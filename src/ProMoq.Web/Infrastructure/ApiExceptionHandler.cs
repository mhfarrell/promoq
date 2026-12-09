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
        if (!ErrorHandlingExtensions.IsApiPath(path))
        {
            return false;
        }

        LogUnhandled(logger, exception, httpContext.Request.Method, path);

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

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception on API request {Method} {Path}")]
    private static partial void LogUnhandled(ILogger logger, Exception exception, string method, PathString path);
}
