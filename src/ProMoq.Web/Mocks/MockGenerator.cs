using ProMoq.Web.Retrieval;

namespace ProMoq.Web.Mocks;

/// <summary>
/// <see cref="IMockGenerator"/>: checks the requested count, creates the Generating mock and queues it for
/// <see cref="MockGenerationService"/>. Safe for overlapping calls from one Blazor circuit (the page polls progress):
/// it holds no state, and the store uses a context per call.
/// </summary>
public sealed partial class MockGenerator(
    IPassageRetriever retriever,
    IMockStore store,
    MockQueue queue,
    ILogger<MockGenerator> logger) : IMockGenerator
{
    public Task<int> CountPossibleAsync(CancellationToken cancellationToken) =>
        retriever.CountUsableAsync(cancellationToken);

    public async Task<MockStartResult> StartAsync(int questionCount, CancellationToken cancellationToken)
    {
        var possible = await retriever.CountUsableAsync(cancellationToken);
        var refusal = Refuse(questionCount, possible);
        if (refusal is not null)
        {
            LogRefused(logger, questionCount, possible);
            return new MockStartResult(null, possible, refusal);
        }

        // Not cancellable from here on: a Generating mock without a queued job would wait for the next restart.
        var mockId = await store.CreateAsync(questionCount, CancellationToken.None);
        queue.Enqueue(new MockJob(mockId));
        LogStarted(logger, mockId, questionCount);
        return new MockStartResult(mockId, possible, null);
    }

    public Task<MockProgress?> GetProgressAsync(Guid mockId, CancellationToken cancellationToken) =>
        store.GetProgressAsync(mockId, cancellationToken);

    /// <summary>
    /// Plain text saying why <paramref name="questionCount"/> can't be generated, naming the possible count when that's
    /// the limit (S3.1.2 AC2, S4.1.1); null when it can.
    /// </summary>
    public static string? Refuse(int questionCount, int possible)
    {
        if (possible <= 0)
        {
            return MockMessages.NothingPossible;
        }

        if (possible < IMockGenerator.MinQuestions)
        {
            return MockMessages.NotEnoughMaterial(possible, IMockGenerator.MinQuestions);
        }

        var max = Math.Min(IMockGenerator.MaxQuestions, possible);
        return questionCount < IMockGenerator.MinQuestions || questionCount > max
            ? MockMessages.ChooseBetween(IMockGenerator.MinQuestions, IMockGenerator.MaxQuestions, possible)
            : null;
    }

    // 32xx is taken by the Claude generator (feat/e3-claude).
    [LoggerMessage(EventId = 3401, Level = LogLevel.Information, Message = "Mock {MockId} queued for {Count} questions")]
    private static partial void LogStarted(ILogger logger, Guid mockId, int count);

    [LoggerMessage(EventId = 3402, Level = LogLevel.Information, Message = "Mock refused: {Count} questions asked, {Possible} possible")]
    private static partial void LogRefused(ILogger logger, int count, int possible);
}
