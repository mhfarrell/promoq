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
    }

    [Fact]
    public void S4_1_2_AC1_OneAtATime()
    {
        Started(View(null, null, null));
        var cut = RenderPage();

        Heading(cut).Should().Be("Question 1 of 3");
        cut.FindAll("[data-testid=question]").Should().ContainSingle();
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
        Radios(cut).Where(r => !r.HasAttribute("disabled")).Should().BeEmpty();
        cut.FindAll("[data-testid=submit]").Should().BeEmpty();
        cut.FindAll("[data-testid=next]").Should().BeEmpty();
        cut.Find("[data-testid=review-note]").TextContent.Should().Contain("detailed review");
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

    private IRenderedComponent<Sitting> RenderPage() => Render<Sitting>(p => p.Add(s => s.MockId, _mockId));

    private void Started(AttemptView view)
    {
        _sitting.Setup(s => s.StartAsync(_mockId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StartAttemptResult(StartAttemptStatus.Started, _attemptId, null));
        _sitting.Setup(s => s.GetAsync(_attemptId, It.IsAny<CancellationToken>())).ReturnsAsync(view);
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
