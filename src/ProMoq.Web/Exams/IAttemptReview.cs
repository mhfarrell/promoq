namespace ProMoq.Web.Exams;

/// <summary>
/// Results and source review (E5). Works only from stored data: implementations must never call
/// <c>IQuestionGenerator</c> or <c>IEmbeddingProvider</c> (D2). Safe for concurrent calls.
/// </summary>
public interface IAttemptReview
{
    /// <summary>Submitted attempts only, newest <see cref="AttemptSummary.SubmittedAt"/> first (S5.1.1 AC3).</summary>
    Task<IReadOnlyList<AttemptSummary>> ListAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The marked attempt with every question, its correct answer, explanation and sources. Refuses an unknown attempt
    /// and one not yet submitted: correct answers and explanations must never leave the server before submit.
    /// Sources for the whole attempt are loaded in one query, projected (never materialising passage embeddings).
    /// </summary>
    Task<AttemptReviewResult> GetAsync(Guid attemptId, CancellationToken cancellationToken);
}

/// <summary>One row of the past-attempts list.</summary>
public sealed record AttemptSummary(Guid AttemptId, Guid MockId, DateTimeOffset SubmittedAt, AttemptScore Score);

public enum AttemptReviewStatus
{
    Found,
    NotFound,
    NotSubmitted,
}

/// <summary>Outcome of <see cref="IAttemptReview.GetAsync"/>. <see cref="Review"/> is set only when <see cref="Status"/> is Found.</summary>
public sealed record AttemptReviewResult(AttemptReviewStatus Status, AttemptReview? Review)
{
    public static AttemptReviewResult NotFound { get; } = new(AttemptReviewStatus.NotFound, null);

    public static AttemptReviewResult NotSubmitted { get; } = new(AttemptReviewStatus.NotSubmitted, null);
}

/// <summary>A submitted attempt for review. Questions are in <see cref="ReviewQuestion.Number"/> order.</summary>
public sealed record AttemptReview(
    Guid AttemptId,
    Guid MockId,
    DateTimeOffset SubmittedAt,
    AttemptScore Score,
    IReadOnlyList<ReviewQuestion> Questions);

/// <summary>
/// One marked question. Options are in their stored order. <see cref="SelectedOptionIndex"/> is null when unanswered
/// (which counts as wrong). All text is stored model output or user data: render it as plain text only.
/// </summary>
public sealed record ReviewQuestion(
    int Number,
    string Stem,
    IReadOnlyList<string> Options,
    int? SelectedOptionIndex,
    int CorrectOptionIndex,
    string Explanation,
    IReadOnlyList<ReviewSource> Sources)
{
    public bool IsCorrect => SelectedOptionIndex == CorrectOptionIndex;
}

/// <summary>
/// One supporting passage (S5.1.2). When the passage (or its document) can't be found, <see cref="Removed"/> is true
/// and <see cref="DocumentName"/>, <see cref="PageNumber"/> and <see cref="Excerpt"/> are null; it gets no link.
/// Order: found sources by document name (ordinal), page, passage ID; removed sources last, by passage ID.
/// </summary>
public sealed record ReviewSource(long PassageId, bool Removed, string? DocumentName, int? PageNumber, string? Excerpt);
