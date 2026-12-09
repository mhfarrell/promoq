namespace ProMoq.Web.Exams;

/// <summary>
/// Sitting and marking a mock (E4). Works only from stored data: implementations must never call
/// <c>IQuestionGenerator</c> or <c>IEmbeddingProvider</c> (D2, S4.1.2 AC3). Safe for concurrent calls.
/// </summary>
public interface IExamSitting
{
    /// <summary>
    /// Returns the mock's attempt, creating it on first call (one per mock; idempotent under concurrent calls, so a
    /// prerender plus an interactive render never make two). Refuses unknown, Generating, Failed and empty mocks.
    /// </summary>
    Task<StartAttemptResult> StartAsync(Guid mockId, CancellationToken cancellationToken);

    /// <summary>The attempt with its questions and saved selections, or null for an unknown attempt.</summary>
    Task<AttemptView?> GetAsync(Guid attemptId, CancellationToken cancellationToken);

    /// <summary>
    /// Saves (or replaces) the selection for question <paramref name="questionNumber"/>; null clears it. Refused once
    /// the attempt is submitted, and for a question or option index that doesn't belong to the attempt's mock.
    /// </summary>
    Task<SaveAnswerOutcome> SaveAnswerAsync(Guid attemptId, int questionNumber, int? optionIndex, CancellationToken cancellationToken);

    /// <summary>
    /// Marks the stored answers against each question's stored correct option (unanswered is wrong) and locks the
    /// attempt, in one transaction. Submitting again returns the same score unchanged. Null for an unknown attempt.
    /// </summary>
    Task<AttemptScore?> SubmitAsync(Guid attemptId, CancellationToken cancellationToken);
}

public enum StartAttemptStatus
{
    Started,
    MockNotFound,
    StillGenerating,
    NoQuestions,
}

/// <summary>Outcome of <see cref="IExamSitting.StartAsync"/>. <see cref="Error"/> is fixed text from <see cref="ExamMessages"/>.</summary>
public sealed record StartAttemptResult(StartAttemptStatus Status, Guid? AttemptId, string? Error)
{
    public bool Started => Status == StartAttemptStatus.Started;
}

public enum SaveAnswerOutcome
{
    Saved,
    AttemptNotFound,
    Locked,
    InvalidQuestion,
    InvalidOption,
}

/// <summary>
/// What the sitting page shows. Before submit it deliberately carries no correct answers or explanations;
/// <see cref="Score"/> is set once submitted.
/// </summary>
public sealed record AttemptView(
    Guid AttemptId,
    Guid MockId,
    IReadOnlyList<AttemptQuestionView> Questions,
    bool Submitted,
    AttemptScore? Score)
{
    public int UnansweredCount => Questions.Count(q => q.SelectedOptionIndex is null);
}

/// <summary>One question as sat: stem and options in their stored order, plus the saved selection.</summary>
public sealed record AttemptQuestionView(int Number, string Stem, IReadOnlyList<string> Options, int? SelectedOptionIndex);

/// <summary>A marked attempt.</summary>
public sealed record AttemptScore(int Correct, int Total)
{
    /// <summary>Whole-number percentage, halves rounded up (0 when there are no questions).</summary>
    public int Percent => Total == 0 ? 0 : (int)Math.Round(100m * Correct / Total, MidpointRounding.AwayFromZero);
}
