using System.Globalization;

namespace ProMoq.Web.Mocks;

/// <summary>
/// Plain user-facing text for refused starts (<see cref="MockStartResult.Error"/>) and failed mocks
/// (<see cref="Data.Mock.FailureReason"/>). Fixed wording: never an exception message or model output.
/// </summary>
public static class MockMessages
{
    public const string NonePassed =
        "None of the generated questions passed the checks. Please try again, or add more material.";

    public const string NoMaterial =
        "No usable passages were found. Check that your documents are Ready, then try again.";

    public const string Interrupted = "Generation was interrupted (the app restarted). Please generate the mock again.";

    public const string Unexpected = "Something went wrong while generating this mock. Please try again.";

    public const string NothingPossible = "No questions are possible yet: upload a PDF and wait until it's Ready.";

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
