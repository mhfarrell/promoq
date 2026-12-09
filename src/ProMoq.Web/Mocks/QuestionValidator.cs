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
    /// The question depends on option order, which the shuffle (S3.2.3 AC5) changes: an "all/none of the above" option, an
    /// option made of other options' letters ("Both A and B"), or an explanation naming an option by letter or position.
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
        if (Array.Exists(options, o => PositionalOption().IsMatch(o) || LetterCombination().IsMatch(o))
            || OptionReference().IsMatch(explanation))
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
    [GeneratedRegex(@"\b(all|none|both|neither)\s+of\s+the\s+(above|options|answers|choices)\b|\b(all|none|both|neither)\s+of\s+these\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PositionalOption();

    /// <summary>
    /// An option that is only other options' letters: "Both A and B", "A and C only", "Neither A nor B", "All except B".
    /// The whole option must be letters, so "Hepatitis B and C" or "Vitamins A, D, E and K" pass; "&amp;" and "/" aren't
    /// joiners, so "D&amp;C" passes. A bare "B and C" is rejected on purpose: it's ambiguous in a lettered list.
    /// </summary>
    [GeneratedRegex(@"^(?:(?i:both|either|neither|only)\s+)?\(?[A-D]\)?(?:(?:\s*,\s*|,?\s+(?i:and|or|nor)\s+)\(?[A-D]\)?)+(?:\s+(?i:only))?\.?$|^(?i:all|none)\s+(?i:except|but)\s+\(?[A-D]\)?\.?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex LetterCombination();

    /// <summary>
    /// An explanation naming an option by letter or position:
    /// <list type="bullet">
    /// <item>"Option B", "answer (C)", "choices A and D";</item>
    /// <item>"the answer is B.", "Answer: C." or "is C because…", where the letter ends its clause, so "the answer is B cells",
    /// "C-reactive protein" and "C. difficile" pass;</item>
    /// <item>"B is correct…" at the start;</item>
    /// <item>"the first option", "the last answer".</item>
    /// </list>
    /// Letters must be upper case, so "answer a question" passes. "First choice" is deliberately not matched: "metformin is
    /// the first choice" is clinical prose (PR #16 re-check C1).
    /// </summary>
    [GeneratedRegex(@"\b(?i:options?|answers?|choices?)\s*\(?[A-D]\b|\b(?i:first|second|third|fourth|last)\s+(?i:option|answer)\b|\b(?i:options?|answers?|choices?)(?:\s+(?i:is|was))?\s*:?\s*\(?[A-D]\)?(?=\s*[,;:!?()]|\s+-|\s*$|\.(?:\s+[A-Z]|\s*$)|\s+(?i:because|since|as)\b)|^\(?[A-D]\)?\s+(?i:is|was)\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex OptionReference();
}
