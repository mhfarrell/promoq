using Microsoft.Extensions.Options;
using ProMoq.Web.Ai;
using ProMoq.Web.Retrieval;

namespace ProMoq.Web.Mocks;

/// <summary>
/// Generates one queued mock (S3.2.1, S3.2.3, S3.2.4). Picks the seeds, then for each seed, with up to
/// <see cref="GenerationOptions.MaxParallel"/> in flight: retrieve related passages, generate, run the code checks,
/// shuffle the options (S3.2.3), run the one model check, and save the question as soon as it passes, so progress shows "6 / 10 ready".
/// <para>
/// <b>Counting.</b> Every seed ends as exactly one of Passed or Rejected; Generated is counted alongside:
/// <list type="bullet">
/// <item><b>Generated</b> +1 once per seed if <see cref="IQuestionGenerator.GenerateAsync"/> returned a question on
/// either attempt, whatever happened to it next. Two failed calls (exceptions) count nothing here.</item>
/// <item><b>Passed</b> +1 when the question passed both checks; it's stored in the same transaction.</item>
/// <item><b>Rejected</b> +1 when a seed ends without a stored question: retrieval returned nothing or threw;
/// generation threw or failed the code checks on both attempts; the model check said no; or the model check threw
/// twice.</item>
/// </list>
/// So when a mock finishes normally, Passed + Rejected = seeds picked (at most Requested), and
/// Passed ≤ Generated ≤ seeds picked.
/// </para>
/// <para>
/// <b>Retries (S3.2.1 AC4).</b> A generation exception and output failing the code checks share one retry: at most two
/// <see cref="IQuestionGenerator.GenerateAsync"/> calls per seed. A "no" from <see cref="IQuestionGenerator.CheckAsync"/>
/// discards the question with no retry; an exception from it retries the check once (not the generation). One
/// question's failure never fails the mock. A store failure stops the run, and the mock is settled as startup recovery
/// would: Ready with what passed, otherwise Failed. Cancellation at shutdown is never counted as a failure: the mock stays
/// Generating and startup recovery settles it.
/// </para>
/// Never logs passage text or model output (including check reasons and generator exception messages): IDs, attempt
/// numbers, defect codes and exception types only.
/// </summary>
public sealed partial class MockBuilder(
    IPassageRetriever retriever,
    IQuestionGenerator generator,
    IMockStore store,
    IRandomSource randomSource,
    IOptions<GenerationOptions> options,
    ILogger<MockBuilder> logger)
{
    /// <summary>The first try and the one retry (S3.2.1 AC4).</summary>
    public const int MaxAttempts = 2;

    private readonly int _maxParallel = Math.Clamp(options.Value.MaxParallel, 1, GenerationOptions.MaxParallelLimit);

    public async Task BuildAsync(Guid mockId, CancellationToken cancellationToken)
    {
        try
        {
            var requested = await store.GetRequestedCountAsync(mockId, cancellationToken);
            if (requested is null)
            {
                LogNotGenerating(logger, mockId);
                return;
            }

            var random = randomSource.Create();
            var picked = await retriever.PickSeedsAsync(requested.Value, random, cancellationToken);
            var seeds = picked.Distinct().Take(requested.Value).ToArray();
            if (seeds.Length == 0)
            {
                LogNoSeeds(logger, mockId);
                await store.SettleAsync(mockId, MockMessages.NoMaterial);
                return;
            }

            // Random isn't thread-safe, so every seed's option order is drawn here, in seed order, before the parallel
            // loop: the loop never touches it, and a seeded source gives the same orders every run.
            var work = seeds.Select(seed => new SeedWork(seed, OptionShuffle.Draw(random))).ToArray();

            // Retrieval is quick next to a model call, so it runs one at a time: the retriever needn't be thread-safe.
            using var retrievalGate = new SemaphoreSlim(1, 1);
            var failures = new FailureCauses();
            var parallel = new ParallelOptions { MaxDegreeOfParallelism = _maxParallel, CancellationToken = cancellationToken };
            await Parallel.ForEachAsync(
                work, parallel, async (item, token) => await BuildQuestionAsync(mockId, item, retrievalGate, failures, token));

            // S3.2.5: when every failed call had the same known cause, a mock with nothing generated says which.
            var noneGenerated = MockMessages.NoneGeneratedFor(failures.Shared);
            var result = await store.FinishAsync(mockId, noneGenerated, cancellationToken);
            LogFinished(logger, mockId, result.Status, result.Passed, result.Requested, result.Generated, result.Rejected);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutting down. The mock stays Generating; startup recovery keeps what passed.
            LogInterrupted(logger, mockId);
            throw;
        }
        catch (Exception ex)
        {
            // Store and retrieval failures land here (per-question generator failures are handled per question).
            // Questions already saved stay usable: Ready if any passed, otherwise Failed (S3.2.4 AC2).
            LogUnexpected(logger, ex, mockId);
            await store.SettleAsync(mockId, MockMessages.Unexpected);
        }
    }

    /// <summary>One seed, start to finish. Throws only for cancellation or a store failure.</summary>
    private async Task BuildQuestionAsync(
        Guid mockId, SeedWork work, SemaphoreSlim retrievalGate, FailureCauses failures, CancellationToken cancellationToken)
    {
        var seedId = work.SeedId;
        var outcome = await TryBuildQuestionAsync(mockId, work, retrievalGate, failures, cancellationToken);
        if (outcome.Question is null)
        {
            await store.RecordRejectedAsync(mockId, outcome.Generated, cancellationToken);
            return;
        }

        var number = await store.SavePassedAsync(mockId, outcome.Question, cancellationToken);
        LogPassed(logger, mockId, seedId, number);
    }

    private async Task<SeedOutcome> TryBuildQuestionAsync(
        Guid mockId, SeedWork work, SemaphoreSlim retrievalGate, FailureCauses failures, CancellationToken cancellationToken)
    {
        var seedId = work.SeedId;
        var passages = await RetrieveAsync(mockId, seedId, retrievalGate, failures, cancellationToken);
        if (passages.Count == 0)
        {
            return new SeedOutcome(null, Generated: false);
        }

        var (valid, generated) = await GenerateValidAsync(mockId, seedId, passages, failures, cancellationToken);
        if (valid is null)
        {
            return new SeedOutcome(null, generated);
        }

        // Shuffled before the model check, so the check and the stored question see the same order (S3.2.3).
        var question = OptionShuffle.Apply(valid, work.OptionOrder);

        // The model check sees only the passages the question cites (S3.2.3 AC2), in citation order.
        var byId = passages.ToDictionary(p => p.Id);
        var cited = question.CitedPassageIds.Select(id => byId[id]).ToArray();
        var passed = await CheckAsync(mockId, seedId, question, cited, cancellationToken);
        return new SeedOutcome(passed ? question : null, Generated: true);
    }

    /// <summary>The seed and its related passages, de-duplicated; empty if the seed isn't usable or retrieval failed.</summary>
    private async Task<IReadOnlyList<SourcePassage>> RetrieveAsync(
        Guid mockId, long seedId, SemaphoreSlim retrievalGate, FailureCauses failures, CancellationToken cancellationToken)
    {
        IReadOnlyList<RetrievedPassage> retrieved;
        await retrievalGate.WaitAsync(cancellationToken);
        try
        {
            retrieved = await retriever.FindRelatedAsync(seedId, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogRetrievalFailed(logger, mockId, seedId, ex.GetType().Name);
            failures.Record(GenerationFailureCause.Other);
            return [];
        }
        finally
        {
            retrievalGate.Release();
        }

        var passages = retrieved
            .DistinctBy(p => p.Id)
            .Select(p => new SourcePassage(p.Id, p.Text))
            .ToArray();
        if (passages.Length == 0)
        {
            LogSeedNotUsable(logger, mockId, seedId);
        }

        return passages;
    }

    /// <summary>Generate and run the code checks, with one retry shared by exceptions and invalid output.</summary>
    private async Task<(GeneratedQuestion? Question, bool Generated)> GenerateValidAsync(
        Guid mockId, long seedId, IReadOnlyList<SourcePassage> passages, FailureCauses failures, CancellationToken cancellationToken)
    {
        var retrievedIds = passages.Select(p => p.Id).ToHashSet();
        var generated = false;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            GeneratedQuestion output;
            try
            {
                output = await generator.GenerateAsync(passages, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // An HttpClient timeout is an OperationCanceledException too; it's a failure, not a shutdown.
                LogGenerateFailed(logger, mockId, seedId, attempt, ex.GetType().Name);
                failures.Record(ex is QuestionGenerationException generation ? generation.Cause : GenerationFailureCause.Other);
                continue;
            }

            generated = true;
            var validation = QuestionValidator.Validate(output, retrievedIds);
            if (validation.IsValid)
            {
                return (validation.Question, true);
            }

            LogInvalidOutput(logger, mockId, seedId, attempt, validation.Defect);
        }

        return (null, generated);
    }

    /// <summary>The one model check: "no" discards at once; an exception gets one retry.</summary>
    private async Task<bool> CheckAsync(
        Guid mockId,
        long seedId,
        GeneratedQuestion question,
        IReadOnlyList<SourcePassage> cited,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            QuestionCheck? check;
            try
            {
                check = await generator.CheckAsync(question, cited, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                LogCheckFailed(logger, mockId, seedId, attempt, ex.GetType().Name);
                continue;
            }

            if (check is { Passed: true })
            {
                return true;
            }

            // The check's reason is model output, so it isn't logged.
            LogCheckRejected(logger, mockId, seedId);
            return false;
        }

        return false;
    }

    /// <summary>
    /// The causes of every failed generation call and retrieval in one run (S3.2.5). Thread-safe: seeds run in
    /// parallel.
    /// </summary>
    private sealed class FailureCauses
    {
        private readonly Lock _lock = new();
        private GenerationFailureCause? _first;
        private bool _mixed;

        /// <summary>The one cause every recorded failure shared; null when none was recorded or they differ.</summary>
        public GenerationFailureCause? Shared
        {
            get
            {
                lock (_lock)
                {
                    return _mixed ? null : _first;
                }
            }
        }

        public void Record(GenerationFailureCause cause)
        {
            lock (_lock)
            {
                _first ??= cause;
                _mixed |= _first != cause;
            }
        }
    }

    private sealed record SeedOutcome(GeneratedQuestion? Question, bool Generated);

    /// <summary>One seed and the option order its question gets, drawn before the parallel loop.</summary>
    private sealed record SeedWork(long SeedId, IReadOnlyList<int> OptionOrder);

    [LoggerMessage(EventId = 3001, Level = LogLevel.Information, Message = "Mock {MockId} finished {Status}: {Passed} of {Requested} passed ({Generated} generated, {Rejected} rejected)")]
    private static partial void LogFinished(
        ILogger logger, Guid mockId, Data.MockStatus status, int passed, int requested, int generated, int rejected);

    [LoggerMessage(EventId = 3002, Level = LogLevel.Debug, Message = "Mock {MockId}: the question from seed {SeedId} passed as number {Number}")]
    private static partial void LogPassed(ILogger logger, Guid mockId, long seedId, int number);

    [LoggerMessage(EventId = 3003, Level = LogLevel.Warning, Message = "Mock {MockId}: generating from seed {SeedId} failed on attempt {Attempt} ({ExceptionType})")]
    private static partial void LogGenerateFailed(ILogger logger, Guid mockId, long seedId, int attempt, string exceptionType);

    [LoggerMessage(EventId = 3004, Level = LogLevel.Information, Message = "Mock {MockId}: output from seed {SeedId} failed the code checks on attempt {Attempt} ({Defect})")]
    private static partial void LogInvalidOutput(ILogger logger, Guid mockId, long seedId, int attempt, QuestionDefect defect);

    [LoggerMessage(EventId = 3005, Level = LogLevel.Information, Message = "Mock {MockId}: the model check rejected the question from seed {SeedId}")]
    private static partial void LogCheckRejected(ILogger logger, Guid mockId, long seedId);

    [LoggerMessage(EventId = 3006, Level = LogLevel.Warning, Message = "Mock {MockId}: the model check for seed {SeedId} failed on attempt {Attempt} ({ExceptionType})")]
    private static partial void LogCheckFailed(ILogger logger, Guid mockId, long seedId, int attempt, string exceptionType);

    [LoggerMessage(EventId = 3007, Level = LogLevel.Warning, Message = "Mock {MockId}: retrieval for seed {SeedId} failed ({ExceptionType})")]
    private static partial void LogRetrievalFailed(ILogger logger, Guid mockId, long seedId, string exceptionType);

    [LoggerMessage(EventId = 3008, Level = LogLevel.Information, Message = "Mock {MockId}: seed {SeedId} is no longer usable")]
    private static partial void LogSeedNotUsable(ILogger logger, Guid mockId, long seedId);

    [LoggerMessage(EventId = 3009, Level = LogLevel.Warning, Message = "Mock {MockId} has no usable passages to generate from")]
    private static partial void LogNoSeeds(ILogger logger, Guid mockId);

    [LoggerMessage(EventId = 3010, Level = LogLevel.Warning, Message = "Mock {MockId} isn't waiting to be generated; skipped")]
    private static partial void LogNotGenerating(ILogger logger, Guid mockId);

    [LoggerMessage(EventId = 3011, Level = LogLevel.Warning, Message = "Generating mock {MockId} was interrupted by shutdown")]
    private static partial void LogInterrupted(ILogger logger, Guid mockId);

    [LoggerMessage(EventId = 3012, Level = LogLevel.Error, Message = "Generating mock {MockId} failed unexpectedly")]
    private static partial void LogUnexpected(ILogger logger, Exception exception, Guid mockId);
}
