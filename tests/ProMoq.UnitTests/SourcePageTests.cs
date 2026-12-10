using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FluentUI.AspNetCore.Components;
using Moq;
using ProMoq.Web.Components.Pages;
using ProMoq.Web.Components.Shared;
using ProMoq.Web.Documents;

namespace ProMoq.UnitTests;

/// <summary>S2.2.3: the source passage page, with IDocumentLibrary mocked.</summary>
public sealed class SourcePageTests : BunitContext
{
    private const string Sentinel = "SENTINEL-do-not-leak-5e8c";

    private readonly BunitPersistentComponentState _state;
    private readonly Mock<IDocumentLibrary> _library = new();

    public SourcePageTests()
    {
        Services.AddFluentUIComponents();
        Services.AddLogging();
        _state = AddBunitPersistentComponentState();
        Services.AddSingleton(_library.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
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

    [Fact]
    public void BackLinkValid()
    {
        var attempt = Guid.NewGuid();
        Returns(42, OneView(42));
        At($"sources/42?attempt={attempt:D}&q=3");

        var cut = Render<Source>(p => p.Add(s => s.PassageId, "42"));

        var link = cut.Find("[data-testid=page-actions] [data-testid=back-to-question]");
        link.GetAttribute("href").Should().Be($"results/{attempt:D}#question-3");
        link.TextContent.Should().Be("Back to question 3");
    }

    [Fact]
    public void BackLinkShownOnNotFound()
    {
        // The way back still works when the source itself has gone.
        var attempt = Guid.NewGuid();
        Returns(42, null);
        At($"sources/42?attempt={attempt:D}&q=12");

        var cut = Render<Source>(p => p.Add(s => s.PassageId, "42"));

        cut.Find("[data-testid=not-found]");
        cut.Find("[data-testid=back-to-question]").GetAttribute("href").Should().Be($"results/{attempt:D}#question-12");
    }

    [Theory]
    [InlineData(null, "3")]
    [InlineData("GOOD", null)]
    [InlineData("not-a-guid", "3")]
    [InlineData("00000000-0000-0000-0000-000000000000", "3")]
    [InlineData("GOOD", "0")]
    [InlineData("GOOD", "-1")]
    [InlineData("GOOD", "+3")]
    [InlineData("GOOD", " 3")]
    [InlineData("GOOD", "3.0")]
    [InlineData("GOOD", "1001")]
    [InlineData("GOOD", "99999999999")]
    public void BackLinkInvalidOmitted(string? attempt, string? question)
    {
        Returns(42, OneView(42));
        var raw = attempt == "GOOD" ? Guid.NewGuid().ToString("D") : attempt;
        At(Query(raw, question));

        var cut = Render<Source>(p => p.Add(s => s.PassageId, "42"));

        cut.Find("mark");
        cut.FindAll("[data-testid=back-to-question]").Should().BeEmpty();
        cut.FindAll("[data-testid=page-actions]").Should().BeEmpty();
    }

    [Theory]
    [InlineData("javascript:alert(1)", "3")]
    [InlineData("//evil.example", "3")]
    [InlineData("https://evil.example/", "3")]
    [InlineData("GOOD#x", "3")]
    [InlineData("{GOOD}", "3")]
    [InlineData("GOOD", "3#evil")]
    [InlineData("GOOD", "3\"><script>")]
    [InlineData("GOOD", "javascript:1")]
    public void BackLinkMaliciousOmitted(string attempt, string question)
    {
        Returns(42, OneView(42));
        var guid = Guid.NewGuid().ToString("D");
        At(Query(attempt.Replace("GOOD", guid, StringComparison.Ordinal), question));

        var cut = Render<Source>(p => p.Add(s => s.PassageId, "42"));

        cut.Find("mark");
        cut.FindAll("[data-testid=back-to-question]").Should().BeEmpty();
        cut.FindAll("script").Should().BeEmpty();
        cut.Markup.Should().NotContain("evil").And.NotContain("javascript");
    }

    [Fact]
    public void RetryFocusesTitle()
    {
        var pending = new TaskCompletionSource<SourcePassageView?>();
        _library.SetupSequence(l => l.GetSourceAsync(5, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel))
            .Returns(pending.Task);
        var cut = Render<Source>(p => p.Add(s => s.PassageId, "5"));
        cut.Find("[data-testid=load-error]");

        cut.Find("[data-testid=retry]").Click();

        // Focus moves to the title while the retry loads: the button it came from has gone.
        cut.Find("[data-testid=loading]");
        JSInterop.VerifyFocusAsyncInvoke().Arguments[0].Should().BeOfType<ElementReference>()
            .Which.Id.Should().Be(cut.Find("[data-testid=page-title]").GetAttribute("blazor:elementReference"));
    }

    [Fact]
    public void SameIdKeepsView()
    {
        var pending = new TaskCompletionSource<SourcePassageView?>();
        _library.SetupSequence(l => l.GetSourceAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OneView(1))
            .Returns(pending.Task);
        var cut = Render<Source>(p => p.Add(s => s.PassageId, "1"));

        // A re-render with the same passage (a parent re-rendering, say) must not blank the page to reload it.
        cut.Render(p => p.Add(s => s.PassageId, "1"));

        cut.FindAll("[data-testid=loading]").Should().BeEmpty();
        cut.Find("mark").TextContent.Should().Be("Cited 1.");
    }

    [Fact]
    public void PrerenderSourceReused()
    {
        // Prerender double load: a second load would throw and show the error state.
        _library.Setup(l => l.GetSourceAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel));
        _state.Persist(Source.StateKey, new Source.SavedSource(7, OneView(7)));

        var cut = Render<Source>(p => p.Add(s => s.PassageId, "7"));

        cut.Find("mark").TextContent.Should().Be("Cited 7.");
        cut.FindAll("[data-testid=load-error]").Should().BeEmpty();
    }

    [Fact]
    public void PrerenderNotFoundReused()
    {
        _library.Setup(l => l.GetSourceAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel));
        _state.Persist(Source.StateKey, new Source.SavedSource(7, null));

        var cut = Render<Source>(p => p.Add(s => s.PassageId, "7"));

        cut.Find("[data-testid=not-found]");
    }

    [Fact]
    public void OtherPassageNotReused()
    {
        _state.Persist(Source.StateKey, new Source.SavedSource(7, OneView(7)));
        Returns(8, OneView(8));

        var cut = Render<Source>(p => p.Add(s => s.PassageId, "8"));

        cut.Find("mark").TextContent.Should().Be("Cited 8.");
    }

    [Fact]
    public void LoadedSourceIsSaved()
    {
        var view = OneView(9);
        Returns(9, view);
        Render<Source>(p => p.Add(s => s.PassageId, "9"));

        _state.TriggerOnPersisting();

        // Round-trips through JSON, so the restored view matches what was loaded.
        _state.TryTake<Source.SavedSource>(Source.StateKey, out var saved).Should().BeTrue();
        saved.Should().BeEquivalentTo(new Source.SavedSource(9, view));
    }

    [Fact]
    public void FailedSourceNotSaved()
    {
        _library.Setup(l => l.GetSourceAsync(9, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException(Sentinel));
        Render<Source>(p => p.Add(s => s.PassageId, "9")).Find("[data-testid=load-error]");

        _state.TriggerOnPersisting();

        _state.TryTake<Source.SavedSource>(Source.StateKey, out _).Should().BeFalse();
    }

    [Fact]
    public void LargeSourceNotSaved()
    {
        Returns(9, new SourcePassageView(9, Guid.NewGuid(), "doc.pdf", 1,
            [new PagePassage(9, 0, new string('x', PrerenderHandoff.MaxBytes + 1), true)]));
        Render<Source>(p => p.Add(s => s.PassageId, "9")).Find("mark");

        _state.TriggerOnPersisting();

        _state.TryTake<Source.SavedSource>(Source.StateKey, out _).Should().BeFalse();
    }

    private void At(string relative)
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(navigation.BaseUri + relative);
    }

    private static string Query(string? attempt, string? question)
    {
        var parts = new List<string>();
        if (attempt is not null)
        {
            parts.Add("attempt=" + Uri.EscapeDataString(attempt));
        }

        if (question is not null)
        {
            parts.Add("q=" + Uri.EscapeDataString(question));
        }

        return "sources/42?" + string.Join('&', parts);
    }

    private static SourcePassageView OneView(long id) =>
        new(id, Guid.NewGuid(), "doc.pdf", 1, [new PagePassage(id, 0, $"Cited {id}.", true)]);

    private void Returns(long id, SourcePassageView? view) =>
        _library.Setup(l => l.GetSourceAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(view);
}
