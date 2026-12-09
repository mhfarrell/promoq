using System.Globalization;

namespace ProMoq.Web.Exams;

/// <summary>Shared wording, limits and routes for E5's results and review pages. Fixed text: never model output.</summary>
public static class ReviewText
{
    /// <summary>Longest excerpt in characters, before the trailing ellipsis (S5.1.2 AC1).</summary>
    public const int ExcerptMaxLength = 160;

    public const string Ellipsis = "…";

    public const string SourceRemoved = "source removed";

    public const string Unanswered = "Not answered";

    public const string Correct = "Correct";

    public const string Incorrect = "Incorrect";

    public const string NoAttempts = "No results yet. Sit a mock and submit it to see your score here.";

    public const string LoadFailed = "Couldn't load your results. Try again in a moment.";

    public const string NotSubmitted = "This attempt hasn't been submitted yet, so there are no results to show.";

    /// <summary>"Backed by 1 source" / "Backed by N sources" (S5.1.2 AC2).</summary>
    public static string BackedBy(int count) =>
        $"Backed by {count.ToString(CultureInfo.InvariantCulture)} {(count == 1 ? "source" : "sources")}";

    /// <summary>"X / N (P%)": the score as a number and a percentage (S5.1.1 AC1).</summary>
    public static string Score(AttemptScore score) =>
        string.Create(CultureInfo.InvariantCulture, $"{score.Correct} / {score.Total} ({score.Percent}%)");

    /// <summary>Fixed, culture-free date for the attempts list, shown in UTC (the container runs in UTC): "9 Dec 2026, 14:05 UTC".</summary>
    public static string Date(DateTimeOffset value) =>
        value.UtcDateTime.ToString("d MMM yyyy, HH:mm 'UTC'", CultureInfo.InvariantCulture);

    public const string ResultsListHref = "results";

    public static string ResultHref(Guid attemptId) => $"results/{attemptId:D}";

    public static string SourceHref(long passageId) =>
        string.Create(CultureInfo.InvariantCulture, $"sources/{passageId}");

    /// <summary>Highest question number a return link accepts; anything above is treated as invalid.</summary>
    public const int MaxQuestionNumber = 1000;

    /// <summary>Query names the source page reads to offer "Back to question n".</summary>
    public const string AttemptQuery = "attempt";

    public const string QuestionQuery = "q";

    /// <summary>A source link from a review question: carries the attempt and question so the source page can link back.</summary>
    public static string SourceHref(long passageId, Guid attemptId, int questionNumber) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{SourceHref(passageId)}?{AttemptQuery}={attemptId:D}&{QuestionQuery}={questionNumber}");

    /// <summary>The id of a question's anchor on the review page.</summary>
    public static string QuestionAnchor(int questionNumber) =>
        string.Create(CultureInfo.InvariantCulture, $"question-{questionNumber}");

    /// <summary>"Back to question n".</summary>
    public static string BackToQuestion(int questionNumber) =>
        string.Create(CultureInfo.InvariantCulture, $"Back to question {questionNumber}");

    /// <summary>
    /// Parses the raw query values strictly: a hyphenated Guid (not empty) and a plain number from 1 to
    /// <see cref="MaxQuestionNumber"/>. Anything else, including signs, spaces or a URL, gives false.
    /// </summary>
    public static bool TryParseReturn(string? attempt, string? question, out Guid attemptId, out int questionNumber)
    {
        questionNumber = 0;
        if (!Guid.TryParseExact(attempt, "D", out attemptId) || attemptId == Guid.Empty
            || !int.TryParse(question, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            || number < 1 || number > MaxQuestionNumber)
        {
            attemptId = Guid.Empty;
            return false;
        }

        questionNumber = number;
        return true;
    }

    /// <summary>The review page at question n, built only from parsed values (never from a raw return URL).</summary>
    public static string QuestionHref(Guid attemptId, int questionNumber) =>
        $"{ResultHref(attemptId)}#{QuestionAnchor(questionNumber)}";

    /// <summary>Reads the question number from a review URL's fragment ("#question-3"); null when it isn't one.</summary>
    public static int? QuestionFromFragment(string? fragment)
    {
        const string Prefix = "#question-";
        return fragment is not null && fragment.StartsWith(Prefix, StringComparison.Ordinal)
            && int.TryParse(fragment.AsSpan(Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            && n >= 1 && n <= MaxQuestionNumber
                ? n
                : null;
    }
}
