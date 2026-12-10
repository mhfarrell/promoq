using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Moq;
using ProMoq.Web.Components.Pages;
using ProMoq.Web.Data;
using ProMoq.Web.Mocks;

namespace ProMoq.UnitTests;

/// <summary>S3.2.4 and the setup parts of S4.1.1: the New mock page, with IMockGenerator mocked.</summary>
public sealed class NewMockPageTests : BunitContext
{
    private const string Sentinel = "SENTINEL-do-not-leak-7f3a";
    private static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(10);

    private readonly Mock<IMockGenerator> _generator = new();
    private readonly Guid _id = Guid.NewGuid();

    public NewMockPageTests()
    {
        Services.AddFluentUIComponents();
        Services.AddLogging();
        Services.AddSingleton(_generator.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    [Trait("Story", "S4.1.1 AC2")]
    public void S411_AC2_ZeroDisablesGenerate()
    {
        Possible(0);

        var cut = Render<NewMock>();

        cut.Find("[data-testid=generate]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=no-material]").TextContent.Should().Contain("at least one Ready document");
        cut.Find("[data-testid=library-link]").GetAttribute("href").Should().Be("library");
        cut.FindAll("[data-testid=count]").Should().BeEmpty();
    }

    [Fact]
    public void ZeroExplainsModelMismatch()
    {
        Possible(0);

        var cut = Render<NewMock>();

        var text = cut.Find("[data-testid=no-material]").TextContent;
        text.Should().Contain("If your documents are already Ready");
        text.Should().Contain("different embedding provider or model");
        text.Should().Contain("upload them again, or reset with docker compose down -v");
        text.Should().Contain("(this deletes all documents and mocks)");
        cut.Find("[data-testid=generate]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=library-link]").GetAttribute("href").Should().Be("library");
    }

    [Fact]
    public async Task PollingStopsAfterFailures()
    {
        _generator.Setup(g => g.GetProgressAsync(_id, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel));
        var logger = new Mock<ILogger<NewMock>>();
        Services.AddSingleton(logger.Object);
        var cut = RenderAt(_id.ToString(), Fast);

        cut.WaitForAssertion(() => cut.Find("[data-testid=check-again]"), TimeSpan.FromSeconds(10));
        await Task.Delay(150);

        ProgressCalls().Should().Be(NewMock.MaxProgressFailures);
        cut.Find("[data-testid=progress-error]").TextContent.Should().Contain("stopped trying");
        cut.Find("[data-testid=announcer]").TextContent.Should().Contain("stopped trying");
        cut.Markup.Should().NotContain(Sentinel);
        Warnings(logger).Should().Be(1);

        cut.Find("[data-testid=check-again]").Click();

        WaitForCalls(NewMock.MaxProgressFailures + 3);
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=check-again]").Should().BeEmpty());

        cut.WaitForAssertion(() => cut.Find("[data-testid=check-again]"), TimeSpan.FromSeconds(10));
        ProgressCalls().Should().Be(2 * NewMock.MaxProgressFailures);
        Warnings(logger).Should().Be(2);
    }

    private static int Warnings(Mock<ILogger<NewMock>> logger) =>
        logger.Invocations.Count(i => i.Method.Name == nameof(ILogger.Log) && i.Arguments[0] is LogLevel.Warning);

    [Fact]
    public void S411_TooFewForMinimum()
    {
        Possible(3);

        var cut = Render<NewMock>();

        cut.Find("[data-testid=generate]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=no-material]").TextContent.Should().Contain("Only 3 questions are possible");
        cut.Find("[data-testid=library-link]").GetAttribute("href").Should().Be("library");
    }

    [Theory]
    [Trait("Story", "S4.1.1 AC1")]
    [InlineData(50, 20, 10)]
    [InlineData(12, 12, 10)]
    [InlineData(7, 7, 7)]
    public void S411_AC1_CountBounds(int possible, int max, int defaultCount)
    {
        Possible(possible);

        var cut = Render<NewMock>();

        var input = cut.Find("[data-testid=count]");
        input.GetAttribute("type").Should().Be("number");
        input.GetAttribute("min").Should().Be("5");
        input.GetAttribute("max").Should().Be(max.ToString());
        input.GetAttribute("value").Should().Be(defaultCount.ToString());
        cut.Find($"label[for={input.Id}]").TextContent.Should().Be("Number of questions");
        cut.Find("[data-testid=generate]").HasAttribute("disabled").Should().BeFalse();
    }

    [Theory]
    [Trait("Story", "S4.1.1 AC1")]
    [InlineData(4)]
    [InlineData(21)]
    public void S411_OutOfRangeNotStarted(int count)
    {
        Possible(50);
        var cut = Render<NewMock>();

        cut.Find("[data-testid=count]").Change(count);
        Generate(cut);

        cut.Find("[data-testid=start-error]").TextContent.Should().Contain("Choose between 5 and 20 questions");
        _generator.Verify(g => g.StartAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void S312_AC2_RefusalErrorShown()
    {
        Possible(12);
        _generator.Setup(g => g.StartAsync(10, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MockStartResult(null, 6, "Only 6 questions are possible <b>now</b>."));
        var cut = Render<NewMock>();

        Generate(cut);

        var error = cut.Find("[data-testid=start-error]");
        error.GetAttribute("role").Should().Be("alert");
        error.TextContent.Should().Contain("Only 6 questions are possible <b>now</b>.");
        cut.FindAll("b").Should().BeEmpty();
        cut.Find("[data-testid=count]").GetAttribute("max").Should().Be("6");
        cut.FindAll("[data-testid=progress]").Should().BeEmpty();
    }

    [Fact]
    public void S312_RefusalBelowMinimum()
    {
        Possible(12);
        _generator.Setup(g => g.StartAsync(10, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MockStartResult(null, 0, "No questions are possible right now."));
        var cut = Render<NewMock>();

        Generate(cut);

        cut.Find("[data-testid=start-error]").TextContent.Should().Contain("No questions are possible right now.");
        cut.Find("[data-testid=generate]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=library-link]").GetAttribute("href").Should().Be("library");
    }

    [Fact]
    public void ClearedCountNotStarted()
    {
        Possible(12);
        var cut = Render<NewMock>();

        cut.Find("[data-testid=count]").Change("");
        Generate(cut);

        cut.Find("[data-testid=start-error]").TextContent.Should().Contain("Choose between 5 and 12 questions");
        cut.Find("[data-testid=count]").GetAttribute("aria-invalid").Should().Be("true");
        _generator.Verify(g => g.StartAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void StartExceptionIsGeneric()
    {
        Possible(12);
        _generator.Setup(g => g.StartAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel));
        var cut = Render<NewMock>();

        Generate(cut);

        cut.Find("[data-testid=start-error]").TextContent.Should().Contain("Couldn't start generating");
        cut.Markup.Should().NotContain(Sentinel);
    }

    [Fact]
    public void S324_AC1_ProgressText()
    {
        Possible(12);
        _generator.Setup(g => g.StartAsync(10, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MockStartResult(_id, 12, null));
        Progress(Gen(6, 2));
        var cut = Render<NewMock>(p => p.Add(m => m.RefreshInterval, TimeSpan.FromHours(1)));

        Generate(cut);

        cut.Find("[data-testid=progress-text]").TextContent.Should().Be("6 / 10 ready");
        cut.Find("[data-testid=rejected]").TextContent.Should().Be("2 questions skipped or rejected");
        var bar = cut.Find("[data-testid=progress-bar]");
        bar.TagName.Should().BeEquivalentTo("fluent-progress-bar");
        bar.GetAttribute("aria-label").Should().Be("Questions ready");
        bar.GetAttribute("max").Should().Be("10");
        bar.GetAttribute("value").Should().Be("6");
        bar.HasAttribute("validation-state").Should().BeFalse();
        var announcer = cut.Find("[data-testid=announcer]");
        announcer.GetAttribute("aria-live").Should().Be("polite");
        announcer.TextContent.Trim().Should().Be("6 / 10 ready");
        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith($"?mock={_id}");
    }

    [Fact]
    public async Task S324_AC1_PollingStopsWhenReady()
    {
        _generator.SetupSequence(g => g.GetProgressAsync(_id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Gen(2, 0))
            .ReturnsAsync(Gen(6, 1))
            .ReturnsAsync(Done(10, 0));
        var cut = RenderAt(_id.ToString(), Fast);

        cut.WaitForAssertion(() => cut.Find("[data-testid=start-link]").GetAttribute("href").Should().Be($"mocks/{_id}"),
            TimeSpan.FromSeconds(5));
        await Task.Delay(150);

        _generator.Verify(g => g.GetProgressAsync(_id, It.IsAny<CancellationToken>()), Times.Exactly(3));
        cut.Find("[data-testid=progress-text]").TextContent.Should().Be("10 / 10 ready");
        cut.FindAll("[data-testid=passed-text]").Should().BeEmpty();
        cut.Find("[data-testid=announcer]").TextContent.Trim().Should().Be("Your mock is ready.");
        _generator.Verify(g => g.CountPossibleAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void ResumeRecoversFromError()
    {
        _generator.SetupSequence(g => g.GetProgressAsync(_id, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel))
            .ReturnsAsync(Gen(6, 0));

        var cut = RenderAt(_id.ToString(), Fast);

        cut.WaitForAssertion(() => cut.Find("[data-testid=progress-text]").TextContent.Should().Be("6 / 10 ready"),
            TimeSpan.FromSeconds(5));
        cut.FindAll("[data-testid=progress-error]").Should().BeEmpty();
        cut.Markup.Should().NotContain(Sentinel);
    }

    [Fact]
    public async Task ResumedFinishedNoPolling()
    {
        Progress(Done(10, 0));

        RenderAt(_id.ToString(), Fast);
        await Task.Delay(150);

        _generator.Verify(g => g.GetProgressAsync(_id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DisposeStopsPolling()
    {
        Progress(Gen(1, 0));
        RenderAt(_id.ToString(), Fast);
        WaitForCalls(2);

        await DisposeComponentsAsync();
        await Task.Delay(50);
        var calls = ProgressCalls();
        await Task.Delay(150);

        ProgressCalls().Should().Be(calls);
    }

    [Fact]
    public void S324_AC2_FewerPassedStartable()
    {
        Progress(Done(8, 3));

        var cut = RenderAt(_id.ToString());

        cut.Find("[data-testid=passed-text]").TextContent.Should().Be("8 of 10 questions passed checks.");
        cut.Find("[data-testid=start-link]").GetAttribute("href").Should().Be($"mocks/{_id}");
        cut.Find("[data-testid=rejected]").TextContent.Should().Be("3 questions skipped or rejected");
    }

    [Fact]
    public void S324_FailedReasonShown()
    {
        Progress(new MockProgress(_id, MockStatus.Failed, 10, 2, 0, 2, "Claude is unavailable <img src=x>"));
        Possible(12);

        var cut = RenderAt(_id.ToString());

        var failed = cut.Find("[data-testid=failed]");
        failed.HasAttribute("role").Should().BeFalse();
        failed.TextContent.Should().Contain("Claude is unavailable <img src=x>");
        cut.FindAll("img").Should().BeEmpty();
        cut.FindAll("[data-testid=start-link]").Should().BeEmpty();

        cut.Find("[data-testid=try-again]").Click();

        Services.GetRequiredService<NavigationManager>().Uri.Should().NotContain("mock=");
        cut.WaitForAssertion(() => cut.Find("[data-testid=count]").GetAttribute("max").Should().Be("12"));
        cut.FindAll("[data-testid=progress]").Should().BeEmpty();
        cut.Find("[data-testid=section-heading]").TextContent.Should().Be("Set up your mock");
        JSInterop.VerifyFocusAsyncInvoke().Arguments[0].Should().BeOfType<ElementReference>();
    }

    [Fact]
    public void S324_ReadyNonePassed()
    {
        Progress(Done(0, 10));

        var cut = RenderAt(_id.ToString());

        cut.Find("[data-testid=failed]").TextContent.Should().Contain("No questions passed checks");
        cut.FindAll("[data-testid=start-link]").Should().BeEmpty();
        cut.FindAll("[data-testid=try-again]").Should().ContainSingle();
    }

    [Fact]
    public void S324_UnknownMockId()
    {
        _generator.Setup(g => g.GetProgressAsync(_id, It.IsAny<CancellationToken>())).ReturnsAsync((MockProgress?)null);

        var cut = RenderAt(_id.ToString());

        cut.Find("[data-testid=not-found]").TextContent.Should().Contain("couldn't find that mock");
        cut.FindAll("[data-testid=start-over]").Should().ContainSingle();
    }

    [Fact]
    public void S324_MalformedMockId()
    {
        var cut = RenderAt("not-a-guid");

        cut.Find("[data-testid=not-found]").TextContent.Should().Contain("couldn't find that mock");
        _generator.Verify(g => g.GetProgressAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void CountErrorThenRetry()
    {
        _generator.SetupSequence(g => g.CountPossibleAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel))
            .ReturnsAsync(12);

        var cut = Render<NewMock>();

        cut.Find("[data-testid=load-error]").GetAttribute("role").Should().Be("alert");
        cut.Markup.Should().NotContain(Sentinel);
        cut.FindAll("fluent-button").Single(b => b.TextContent.Trim() == "Try again").Click();

        cut.Find("[data-testid=count]").GetAttribute("max").Should().Be("12");
    }

    [Fact]
    [Trait("Story", "S6.3.1 AC1")]
    public void S631_PageHeaderShown()
    {
        Possible(12);

        var cut = Render<NewMock>();

        cut.FindAll("h1").Should().ContainSingle().Which.TextContent.Should().Be("New mock");
        cut.Find("[data-testid=page-header] [data-testid=page-description]").TextContent.Should().NotBeEmpty();
        var heading = cut.Find("[data-testid=section-heading]");
        heading.TagName.Should().BeEquivalentTo("h2");
        // Long unbroken words wrap at 360px: the panel's overflow-wrap is inherited by everything in it.
        heading.ParentElement!.ClassList.Should().Contain("wrap-anywhere").And.Contain("border-solid");
    }

    [Theory]
    [Trait("Story", "S6.3.1 AC3")]
    [InlineData(MockStatus.Ready, 8, "success")]
    [InlineData(MockStatus.Ready, 0, "error")]
    [InlineData(MockStatus.Failed, 2, "error")]
    public void S631_BarShowsOutcome(MockStatus status, int passed, string state)
    {
        Progress(new MockProgress(_id, status, 10, 10, passed, 10 - passed, null));

        var cut = RenderAt(_id.ToString());

        var bar = cut.Find("[data-testid=progress-bar]");
        bar.GetAttribute("validation-state").Should().Be(state);
        bar.GetAttribute("value").Should().Be(passed.ToString());
        cut.Find("[data-testid=progress-text]").TextContent.Should().Be($"{passed} / 10 ready");
    }

    [Fact]
    [Trait("Story", "S6.3.1 AC3")]
    public void S631_BarValueWithinMax()
    {
        Progress(new MockProgress(_id, MockStatus.Generating, 0, 0, 3, 0, null));

        var cut = RenderAt(_id.ToString());

        var bar = cut.Find("[data-testid=progress-bar]");
        bar.GetAttribute("max").Should().Be("1");
        bar.GetAttribute("value").Should().Be("1");
    }

    /// <summary>Opens the page at <c>?mock={mock}</c>, as a refresh or a shared link would.</summary>
    private IRenderedComponent<NewMock> RenderAt(string mock, TimeSpan? interval = null)
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(navigation.GetUriWithQueryParameter("mock", mock));
        return Render<NewMock>(p => p.Add(m => m.RefreshInterval, interval ?? TimeSpan.FromHours(1)));
    }

    private void Possible(int count) =>
        _generator.Setup(g => g.CountPossibleAsync(It.IsAny<CancellationToken>())).ReturnsAsync(count);

    private void Progress(MockProgress progress) =>
        _generator.Setup(g => g.GetProgressAsync(_id, It.IsAny<CancellationToken>())).ReturnsAsync(progress);

    private MockProgress Gen(int passed, int rejected) =>
        new(_id, MockStatus.Generating, 10, passed + rejected, passed, rejected, null);

    private MockProgress Done(int passed, int rejected) =>
        new(_id, MockStatus.Ready, 10, passed + rejected, passed, rejected, null);

    private static void Generate(IRenderedComponent<NewMock> cut) => cut.Find("[data-testid=generate]").Click();

    private int ProgressCalls() => _generator.Invocations.Count(i => i.Method.Name == nameof(IMockGenerator.GetProgressAsync));

    private void WaitForCalls(int calls)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (ProgressCalls() < calls && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(10);
        }

        ProgressCalls().Should().BeGreaterThanOrEqualTo(calls);
    }
}
