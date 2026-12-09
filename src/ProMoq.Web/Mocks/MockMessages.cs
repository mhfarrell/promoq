using System.Globalization;

namespace ProMoq.Web.Mocks;

/// <summary>
/// Plain user-facing text for refused starts (<see cref="MockStartResult.Error"/>) and failed mocks
/// (<see cref="Data.Mock.FailureReason"/>). Fixed wording: never an exception message or model output.
/// </summary>
public static class MockMessages
{
    public const string NonePassed =
        "None of the generated questions passed the checks, or the checks couldn't run. Check the app logs, then try again, or add more material.";

    /// <summary>Nothing was generated at all: usually the question service (key, model or outage), not the material.</summary>
    public const string NoneGenerated =
        "No questions could be generated: the question service or the passage search failed every time. Check the app logs and the Claude settings (LLM_API_KEY, LLM_MODEL, LLM_EFFORT), then try again.";

    /// <summary>S3.2.5: Claude refused every call because the account's credit balance is too low.</summary>
    public const string NoCredit =
        "No questions could be generated: the Claude account's credit balance is too low. Add credit at console.anthropic.com, then try again.";

    /// <summary>S3.2.5: Claude refused every call with an authentication or permission error.</summary>
    public const string BadKey =
        "No questions could be generated: the Claude API key was refused. Check LLM_API_KEY, then try again.";

    /// <summary>S3.2.5: Claude rate-limited every call.</summary>
    public const string RateLimited =
        "No questions could be generated: the Claude account is being rate-limited. Wait a minute, then try again.";

    /// <summary>S3.2.5: Claude was overloaded or unavailable for every call.</summary>
    public const string Overloaded =
        "No questions could be generated: the Claude service is overloaded or unavailable. Try again in a few minutes.";

    public const string NoMaterial =
        "No usable passages were found. Check that your documents are Ready, then try again.";

    public const string Interrupted = "Generation was interrupted (the app restarted). Please generate the mock again.";

    public const string Unexpected = "Something went wrong while generating this mock. Please try again.";

    public const string NothingPossible =
        "No questions are possible yet: upload a PDF and wait until it's Ready. If your documents are already Ready, they were processed with a different embedding model: upload them again, or reset with docker compose down -v (this deletes all documents and mocks).";

    /// <summary>
    /// The reason a mock that finished normally records: null when anything passed; <paramref name="noneGenerated"/>
    /// (default <see cref="NoneGenerated"/>) when nothing was generated; else <see cref="NonePassed"/>.
    /// </summary>
    public static string? Finished(int passed, int generated, string noneGenerated = NoneGenerated) =>
        passed > 0 ? null : generated == 0 ? noneGenerated : NonePassed;

    /// <summary>
    /// S3.2.5: the reason for a mock where nothing was generated, given the one cause every failed call shared (null
    /// when the causes were mixed or unknown).
    /// </summary>
    public static string NoneGeneratedFor(Ai.GenerationFailureCause? cause) => cause switch
    {
        Ai.GenerationFailureCause.NoCredit => NoCredit,
        Ai.GenerationFailureCause.BadKey => BadKey,
        Ai.GenerationFailureCause.RateLimited => RateLimited,
        Ai.GenerationFailureCause.Overloaded => Overloaded,
        _ => NoneGenerated,
    };

    /// <summary>Fewer usable passages than the smallest mock.</summary>
    public static string NotEnoughMaterial(int possible, int min) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"Only {possible} {Questions(possible)} {(possible == 1 ? "is" : "are")} possible from your Ready documents, and a mock needs at least {min}. Add more material.");

    /// <summary>A count outside what's allowed; names the possible count when it's below <paramref name="max"/>.</summary>
    public static string ChooseBetween(int min, int max, int possible) =>
        possible >= max
            ? string.Create(CultureInfo.InvariantCulture, $"Choose between {min} and {max} questions.")
            : string.Create(
                CultureInfo.InvariantCulture,
                $"Choose between {min} and {possible} questions: only {possible} are possible from your Ready documents.");

    private static string Questions(int count) => count == 1 ? "question" : "questions";
}
