using Microsoft.AspNetCore.Components;

namespace ProMoq.Web.Components.Shared;

/// <summary>
/// Error boundary for page content: shows a friendly message in place of the failed content and logs the
/// exception. Unlike the framework's <c>ErrorBoundary</c>, it never renders exception details.
/// </summary>
public partial class AppErrorBoundary
{
    [Inject]
    private ILogger<AppErrorBoundary> Logger { get; set; } = default!;

    protected override Task OnErrorAsync(Exception exception)
    {
        LogComponentError(Logger, exception);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception in a component; showing the error boundary")]
    private static partial void LogComponentError(ILogger logger, Exception exception);
}
