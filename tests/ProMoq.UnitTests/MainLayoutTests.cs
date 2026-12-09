using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FluentUI.AspNetCore.Components;
using ProMoq.Web.Components.Layout;

namespace ProMoq.UnitTests;

/// <summary>S1.1.2 AC2: the layout's error boundary clears when the page (Body) changes.</summary>
public sealed class MainLayoutTests : BunitContext
{
    private const string Sentinel = "SENTINEL-do-not-leak-9b2d";

    public MainLayoutTests()
    {
        Services.AddFluentUIComponents();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void S1_1_2_AC2_Given_a_page_failed_when_I_navigate_to_another_page_then_it_renders()
    {
        var cut = Render<MainLayout>(p => p.Add(l => l.Body, Page<Thrower>()));
        cut.Markup.Should().Contain("Something went wrong");

        cut.Render(p => p.Add(l => l.Body, Page<HealthyPage>()));

        cut.Markup.Should().Contain("Healthy page").And.NotContain("Something went wrong").And.NotContain(Sentinel);
    }

    private static RenderFragment Page<TPage>() where TPage : IComponent => builder =>
    {
        builder.OpenComponent<TPage>(0);
        builder.CloseComponent();
    };

    private sealed class Thrower : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) => throw new InvalidOperationException(Sentinel);
    }

    private sealed class HealthyPage : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, "Healthy page");
    }
}
