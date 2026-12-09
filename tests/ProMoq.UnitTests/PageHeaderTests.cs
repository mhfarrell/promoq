using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using ProMoq.Web.Components.Shared;

namespace ProMoq.UnitTests;

/// <summary>S6.3.1 AC1: the shared page header renders a plain-text h1, an optional description and optional actions.</summary>
public sealed class PageHeaderTests : BunitContext
{
    [Fact]
    public void S6_3_1_AC1_Title_only()
    {
        var cut = Render<PageHeader>(p => p.Add(h => h.Title, "Library"));

        cut.Find("h1[data-testid=page-title]").TextContent.Should().Be("Library");
        cut.FindAll("[data-testid=page-description]").Should().BeEmpty();
        cut.FindAll("[data-testid=page-actions]").Should().BeEmpty();
    }

    [Fact]
    public void S6_3_1_AC1_Full_header()
    {
        var cut = Render<PageHeader>(p => p
            .Add(h => h.Title, "Results")
            .Add(h => h.Description, "Your past attempts.")
            .Add(h => h.Actions, (RenderFragment)(b => b.AddMarkupContent(0, "<a href=\"mocks/new\">New mock</a>"))));

        cut.Find("[data-testid=page-description]").TextContent.Should().Be("Your past attempts.");
        cut.Find("[data-testid=page-actions] a").GetAttribute("href").Should().Be("mocks/new");
    }

    [Fact]
    public void S6_3_1_AC1_Title_is_text()
    {
        const string hostile = "<img src=x onerror=alert(1)>";

        var cut = Render<PageHeader>(p => p.Add(h => h.Title, hostile).Add(h => h.Description, hostile));

        cut.FindAll("img").Should().BeEmpty();
        cut.Find("h1").TextContent.Should().Be(hostile);
        cut.Find("[data-testid=page-description]").TextContent.Should().Be(hostile);
    }
}
