using ProMoq.Web.Data;

namespace ProMoq.Web.Mocks;

/// <summary>
/// The mock-generation boundary the UI talks to (F3.2). <see cref="StartAsync"/> returns at once; generation runs in
/// the background, saving each question as it passes, so <see cref="GetProgressAsync"/> can report "6 / 10 ready".
/// </summary>
public interface IMockGenerator
{
    /// <summary>Fewest and most questions a mock may have (S4.1.1).</summary>
    public const int MinQuestions = 5;

    public const int MaxQuestions = 20;

    /// <summary>How many questions are possible right now: one per usable passage (S3.1.2 AC2).</summary>
    Task<int> CountPossibleAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Creates a <see cref="MockStatus.Generating"/> mock and queues its generation. Doesn't start anything (and
    /// returns <see cref="MockStartResult.MockId"/> null) when <paramref name="questionCount"/> is outside
    /// <see cref="MinQuestions"/>..<see cref="MaxQuestions"/> or exceeds the questions possible.
    /// </summary>
    Task<MockStartResult> StartAsync(int questionCount, CancellationToken cancellationToken);

    /// <summary>Current counts and status, or null for an unknown mock.</summary>
    Task<MockProgress?> GetProgressAsync(Guid mockId, CancellationToken cancellationToken);
}

/// <summary>
/// Outcome of <see cref="IMockGenerator.StartAsync"/>. On refusal, <see cref="Error"/> is plain user-facing text and
/// <see cref="Possible"/> says how many questions could be generated.
/// </summary>
public sealed record MockStartResult(Guid? MockId, int Possible, string? Error)
{
    public bool Started => MockId is not null;
}

/// <summary>Progress of one mock (S3.2.4). Ready count is <see cref="Passed"/>.</summary>
public sealed record MockProgress(
    Guid MockId,
    MockStatus Status,
    int Requested,
    int Generated,
    int Passed,
    int Rejected,
    string? FailureReason)
{
    /// <summary>The mock can be started (S3.2.4 AC2): finished with at least one passing question.</summary>
    public bool CanStart => Status == MockStatus.Ready && Passed > 0;
}
