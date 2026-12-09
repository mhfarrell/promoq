namespace ProMoq.Web.Infrastructure;

public static class ErrorHandlingExtensions
{
    /// <summary>Requests under this prefix are API calls and get ProblemDetails errors; everything else is a page.</summary>
    public const string ApiPrefix = "/api";

    public static IServiceCollection AddAppErrorHandling(this IServiceCollection services)
    {
        services.AddProblemDetails();
        services.AddExceptionHandler<ApiExceptionHandler>();
        return services;
    }

    /// <summary>First middleware in the pipeline. Same behaviour in every environment, so Development never leaks a stack trace either.</summary>
    public static WebApplication UseAppErrorHandling(this WebApplication app)
    {
        // API requests: ApiExceptionHandler writes ProblemDetails. Page requests: it declines, and the
        // middleware re-executes /Error. Both stay on the main pipeline: re-execution needs the app's routes.
        app.UseExceptionHandler("/Error", createScopeForErrors: true);

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        // Empty error responses: the Not Found page for pages (outer, on the main pipeline for the same reason);
        // the inner API branch writes ProblemDetails first, and the outer one leaves a response that has a body.
        app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
        app.UseWhen(IsApiRequest, api => api.UseStatusCodePages());

        return app;
    }

    internal static bool IsApiRequest(HttpContext context) => IsApiPath(context.Request.Path);

    internal static bool IsApiPath(PathString path) =>
        path.StartsWithSegments(ApiPrefix, StringComparison.OrdinalIgnoreCase);
}
