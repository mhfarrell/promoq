using Microsoft.EntityFrameworkCore;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;

namespace ProMoq.Web.Mocks;

/// <summary>
/// <see cref="IMockStore"/> on PostgreSQL. Counters change only through single-statement increments, so concurrent
/// question saves never lose an update.
/// </summary>
public sealed class MockStore(IDbContextFactory<AppDbContext> dbFactory, TimeProvider timeProvider) : IMockStore
{
    public async Task<Guid> CreateAsync(int requestedCount, CancellationToken cancellationToken)
    {
        var mock = new Mock
        {
            Id = Guid.CreateVersion7(),
            CreatedAt = timeProvider.GetUtcNow(),
            RequestedCount = requestedCount,
            Status = MockStatus.Generating,
        };

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        db.Mocks.Add(mock);
        await db.SaveChangesAsync(cancellationToken);
        return mock.Id;
    }

    public async Task<MockProgress?> GetProgressAsync(Guid mockId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Mocks
            .AsNoTracking()
            .Where(m => m.Id == mockId)
            .Select(m => new MockProgress(
                m.Id, m.Status, m.RequestedCount, m.GeneratedCount, m.PassedCount, m.RejectedCount, m.FailureReason))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<int?> GetRequestedCountAsync(Guid mockId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Mocks
            .AsNoTracking()
            .Where(m => m.Id == mockId && m.Status == MockStatus.Generating)
            .Select(m => (int?)m.RequestedCount)
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<int> SavePassedAsync(Guid mockId, GeneratedQuestion question, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(question);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The increment locks the mock row until commit, so concurrent savers take turns; each then reads its own
        // incremented count back as the question's Number. A failed insert rolls the increment back: no gaps.
        var updated = await db.Mocks
            .Where(m => m.Id == mockId && m.Status == MockStatus.Generating)
            .ExecuteUpdateAsync(
                s => s.SetProperty(m => m.PassedCount, m => m.PassedCount + 1)
                    .SetProperty(m => m.GeneratedCount, m => m.GeneratedCount + 1),
                cancellationToken);
        if (updated == 0)
        {
            throw new InvalidOperationException($"Mock {mockId} is no longer generating.");
        }

        var number = await db.Mocks
            .Where(m => m.Id == mockId)
            .Select(m => m.PassedCount)
            .SingleAsync(cancellationToken);

        db.MockQuestions.Add(new MockQuestion
        {
            MockId = mockId,
            Number = number,
            Stem = question.Stem,
            Options = [.. question.Options],
            CorrectOptionIndex = question.CorrectOptionIndex,
            Explanation = question.Explanation,
            Sources = [.. question.CitedPassageIds.Distinct().Select(id => new MockQuestionSource { PassageId = id })],
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return number;
    }

    public async Task RecordRejectedAsync(Guid mockId, bool generated, CancellationToken cancellationToken)
    {
        var generatedDelta = generated ? 1 : 0;
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await db.Mocks
            .Where(m => m.Id == mockId && m.Status == MockStatus.Generating)
            .ExecuteUpdateAsync(
                s => s.SetProperty(m => m.RejectedCount, m => m.RejectedCount + 1)
                    .SetProperty(m => m.GeneratedCount, m => m.GeneratedCount + generatedDelta),
                cancellationToken);
    }

    public async Task<MockProgress> FinishAsync(Guid mockId, string noneGeneratedReason, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        // Every question of this mock is done by now, so nothing else writes its counts.
        var counts = await db.Mocks
            .Where(m => m.Id == mockId)
            .Select(m => new { m.PassedCount, m.GeneratedCount })
            .SingleAsync(cancellationToken);
        var status = counts.PassedCount > 0 ? MockStatus.Ready : MockStatus.Failed;
        var reason = MockMessages.Finished(counts.PassedCount, counts.GeneratedCount, noneGeneratedReason);
        await db.Mocks
            .Where(m => m.Id == mockId && m.Status == MockStatus.Generating)
            .ExecuteUpdateAsync(
                s => s.SetProperty(m => m.Status, status).SetProperty(m => m.FailureReason, reason),
                cancellationToken);

        return await GetProgressAsync(mockId, cancellationToken)
            ?? throw new InvalidOperationException($"Mock {mockId} disappeared while finishing.");
    }

    public async Task SettleAsync(Guid mockId, string reason)
    {
        await using var db = await dbFactory.CreateDbContextAsync(CancellationToken.None);
        await using var transaction = await db.Database.BeginTransactionAsync(CancellationToken.None);

        // Same rule as startup recovery: questions that passed were saved one by one, so they can still be sat.
        await db.Mocks
            .Where(m => m.Id == mockId && m.Status == MockStatus.Generating && m.PassedCount > 0)
            .ExecuteUpdateAsync(
                s => s.SetProperty(m => m.Status, MockStatus.Ready).SetProperty(m => m.FailureReason, (string?)null),
                CancellationToken.None);
        await db.Mocks
            .Where(m => m.Id == mockId && m.Status == MockStatus.Generating)
            .ExecuteUpdateAsync(
                s => s.SetProperty(m => m.Status, MockStatus.Failed).SetProperty(m => m.FailureReason, reason),
                CancellationToken.None);

        await transaction.CommitAsync(CancellationToken.None);
    }

    public async Task<MockRecovery> RecoverInterruptedAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Questions that passed were saved one by one, so they're complete and the mock can still be sat (S3.2.4 AC2).
        var ready = await db.Mocks
            .Where(m => m.Status == MockStatus.Generating && m.PassedCount > 0)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, MockStatus.Ready), cancellationToken);
        var failed = await db.Mocks
            .Where(m => m.Status == MockStatus.Generating)
            .ExecuteUpdateAsync(
                s => s.SetProperty(m => m.Status, MockStatus.Failed)
                    .SetProperty(m => m.FailureReason, MockMessages.Interrupted),
                cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new MockRecovery(ready, failed);
    }
}
