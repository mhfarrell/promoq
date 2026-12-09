using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using ProMoq.Web.Components.Layout;
using ProMoq.Web.Components.Shared;

namespace ProMoq.UnitTests;

/// <summary>S1.1.2 AC2: a component exception shows a friendly message in place and goes to the log only.</summary>
public sealed class AppErrorBoundaryTests : BunitContext
{
    private const string Sentinel = "SENTINEL-do-not-leak-4c1e";
    private readonly CapturingLoggerProvider _logs = new();

    public AppErrorBoundaryTests()
    {
        Services.AddFluentUIComponents();
        Services.AddLogging(logging => logging.AddProvider(_logs));
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void S1_1_2_AC2_Given_a_child_throws_then_a_friendly_message_is_shown_in_place_without_exception_details()
    {
        var cut = Render<AppErrorBoundary>(p => p.AddChildContent<Thrower>());

        var markup = cut.Markup;
        markup.Should().Contain("Something went wrong")
            .And.Contain("be shown. Try again, or pick another page")
            .And.Contain("Try again</fluent-button>")
            .And.Contain("role=\"alert\"")
            .And.NotContain(Sentinel)
            .And.NotContain(nameof(InvalidOperationException))
            .And.NotContain("   at ");
    }

    [Fact]
    public void S1_1_2_AC2_Given_a_child_throws_then_the_exception_is_logged_as_an_error()
    {
        Render<AppErrorBoundary>(p => p.AddChildContent<Thrower>());

        _logs.Entries.Should().ContainSingle(e => e.Category == typeof(AppErrorBoundary).FullName)
            .Which.Should().Match<LogEntry>(e => e.Level == LogLevel.Error
                && e.Exception is InvalidOperationException && e.Exception.Message == Sentinel);
    }

    [Fact]
    public void S1_1_2_AC2_The_layout_wraps_every_page_in_the_boundary_and_keeps_the_navigation()
    {
        var cut = Render<MainLayout>(p => p.Add(l => l.Body, builder =>
        {
            builder.OpenComponent<Thrower>(0);
            builder.CloseComponent();
        }));

        cut.Markup.Should().Contain("Something went wrong")
            .And.Contain("<nav aria-label=\"Main\"")
            .And.NotContain(Sentinel);
    }

    [Fact]
    public void Given_no_error_then_the_child_content_renders()
    {
        var cut = Render<AppErrorBoundary>(p => p.AddChildContent("<p>All good</p>"));

        cut.Markup.Should().Contain("All good").And.NotContain("Something went wrong");
        _logs.Entries.Should().NotContain(e => e.Category == typeof(AppErrorBoundary).FullName);
    }

    [Fact]
    public void S1_1_2_AC2_Clicking_Try_again_shows_the_child_content_again()
    {
        var shouldThrow = true;
        var cut = Render<AppErrorBoundary>(p => p.AddChildContent<Thrower>(c => c.Add(t => t.ShouldThrow, () => shouldThrow)));
        cut.Markup.Should().Contain("Something went wrong");

        shouldThrow = false;
        cut.FindAll("fluent-button").Should().ContainSingle(b => b.TextContent.Trim() == "Try again").Subject.Click();

        cut.Markup.Should().Contain("Recovered").And.NotContain("Something went wrong");
    }

    private sealed class Thrower : ComponentBase
    {
        [Parameter] public Func<bool> ShouldThrow { get; set; } = () => true;

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (ShouldThrow())
            {
                throw new InvalidOperationException(Sentinel);
            }

            builder.AddContent(0, "Recovered");
        }
    }

    private sealed record LogEntry(string Category, LogLevel Level, Exception? Exception);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly List<LogEntry> _entries = [];

        public IReadOnlyList<LogEntry> Entries
        {
            get { lock (_entries) { return [.. _entries]; } }
        }

        public ILogger CreateLogger(string categoryName) => new Logger(categoryName, this);

        public void Dispose() { }

        private sealed class Logger(string category, CapturingLoggerProvider owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (owner._entries) { owner._entries.Add(new LogEntry(category, logLevel, exception)); }
            }
        }
    }
}
