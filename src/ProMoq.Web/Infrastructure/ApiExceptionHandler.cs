using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace ProMoq.Web.Infrastructure;

/// <summary>
/// Turns an unhandled exception on an API request into a 500 ProblemDetails with a fixed message:
/// no exception message, type or stack trace in the response. The details go to the log.
/// Page requests are declined so the exception handler middleware shows the Error page instead.
/// </summary>
internal sealed partial class ApiExceptionHandler(IProblemDetailsService problemDetails, ILogger<ApiExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // The middleware may already have rewritten Request.Path for re-execution; the feature keeps the original.
        var path = new PathString(httpContext.Features.Get<IExceptionHandlerPathFeature>()?.Path ?? httpContext.Request.Path);
        var reference = ErrorReference(httpContext);
        if (!ErrorHandlingExtensions.IsApiPath(path))
        {
            // The middleware also logs the exception; this entry carries it with the reference the Error page shows,
            // so one log line has both.
            LogPageError(logger, exception, httpContext.Request.Method, path, reference);
            return false;
        }

        LogUnhandled(logger, exception, httpContext.Request.Method, path, reference);

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "Something went wrong.",
                Detail = "The request couldn't be completed. Please try again.",
            },
            // Exception left out on purpose: the response must not carry its details.
        });
    }

    /// <summary>
    /// The reference a user can quote: the same value the ProblemDetails <c>traceId</c> and the Error page show,
    /// so it can be found in the log.
    /// </summary>
    private static string ErrorReference(HttpContext httpContext) => Activity.Current?.Id ?? httpContext.TraceIdentifier;

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception on API request {Method} {Path} (reference {TraceId})")]
    private static partial void LogUnhandled(ILogger logger, Exception exception, string method, PathString path, string traceId);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Unhandled exception on page request {Method} {Path}; showing the Error page (reference {TraceId})")]
    private static partial void LogPageError(ILogger logger, Exception exception, string method, PathString path, string traceId);
}
