using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ProMoq.IntegrationTests;

/// <summary>The reference shown to the user (ProblemDetails traceId, Error page) is in the log, so it can be looked up.</summary>
[Collection(PostgresAppCollection.Name)]
public partial class ErrorReferenceLoggingTests(PostgresAppFactory factory)
{
    private const string ApiThrowPath = "/api/test/throw";
    private const string PageThrowPath = "/test/throw-page";
    private const string ThrownMessage = "test failure";

    // ApiExceptionHandler is internal to the app; its log category is its full type name.
    private const string HandlerCategory = "ProMoq.Web.Infrastructure.ApiExceptionHandler";

    [Fact]
    public async Task Api_error_traceId_is_in_the_log()
    {
        var logs = new CapturingLoggerProvider();
        using var app = WithThrowingEndpoint(ApiThrowPath, logs);
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var response = await client.GetAsync(ApiThrowPath);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var reference = body.GetProperty("traceId").GetString();
        reference.Should().NotBeNullOrWhiteSpace();
        logs.Entries.Should().Contain(e => e.StartsWith(HandlerCategory, StringComparison.Ordinal) && e.Contains(reference!));
    }

    [Fact]
    public async Task Error_page_reference_is_in_the_log()
    {
        var logs = new CapturingLoggerProvider();
        using var app = WithThrowingEndpoint(PageThrowPath, logs);
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));

        var response = await client.GetAsync(PageThrowPath);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var match = ReferencePattern().Match(await response.Content.ReadAsStringAsync());
        match.Success.Should().BeTrue("the Error page shows a reference");
        var reference = WebUtility.HtmlDecode(match.Groups[1].Value);
        reference.Should().NotBeNullOrWhiteSpace();
        logs.Entries.Should().Contain(
            e => e.StartsWith(HandlerCategory, StringComparison.Ordinal) && e.Contains(reference)
                && e.Contains(nameof(InvalidOperationException)) && e.Contains(ThrownMessage),
            "the entry with the reference must also carry the exception, so one log line has both");
    }

    [GeneratedRegex("quote this reference: <code[^>]*>([^<]+)</code>")]
    private static partial Regex ReferencePattern();

    /// <summary>
    /// The same test-only throwing endpoint as <see cref="ErrorHandlingTests"/> (mapped by the test host only,
    /// after the app's pipeline), plus a capturing logger.
    /// </summary>
    private WebApplicationFactory<Program> WithThrowingEndpoint(string path, CapturingLoggerProvider logs) =>
        factory.WithWebHostBuilder(builder => builder
            .UseEnvironment("Production")
            .ConfigureServices(services => services
                .AddSingleton<ILoggerProvider>(logs)
                .AddTransient<IStartupFilter>(_ => new ThrowingEndpointFilter(path))));

    private sealed class ThrowingEndpointFilter(string path) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Map(path, branch => branch.Run(_ => throw new InvalidOperationException(ThrownMessage)));
        };
    }
}
