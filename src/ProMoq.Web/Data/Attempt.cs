namespace ProMoq.Web.Data;

/// <summary>
/// One sitting of a mock (E4). One attempt per mock (unique <see cref="MockId"/>), so opening a mock twice resumes the
/// same sitting. Marked from stored data only (D2, D7): no AI is called from here on.
/// </summary>
public class Attempt
{
    public Guid Id { get; set; }

    public Guid MockId { get; set; }

    public Mock? Mock { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    /// <summary>Set once on submit; the attempt is locked from then on (S4.1.3 AC2).</summary>
    public DateTimeOffset? SubmittedAt { get; set; }

    /// <summary>Questions answered correctly, set on submit. Unanswered counts as wrong.</summary>
    public int? CorrectCount { get; set; }

    /// <summary>Questions in the mock when the attempt started (the score's denominator).</summary>
    public int QuestionCount { get; set; }

    public List<AttemptAnswer> Answers { get; set; } = [];
}

/// <summary>The option chosen for one question, saved as the student goes (S4.1.2 AC2). No row means unanswered.</summary>
public class AttemptAnswer
{
    public Guid AttemptId { get; set; }

    public long MockQuestionId { get; set; }

    /// <summary>Zero-based index into <see cref="MockQuestion.Options"/>, in their stored order.</summary>
    public int SelectedOptionIndex { get; set; }
}
