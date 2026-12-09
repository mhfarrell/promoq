using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FluentUI.AspNetCore.Components;
using Moq;
using ProMoq.Web.Components.Pages;
using ProMoq.Web.Documents;

namespace ProMoq.UnitTests;

/// <summary>S2.2.3: the source passage page, with IDocumentLibrary mocked.</summary>
public sealed class SourcePageTests : BunitContext
{
    private const string Sentinel = "SENTINEL-do-not-leak-5e8c";

    private readonly Mock<IDocumentLibrary> _library = new();

    public SourcePageTests()
    {
        Services.AddFluentUIComponents();
        Services.AddLogging();
        Services.AddSingleton(_library.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void S223_AC1_TargetAndNeighbours()
    {
        // Deliberately out of order: the page sorts by position.
        Returns(42, new SourcePassageView(42, Guid.NewGuid(), "Gray's Anatomy.pdf", 137,
        [
            new PagePassage(43, 3, "After.", false),
            new PagePassage(41, 1, "Before.", false),
            new PagePassage(42, 2, "The cited text.", true),
        ]));

        var cut = Render<Source>(p => p.Add(s => s.PassageId, "42"));

        cut.Find("h1").TextContent.Should().Be("Gray's Anatomy.pdf");
        cut.Find("[data-testid=page-number]").TextContent.Should().Be("Page 137");
        cut.Find("[data-testid=passages]").Children
            .Select(c => (c.GetAttribute("data-testid"), (c.QuerySelector("mark") ?? c).TextContent))
            .Should().Equal(("neighbour", "Before."), ("target", "The cited text."), ("neighbour", "After."));
        var target = cut.Find("[data-testid=target]");
        target.QuerySelector("mark")!.TextContent.Should().Be("The cited text.");
        target.QuerySelector("h2")!.TextContent.Should().Be("Cited passage");
    }

    [Fact]
    public void S223_AC2_ScriptIsText()
    {
        const string Hostile = "<script>alert('x')</script><img src=x onerror=alert(1)>";
        Returns(7, new SourcePassageView(7, Guid.NewGuid(), "<b>doc</b>.pdf", 1,
            [new PagePassage(6, 0, Hostile, false), new PagePassage(7, 1, Hostile, true)]));

        var cut = Render<Source>(p => p.Add(s => s.PassageId, "7"));

        cut.FindAll("script").Should().BeEmpty();
        cut.FindAll("img").Should().BeEmpty();
        cut.FindAll("b").Should().BeEmpty();
        cut.Find("h1").TextContent.Should().Be("<b>doc</b>.pdf");
        cut.Find("mark").TextContent.Should().Be(Hostile);
        cut.Find("[data-testid=neighbour]").TextContent.Should().Be(Hostile);
        cut.Markup.Should().Contain("&lt;script&gt;");
    }

    [Fact]
    public void S223_AC3_UnknownIdNotFound()
    {
        Returns(99, null);

        var cut = Render<Source>(p => p.Add(s => s.PassageId, "99"));

        cut.Find("[data-testid=not-found]").TextContent.Should().Contain("Source removed or not found");
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("0")]
    [InlineData("99999999999999999999")]
    public void S223_AC3_BadIdNotFound(string raw)
    {
        var cut = Render<Source>(p => p.Add(s => s.PassageId, raw));

        cut.Find("[data-testid=not-found]").TextContent.Should().Contain("Source removed or not found");
        _library.Verify(l => l.GetSourceAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void S223_AC3_ErrorIsFriendly()
    {
        _library.Setup(l => l.GetSourceAsync(5, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel));

        var cut = Render<Source>(p => p.Add(s => s.PassageId, "5"));

        var error = cut.Find("[data-testid=load-error]");
        error.GetAttribute("role").Should().Be("alert");
        error.TextContent.Should().Contain("Couldn't load this source");
        cut.Markup.Should().NotContain(Sentinel).And.NotContain("Something went wrong");
    }

    [Fact]
    public void ErrorThenRetryLoads()
    {
        _library.SetupSequence(l => l.GetSourceAsync(5, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel))
            .ReturnsAsync(new SourcePassageView(5, Guid.NewGuid(), "five.pdf", 3, [new PagePassage(5, 0, "Cited.", true)]));
        var cut = Render<Source>(p => p.Add(s => s.PassageId, "5"));
        cut.Find("[data-testid=load-error]");

        cut.FindAll("fluent-button").Single(b => b.TextContent.Trim() == "Try again").Click();

        cut.FindAll("[data-testid=load-error]").Should().BeEmpty();
        cut.Find("h1").TextContent.Should().Be("five.pdf");
        cut.Find("mark").TextContent.Should().Be("Cited.");
        _library.Verify(l => l.GetSourceAsync(5, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task StaleFailureKeepsNewView()
    {
        var first = new TaskCompletionSource<SourcePassageView?>();
        _library.Setup(l => l.GetSourceAsync(1, It.IsAny<CancellationToken>())).Returns(first.Task);
        Returns(2, new SourcePassageView(2, Guid.NewGuid(), "two.pdf", 2, [new PagePassage(2, 0, "Second.", true)]));
        var cut = Render<Source>(p => p.Add(s => s.PassageId, "1"));
        cut.Render(p => p.Add(s => s.PassageId, "2"));
        cut.Find("h1").TextContent.Should().Be("two.pdf");

        // The superseded load fails with something other than a cancellation, after the newer one has loaded.
        await cut.InvokeAsync(() => first.SetException(new InvalidOperationException(Sentinel)));

        cut.FindAll("[data-testid=load-error]").Should().BeEmpty();
        cut.Find("h1").TextContent.Should().Be("two.pdf");
        cut.Find("mark").TextContent.Should().Be("Second.");
    }

    [Fact]
    public void NewIdReloads()
    {
        Returns(1, new SourcePassageView(1, Guid.NewGuid(), "one.pdf", 1, [new PagePassage(1, 0, "First.", true)]));
        Returns(2, new SourcePassageView(2, Guid.NewGuid(), "two.pdf", 2, [new PagePassage(2, 0, "Second.", true)]));
        var cut = Render<Source>(p => p.Add(s => s.PassageId, "1"));

        cut.Render(p => p.Add(s => s.PassageId, "2"));

        cut.Find("h1").TextContent.Should().Be("two.pdf");
        cut.Find("mark").TextContent.Should().Be("Second.");
    }

    private void Returns(long id, SourcePassageView? view) =>
        _library.Setup(l => l.GetSourceAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(view);
}
