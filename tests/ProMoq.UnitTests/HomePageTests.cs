using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FluentUI.AspNetCore.Components;
using ProMoq.Web.Components.Pages;

namespace ProMoq.UnitTests;

/// <summary>S6.3.1 AC1 and AC2: Home says what ProMoq does and links to the next steps, under the shared header.</summary>
public sealed class HomePageTests : BunitContext
{
    public HomePageTests()
    {
        Services.AddFluentUIComponents();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void S6_3_1_AC2_Home_next_steps()
    {
        var cut = Render<Home>();

        var links = cut.FindAll("[data-testid=next-step-link]");
        links.Select(a => (a.TextContent.Trim(), a.GetAttribute("href")))
            .Should().Equal(("Library", "library"), ("New mock", "mocks/new"), ("Results", "results"));
    }

    [Fact]
    public void S6_3_1_AC2_Home_says_what()
    {
        var cut = Render<Home>();

        cut.Find("[data-testid=intro]").TextContent
            .Should().Contain("PDFs").And.Contain("multiple-choice").And.Contain("checking step").And.Contain("sources");
    }

    [Fact]
    public void S6_3_1_AC1_Home_one_h1()
    {
        var cut = Render<Home>();

        cut.FindAll("h1").Should().ContainSingle()
            .Which.TextContent.Should().Be("ProMoq");
        cut.FindAll("[data-testid=page-header]").Should().ContainSingle();
    }
}
