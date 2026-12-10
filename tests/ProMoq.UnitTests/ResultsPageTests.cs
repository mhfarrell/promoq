using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FluentUI.AspNetCore.Components;
using Moq;
using ProMoq.Web.Components.Pages;
using ProMoq.Web.Exams;

namespace ProMoq.UnitTests;

/// <summary>S5.1.1 AC3: the past-attempts list, with IAttemptReview mocked.</summary>
public sealed class ResultsPageTests : BunitContext
{
    private const string Sentinel = "SENTINEL-do-not-leak-91c2";

    private readonly BunitPersistentComponentState _state;
    private readonly Mock<IAttemptReview> _review = new(MockBehavior.Strict);

    public ResultsPageTests()
    {
        Services.AddFluentUIComponents();
        Services.AddLogging();
        _state = AddBunitPersistentComponentState();
        Services.AddSingleton(_review.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    [Fact]
    public void S5_1_1_AC3_NewestFirst()
    {
        var newest = Guid.NewGuid();
        var older = Guid.NewGuid();
        // The service orders the list; the page keeps its order.
        Lists(
            new AttemptSummary(newest, Guid.NewGuid(), new DateTimeOffset(2026, 12, 9, 14, 5, 0, TimeSpan.Zero), new AttemptScore(2, 3)),
            new AttemptSummary(older, Guid.NewGuid(), new DateTimeOffset(2026, 12, 8, 9, 30, 0, TimeSpan.FromHours(2)), new AttemptScore(0, 4)));

        var cut = Render<Results>();

        cut.Find("h1").TextContent.Should().Be("Results");
        cut.FindAll("[data-testid=attempt]").Select(a => a.GetAttribute("href"))
            .Should().Equal($"results/{newest:D}", $"results/{older:D}");
        cut.FindAll("[data-testid=attempt-date]").Select(d => d.TextContent)
            .Should().Equal("9 Dec 2026, 14:05 UTC", "8 Dec 2026, 07:30 UTC");
        cut.FindAll("[data-testid=attempt-score]").Select(d => d.TextContent)
            .Should().Equal("2 / 3 (67%)", "0 / 4 (0%)");
        // Each open link names its attempt, so a screen-reader link list isn't a column of "Open".
        cut.FindAll("[data-testid=attempt]").Select(a => a.TextContent)
            .Should().Equal("Open results from 9 Dec 2026, 14:05 UTC", "Open results from 8 Dec 2026, 07:30 UTC");
        cut.FindAll("[data-testid=empty]").Should().BeEmpty();
    }

    [Fact]
    public void S5_1_1_AC3_EmptyState()
    {
        Lists();

        var cut = Render<Results>();

        cut.Find("[data-testid=empty]").TextContent.Should().Be(ReviewText.NoAttempts);
        cut.FindAll("[data-testid=attempt]").Should().BeEmpty();
        cut.Markup.Should().NotContain("Coming soon");
    }

    [Fact]
    public async Task S5_1_1_AC3_LoadingState()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<AttemptSummary>>();
        _review.Setup(r => r.ListAsync(It.IsAny<CancellationToken>())).Returns(pending.Task);

        var cut = Render<Results>();
        cut.Find("[data-testid=loading]").GetAttribute("role").Should().Be("status");

        await cut.InvokeAsync(() => pending.SetResult([]));

        cut.FindAll("[data-testid=loading]").Should().BeEmpty();
        cut.Find("[data-testid=empty]");
    }

    [Fact]
    public void S5_1_1_AC3_ErrorThenRetry()
    {
        _review.SetupSequence(r => r.ListAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel))
            .ReturnsAsync([new AttemptSummary(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UnixEpoch, new AttemptScore(1, 1))]);
        var cut = Render<Results>();

        var error = cut.Find("[data-testid=load-error]");
        error.GetAttribute("role").Should().Be("alert");
        error.TextContent.Should().Contain(ReviewText.LoadFailed);
        cut.Markup.Should().NotContain(Sentinel);
        cut.Find("h1").TextContent.Should().Be("Results");

        cut.Find("[data-testid=retry]").Click();

        cut.FindAll("[data-testid=load-error]").Should().BeEmpty();
        cut.FindAll("[data-testid=attempt]").Should().ContainSingle();
        cut.FindAll("h1").Should().ContainSingle();
    }

    [Fact]
    public void RetryFocusesTitle()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<AttemptSummary>>();
        _review.SetupSequence(r => r.ListAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel))
            .Returns(pending.Task);
        var cut = Render<Results>();
        JSInterop.Invocations.Should().NotContain(i => i.Identifier == "Blazor._internal.domWrapper.focus");

        cut.Find("[data-testid=retry]").Click();

        // Focus moves to the title while the retry loads: the button it came from has gone.
        cut.Find("[data-testid=loading]");
        var focus = JSInterop.VerifyFocusAsyncInvoke();
        focus.Arguments[0].Should().BeOfType<ElementReference>()
            .Which.Id.Should().Be(cut.Find("[data-testid=page-title]").GetAttribute("blazor:elementReference"));
    }

    [Fact]
    public void GridIsLabelled()
    {
        Lists(new AttemptSummary(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UnixEpoch, new AttemptScore(1, 1)));

        var cut = Render<Results>();

        cut.Find("table").GetAttribute("aria-label").Should().Be("Past attempts, newest first");
    }

    [Fact]
    public void PrerenderListReused()
    {
        // Prerender double load: the circuit shows the list the prerender handed over. The strict mock has no
        // setup, so a second load would fail and show the error state instead.
        var id = Guid.NewGuid();
        _state.Persist(Results.StateKey,
            new[] { new AttemptSummary(id, Guid.NewGuid(), DateTimeOffset.UnixEpoch, new AttemptScore(1, 2)) });

        var cut = Render<Results>();

        cut.FindAll("[data-testid=attempt]").Select(a => a.GetAttribute("href")).Should().Equal($"results/{id:D}");
        cut.FindAll("[data-testid=load-error]").Should().BeEmpty();
    }

    [Fact]
    public void LoadedListIsSaved()
    {
        var attempt = new AttemptSummary(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UnixEpoch, new AttemptScore(3, 4));
        Lists(attempt);
        Render<Results>();

        _state.TriggerOnPersisting();

        _state.TryTake<AttemptSummary[]>(Results.StateKey, out var saved).Should().BeTrue();
        saved.Should().Equal(attempt);
    }

    [Fact]
    public void FailedListNotSaved()
    {
        _review.Setup(r => r.ListAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException(Sentinel));
        Render<Results>().Find("[data-testid=load-error]");

        _state.TriggerOnPersisting();

        // An error must load again on the circuit, not be frozen in.
        _state.TryTake<AttemptSummary[]>(Results.StateKey, out _).Should().BeFalse();
    }

    [Fact]
    public void LargeListNotSaved()
    {
        // Over the handoff budget: the circuit-start message would be too big, so the list loads again instead.
        Lists([.. Enumerable.Range(0, 200).Select(_ =>
            new AttemptSummary(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UnixEpoch, new AttemptScore(1, 2)))]);
        Render<Results>().FindAll("[data-testid=attempt]").Should().HaveCount(200);

        _state.TriggerOnPersisting();

        _state.TryTake<AttemptSummary[]>(Results.StateKey, out _).Should().BeFalse();
    }

    private void Lists(params AttemptSummary[] attempts) =>
        _review.Setup(r => r.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync(attempts);
}
