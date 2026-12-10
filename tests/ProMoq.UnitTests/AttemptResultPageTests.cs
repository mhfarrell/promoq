using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FluentUI.AspNetCore.Components;
using Moq;
using ProMoq.Web.Components.Pages;
using ProMoq.Web.Components.Shared;
using ProMoq.Web.Exams;

namespace ProMoq.UnitTests;

/// <summary>S5.1.1 AC1-AC2 and S5.1.2: one attempt's review page, with IAttemptReview mocked.</summary>
public sealed class AttemptResultPageTests : BunitContext
{
    private const string Sentinel = "SENTINEL-do-not-leak-4b7d";

    private readonly BunitPersistentComponentState _state;
    private readonly Mock<IAttemptReview> _review = new(MockBehavior.Strict);
    private readonly Guid _attemptId = Guid.NewGuid();

    public AttemptResultPageTests()
    {
        Services.AddFluentUIComponents();
        Services.AddLogging();
        _state = AddBunitPersistentComponentState();
        Services.AddSingleton(_review.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    [Fact]
    public void S5_1_1_AC1_ScoreAndMarks()
    {
        Found(new AttemptScore(1, 3),
            Question(1, selected: 0, correct: 0),
            Question(2, selected: 1, correct: 2),
            Question(3, selected: null, correct: 3));

        var cut = RenderPage();

        cut.Find("[data-testid=score]").TextContent.Should().Be("Score: 1 / 3 (33%)");
        var questions = Questions(cut);
        questions.Should().HaveCount(3);
        questions.Select(q => q.QuerySelector("[data-testid=mark]")!.TextContent).Should().Equal("✔", "✘", "✘");
        questions.Should().OnlyContain(q => q.QuerySelector("[data-testid=mark]")!.GetAttribute("aria-hidden") == "true");
        questions.Select(q => q.QuerySelector("[data-testid=mark-text]")!.TextContent)
            .Should().Equal(ReviewText.Correct, ReviewText.Incorrect, ReviewText.Incorrect);
        // A Fluent badge with visible text beside the glyph, so the mark isn't colour or symbol alone.
        questions.Should().OnlyContain(q => q.QuerySelector("[data-testid=mark-badge] [data-testid=mark-text]") != null);
        questions.Select(q => q.Id).Should().Equal("question-1", "question-2", "question-3");
        questions.Select(q => q.QuerySelector("summary [data-testid=stem]")!.TextContent)
            .Should().Equal("Stem 1", "Stem 2", "Stem 3");
    }

    [Fact]
    public void S5_1_1_AC2_Expand()
    {
        Found(new AttemptScore(0, 1), Question(1, selected: 1, correct: 2));

        var cut = RenderPage();

        // Native disclosure: closed until the user opens it; the details hold the answers and explanation.
        var details = Questions(cut)[0].QuerySelector("details")!;
        details.HasAttribute("open").Should().BeFalse();
        details.QuerySelector("summary").Should().NotBeNull();
        Answer(details, "your-answer").Should().Be("Q1 option 1");
        Answer(details, "correct-answer").Should().Be("Q1 option 2");
        details.QuerySelector("[data-testid=explanation]")!.TextContent.Should().Be("Because 1.");
        details.QuerySelectorAll("dt").Select(d => d.TextContent).Should().Equal("Your answer", "Correct answer");
    }

    [Fact]
    public void S5_1_1_AC2_DiffersStyled()
    {
        Found(new AttemptScore(1, 2), Question(1, selected: 1, correct: 2), Question(2, selected: 3, correct: 3));

        var cut = RenderPage();
        var wrong = Questions(cut)[0].QuerySelector("[data-testid=correct-answer]")!;
        var right = Questions(cut)[1].QuerySelector("[data-testid=correct-answer]")!;

        // Not colour alone: a left border and bold text, beside the "Correct answer" label.
        wrong.ClassList.Should().Contain(["border-l-4", "border-solid"]);
        wrong.QuerySelector("dd")!.ClassList.Should().Contain("font-semibold");
        right.ClassList.Should().NotContain("border-l-4");
        right.QuerySelector("dd")!.ClassList.Should().NotContain("font-semibold");
    }

    [Fact]
    public void S5_1_1_AC2_Unanswered()
    {
        Found(new AttemptScore(0, 1), Question(1, selected: null, correct: 0));

        var cut = RenderPage();
        var question = Questions(cut)[0];

        question.QuerySelector("[data-testid=unanswered]")!.TextContent.Should().Be(ReviewText.Unanswered);
        question.QuerySelector("[data-testid=mark-text]")!.TextContent.Should().Be(ReviewText.Incorrect);
        Answer(question, "correct-answer").Should().Be("Q1 option 0");
        question.QuerySelector("[data-testid=correct-answer]")!.ClassList.Should().Contain("border-l-4");
    }

    [Fact]
    public void S5_1_2_AC1_OneSource()
    {
        Found(new AttemptScore(1, 1), Question(1, 0, 0, Source(42, "Gray's Anatomy.pdf", 137, "The brachial plexus is…")));

        var cut = RenderPage();
        var question = Questions(cut)[0];

        question.QuerySelector("[data-testid=backed-by]")!.TextContent.Should().Be("Backed by 1 source");
        var link = question.QuerySelector("[data-testid=source] a")!;
        link.GetAttribute("href").Should().Be($"sources/42?attempt={_attemptId:D}&q=1");
        link.QuerySelector("[data-testid=source-doc]")!.TextContent.Should().Be("Gray's Anatomy.pdf");
        link.QuerySelector("[data-testid=source-page]")!.TextContent.Should().Be("page 137");
        link.QuerySelector("[data-testid=source-excerpt]")!.TextContent.Should().Be("The brachial plexus is…");
    }

    [Fact]
    public void S5_1_2_AC2_TwoDocuments()
    {
        Found(new AttemptScore(1, 1), Question(1, 0, 0,
            Source(7, "Gray's Anatomy.pdf", 12, "First excerpt."),
            Source(9, "Brachial plexus.pdf", 3, "Second excerpt.")));

        var cut = RenderPage();
        var question = Questions(cut)[0];

        question.QuerySelector("[data-testid=backed-by]")!.TextContent.Should().Be("Backed by 2 sources");
        question.QuerySelector("[data-testid=backed-by] h3").Should().NotBeNull();
        var links = question.QuerySelectorAll("[data-testid=source] a");
        links.Should().HaveCount(2);
        links.Select(l => l.GetAttribute("href")).Should().Equal($"sources/7?attempt={_attemptId:D}&q=1", $"sources/9?attempt={_attemptId:D}&q=1");
        links.Select(l => l.QuerySelector("[data-testid=source-doc]")!.TextContent)
            .Should().Equal("Gray's Anatomy.pdf", "Brachial plexus.pdf");
        links.Select(l => l.QuerySelector("[data-testid=source-page]")!.TextContent).Should().Equal("page 12", "page 3");
        // The list is labelled by the "Backed by" heading.
        var list = question.QuerySelector("[data-testid=sources]")!;
        list.GetAttribute("aria-labelledby").Should().Be(question.QuerySelector("[data-testid=backed-by]")!.Id);
    }

    [Fact]
    public void S5_1_2_AC3_RemovedSource()
    {
        Found(new AttemptScore(1, 2),
            Question(1, 0, 0, Source(5, "kept.pdf", 2, "Kept excerpt."), new ReviewSource(6, true, null, null, null)),
            Question(2, 1, 0, Source(8, "other.pdf", 4, "Other excerpt.")));

        var cut = RenderPage();
        var first = Questions(cut)[0];

        var removed = first.QuerySelector("[data-testid=source-removed]")!;
        removed.TextContent.Should().Be(ReviewText.SourceRemoved);
        removed.QuerySelector("a").Should().BeNull();
        cut.FindAll("a[href^='sources/6']").Should().BeEmpty();
        first.QuerySelector("[data-testid=backed-by]")!.TextContent.Should().Be("Backed by 2 sources");
        // The rest of the page still works.
        first.QuerySelector("[data-testid=source] a")!.GetAttribute("href").Should().Be($"sources/5?attempt={_attemptId:D}&q=1");
        Questions(cut)[1].QuerySelector("[data-testid=source] a")!.GetAttribute("href").Should().Be($"sources/8?attempt={_attemptId:D}&q=2");
        cut.Find("[data-testid=score]").TextContent.Should().Be("Score: 1 / 2 (50%)");
    }

    [Fact]
    public void S5_1_2_HostileTextEscaped()
    {
        const string Hostile = "<script>alert('x')</script><img src=x onerror=alert(1)>";
        Found(new AttemptScore(0, 1), new ReviewQuestion(1, Hostile, [Hostile, "<b>B</b>"], 0, 1, Hostile,
            [Source(3, "<b>doc</b>.pdf", 1, Hostile)]));

        var cut = RenderPage();

        cut.FindAll("script").Should().BeEmpty();
        cut.FindAll("img").Should().BeEmpty();
        cut.FindAll("b").Should().BeEmpty();
        cut.Find("[data-testid=stem]").TextContent.Should().Be(Hostile);
        Answer(cut.Find("[data-testid=review-question]"), "your-answer").Should().Be(Hostile);
        Answer(cut.Find("[data-testid=review-question]"), "correct-answer").Should().Be("<b>B</b>");
        cut.Find("[data-testid=explanation]").TextContent.Should().Be(Hostile);
        cut.Find("[data-testid=source-doc]").TextContent.Should().Be("<b>doc</b>.pdf");
        cut.Find("[data-testid=source-excerpt]").TextContent.Should().Be(Hostile);
        cut.Markup.Should().Contain("&lt;script&gt;");
    }

    [Fact]
    public void S5_1_1_NotFound()
    {
        Returns(AttemptReviewResult.NotFound);

        var cut = RenderPage();

        cut.Find("[data-testid=not-found]").TextContent.Should().Contain(ExamMessages.AttemptNotFound);
        cut.FindAll("[data-testid=score]").Should().BeEmpty();
        cut.Find("[data-testid=results-link]").GetAttribute("href").Should().Be(ReviewText.ResultsListHref);
    }

    [Fact]
    public void S5_1_1_NotSubmitted()
    {
        Returns(AttemptReviewResult.NotSubmitted);

        var cut = RenderPage();

        cut.Find("[data-testid=not-submitted]").TextContent.Should().Contain(ReviewText.NotSubmitted);
        cut.FindAll("[data-testid=score]").Should().BeEmpty();
        cut.FindAll("[data-testid=review-question]").Should().BeEmpty();
    }

    [Fact]
    public async Task S5_1_1_LoadingThenError()
    {
        var pending = new TaskCompletionSource<AttemptReviewResult>();
        _review.Setup(r => r.GetAsync(_attemptId, It.IsAny<CancellationToken>())).Returns(pending.Task);

        var cut = RenderPage();
        cut.Find("[data-testid=loading]").GetAttribute("role").Should().Be("status");

        await cut.InvokeAsync(() => pending.SetException(new InvalidOperationException(Sentinel)));

        var error = cut.Find("[data-testid=load-error]");
        error.GetAttribute("role").Should().Be("alert");
        error.TextContent.Should().Contain(ReviewText.LoadFailed);
        cut.Markup.Should().NotContain(Sentinel);
    }

    [Fact]
    public void S5_1_1_ErrorThenRetry()
    {
        _review.SetupSequence(r => r.GetAsync(_attemptId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel))
            .ReturnsAsync(FoundResult(_attemptId, new AttemptScore(1, 1), Question(1, selected: 0, correct: 0)));
        var cut = RenderPage();
        cut.Find("[data-testid=load-error]").TextContent.Should().Contain(ReviewText.LoadFailed);

        cut.Find("[data-testid=retry]").Click();

        cut.FindAll("[data-testid=load-error]").Should().BeEmpty();
        cut.Find("[data-testid=score]").TextContent.Should().Be("Score: 1 / 1 (100%)");
        _review.Verify(r => r.GetAsync(_attemptId, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public void S5_1_1_NewIdLoadsNew()
    {
        var other = Guid.NewGuid();
        Found(new AttemptScore(1, 1), Question(1, selected: 0, correct: 0));
        _review.Setup(r => r.GetAsync(other, It.IsAny<CancellationToken>()))
            .ReturnsAsync(FoundResult(other, new AttemptScore(0, 2), Question(1, 1, 0), Question(2, null, 3)));
        var cut = RenderPage();
        cut.Find("[data-testid=score]").TextContent.Should().Be("Score: 1 / 1 (100%)");

        cut.Render(p => p.Add(s => s.AttemptId, other));

        cut.Find("[data-testid=score]").TextContent.Should().Be("Score: 0 / 2 (0%)");
        Questions(cut).Should().HaveCount(2);
        _review.Verify(r => r.GetAsync(other, It.IsAny<CancellationToken>()), Times.Once());
        _review.Verify(r => r.GetAsync(_attemptId, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public void S5_1_1_FoundWithoutReview()
    {
        Returns(new AttemptReviewResult(AttemptReviewStatus.Found, null));

        var cut = RenderPage();

        cut.Find("[data-testid=load-error]").TextContent.Should().Contain(ReviewText.LoadFailed);
    }

    [Fact]
    public void S5_1_1_BadIndexNoThrow()
    {
        // A bad stored index must not take the whole page down.
        Found(new AttemptScore(0, 1), Question(1, selected: 9, correct: -1));

        var cut = RenderPage();

        Questions(cut).Should().ContainSingle();
        cut.Find("[data-testid=unanswered]").TextContent.Should().Be(ReviewText.Unanswered);
    }

    [Fact]
    public void ReturnOpensAndFocuses()
    {
        Found(new AttemptScore(1, 3), Question(1, 0, 0), Question(2, 1, 0), Question(3, 0, 0));
        At($"results/{_attemptId:D}#question-2");

        var cut = RenderPage();

        // Back from a source: that question is open and focused (which also scrolls it into view).
        Questions(cut).Select(q => q.QuerySelector("details")!.HasAttribute("open")).Should().Equal(false, true, false);
        var summary = Questions(cut)[1].QuerySelector("summary")!;
        JSInterop.VerifyFocusAsyncInvoke().Arguments[0].Should().BeOfType<ElementReference>()
            .Which.Id.Should().Be(summary.GetAttribute("blazor:elementReference"));
    }

    [Fact]
    public async Task ReturnSurvivesRetry()
    {
        var retry = new TaskCompletionSource<AttemptReviewResult>();
        _review.SetupSequence(r => r.GetAsync(_attemptId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel))
            .Returns(retry.Task);
        At($"results/{_attemptId:D}#question-3");
        var cut = RenderPage();
        cut.Find("[data-testid=load-error]");

        cut.Find("[data-testid=retry]").Click();
        cut.Find("[data-testid=loading]");
        await cut.InvokeAsync(() => retry.SetResult(
            FoundResult(_attemptId, new AttemptScore(2, 3), Question(1, 0, 0), Question(2, 1, 0), Question(3, 0, 0))));

        // The fragment still applies after a failed first load: question 3 is open and is the last focus target.
        Questions(cut).Select(q => q.QuerySelector("details")!.HasAttribute("open")).Should().Equal(false, false, true);
        var summary = Questions(cut)[2].QuerySelector("summary")!;
        JSInterop.Invocations.Where(i => i.Identifier == "Blazor._internal.domWrapper.focus").Last()
            .Arguments[0].Should().BeOfType<ElementReference>()
            .Which.Id.Should().Be(summary.GetAttribute("blazor:elementReference"));
    }

    [Theory]
    [InlineData("#question-9")]
    [InlineData("#question-0")]
    [InlineData("#question-x")]
    [InlineData("#question--1")]
    [InlineData("#other-2")]
    public void BadFragmentIgnored(string fragment)
    {
        Found(new AttemptScore(1, 2), Question(1, 0, 0), Question(2, 1, 0));
        At($"results/{_attemptId:D}{fragment}");

        var cut = RenderPage();

        Questions(cut).Should().OnlyContain(q => !q.QuerySelector("details")!.HasAttribute("open"));
        JSInterop.Invocations.Should().NotContain(i => i.Identifier == "Blazor._internal.domWrapper.focus");
    }

    [Fact]
    public void RetryFocusesTitle()
    {
        var pending = new TaskCompletionSource<AttemptReviewResult>();
        _review.SetupSequence(r => r.GetAsync(_attemptId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel))
            .Returns(pending.Task);
        var cut = RenderPage();
        cut.Find("[data-testid=load-error]");

        cut.Find("[data-testid=retry]").Click();

        // Focus moves to the title while the retry loads: the button it came from has gone.
        // While loading, the title is the only element the page holds a reference to. (bUnit blanks the h1's
        // reference attribute when the header re-renders with its actions, so the id can't be compared here.)
        cut.Find("[data-testid=loading]");
        JSInterop.VerifyFocusAsyncInvoke().Arguments[0].Should().BeOfType<ElementReference>()
            .Which.Id.Should().NotBeNullOrEmpty();
        cut.FindAll("summary").Should().BeEmpty();
    }

    [Fact]
    public void PrerenderReviewReused()
    {
        // Prerender double load: the strict mock has no setup, so a second load would show the error state.
        _state.Persist(AttemptResult.StateKey, new AttemptResult.SavedReview(_attemptId,
            FoundResult(_attemptId, new AttemptScore(1, 2), Question(1, 0, 0), Question(2, 1, 0))));

        var cut = RenderPage();

        cut.Find("[data-testid=score]").TextContent.Should().Be("Score: 1 / 2 (50%)");
        Questions(cut).Should().HaveCount(2);
        cut.FindAll("[data-testid=load-error]").Should().BeEmpty();
    }

    [Fact]
    public void RestoredReturnOpens()
    {
        // The prerender never sees "#question-n", so a restored review must still open and focus that question.
        _state.Persist(AttemptResult.StateKey, new AttemptResult.SavedReview(_attemptId,
            FoundResult(_attemptId, new AttemptScore(1, 2), Question(1, 0, 0), Question(2, 1, 0))));
        At($"results/{_attemptId:D}#question-2");

        var cut = RenderPage();

        Questions(cut).Select(q => q.QuerySelector("details")!.HasAttribute("open")).Should().Equal(false, true);
        JSInterop.VerifyFocusAsyncInvoke().Arguments[0].Should().BeOfType<ElementReference>()
            .Which.Id.Should().Be(Questions(cut)[1].QuerySelector("summary")!.GetAttribute("blazor:elementReference"));
    }

    [Fact]
    public void OtherAttemptNotReused()
    {
        var other = Guid.NewGuid();
        _state.Persist(AttemptResult.StateKey, new AttemptResult.SavedReview(other,
            FoundResult(other, new AttemptScore(0, 1), Question(1, 1, 0))));
        Found(new AttemptScore(2, 2), Question(1, 0, 0), Question(2, 1, 1));

        var cut = RenderPage();

        // Saved state for another attempt is ignored: this attempt loads from the service.
        cut.Find("[data-testid=score]").TextContent.Should().Be("Score: 2 / 2 (100%)");
    }

    [Theory]
    [InlineData(AttemptReviewStatus.Found)]
    [InlineData(AttemptReviewStatus.NotSubmitted)]
    public void FinishedReviewIsSaved(AttemptReviewStatus status)
    {
        var result = status == AttemptReviewStatus.Found
            ? FoundResult(_attemptId, new AttemptScore(1, 1), Question(1, 0, 0, Source(5, "a.pdf", 2, "Text.")))
            : AttemptReviewResult.NotSubmitted;
        Returns(result);
        RenderPage();

        _state.TriggerOnPersisting();

        // Round-trips through JSON, so the restored review matches what was loaded.
        _state.TryTake<AttemptResult.SavedReview>(AttemptResult.StateKey, out var saved).Should().BeTrue();
        saved!.AttemptId.Should().Be(_attemptId);
        saved.Result.Should().BeEquivalentTo(result);
    }

    [Fact]
    public void FailedReviewNotSaved()
    {
        _review.Setup(r => r.GetAsync(_attemptId, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException(Sentinel));
        RenderPage().Find("[data-testid=load-error]");

        _state.TriggerOnPersisting();

        _state.TryTake<AttemptResult.SavedReview>(AttemptResult.StateKey, out _).Should().BeFalse();
    }

    [Fact]
    public void LargeReviewNotSaved()
    {
        // Over the handoff budget (counted in UTF-8 bytes, so non-ASCII text counts in full): loads again instead.
        var question = Question(1, 0, 0) with { Explanation = new string('é', PrerenderHandoff.MaxBytes / 2 + 1) };
        Returns(FoundResult(_attemptId, new AttemptScore(1, 1), question));
        RenderPage().Find("[data-testid=score]");

        _state.TriggerOnPersisting();

        _state.TryTake<AttemptResult.SavedReview>(AttemptResult.StateKey, out _).Should().BeFalse();
    }

    private void At(string relative)
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(navigation.BaseUri + relative);
    }

    private IRenderedComponent<AttemptResult> RenderPage() =>
        Render<AttemptResult>(p => p.Add(s => s.AttemptId, _attemptId));

    private void Returns(AttemptReviewResult result) =>
        _review.Setup(r => r.GetAsync(_attemptId, It.IsAny<CancellationToken>())).ReturnsAsync(result);

    private void Found(AttemptScore score, params ReviewQuestion[] questions) =>
        Returns(FoundResult(_attemptId, score, questions));

    private static AttemptReviewResult FoundResult(Guid attemptId, AttemptScore score, params ReviewQuestion[] questions) =>
        new(AttemptReviewStatus.Found,
            new AttemptReview(attemptId, Guid.NewGuid(), new DateTimeOffset(2026, 12, 9, 14, 5, 0, TimeSpan.Zero), score, questions));

    private static ReviewQuestion Question(int number, int? selected, int correct, params ReviewSource[] sources) =>
        new(number, $"Stem {number}", [.. Enumerable.Range(0, 4).Select(i => $"Q{number} option {i}")], selected, correct,
            $"Because {number}.", sources);

    private static ReviewSource Source(long id, string name, int page, string excerpt) => new(id, false, name, page, excerpt);

    private static IReadOnlyList<IElement> Questions(IRenderedComponent<AttemptResult> cut) =>
        cut.FindAll("[data-testid=review-question]");

    private static string Answer(IElement scope, string testId) =>
        scope.QuerySelector($"[data-testid={testId}] dd")!.TextContent.Trim();
}
