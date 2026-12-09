namespace ProMoq.Web.Exams;

/// <summary>Contracts stub for E5; the dotnet-developer replaces the bodies. Registered so pages resolve meanwhile.</summary>
public sealed class AttemptReviewService : IAttemptReview
{
    public Task<IReadOnlyList<AttemptSummary>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AttemptSummary>>([]);

    public Task<AttemptReviewResult> GetAsync(Guid attemptId, CancellationToken cancellationToken) =>
        Task.FromResult(AttemptReviewResult.NotFound);
}
