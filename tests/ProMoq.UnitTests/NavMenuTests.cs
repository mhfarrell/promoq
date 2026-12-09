using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using ProMoq.Web.Components.Layout;

namespace ProMoq.UnitTests;

/// <summary>S6.3.1: the main nav is a labelled landmark of plain links, and marks the current page.</summary>
public sealed class NavMenuTests : BunitContext
{
    [Fact]
    public void S6_3_1_Nav_links()
    {
        var cut = Render<NavMenu>();

        cut.Find("nav").GetAttribute("aria-label").Should().Be("Main");
        cut.FindAll("nav a").Select(a => (a.TextContent, a.GetAttribute("href")))
            .Should().Equal(("Library", "library"), ("New mock", "mocks/new"), ("Results", "results"));
    }

    [Fact]
    public void S6_3_1_Nav_marks_active()
    {
        var cut = Render<NavMenu>();

        Services.GetRequiredService<NavigationManager>().NavigateTo("results");

        cut.WaitForAssertion(() =>
        {
            var active = cut.FindAll("nav a.active").Should().ContainSingle().Which;
            active.TextContent.Should().Be("Results");
            active.GetAttribute("aria-current").Should().Be("page");
        });
    }
}
