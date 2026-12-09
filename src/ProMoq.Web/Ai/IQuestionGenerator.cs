namespace ProMoq.Web.Ai;

/// <summary>
/// Writes one multiple-choice question from a set of passages (D2, D5). Implementations: Fake now, Claude in E3.
/// The output is untrusted: callers check it (S3.2.3) before storing it, and it's only ever used as data.
/// </summary>
public interface IQuestionGenerator
{
    /// <param name="passages">The seed passage first, then related passages. Must not be empty.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task<GeneratedQuestion> GenerateAsync(IReadOnlyList<SourcePassage> passages, CancellationToken cancellationToken);

    /// <summary>
    /// The one model check (S3.2.3 AC2): shown only the question and its cited passages, is the marked answer correct
    /// and the only correct one according to those passages? Called only after the code checks pass.
    /// </summary>
    /// <param name="question">A question that already passed the code checks.</param>
    /// <param name="citedPassages">Exactly the passages the question cites.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Passed, or failed with a short reason for the log. Throws on API errors (the caller retries once).</returns>
    Task<QuestionCheck> CheckAsync(
        GeneratedQuestion question, IReadOnlyList<SourcePassage> citedPassages, CancellationToken cancellationToken);
}

/// <summary>Result of <see cref="IQuestionGenerator.CheckAsync"/>. <see cref="Reason"/> is for logs, never shown raw.</summary>
public sealed record QuestionCheck(bool Passed, string? Reason)
{
    public static QuestionCheck Pass { get; } = new(true, null);

    public static QuestionCheck Fail(string reason) => new(false, reason);
}

/// <summary>A passage handed to the generator: its <see cref="Data.Passage.Id"/> and its text.</summary>
public sealed record SourcePassage(long Id, string Text);

/// <summary>A question as the generator returned it, before validation.</summary>
/// <param name="Stem">The question text.</param>
/// <param name="Options">The answer options; a valid question has exactly <see cref="OptionCount"/>.</param>
/// <param name="CorrectOptionIndex">Zero-based index into <paramref name="Options"/>.</param>
/// <param name="Explanation">Why the correct option is right.</param>
/// <param name="CitedPassageIds">Every input passage that supports the answer (1..n).</param>
public sealed record GeneratedQuestion(
    string Stem,
    IReadOnlyList<string> Options,
    int CorrectOptionIndex,
    string Explanation,
    IReadOnlyList<long> CitedPassageIds)
{
    /// <summary>Single best answer with 4 options (D3).</summary>
    public const int OptionCount = 4;
}
