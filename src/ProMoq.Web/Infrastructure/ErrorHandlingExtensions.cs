namespace ProMoq.Web.Infrastructure;

public static class ErrorHandlingExtensions
{
    public static IServiceCollection AddAppErrorHandling(this IServiceCollection services)
    {
        // S1.1.2 fills this in: ProblemDetails and the exception handler services.
        return services;
    }

    /// <summary>First middleware in the pipeline.</summary>
    public static WebApplication UseAppErrorHandling(this WebApplication app)
    {
        // S1.1.2 fills this in: exception handler, status code pages, no stack traces in responses.
        return app;
    }
}
