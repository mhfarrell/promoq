using ProMoq.Web.Ai;
using ProMoq.Web.Mocks;
using MockStatus = ProMoq.Web.Data.MockStatus;

namespace ProMoq.UnitTests;

/// <summary>
/// One mock held in memory, applying the store's calls the way <see cref="MockStore"/> does (numbers are the passed
/// count after each save). Thread-safe, since the builder saves questions in parallel.
/// </summary>
internal sealed class InMemoryMockStore(int requested) : IMockStore
{
    private readonly Lock _lock = new();
    private readonly List<(int Number, GeneratedQuestion Question)> _saved = [];

    public Guid MockId { get; } = Guid.NewGuid();

    public MockStatus Status { get; private set; } = MockStatus.Generating;

    public int Generated { get; private set; }

    public int Passed { get; private set; }

    public int Rejected { get; private set; }

    public string? FailureReason { get; private set; }

    public bool Finished { get; private set; }

    /// <summary>When set, <see cref="SavePassedAsync"/> throws it, as a database failure would.</summary>
    public Exception? SaveFailure { get; set; }

    public IReadOnlyList<(int Number, GeneratedQuestion Question)> Saved
    {
        get
        {
            lock (_lock)
            {
                return [.. _saved];
            }
        }
    }

    public Task<Guid> CreateAsync(int requestedCount, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<MockProgress?> GetProgressAsync(Guid mockId, CancellationToken cancellationToken) =>
        Task.FromResult<MockProgress?>(Snapshot());

    public Task<int?> GetRequestedCountAsync(Guid mockId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult(mockId == MockId && Status == MockStatus.Generating ? requested : (int?)null);
        }
    }

    public Task<int> SavePassedAsync(Guid mockId, GeneratedQuestion question, CancellationToken cancellationToken)
    {
        if (SaveFailure is not null)
        {
            throw SaveFailure;
        }

        lock (_lock)
        {
            Passed++;
            Generated++;
            _saved.Add((Passed, question));
            return Task.FromResult(Passed);
        }
    }

    public Task RecordRejectedAsync(Guid mockId, bool generated, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            Rejected++;
            Generated += generated ? 1 : 0;
        }

        return Task.CompletedTask;
    }

    public Task<MockProgress> FinishAsync(Guid mockId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            Finished = true;
            Status = Passed > 0 ? MockStatus.Ready : MockStatus.Failed;
            FailureReason = Passed > 0 ? null : MockMessages.NonePassed;
        }

        return Task.FromResult(Snapshot());
    }

    public Task FailAsync(Guid mockId, string reason)
    {
        lock (_lock)
        {
            if (Status == MockStatus.Generating)
            {
                Status = MockStatus.Failed;
                FailureReason = reason;
            }
        }

        return Task.CompletedTask;
    }

    public Task<MockRecovery> RecoverInterruptedAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    private MockProgress Snapshot()
    {
        lock (_lock)
        {
            return new MockProgress(MockId, Status, requested, Generated, Passed, Rejected, FailureReason);
        }
    }
}
