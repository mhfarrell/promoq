using Microsoft.Playwright;

namespace ProMoq.E2ETests;

/// <summary>
/// E5 follow-up "360px check" (S6.3.1): at a 360px viewport, with a long unbroken document name on screen, nothing
/// scrolls sideways. Each test first proves the long name (or the page's content) is showing, so the width check
/// can't pass on an empty page.
/// </summary>
[Category("E2E")]
public sealed class NarrowViewportTests : AppPageTest
{
    // 150 characters with no break opportunity, built in code (a long literal could trip the secret scan).
    private static readonly string LongName = new string('a', 146) + ".pdf";

    private Guid _attemptId;

    public override BrowserNewContextOptions ContextOptions()
    {
        var options = base.ContextOptions();
        options.ViewportSize = new ViewportSize { Width = 360, Height = 800 };
        return options;
    }

    protected override async Task SeedAsync()
    {
        await SeedDocumentAsync(LongName, PageTexts("narrow", 5));
        _attemptId = await SeedSubmittedAttemptAsync(5);
    }

    [Test]
    public async Task S6_3_1_Library360()
    {
        await GotoInteractiveAsync("library");

        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = LongName })).ToBeVisibleAsync();
        (await HorizontalOverflowAsync()).Should().BeLessThanOrEqualTo(0);
    }

    [Test]
    public async Task S6_3_1_Results360()
    {
        await GotoInteractiveAsync("results");

        await Expect(Page.GetByTestId("attempt")).ToBeVisibleAsync();
        (await HorizontalOverflowAsync()).Should().BeLessThanOrEqualTo(0);
    }

    [Test]
    public async Task S6_3_1_Review360()
    {
        await GotoInteractiveAsync($"results/{_attemptId:D}");
        var question = Page.GetByTestId("review-question").First;
        await question.Locator("summary").ClickAsync();

        await Expect(question.Locator("details")).ToHaveJSPropertyAsync("open", true);
        var sourceDoc = question.GetByTestId("source-doc").First;
        await Expect(sourceDoc).ToBeVisibleAsync();
        await Expect(sourceDoc).ToHaveTextAsync(LongName);
        (await HorizontalOverflowAsync()).Should().BeLessThanOrEqualTo(0);
    }

    [Test]
    public async Task S6_3_1_Source360()
    {
        await GotoInteractiveAsync($"results/{_attemptId:D}");
        var question = Page.GetByTestId("review-question").First;
        await question.Locator("summary").ClickAsync();
        await question.GetByTestId("source").First.GetByRole(AriaRole.Link).ClickAsync();

        await Expect(Page.GetByTestId("page-title")).ToHaveTextAsync(LongName);
        (await HorizontalOverflowAsync()).Should().BeLessThanOrEqualTo(0);
    }

    /// <summary>scrollWidth minus clientWidth on the document element: above 0 means the page scrolls sideways.</summary>
    private async Task<int> HorizontalOverflowAsync() =>
        await Page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
}
