using Bunit;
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

    private readonly Mock<IAttemptReview> _review = new(MockBehavior.Strict);

    public ResultsPageTests()
    {
        Services.AddFluentUIComponents();
        Services.AddLogging();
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
        var rows = cut.FindAll("[data-testid=attempt]");
        rows.Select(r => r.QuerySelector("a")!.GetAttribute("href"))
            .Should().Equal($"results/{newest:D}", $"results/{older:D}");
        rows.Select(r => r.QuerySelector("[data-testid=attempt-date]")!.TextContent)
            .Should().Equal("9 Dec 2026, 14:05 UTC", "8 Dec 2026, 07:30 UTC");
        rows.Select(r => r.QuerySelector("[data-testid=attempt-score]")!.TextContent)
            .Should().Equal("2 / 3 (67%)", "0 / 4 (0%)");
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
    }

    private void Lists(params AttemptSummary[] attempts) =>
        _review.Setup(r => r.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync(attempts);
}
