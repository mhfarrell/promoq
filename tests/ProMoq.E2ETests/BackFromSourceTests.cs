using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace ProMoq.E2ETests;

/// <summary>
/// E5 follow-up "Back from a source": from a question's source, "Back to question n" returns to the review with that
/// question open and focused.
/// </summary>
[Category("E2E")]
public sealed class BackFromSourceTests : AppPageTest
{
    private Guid _attemptId;

    protected override async Task SeedAsync()
    {
        await SeedDocumentAsync("back.pdf", PageTexts("back", 5));
        _attemptId = await SeedSubmittedAttemptAsync(5);
    }

    [Test]
    public async Task S6_2_3_BackOpensQuestion()
    {
        await FollowSourceAndBackAsync();

        await Expect(Page).ToHaveURLAsync(new Regex("#question-2$"));
        await Expect(Page.Locator("#question-2 details")).ToHaveJSPropertyAsync("open", true);
    }

    [Test]
    public async Task S6_2_3_BackFocusesQuestion()
    {
        await FollowSourceAndBackAsync();

        await Expect(Page.Locator("#question-2 summary")).ToBeFocusedAsync();
    }

    /// <summary>Opens question 2 on the review, follows its first source, then the source page's back link.</summary>
    private async Task FollowSourceAndBackAsync()
    {
        await GotoInteractiveAsync($"results/{_attemptId:D}");
        var question = Page.Locator("#question-2");
        await question.Locator("summary").ClickAsync();
        await question.GetByTestId("source").First.GetByRole(AriaRole.Link).ClickAsync();

        var back = Page.GetByRole(AriaRole.Link, new() { Name = "Back to question 2" });
        await Expect(back).ToBeVisibleAsync();
        await back.ClickAsync();
    }
}
