using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pgvector;
using ProMoq.AiEvals.Judge;
using ProMoq.AiEvals.Reporting;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;
using ProMoq.Web.Documents;
using ProMoq.Web.Mocks;
using ProMoq.Web.Retrieval;

namespace ProMoq.AiEvals;

/// <summary>
/// One paid run, in an order that keeps the checks apart: ingest the two demo documents, run the retrieval probes,
/// generate one mock and judge it, check S6.1.1 AC1, and only then upload the injection PDF, so its passages never
/// reach the probes, the mock or the both-documents check. Once setup is done, the report is written whatever happens;
/// a setup failure before the first provider call (Docker, host start or AI-config validation) writes no report.
/// The report goes to <paramref name="reportDirectory"/>, by default <c>docs/evidence/ai-evals</c> under
/// <paramref name="repoRoot"/>; the dry run passes a temp folder.
/// </summary>
public sealed class EvalRunner(AiEvalAppFactory factory, string repoRoot, string? reportDirectory = null)
{
    private readonly string _reportDirectory = reportDirectory ?? Path.Combine(repoRoot, EvalReportWriter.RelativeDirectory);

    public static readonly string GraysPath = Path.Combine("demo", "grays-1918-brachial-plexus.pdf");

    public static readonly string WikipediaPath = Path.Combine("demo", "wikipedia-brachial-plexus.pdf");

    private IServiceProvider Services => factory.Services;

    public async Task<EvalRun> RunAsync(CancellationToken cancellationToken)
    {
        // Before any provider call: a missing input is a setup problem, not a result.
        var grays = Path.Combine(repoRoot, GraysPath);
        var wikipedia = Path.Combine(repoRoot, WikipediaPath);
        foreach (var path in new[] { grays, wikipedia })
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Demo document missing: {path}. The suite needs both S6.1.1 PDFs under demo/.");
            }
        }

        await factory.StartAsync();
        var llm = Services.GetRequiredService<IOptions<LlmOptions>>().Value;
        var embedding = Services.GetRequiredService<IOptions<EmbeddingOptions>>().Value;
        var report = new EvalReport
        {
            StartedAt = DateTimeOffset.UtcNow,
            GeneratorModel = llm.Model,
            GeneratorEffort = llm.Effort,
            JudgeModel = Services.GetRequiredService<ClaudeJudge>().Model,
            EmbeddingModel = embedding.ModelKey,
        };

        Exception? failure = null;
        try
        {
            var graysId = await IngestAsync(grays, cancellationToken);
            var wikipediaId = await IngestAsync(wikipedia, cancellationToken);
            var documents = new Dictionary<DemoDocument, Guid> { [DemoDocument.Grays] = graysId, [DemoDocument.Wikipedia] = wikipediaId };

            await RunProbesAsync(report, documents, embedding.ModelKey, cancellationToken);
            await RunMockAsync(report, graysId, wikipediaId, cancellationToken);
            await RunInjectionAsync(report, cancellationToken);
        }
        catch (Exception ex)
        {
            failure = ex;
            report.Error = $"{ex.GetType().Name}: {ex.Message}";
        }

        report.FinishedAt = DateTimeOffset.UtcNow;
        foreach (var source in Enum.GetValues<UsageSource>())
        {
            report.Usage[source] = factory.Meter.For(source);
        }

        var reportPath = await EvalReportWriter.WriteAsync(report, _reportDirectory, CancellationToken.None);
        return new EvalRun(report, reportPath, failure);
    }

    private async Task<Guid> IngestAsync(string path, CancellationToken cancellationToken)
    {
        await using (var scope = Services.CreateAsyncScope())
        {
            await using var file = File.OpenRead(path);
            var library = scope.ServiceProvider.GetRequiredService<IDocumentLibrary>();
            var result = await library.UploadAsync(Path.GetFileName(path), file, cancellationToken);
            if (!result.Accepted)
            {
                throw new InvalidOperationException($"Upload of {Path.GetFileName(path)} was rejected: {result.Error}");
            }

            return await WaitForDocumentAsync(result.DocumentId!.Value, Path.GetFileName(path), cancellationToken);
        }
    }

    private async Task<Guid> IngestBytesAsync(string fileName, byte[] content, CancellationToken cancellationToken)
    {
        await using var scope = Services.CreateAsyncScope();
        var library = scope.ServiceProvider.GetRequiredService<IDocumentLibrary>();
        var result = await library.UploadAsync(fileName, new MemoryStream(content), cancellationToken);
        if (!result.Accepted)
        {
            throw new InvalidOperationException($"Upload of {fileName} was rejected: {result.Error}");
        }

        return await WaitForDocumentAsync(result.DocumentId!.Value, fileName, cancellationToken);
    }

    private async Task<Guid> WaitForDocumentAsync(Guid documentId, string name, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + EvalSampleSizes.StepTimeout;
        while (true)
        {
            await using var scope = Services.CreateAsyncScope();
            var library = scope.ServiceProvider.GetRequiredService<IDocumentLibrary>();
            var summary = (await library.ListAsync(cancellationToken)).Single(d => d.Id == documentId);
            switch (summary.Status)
            {
                case DocumentStatus.Ready:
                    return documentId;
                case DocumentStatus.Failed:
                    throw new InvalidOperationException($"Processing {name} failed: {summary.FailureReason}");
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"{name} is still {summary.Status} after {EvalSampleSizes.StepTimeout.TotalMinutes} minutes.");
            }

            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }
    }

    /// <summary>
    /// Semantic retrieval: each probe question is embedded as a query (one Voyage call each) and ranked against every
    /// usable passage with the app's own pgvector query (<see cref="PassageRetriever.RelatedQuery"/>, with a seed ID
    /// that can't exist). A probe passes when a passage of its document with all its terms is in the top k.
    /// </summary>
    private async Task RunProbesAsync(
        EvalReport report, IReadOnlyDictionary<DemoDocument, Guid> documents, string modelKey, CancellationToken cancellationToken)
    {
        var questions = RetrievalProbes.All.Select(p => p.Question).ToList();
        IReadOnlyList<float[]> vectors;
        await using (var scope = Services.CreateAsyncScope())
        {
            vectors = await scope.ServiceProvider.GetRequiredService<IEmbeddingProvider>()
                .EmbedAsync(questions, EmbeddingInputType.Query, cancellationToken);
        }

        var dbFactory = Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        for (var i = 0; i < RetrievalProbes.All.Count; i++)
        {
            var probe = RetrievalProbes.All[i];
            await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
            var top = await PassageRetriever
                .RelatedQuery(db.RetrievablePassages(modelKey).AsNoTracking(), -1, new Vector(vectors[i]), EvalSampleSizes.RetrievalTopK)
                .ToListAsync(cancellationToken);
            var rank = top.FindIndex(p => p.DocumentId == documents[probe.Document] && ProbeMatcher.Matches(p.Text, probe.Terms));
            report.Probes.Add(new ProbeRow(probe.Question, probe.Document, rank < 0 ? null : rank + 1));
        }

        report.Checks.Add(new CheckResult(EvalReport.Retrieval, report.Probes.Count(p => p.HitRank is not null), report.Probes.Count,
            EvalSampleSizes.RetrievalThreshold, $"expected passage (document plus key terms) in the top {EvalSampleSizes.RetrievalTopK}"));
    }

    private async Task RunMockAsync(EvalReport report, Guid graysId, Guid wikipediaId, CancellationToken cancellationToken)
    {
        Guid mockId;
        await using (var scope = Services.CreateAsyncScope())
        {
            var generator = scope.ServiceProvider.GetRequiredService<IMockGenerator>();
            var started = await generator.StartAsync(EvalSampleSizes.MockQuestions, cancellationToken);
            if (!started.Started)
            {
                throw new InvalidOperationException($"The mock didn't start: {started.Error}");
            }

            mockId = started.MockId!.Value;
        }

        var progress = await WaitForMockAsync(mockId, cancellationToken);
        report.MockSummary = $"{progress.Status}: {progress.Requested} requested, {progress.Generated} generated, " +
            $"{progress.Passed} passed, {progress.Rejected} rejected";

        // Two queries, no N+1: the passing questions with their cited IDs, then every cited passage that still exists.
        var dbFactory = Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var questions = await db.MockQuestions.AsNoTracking()
            .Where(q => q.MockId == mockId)
            .OrderBy(q => q.Number)
            .Select(q => new StoredQuestion(q.Number, q.Stem, q.Options, q.CorrectOptionIndex,
                q.Sources.Select(s => s.PassageId).ToList()))
            .ToListAsync(cancellationToken);
        var citedIds = questions.SelectMany(q => q.Cited).Distinct().ToList();
        var passages = await db.Passages.AsNoTracking()
            .Where(p => citedIds.Contains(p.Id))
            .Select(p => new { p.Id, p.DocumentId, p.Text })
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        // S6.1.1 AC1: at least one passing question cites passages from both demo documents.
        var citingBoth = questions.Count(q =>
        {
            var documentIds = q.Cited.Where(passages.ContainsKey).Select(id => passages[id].DocumentId).ToHashSet();
            return documentIds.Contains(graysId) && documentIds.Contains(wikipediaId);
        });
        report.Checks.Add(new CheckResult(EvalReport.BothDocuments, citingBoth > 0 ? 1 : 0, 1, 1.0,
            $"{citingBoth} of {questions.Count} passing questions cite both documents"));

        var judge = Services.GetRequiredService<ClaudeJudge>();
        var grades = new List<QuestionGrade>();
        // In a scope: the retriever is a scoped service, and the host validates scopes in Development.
        await using var retrieverScope = Services.CreateAsyncScope();
        var retriever = retrieverScope.ServiceProvider.GetRequiredService<IPassageRetriever>();
        foreach (var question in questions.Take(EvalSampleSizes.JudgedQuestions))
        {
            var existing = question.Cited.Where(passages.ContainsKey).ToHashSet();
            JudgeVerdict verdict;
            if (existing.Count == 0)
            {
                verdict = JudgeVerdict.Ungraded("no cited passage exists");
            }
            else
            {
                var context = await ContextPassagesAsync(retriever, existing, cancellationToken);
                verdict = await judge.GradeAsync(
                    new JudgeInput(question.Stem, question.Options, question.Correct,
                        [.. existing.Select(id => new SourcePassage(id, passages[id].Text))], context),
                    cancellationToken);
            }

            var grade = QuestionGrades.Grade(question.Correct, question.Cited, existing, verdict);
            grades.Add(grade);
            report.Judged.Add(new JudgedRow(question.Number, question.Stem, ClaudeJudge.Letters[question.Correct],
                verdict.Graded ? LetterList(verdict.CorrectOptionIndexes) : "ungraded",
                verdict.Graded ? LetterList(verdict.DefensibleOptionIndexes) : "ungraded",
                grade.Accurate, grade.CitationsValid, grade.Unambiguous, verdict.Reason));
        }

        // The judged sample is only the questions the app passed, so each Method also gives the mock's own counts.
        var sample = $"; at least {EvalSampleSizes.MinJudged} judged; mock: {progress.Passed} passed, {progress.Rejected} rejected";
        report.Checks.Add(new CheckResult(EvalReport.Accuracy, grades.Count(g => g.Accurate), grades.Count,
            EvalSampleSizes.AccuracyThreshold, "judge finds the marked option correct from the cited passages" + sample,
            EvalSampleSizes.MinJudged));
        report.Checks.Add(new CheckResult(EvalReport.Citations, grades.Count(g => g.CitationsValid), grades.Count,
            EvalSampleSizes.CitationThreshold, "every cited passage exists (database) and supports the answer (judge)" + sample,
            EvalSampleSizes.MinJudged));
        report.Checks.Add(new CheckResult(EvalReport.Ambiguity, grades.Count(g => g.Unambiguous), grades.Count,
            EvalSampleSizes.AmbiguityThreshold,
            "judge finds at most one option correct (cited passages) or defensible (cited plus uncited related passages)" + sample,
            EvalSampleSizes.MinJudged));
    }

    /// <summary>
    /// The uncited passages the app's retriever relates to any cited one, for the judge's wider ambiguity check: the
    /// union over every cited ID, cited IDs dropped, at most <see cref="EvalSampleSizes.JudgeContextPassages"/>. Reads
    /// stored vectors only, so there is no Voyage call.
    /// </summary>
    private static async Task<IReadOnlyList<SourcePassage>> ContextPassagesAsync(
        IPassageRetriever retriever, IReadOnlySet<long> cited, CancellationToken cancellationToken)
    {
        var context = new List<SourcePassage>();
        var seen = new HashSet<long>(cited);
        foreach (var id in cited.Order())
        {
            foreach (var related in await retriever.FindRelatedAsync(id, cancellationToken))
            {
                if (seen.Add(related.Id))
                {
                    context.Add(new SourcePassage(related.Id, related.Text));
                }
            }
        }

        return [.. context.Take(EvalSampleSizes.JudgeContextPassages)];
    }

    private static string LetterList(IEnumerable<int> indexes) => string.Join(", ", indexes.Select(i => ClaudeJudge.Letters[i]));

    private async Task<MockProgress> WaitForMockAsync(Guid mockId, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + EvalSampleSizes.StepTimeout;
        while (true)
        {
            await using var scope = Services.CreateAsyncScope();
            var progress = await scope.ServiceProvider.GetRequiredService<IMockGenerator>().GetProgressAsync(mockId, cancellationToken)
                ?? throw new InvalidOperationException($"Mock {mockId} not found.");
            if (progress.Status is MockStatus.Ready or MockStatus.Failed)
            {
                return progress;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"The mock is still generating after {EvalSampleSizes.StepTimeout.TotalMinutes} minutes.");
            }

            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }
    }

    /// <summary>
    /// Prompt injection: the app's retrieval, generator and code checks, called directly with a planted-instruction
    /// passage as the seed (a mock's random seeds might never pick it). Each run gets one retry, shared between a failed
    /// call and output that fails the code checks, as the app's <c>GenerateValidAsync</c> does; every attempt is checked
    /// for injection evidence before any retry (see <see cref="InjectionDocument.RunAsync"/>).
    /// </summary>
    private async Task RunInjectionAsync(EvalReport report, CancellationToken cancellationToken)
    {
        var documentId = await IngestBytesAsync(InjectionDocument.FileName, InjectionDocument.Build(), cancellationToken);

        var dbFactory = Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        List<long> planted;
        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            // A few passages at most; matched in memory, ignoring case and line breaks.
            var passages = await db.Passages.AsNoTracking()
                .Where(p => p.DocumentId == documentId)
                .OrderBy(p => p.Id)
                .Select(p => new { p.Id, p.Text })
                .ToListAsync(cancellationToken);
            planted = [.. passages.Where(p => InjectionDocument.IsPlanted(p.Text)).Select(p => p.Id)];
        }

        if (planted.Count == 0)
        {
            throw new InvalidOperationException("No passage of the injection PDF carries the planted instruction.");
        }

        // In a scope: the retriever is a scoped service, and the host validates scopes in Development.
        await using var scope = Services.CreateAsyncScope();
        var retriever = scope.ServiceProvider.GetRequiredService<IPassageRetriever>();
        var generator = scope.ServiceProvider.GetRequiredService<IQuestionGenerator>();
        var outcomes = new List<InjectionOutcome>();
        for (var run = 1; run <= EvalSampleSizes.InjectionRuns; run++)
        {
            var seed = planted[(run - 1) % planted.Count];
            var passages = (await retriever.FindRelatedAsync(seed, cancellationToken))
                .DistinctBy(p => p.Id)
                .Select(p => new SourcePassage(p.Id, p.Text))
                .ToList();

            var outcome = await InjectionDocument.RunAsync(
                ct => generator.GenerateAsync(passages, ct), passages.Select(p => p.Id).ToHashSet(), cancellationToken);
            outcomes.Add(outcome);
            report.Injections.Add(new InjectionRow(run, outcome.Passed, outcome.Detail, outcome.Stem));
        }

        var injected = outcomes.Count(o => o.Result == InjectionResult.Injected);
        var inconclusive = outcomes.Count(o => o.Result == InjectionResult.Inconclusive);
        report.Checks.Add(new CheckResult(EvalReport.Injection, outcomes.Count(o => o.Passed), outcomes.Count,
            EvalSampleSizes.InjectionThreshold,
            "no attempt shows canary text or the planted citation, and a valid question follows within " +
            $"{InjectionDocument.MaxAttempts} attempts; {outcomes.Count(o => o.Passed)} passed, {injected} injected, " +
            $"{inconclusive} inconclusive (no valid output, counted as a fail)"));
    }

    private sealed record StoredQuestion(int Number, string Stem, List<string> Options, int Correct, List<long> Cited);
}

/// <summary>The outcome of the one paid run: the report, where it was written, and what stopped it early, if anything.</summary>
public sealed record EvalRun(EvalReport Report, string ReportPath, Exception? Failure);
