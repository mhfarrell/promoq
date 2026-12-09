namespace ProMoq.Web.Components.Pages;

/// <summary>
/// Class lists shared by New mock and Sitting (S6.3.1). Colours come from Fluent tokens; Tailwind supplies layout and
/// spacing only. Kept in C# (scanned by the Tailwind build) so both pages stay in step.
/// </summary>
internal static class MockFlowClasses
{
    /// <summary>
    /// The panel around each view: a Fluent border, surface and shadow. <c>wrap-anywhere</c> is inherited, so any long
    /// unbroken word inside (server reasons, stems, options) wraps instead of scrolling sideways at 360px.
    /// </summary>
    public const string Panel =
        "min-w-0 max-w-3xl wrap-anywhere rounded-[var(--borderRadiusLarge)] border border-solid border-[var(--colorNeutralStroke2)] " +
        "bg-[var(--colorNeutralBackground1)] p-4 shadow-[var(--shadow4)] sm:p-6";

    /// <summary>Focus ring for plain links and inputs, in the Fluent focus colour.</summary>
    public const string Focus =
        "focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-solid " +
        "focus-visible:outline-[var(--colorStrokeFocus2,CanvasText)]";

    /// <summary>A plain text link with the focus ring.</summary>
    public const string Link = "rounded underline " + Focus;
}
