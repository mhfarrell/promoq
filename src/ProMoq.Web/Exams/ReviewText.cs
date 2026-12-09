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
}
