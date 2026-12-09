namespace ProMoq.Web.Exams;

/// <summary>Plain user-facing text for the sitting page. Fixed wording: never an exception message or model output.</summary>
public static class ExamMessages
{
    public const string MockNotFound = "We couldn't find that mock. It may have been removed, or the link is incomplete.";

    public const string StillGenerating = "This mock is still being generated. Wait until it's ready, then start it.";

    public const string NoQuestions = "This mock has no questions that passed the checks, so it can't be sat. Generate a new one.";

    public const string AttemptNotFound = "We couldn't find that attempt.";

    public const string Locked = "This attempt has been submitted, so answers can't be changed.";

    public const string SaveFailed = "Couldn't save your answer. Try selecting it again.";

    public const string LoadFailed = "Couldn't load this mock. Try again in a moment.";

    public const string SubmitFailed = "Couldn't submit. Your answers are saved; try again in a moment.";

    /// <summary>The confirm prompt before submitting with gaps (S4.1.3 AC1).</summary>
    public static string UnansweredConfirm(int unanswered) =>
        $"You have {unanswered} unanswered {(unanswered == 1 ? "question" : "questions")}. Unanswered questions count as wrong. Submit anyway?";
}
