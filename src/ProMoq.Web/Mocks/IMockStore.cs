using ProMoq.Web.Ai;

namespace ProMoq.Web.Mocks;

/// <summary>
/// Persistence for mocks and their generation run, so the orchestration in <see cref="MockBuilder"/> can be tested
/// without a database. Safe for concurrent calls: every method uses its own short-lived context.
/// </summary>
public interface IMockStore
{
    /// <summary>Creates a <see cref="Data.MockStatus.Generating"/> mock with zero counts and returns its ID.</summary>
    Task<Guid> CreateAsync(int requestedCount, CancellationToken cancellationToken);

    /// <summary>Current counts and status, or null for an unknown mock.</summary>
    Task<MockProgress?> GetProgressAsync(Guid mockId, CancellationToken cancellationToken);

    /// <summary>The requested count of a mock that is still Generating; null if it's unknown or already settled.</summary>
    Task<int?> GetRequestedCountAsync(Guid mockId, CancellationToken cancellationToken);

    /// <summary>
    /// Stores a question that passed both checks, with every cited passage as a source, and counts it generated and
    /// passed, all in one transaction. Its <see cref="Data.MockQuestion.Number"/> is the new passed count, so numbers
    /// stay unique and gap-free under concurrent saves. Returns that number.
    /// </summary>
    Task<int> SavePassedAsync(Guid mockId, GeneratedQuestion question, CancellationToken cancellationToken);

    /// <summary>Counts one rejected question; <paramref name="generated"/> also counts it generated.</summary>
    Task RecordRejectedAsync(Guid mockId, bool generated, CancellationToken cancellationToken);

    /// <summary>
    /// Settles a Generating mock once every question is done: Ready if any passed, otherwise Failed with
    /// <paramref name="noneGeneratedReason"/> when nothing was generated (<see cref="MockMessages.NoneGenerated"/> or
    /// a cause-specific message, S3.2.5), else <see cref="MockMessages.NonePassed"/>. Returns the final progress.
    /// </summary>
    Task<MockProgress> FinishAsync(Guid mockId, string noneGeneratedReason, CancellationToken cancellationToken);

    /// <summary>
    /// Settles a Generating mock whose run stopped early, the way startup recovery does: Ready if any question passed
    /// (they're stored and can be sat, S3.2.4 AC2), otherwise Failed with <paramref name="reason"/>. Not cancellable: it
    /// runs after the work stopped.
    /// </summary>
    Task SettleAsync(Guid mockId, string reason);

    /// <summary>
    /// Settles mocks a previous run left Generating: Ready if any question passed, otherwise Failed with
    /// <see cref="MockMessages.Interrupted"/>. Run at startup, before requests are served.
    /// </summary>
    Task<MockRecovery> RecoverInterruptedAsync(CancellationToken cancellationToken);
}

/// <summary>How many interrupted mocks startup recovery settled, by outcome.</summary>
public sealed record MockRecovery(int Ready, int Failed);
