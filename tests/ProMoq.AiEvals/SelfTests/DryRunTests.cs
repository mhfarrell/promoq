using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using ProMoq.AiEvals.Judge;
using ProMoq.AiEvals.Reporting;
using ProMoq.Web.Ai;

namespace ProMoq.AiEvals.SelfTests;

/// <summary>
/// F8: the paid run's whole orchestration (ingest, probes, mock, judge, injection, report), run free on the Fake
/// providers and a stub judge, with no keys, on a throwaway pgvector Postgres (Docker, like the integration tests'
/// <c>PostgresAppFactory</c>). Always on, never gated. Reports go to a temp folder, never to <c>docs/evidence</c>.
/// Checks are asserted present, not passing: the Fakes don't answer like the real models.
/// </summary>
public sealed partial class DryRunTests
{
    private static readonly string[] AllChecks =
    [
        EvalReport.Retrieval, EvalReport.BothDocuments, EvalReport.Accuracy,
        EvalReport.Citations, EvalReport.Ambiguity, EvalReport.Injection,
    ];

    [Fact]
    public async Task DryRun_WritesAllChecks()
    {
        var outcome = await DryRunAsync(new EchoJudgeModel());

        outcome.Run.Failure.Should().BeNull();
        outcome.Run.Report.Error.Should().BeNull();
        outcome.ReportText.Should().ContainAll(AllChecks);
        outcome.Run.Report.Checks.Select(c => c.Name).Should().BeEquivalentTo(AllChecks);
        outcome.Run.Report.Judged.Should().NotBeEmpty().And.OnlyContain(r => r.JudgeCorrect != "ungraded");
    }

    [Fact]
    public async Task DryRun_JudgeThrows_Report()
    {
        var outcome = await DryRunAsync(new ThrowingJudgeModel());

        outcome.Run.Failure.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be(ThrowingJudgeModel.Message);
        outcome.Run.Report.Error.Should().Contain(ThrowingJudgeModel.Message);
        outcome.ReportText.Should().Contain("The run stopped early")
            .And.Contain(EvalReport.Retrieval).And.Contain(EvalReport.BothDocuments);
        outcome.Run.Report.Check(EvalReport.Accuracy).Should().BeNull("the run stopped at the judge");
        outcome.Run.Report.Check(EvalReport.Injection).Should().BeNull();
    }

    /// <summary>
    /// One run on its own container and temp report folder. Also proves nothing could be spent: the resolved providers
    /// are the Fakes and the judge is the stub, and the meter saw no billed reply from any source.
    /// </summary>
    private static async Task<DryRunOutcome> DryRunAsync(IJudgeModel judge)
    {
        var reportDirectory = Directory.CreateTempSubdirectory("promoq-ai-evals-dry-").FullName;
        var factory = AiEvalAppFactory.ForDryRun(judge);
        try
        {
            var run = await new EvalRunner(factory, RepoRoot.Find(), reportDirectory).RunAsync(CancellationToken.None);

            await using (var scope = factory.Services.CreateAsyncScope())
            {
                scope.ServiceProvider.GetRequiredService<IQuestionGenerator>().Should().BeOfType<FakeQuestionGenerator>();
                scope.ServiceProvider.GetRequiredService<IEmbeddingProvider>().Should().BeOfType<FakeEmbeddingProvider>();
                scope.ServiceProvider.GetRequiredService<IJudgeModel>().Should().BeSameAs(judge);
            }

            foreach (var source in Enum.GetValues<UsageSource>())
            {
                factory.Meter.For(source).Should().Be(new UsageTotals(0, 0, 0), "no {0} call may happen in a dry run", source);
            }

            Path.GetDirectoryName(run.ReportPath).Should().Be(reportDirectory);
            File.Exists(run.ReportPath).Should().BeTrue();
            return new DryRunOutcome(run, await File.ReadAllTextAsync(run.ReportPath));
        }
        finally
        {
            await factory.DisposeAsync();
            Directory.Delete(reportDirectory, recursive: true);
        }
    }

    private sealed record DryRunOutcome(EvalRun Run, string ReportText);

    /// <summary>A judge that agrees with the marked answer and says every cited passage supports it.</summary>
    private sealed partial class EchoJudgeModel : IJudgeModel
    {
        public string Model => "stub-judge";

        public Task<string> CompleteAsync(
            string systemPrompt, string userMessage, IReadOnlyDictionary<string, JsonElement> schema, CancellationToken cancellationToken)
        {
            var cited = userMessage[..userMessage.IndexOf("</passages>", StringComparison.Ordinal)];
            var ids = PassageId().Matches(cited).Select(m => long.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
            var marked = MarkedLetter().Match(userMessage).Groups[1].Value;
            return Task.FromResult(JsonSerializer.Serialize(new
            {
                correct_options = new[] { marked },
                defensible_options = new[] { marked },
                passages = ids.Select(id => new { id, supports_marked_answer = true }),
                reason = "stub",
            }));
        }

        [GeneratedRegex("<passage id=\"(\\d+)\">")]
        private static partial Regex PassageId();

        [GeneratedRegex("<marked_answer letter=\"([A-D])\"/>")]
        private static partial Regex MarkedLetter();
    }

    /// <summary>A judge that fails with something other than <see cref="JudgeUnavailableException"/>.</summary>
    private sealed class ThrowingJudgeModel : IJudgeModel
    {
        public const string Message = "stub judge defect";

        public string Model => "stub-judge";

        public Task<string> CompleteAsync(
            string systemPrompt, string userMessage, IReadOnlyDictionary<string, JsonElement> schema, CancellationToken cancellationToken) =>
            throw new InvalidOperationException(Message);
    }
}
