using AngleSharp.Dom;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FluentUI.AspNetCore.Components;
using Moq;
using ProMoq.Web.Components.Pages;
using ProMoq.Web.Exams;

namespace ProMoq.UnitTests;

/// <summary>S4.1.2 and S4.1.3: the sitting page, with IExamSitting mocked.</summary>
public sealed class SittingPageTests : BunitContext
{
    private const string Sentinel = "SENTINEL-do-not-leak-7f3a";

    private readonly Mock<IExamSitting> _sitting = new(MockBehavior.Strict);
    private readonly Guid _mockId = Guid.NewGuid();
    private readonly Guid _attemptId = Guid.NewGuid();

    public SittingPageTests()
    {
        Services.AddFluentUIComponents();
        Services.AddLogging();
        Services.AddSingleton(_sitting.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    [Fact]
    public void S4_1_2_StaticRenderDisabled()
    {
        // The prerender has no circuit, so a click there would be lost: the radios stay disabled until interactive.
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        Started(View(null, null, null));

        var cut = RenderPage();

        cut.Find("[data-testid=stem]").TextContent.Should().Be("Stem 1");
        cut.Find("[data-testid=question]").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void S4_1_2_AC1_OneAtATime()
    {
        Started(View(null, null, null));
        var cut = RenderPage();

        Heading(cut).Should().Be("Question 1 of 3");
        cut.FindAll("[data-testid=question]").Should().ContainSingle();
        // Interactive, so the radios take clicks.
        cut.Find("[data-testid=question]").HasAttribute("disabled").Should().BeFalse();
        cut.Find("[data-testid=stem]").TextContent.Should().Be("Stem 1");
        cut.Find("legend").TextContent.Should().Be("Stem 1");
        Radios(cut).Should().HaveCount(4);
        Radios(cut).Select(r => r.GetAttribute("name")).Distinct().Should().ContainSingle();
        cut.FindAll("[data-testid=option]").Select(o => o.TextContent.Trim())
            .Should().Equal("Q1 option 0", "Q1 option 1", "Q1 option 2", "Q1 option 3");
        Disabled(cut, "previous").Should().BeTrue();
        Disabled(cut, "next").Should().BeFalse();

        Click(cut, "next");
        Heading(cut).Should().Be("Question 2 of 3");
        cut.Find("[data-testid=stem]").TextContent.Should().Be("Stem 2");
        Disabled(cut, "previous").Should().BeFalse();

        Click(cut, "next");
        Heading(cut).Should().Be("Question 3 of 3");
        Disabled(cut, "next").Should().BeTrue();

        Click(cut, "previous");
        Heading(cut).Should().Be("Question 2 of 3");
        JSInterop.VerifyFocusAsyncInvoke(3);
    }

    [Fact]
    public void S4_1_2_AC2_SelectionKept()
    {
        Started(View(null, null, null));
        Saves(SaveAnswerOutcome.Saved);
        var cut = RenderPage();

        Radios(cut)[2].Change(true);
        cut.WaitForAssertion(() => _sitting.Verify(
            s => s.SaveAnswerAsync(_attemptId, 1, 2, It.IsAny<CancellationToken>()), Times.Once));

        Click(cut, "next");
        Checked(cut).Should().BeNull();
        Click(cut, "previous");

        Checked(cut).Should().Be(2);
        cut.FindAll("[data-testid=save-error]").Should().BeEmpty();
    }

    [Fact]
    public void S4_1_2_AC2_SavedAfterReload()
    {
        Started(View(3, 1, null));
        var cut = RenderPage();

        Checked(cut).Should().Be(3);
        Click(cut, "next");
        Checked(cut).Should().Be(1);
        Click(cut, "next");
        Checked(cut).Should().BeNull();
    }

    [Fact]
    [Trait("Story", "S6.3.1 AC1")]
    public void S631_SittingHeader()
    {
        Started(View(null, null, null));

        var cut = RenderPage();

        cut.FindAll("h1").Should().ContainSingle().Which.TextContent.Should().Be("Mock");
        cut.Find("[data-testid=page-header] [data-testid=page-description]").TextContent.Should().NotBeEmpty();
        Heading(cut).Should().Be("Question 1 of 3");
    }

    [Fact]
    [Trait("Story", "S6.3.1")]
    public void S631_NoHintWhenSubmitted()
    {
        Started(View(0, 1, null) with { Submitted = true, Score = new AttemptScore(1, 3) });

        var cut = RenderPage();

        cut.FindAll("[data-testid=page-description]").Should().BeEmpty();
    }

    [Fact]
    [Trait("Story", "S6.3.1")]
    public void S631_SubmitDescribed()
    {
        Started(View(null, null, null));

        var cut = RenderPage();

        cut.Find("[data-testid=submit]").GetAttribute("aria-describedby").Should().Be("submit-help");
        cut.Find("#submit-help").TextContent.Should().Contain("can't change answers");
    }

    [Fact]
    [Trait("Story", "S6.3.1")]
    public void S631_AnsweredProgress()
    {
        Started(View(3, null, null));
        Saves(SaveAnswerOutcome.Saved);
        var cut = RenderPage();

        Answered(cut).Should().Be("1 of 3 answered");
        var bar = cut.Find("[data-testid=answered-bar]");
        bar.GetAttribute("max").Should().Be("3");
        bar.GetAttribute("value").Should().Be("1");
        bar.GetAttribute("aria-labelledby").Should().Be(cut.Find("[data-testid=answered]").Id);

        Click(cut, "next");
        Radios(cut)[0].Change(true);

        cut.WaitForAssertion(() => Answered(cut).Should().Be("2 of 3 answered"));
        cut.Find("[data-testid=answered-bar]").GetAttribute("value").Should().Be("2");
    }

    [Fact]
    [Trait("Story", "S6.3.1")]
    public void S631_OptionLabelIsTarget()
    {
        Started(View(null, null, null));

        var cut = RenderPage();

        // Each radio sits inside its label, so the whole padded label is the tap target.
        cut.FindAll("[data-testid=option]").Should().HaveCount(4)
            .And.OnlyContain(o => o.TagName == "LABEL" && o.QuerySelector("input[type=radio]") != null);
    }

    private static string Answered(IRenderedComponent<Sitting> cut) => cut.Find("[data-testid=answered]").TextContent;

    [Theory]
    [InlineData(SaveAnswerOutcome.InvalidOption)]
    [InlineData(SaveAnswerOutcome.InvalidQuestion)]
    [InlineData(SaveAnswerOutcome.AttemptNotFound)]
    public void S4_1_2_SaveFailReverts(SaveAnswerOutcome outcome)
    {
        Started(View(1, null, null));
        Saves(outcome);
        var cut = RenderPage();

        Radios(cut)[3].Change(true);

        cut.WaitForAssertion(() => cut.Find("[data-testid=save-error]").TextContent.Should().Contain(ExamMessages.SaveFailed));
        cut.Find("[data-testid=save-error]").GetAttribute("role").Should().Be("alert");
        Checked(cut).Should().Be(1);
    }

    [Fact]
    public void S4_1_2_PendingSaveReverts()
    {
        Started(View(1, null, null));
        var pending = new TaskCompletionSource<SaveAnswerOutcome>();
        _sitting.Setup(s => s.SaveAnswerAsync(_attemptId, 1, 3, It.IsAny<CancellationToken>())).Returns(pending.Task);
        var cut = RenderPage();

        Radios(cut)[3].Change(true);

        // The choice shows while the save is in flight, so a revert is a real change the browser must apply.
        cut.WaitForAssertion(() => Checked(cut).Should().Be(3));
        Click(cut, "next");
        cut.InvokeAsync(() => pending.SetResult(SaveAnswerOutcome.InvalidOption));

        cut.WaitForAssertion(() => cut.Find("[data-testid=save-error]").TextContent
            .Should().Be($"Question 1: {ExamMessages.SaveFailed}"));
        Click(cut, "previous");
        Checked(cut).Should().Be(1);
    }

    [Fact]
    public void S4_1_3_SelectClosesConfirm()
    {
        Started(View(null, null, null));
        Saves(SaveAnswerOutcome.Saved);
        var cut = RenderPage();
        Click(cut, "submit");
        cut.Find("[data-testid=confirm-text]").TextContent.Should().Be(ExamMessages.UnansweredConfirm(3));

        Radios(cut)[0].Change(true);

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=confirm]").Should().BeEmpty());
        Click(cut, "submit");
        cut.WaitForAssertion(() =>
            cut.Find("[data-testid=confirm-text]").TextContent.Should().Be(ExamMessages.UnansweredConfirm(2)));
    }

    [Fact]
    public void S4_1_2_SaveThrowsReverts()
    {
        Started(View(null, null, null));
        _sitting.Setup(s => s.SaveAnswerAsync(_attemptId, It.IsAny<int>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel));
        var cut = RenderPage();

        Radios(cut)[0].Change(true);

        cut.WaitForAssertion(() => cut.Find("[data-testid=save-error]").TextContent.Should().Contain(ExamMessages.SaveFailed));
        Checked(cut).Should().BeNull();
        cut.Markup.Should().NotContain(Sentinel);
    }

    [Fact]
    public void S4_1_2_LockedReloads()
    {
        _sitting.Setup(s => s.StartAsync(_mockId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StartAttemptResult(StartAttemptStatus.Started, _attemptId, null));
        _sitting.SetupSequence(s => s.GetAsync(_attemptId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(View(null, null, null))
            .ReturnsAsync(View(0, null, null) with { Submitted = true, Score = new AttemptScore(1, 3) });
        Saves(SaveAnswerOutcome.Locked);
        var cut = RenderPage();

        Radios(cut)[0].Change(true);

        cut.WaitForAssertion(() => cut.Find("[data-testid=locked]").TextContent.Should().Be(ExamMessages.Locked));
        cut.Find("[data-testid=score]").TextContent.Should().Be("You scored 1 / 3 (33%)");
        Radios(cut).Should().BeEmpty();
    }

    [Fact]
    public void S4_1_3_AC1_ConfirmCount()
    {
        Started(View(2, null, null));
        _sitting.Setup(s => s.SubmitAsync(_attemptId, It.IsAny<CancellationToken>())).ReturnsAsync(new AttemptScore(1, 3));
        var cut = RenderPage();

        Click(cut, "submit");

        cut.Find("[data-testid=confirm-text]").TextContent.Should().Be(ExamMessages.UnansweredConfirm(2));
        cut.FindAll("[data-testid=submit]").Should().BeEmpty();
        JSInterop.VerifyFocusAsyncInvoke(1);
        _sitting.Verify(s => s.SubmitAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);

        Click(cut, "cancel-submit");

        // Focus goes back to Submit, not lost to <body> with the vanished Cancel button.
        JSInterop.VerifyFocusAsyncInvoke(2);
        cut.FindAll("[data-testid=confirm]").Should().BeEmpty();
        cut.FindAll("[data-testid=submit]").Should().ContainSingle();
        Radios(cut).Should().HaveCount(4);
        _sitting.Verify(s => s.SubmitAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);

        Click(cut, "submit");
        Click(cut, "confirm-submit");

        cut.WaitForAssertion(() => cut.Find("[data-testid=score]").TextContent.Should().Be("You scored 1 / 3 (33%)"));
        _sitting.Verify(s => s.SubmitAsync(_attemptId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void S4_1_3_AC1_CountsNewAnswers()
    {
        Started(View(null, null, null));
        Saves(SaveAnswerOutcome.Saved);
        var cut = RenderPage();

        Radios(cut)[1].Change(true);
        cut.WaitForAssertion(() => _sitting.Verify(
            s => s.SaveAnswerAsync(_attemptId, 1, 1, It.IsAny<CancellationToken>()), Times.Once));
        Click(cut, "submit");

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid=confirm-text]").TextContent.Should().Be(ExamMessages.UnansweredConfirm(2)));
    }

    [Fact]
    public void S4_1_3_AllAnsweredSubmits()
    {
        Started(View(0, 1, 2));
        _sitting.Setup(s => s.SubmitAsync(_attemptId, It.IsAny<CancellationToken>())).ReturnsAsync(new AttemptScore(3, 3));
        var cut = RenderPage();

        Click(cut, "submit");

        cut.WaitForAssertion(() => cut.Find("[data-testid=score]").TextContent.Should().Be("You scored 3 / 3 (100%)"));
        cut.FindAll("[data-testid=confirm]").Should().BeEmpty();
        _sitting.Verify(s => s.SubmitAsync(_attemptId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void S4_1_3_AC2_LockedAfterSubmit()
    {
        Started(View(0, 1, 2));
        _sitting.Setup(s => s.SubmitAsync(_attemptId, It.IsAny<CancellationToken>())).ReturnsAsync(new AttemptScore(2, 3));
        var cut = RenderPage();

        Click(cut, "submit");

        cut.WaitForAssertion(() => cut.Find("[data-testid=score]").TextContent.Should().Be("You scored 2 / 3 (67%)"));
        Heading(cut).Should().Be("Mock submitted");
        Radios(cut).Should().BeEmpty();
        cut.FindAll("[data-testid=submit]").Should().BeEmpty();
        cut.FindAll("[data-testid=next]").Should().BeEmpty();
        cut.Find("[data-testid=results-link]").GetAttribute("href").Should().Be(ReviewText.ResultHref(_attemptId));
        cut.Find("[data-testid=announcer]").TextContent.Trim().Should().Be("You scored 2 / 3 (67%)");
        _sitting.Verify(s => s.SaveAnswerAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public void S4_1_3_SubmittedOpensResult()
    {
        Started(View(0, 1, null) with { Submitted = true, Score = new AttemptScore(1, 3) });

        var cut = RenderPage();

        cut.Find("[data-testid=score]").TextContent.Should().Be("You scored 1 / 3 (33%)");
        Radios(cut).Should().BeEmpty();
        cut.FindAll("[data-testid=locked]").Should().BeEmpty();
    }

    [Fact]
    public void S5_1_1_SittingLinksResult()
    {
        Started(View(0, 1, null) with { Submitted = true, Score = new AttemptScore(1, 3) });

        var cut = RenderPage();

        var link = cut.Find("[data-testid=results-link]");
        link.TagName.Should().Be("A");
        link.GetAttribute("href").Should().Be($"results/{_attemptId:D}");
        // Next to the locked score, in the same result section.
        link.Closest("[data-testid=result]").Should().NotBeNull();
        cut.Markup.Should().NotContain("coming soon");
    }

    [Fact]
    public void S4_1_3_SubmitFailedStays()
    {
        Started(View(0, 1, 2));
        _sitting.Setup(s => s.SubmitAsync(_attemptId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel));
        var cut = RenderPage();

        Click(cut, "submit");

        cut.WaitForAssertion(() => cut.Find("[data-testid=submit-error]").TextContent.Should().Contain(ExamMessages.SubmitFailed));
        cut.Find("[data-testid=submit-error]").GetAttribute("role").Should().Be("alert");
        Radios(cut).Should().HaveCount(4);
        cut.FindAll("[data-testid=score]").Should().BeEmpty();
        cut.Markup.Should().NotContain(Sentinel);
    }

    [Fact]
    public void S4_1_3_SubmitUnknownAttempt()
    {
        Started(View(0, 1, 2));
        _sitting.Setup(s => s.SubmitAsync(_attemptId, It.IsAny<CancellationToken>())).ReturnsAsync((AttemptScore?)null);
        var cut = RenderPage();

        Click(cut, "submit");

        cut.WaitForAssertion(() => cut.Find("[data-testid=submit-error]").TextContent.Should().Contain(ExamMessages.AttemptNotFound));
        cut.FindAll("[data-testid=score]").Should().BeEmpty();
    }

    [Theory]
    [InlineData(StartAttemptStatus.MockNotFound, ExamMessages.MockNotFound)]
    [InlineData(StartAttemptStatus.StillGenerating, ExamMessages.StillGenerating)]
    [InlineData(StartAttemptStatus.NoQuestions, ExamMessages.NoQuestions)]
    public void S4_1_2_RefusalShown(StartAttemptStatus status, string message)
    {
        _sitting.Setup(s => s.StartAsync(_mockId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StartAttemptResult(status, null, message));

        var cut = RenderPage();

        cut.Find("[data-testid=refusal]").TextContent.Should().Be(message);
        cut.Find("[data-testid=new-mock-link]").GetAttribute("href").Should().Be("mocks/new");
        cut.FindAll("[data-testid=progress-link]").Should().HaveCount(status == StartAttemptStatus.StillGenerating ? 1 : 0);
        Radios(cut).Should().BeEmpty();
        _sitting.Verify(s => s.GetAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void S4_1_2_RefusalWithoutText()
    {
        _sitting.Setup(s => s.StartAsync(_mockId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StartAttemptResult(StartAttemptStatus.StillGenerating, null, null));

        var cut = RenderPage();

        cut.Find("[data-testid=refusal]").TextContent.Should().Be(ExamMessages.StillGenerating);
    }

    [Fact]
    public void S4_1_2_LoadFailedRetry()
    {
        _sitting.SetupSequence(s => s.StartAsync(_mockId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel))
            .ReturnsAsync(new StartAttemptResult(StartAttemptStatus.Started, _attemptId, null));
        _sitting.Setup(s => s.GetAsync(_attemptId, It.IsAny<CancellationToken>())).ReturnsAsync(View(null, null, null));
        var cut = RenderPage();

        var error = cut.Find("[data-testid=load-error]");
        error.GetAttribute("role").Should().Be("alert");
        error.TextContent.Should().Contain(ExamMessages.LoadFailed);
        cut.Markup.Should().NotContain(Sentinel);

        Click(cut, "retry");

        cut.WaitForAssertion(() => Heading(cut).Should().Be("Question 1 of 3"));
    }

    [Fact]
    public void S4_1_2_UnknownAttemptFails()
    {
        _sitting.Setup(s => s.StartAsync(_mockId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StartAttemptResult(StartAttemptStatus.Started, _attemptId, null));
        _sitting.Setup(s => s.GetAsync(_attemptId, It.IsAny<CancellationToken>())).ReturnsAsync((AttemptView?)null);

        var cut = RenderPage();

        cut.Find("[data-testid=load-error]").TextContent.Should().Contain(ExamMessages.LoadFailed);
    }

    [Fact]
    public void S4_1_2_NoAnswersBeforeSubmit()
    {
        // A score the page must not show while the attempt is still open.
        Started(View(0, null, null) with { Score = new AttemptScore(3, 3) });

        var cut = RenderPage();

        Radios(cut).Should().HaveCount(4);
        cut.FindAll("[data-testid=score]").Should().BeEmpty();
        cut.FindAll("[data-testid=result]").Should().BeEmpty();
        cut.Markup.Should().NotContainEquivalentOf("correct");
        cut.Markup.Should().NotContainEquivalentOf("explanation");
        cut.Markup.Should().NotContain("You scored");
    }

    [Fact]
    public void S4_1_2_UntrustedTextIsText()
    {
        var view = new AttemptView(_attemptId, _mockId,
            [new AttemptQuestionView(1, "Which <b>nerve</b>?", ["<img src=x onerror=alert(1)>", "B", "C", "D"], null)],
            false, null);
        Started(view);

        var cut = RenderPage();

        cut.Find("[data-testid=stem]").TextContent.Should().Be("Which <b>nerve</b>?");
        cut.FindAll("[data-testid=option]")[0].TextContent.Trim().Should().Be("<img src=x onerror=alert(1)>");
        cut.FindAll("b").Should().BeEmpty();
        cut.FindAll("img").Should().BeEmpty();
    }

    [Theory]
    [InlineData(SaveAnswerOutcome.Saved, 1)]
    [InlineData(SaveAnswerOutcome.InvalidOption, 2)]
    public void S4_1_3_SubmitDrainsSaves(SaveAnswerOutcome first, int unanswered)
    {
        Started(View(null, null, null));
        var q1 = Held(1, 0);
        var q2 = Held(2, 0);
        var cut = RenderPage();

        Radios(cut)[0].Change(true);
        WaitForSave(1, 0);
        Click(cut, "submit");

        cut.WaitForAssertion(() => Disabled(cut, "submit").Should().BeTrue());
        cut.FindAll("[data-testid=confirm]").Should().BeEmpty();

        // A save chosen while Submit waits must be counted too.
        Click(cut, "next");
        Radios(cut)[0].Change(true);
        cut.InvokeAsync(() => q1.SetResult(first));
        WaitForSave(2, 0);
        cut.FindAll("[data-testid=confirm]").Should().BeEmpty();

        cut.InvokeAsync(() => q2.SetResult(SaveAnswerOutcome.Saved));

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid=confirm-text]").TextContent.Should().Be(ExamMessages.UnansweredConfirm(unanswered)));
        _sitting.Verify(s => s.SubmitAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void S4_1_2_SavesInOrder()
    {
        Started(View(null, null, null));
        var first = Held(1, 3);
        bool? firstDone = null;
        _sitting.Setup(s => s.SaveAnswerAsync(_attemptId, 1, 2, It.IsAny<CancellationToken>()))
            .Callback(() => firstDone = first.Task.IsCompleted)
            .ReturnsAsync(SaveAnswerOutcome.Saved);
        var cut = RenderPage();

        Radios(cut)[3].Change(true);
        WaitForSave(1, 3);
        Radios(cut)[2].Change(true);
        cut.InvokeAsync(() => first.SetResult(SaveAnswerOutcome.InvalidOption));

        WaitForSave(1, 2);
        // The second save waited for the first, so the server sees them in the order chosen.
        firstDone.Should().BeTrue();
        cut.WaitForAssertion(() => Checked(cut).Should().Be(2));
        cut.FindAll("[data-testid=save-error]").Should().BeEmpty();
    }

    [Fact]
    public void S4_1_3_ConfirmSubmitOnce()
    {
        Started(View(null, null, null));
        var submit = new TaskCompletionSource<AttemptScore?>();
        _sitting.Setup(s => s.SubmitAsync(_attemptId, It.IsAny<CancellationToken>())).Returns(submit.Task);
        var cut = RenderPage();
        Click(cut, "submit");

        Click(cut, "confirm-submit");
        Click(cut, "confirm-submit");

        Disabled(cut, "confirm-submit").Should().BeTrue();
        Disabled(cut, "cancel-submit").Should().BeTrue();
        cut.Find("[data-testid=question]").HasAttribute("disabled").Should().BeTrue();
        _sitting.Verify(s => s.SubmitAsync(_attemptId, It.IsAny<CancellationToken>()), Times.Once);

        cut.InvokeAsync(() => submit.SetResult(new AttemptScore(0, 3)));

        cut.WaitForAssertion(() => cut.Find("[data-testid=score]").TextContent.Should().Be("You scored 0 / 3 (0%)"));
        _sitting.Verify(s => s.SubmitAsync(_attemptId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task S4_1_2_LockedReloadsOnce()
    {
        _sitting.Setup(s => s.StartAsync(_mockId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StartAttemptResult(StartAttemptStatus.Started, _attemptId, null));
        _sitting.SetupSequence(s => s.GetAsync(_attemptId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(View(null, null, null))
            .ReturnsAsync(View(0, null, null) with { Submitted = true, Score = new AttemptScore(1, 3) });
        var first = Held(1, 0);
        var second = Held(1, 1);
        var cut = RenderPage();

        Radios(cut)[0].Change(true);
        WaitForSave(1, 0);
        var queued = Radios(cut)[1].ChangeAsync(new ChangeEventArgs { Value = true });
        await cut.InvokeAsync(() => first.SetResult(SaveAnswerOutcome.Locked));
        WaitForSave(1, 1);
        await cut.InvokeAsync(() => second.SetResult(SaveAnswerOutcome.Locked));

        // The second save's handler has finished, so a second reload would already show.
        await queued.WaitAsync(TimeSpan.FromSeconds(5));
        cut.WaitForAssertion(() => cut.Find("[data-testid=locked]").TextContent.Should().Be(ExamMessages.Locked));
        _sitting.Verify(s => s.GetAsync(_attemptId, It.IsAny<CancellationToken>()), Times.Exactly(2));
        // Announce adds a no-break space on every other call, so a second announcement would drop it.
        cut.Find("[data-testid=announcer]").TextContent.Should().Be(ExamMessages.Locked + "\u00A0");
    }

    [Fact]
    public async Task S4_1_2_LockedReloadInFlight()
    {
        _sitting.Setup(s => s.StartAsync(_mockId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StartAttemptResult(StartAttemptStatus.Started, _attemptId, null));
        var reload = new TaskCompletionSource<AttemptView?>();
        _sitting.SetupSequence(s => s.GetAsync(_attemptId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(View(null, null, null))
            .Returns(reload.Task)
            .ReturnsAsync(View(0, null, null) with { Submitted = true, Score = new AttemptScore(1, 3) });
        var first = Held(1, 0);
        var second = Held(1, 1);
        var cut = RenderPage();

        Radios(cut)[0].Change(true);
        WaitForSave(1, 0);
        var queued = Radios(cut)[1].ChangeAsync(new ChangeEventArgs { Value = true });
        await cut.InvokeAsync(() => first.SetResult(SaveAnswerOutcome.Locked));
        WaitForSave(1, 1);

        // The second save finds the attempt locked while the first save's reload is still loading.
        await cut.InvokeAsync(() => second.SetResult(SaveAnswerOutcome.Locked));
        await queued.WaitAsync(TimeSpan.FromSeconds(5));
        _sitting.Verify(s => s.GetAsync(_attemptId, It.IsAny<CancellationToken>()), Times.Exactly(2));

        await cut.InvokeAsync(() => reload.SetResult(View(0, null, null) with { Submitted = true, Score = new AttemptScore(1, 3) }));

        cut.WaitForAssertion(() => cut.Find("[data-testid=locked]").TextContent.Should().Be(ExamMessages.Locked));
        _sitting.Verify(s => s.GetAsync(_attemptId, It.IsAny<CancellationToken>()), Times.Exactly(2));
        cut.Find("[data-testid=announcer]").TextContent.Should().Be(ExamMessages.Locked + "\u00A0");
    }

    [Fact]
    public async Task S4_1_2_LockedReloadFails()
    {
        _sitting.Setup(s => s.StartAsync(_mockId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StartAttemptResult(StartAttemptStatus.Started, _attemptId, null));
        _sitting.SetupSequence(s => s.GetAsync(_attemptId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(View(null, null, null))
            .ThrowsAsync(new InvalidOperationException(Sentinel));
        var first = Held(1, 0);
        var second = Held(1, 1);
        var cut = RenderPage();

        Radios(cut)[0].Change(true);
        WaitForSave(1, 0);
        var queued = Radios(cut)[1].ChangeAsync(new ChangeEventArgs { Value = true });
        await cut.InvokeAsync(() => first.SetResult(SaveAnswerOutcome.Locked));

        cut.WaitForAssertion(() => cut.Find("[data-testid=load-error]").TextContent.Should().Contain(ExamMessages.LoadFailed));
        WaitForSave(1, 1);
        await cut.InvokeAsync(() => second.SetResult(SaveAnswerOutcome.InvalidOption));

        // The view is gone, so the failed save has nothing to revert and must not throw.
        await FluentActions.Awaiting(() => queued).Should().NotThrowAsync();
        Renderer.UnhandledException.IsCompleted.Should().BeFalse();
        cut.Find("[data-testid=load-error]").TextContent.Should().Contain(ExamMessages.LoadFailed);
        cut.FindAll("[data-testid=save-error]").Should().BeEmpty();
        cut.Markup.Should().NotContain(Sentinel);
    }

    [Fact]
    public async Task S4_1_2_SaveSurvivesDispose()
    {
        Started(View(null, null, null));
        var first = Held(1, 0);
        var reached = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        _sitting.Setup(s => s.SaveAnswerAsync(_attemptId, 1, 1, It.IsAny<CancellationToken>()))
            .Callback<Guid, int, int?, CancellationToken>((_, _, _, token) => reached.TrySetResult(token))
            .ReturnsAsync(SaveAnswerOutcome.Saved);
        var cut = RenderPage();

        Radios(cut)[0].Change(true);
        WaitForSave(1, 0);
        Radios(cut)[1].Change(true);

        // Leaving the page must not drop an answer already chosen.
        await DisposeComponentsAsync();
        await cut.InvokeAsync(() => first.SetResult(SaveAnswerOutcome.Saved));

        var token = await reached.Task.WaitAsync(TimeSpan.FromSeconds(5));
        token.IsCancellationRequested.Should().BeFalse();
    }

    [Fact]
    public void S4_1_2_GeneratingLinksProgress()
    {
        _sitting.Setup(s => s.StartAsync(_mockId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StartAttemptResult(StartAttemptStatus.StillGenerating, null, null));

        var cut = RenderPage();

        cut.Find("[data-testid=progress-link]").GetAttribute("href").Should().Be($"mocks/new?mock={_mockId}");
        cut.Find("[data-testid=new-mock-link]").GetAttribute("href").Should().Be("mocks/new");
    }

    private IRenderedComponent<Sitting> RenderPage() => Render<Sitting>(p => p.Add(s => s.MockId, _mockId));

    private void Started(AttemptView view)
    {
        _sitting.Setup(s => s.StartAsync(_mockId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StartAttemptResult(StartAttemptStatus.Started, _attemptId, null));
        _sitting.Setup(s => s.GetAsync(_attemptId, It.IsAny<CancellationToken>())).ReturnsAsync(view);
    }

    /// <summary>Waits for a save that starts off the render path, which a render-driven WaitForAssertion can miss.</summary>
    private void WaitForSave(int number, int option) =>
        SpinWait.SpinUntil(() => _sitting.Invocations.Any(i => i.Method.Name == nameof(IExamSitting.SaveAnswerAsync)
                && i.Arguments[1] is int n && n == number && (int?)i.Arguments[2] == option), TimeSpan.FromSeconds(5))
            .Should().BeTrue($"question {number} option {option} should be saved");

    /// <summary>A save of this answer that stays pending until the test completes it.</summary>
    private TaskCompletionSource<SaveAnswerOutcome> Held(int number, int option)
    {
        var pending = new TaskCompletionSource<SaveAnswerOutcome>();
        _sitting.Setup(s => s.SaveAnswerAsync(_attemptId, number, option, It.IsAny<CancellationToken>())).Returns(pending.Task);
        return pending;
    }

    private void Saves(SaveAnswerOutcome outcome) =>
        _sitting.Setup(s => s.SaveAnswerAsync(_attemptId, It.IsAny<int>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(outcome);

    /// <summary>Three questions of four options each, with the given saved selections.</summary>
    private AttemptView View(int? first, int? second, int? third) =>
        new(_attemptId, _mockId,
            [Question(1, first), Question(2, second), Question(3, third)],
            false, null);

    private static AttemptQuestionView Question(int number, int? selected) =>
        new(number, $"Stem {number}", [.. Enumerable.Range(0, 4).Select(i => $"Q{number} option {i}")], selected);

    private static string Heading(IRenderedComponent<Sitting> cut) => cut.Find("[data-testid=section-heading]").TextContent;

    private static IReadOnlyList<IElement> Radios(IRenderedComponent<Sitting> cut) => cut.FindAll("input[type=radio]");

    private static int? Checked(IRenderedComponent<Sitting> cut)
    {
        var radios = Radios(cut);
        var index = radios.ToList().FindIndex(r => r.HasAttribute("checked"));
        return index < 0 ? null : index;
    }

    private static bool Disabled(IRenderedComponent<Sitting> cut, string testId) =>
        cut.Find($"[data-testid={testId}]").HasAttribute("disabled");

    private static void Click(IRenderedComponent<Sitting> cut, string testId) => cut.Find($"[data-testid={testId}]").Click();
}
