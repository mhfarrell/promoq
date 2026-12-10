using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace ProMoq.E2ETests;

/// <summary>
/// S6.2.3 AC1: upload two PDFs, generate a mock, answer it, submit, and follow a source from the review.
/// Both PDFs hold the same five pages. The Fake generator cites the seed passage plus its nearest neighbour, and the
/// Fake embedder gives identical text identical vectors, so every question cites one page in each document.
/// </summary>
[Category("E2E")]
public sealed class MockJourneyTests : AppPageTest
{
    private const string GrayName = "ac1-grays.pdf";
    private const string WikiName = "ac1-wikipedia.pdf";
    private const int QuestionCount = 5;

    private static readonly TimeSpan Background = TimeSpan.FromSeconds(60);
    private static readonly string[] Pages = PageTexts("ac1", 5);

    [Test]
    public async Task S6_2_3_AC1_TwoSources()
    {
        await UploadOnLibraryAsync(Pdf(GrayName, Pages), Pdf(WikiName, Pages));
        await Expect(Page.GetByTestId("upload-outcome")).ToHaveTextAsync(["Uploaded", "Uploaded"]);
        foreach (var name in new[] { GrayName, WikiName })
        {
            var row = Page.GetByTestId("document").Filter(new() { Has = Page.GetByRole(AriaRole.Heading, new() { Name = name }) });
            await Expect(row.GetByTestId("status-badge")).ToHaveTextAsync("Ready", new() { Timeout = (float)Background.TotalMilliseconds });
        }

        await GotoInteractiveAsync("mocks/new");
        await Page.GetByLabel("Number of questions").FillAsync(QuestionCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        // Fluent buttons (fluent-button web components) aren't found by GetByRole(Button, Name), tried here; use test ids.
        await Page.GetByTestId("generate").ClickAsync();
        var start = Page.GetByTestId("start-link");
        await Expect(start).ToBeVisibleAsync(new() { Timeout = (float)Background.TotalMilliseconds });
        await start.ClickAsync();

        for (var number = 1; number <= QuestionCount; number++)
        {
            await Expect(Page.GetByTestId("section-heading")).ToContainTextAsync($"Question {number}");
            await Page.GetByRole(AriaRole.Radio).First.CheckAsync();
            await Expect(Page.GetByTestId("answered")).ToHaveTextAsync($"{number} of {QuestionCount} answered");
            if (number < QuestionCount)
            {
                await Page.GetByTestId("next").ClickAsync();
            }
        }

        await Page.GetByTestId("submit").ClickAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "See each question and its sources" }).ClickAsync();

        var question = Page.GetByTestId("review-question").First;
        await question.Locator("summary").ClickAsync();
        var sources = question.GetByTestId("source");
        await Expect(sources).ToHaveCountAsync(2);
        var documents = await sources.GetByTestId("source-doc").AllTextContentsAsync();
        documents.Should().BeEquivalentTo(GrayName, WikiName);

        var pageText = await sources.First.GetByTestId("source-page").TextContentAsync();
        var pageNumber = int.Parse(Regex.Match(pageText!, @"\d+").Value, System.Globalization.CultureInfo.InvariantCulture);
        await sources.First.GetByRole(AriaRole.Link).ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex("/sources/\\d+"));
        await Expect(Page.GetByTestId("target")).ToContainTextAsync(Pages[pageNumber - 1]);
    }
}
