using System.Text.RegularExpressions;
using ProMoq.Web.Ai;

namespace ProMoq.Web.Mocks;

/// <summary>Why a generated question failed the code checks. Logged as a code; never shown, never the content.</summary>
public enum QuestionDefect
{
    None,
    Missing,
    EmptyStem,
    WrongOptionCount,
    EmptyOption,
    DuplicateOptions,
    CorrectIndexOutOfRange,
    EmptyExplanation,
    TooLong,
    NoCitations,
    UnknownCitation,

    /// <summary>
    /// The question depends on option order, which the shuffle (S3.2.3 AC5) changes: an "all/none of the above" option,
    /// or an explanation naming an option by letter or position.
    /// </summary>
    OrderDependent,
}

/// <summary>Result of <see cref="QuestionValidator.Validate"/>. <see cref="Question"/> is set only when valid.</summary>
public sealed record QuestionValidation(GeneratedQuestion? Question, QuestionDefect Defect)
{
    public bool IsValid => Defect == QuestionDefect.None;
}

/// <summary>
/// The code checks (S3.2.3 AC1, S3.2.1 AC1 and AC3), run on untrusted model output before the one model check. Pure: no
/// I/O. A valid question comes back normalised: text trimmed, cited IDs de-duplicated in first-seen order.
/// </summary>
public static partial class QuestionValidator
{
    /// <summary>Longest stem kept, in characters: room for a clinical vignette, not for runaway output.</summary>
    public const int MaxStemLength = 2_000;

    public const int MaxOptionLength = 500;

    public const int MaxExplanationLength = 4_000;

    /// <param name="question">The generator's output; may be null or partly null, since it's parsed model output.</param>
    /// <param name="retrievedPassageIds">The IDs of the passages the generator was given; every citation must be one.</param>
    public static QuestionValidation Validate(GeneratedQuestion? question, IReadOnlySet<long> retrievedPassageIds)
    {
        ArgumentNullException.ThrowIfNull(retrievedPassageIds);
        if (question is null)
        {
            return Fail(QuestionDefect.Missing);
        }

        var stem = question.Stem?.Trim();
        if (string.IsNullOrEmpty(stem))
        {
            return Fail(QuestionDefect.EmptyStem);
        }

        if (question.Options is null || question.Options.Count != GeneratedQuestion.OptionCount)
        {
            return Fail(QuestionDefect.WrongOptionCount);
        }

        var options = new string[GeneratedQuestion.OptionCount];
        for (var i = 0; i < options.Length; i++)
        {
            var option = question.Options[i]?.Trim();
            if (string.IsNullOrEmpty(option))
            {
                return Fail(QuestionDefect.EmptyOption);
            }

            options[i] = option;
        }

        // "Paris" and " paris" are the same answer to a student.
        if (options.Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Length)
        {
            return Fail(QuestionDefect.DuplicateOptions);
        }

        // One index, so exactly one option is marked correct once it's in range.
        if (question.CorrectOptionIndex < 0 || question.CorrectOptionIndex >= options.Length)
        {
            return Fail(QuestionDefect.CorrectIndexOutOfRange);
        }

        var explanation = question.Explanation?.Trim();
        if (string.IsNullOrEmpty(explanation))
        {
            return Fail(QuestionDefect.EmptyExplanation);
        }

        if (stem.Length > MaxStemLength
            || explanation.Length > MaxExplanationLength
            || Array.Exists(options, o => o.Length > MaxOptionLength))
        {
            return Fail(QuestionDefect.TooLong);
        }

        // The prompt forbids both; this enforces it, because the shuffle would make either one wrong (S3.2.3 AC5).
        if (Array.Exists(options, o => PositionalOption().IsMatch(o)) || OptionReference().IsMatch(explanation))
        {
            return Fail(QuestionDefect.OrderDependent);
        }

        if (question.CitedPassageIds is null || question.CitedPassageIds.Count == 0)
        {
            return Fail(QuestionDefect.NoCitations);
        }

        var cited = question.CitedPassageIds.Distinct().ToArray();
        if (!Array.TrueForAll(cited, retrievedPassageIds.Contains))
        {
            return Fail(QuestionDefect.UnknownCitation);
        }

        return new QuestionValidation(
            new GeneratedQuestion(stem, options, question.CorrectOptionIndex, explanation, cited), QuestionDefect.None);
    }

    private static QuestionValidation Fail(QuestionDefect defect) => new(null, defect);

    /// <summary>"All of the above", "none of these", "both of the options" and the like.</summary>
    [GeneratedRegex(@"\b(all|none|both|neither)\s+of\s+the\s+(above|options|answers|choices|these)\b|\b(all|none|neither)\s+of\s+these\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PositionalOption();

    /// <summary>
    /// "Option B", "answer (C)", "choices A and D", "the first option". The letter must be an upper-case A–D, so prose such
    /// as "answer a question" doesn't match.
    /// </summary>
    [GeneratedRegex(@"\b(?i:options?|answers?|choices?)\s*\(?[A-D]\b|\b(?i:first|second|third|fourth|last)\s+(?i:option|answer|choice)\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex OptionReference();
}
