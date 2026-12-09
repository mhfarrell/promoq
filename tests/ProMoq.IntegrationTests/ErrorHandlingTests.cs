using System.Net;
using System.Net.Http.Headers;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace ProMoq.IntegrationTests;

/// <summary>S1.1.2 AC3: API errors are ProblemDetails with no stack trace or exception details.</summary>
[Collection(PostgresAppCollection.Name)]
public class ErrorHandlingTests(PostgresAppFactory factory)
{
    private const string ThrowPath = "/api/test/throw";
    private const string Sentinel = "SENTINEL-do-not-leak-7f3a";

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task S1_1_2_AC3_Api_exception_is_safe_problem_details(string environment)
    {
        using var app = WithThrowingEndpoint(environment);
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var response = await client.GetAsync(ThrowPath);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("\"status\":500")
            .And.NotContain(Sentinel)
            .And.NotContain(nameof(InvalidOperationException))
            .And.NotContain("   at ")
            .And.NotContainEquivalentOf("stack");
    }

    [Fact]
    public async Task S1_1_2_AC3_Given_an_API_exception_and_no_Accept_header_then_it_is_still_ProblemDetails()
    {
        using var app = WithThrowingEndpoint("Development");
        using var client = app.CreateClient();

        var response = await client.GetAsync(ThrowPath);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        (await response.Content.ReadAsStringAsync()).Should().NotContain(Sentinel);
    }

    [Fact]
    public async Task S1_1_2_AC3_An_unknown_API_route_returns_a_404_problem_details()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var response = await client.GetAsync("/api/does-not-exist");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        (await response.Content.ReadAsStringAsync()).Should().Contain("\"status\":404");
    }

    [Fact]
    public async Task An_unknown_page_shows_the_Not_Found_page_not_a_raw_404()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));

        var response = await client.GetAsync("/no-such-page");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.Should().Be("text/html");
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        html.Should().Contain("<title>Page not found · ProMoq</title>")
            .And.MatchRegex("<h1[^>]*>Page not found</h1>")
            .And.Contain("<nav aria-label=\"Main\"");
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task An_unhandled_page_exception_shows_the_friendly_Error_page(string environment)
    {
        using var app = WithThrowingEndpoint(environment, path: "/test/throw-page");
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));

        var response = await client.GetAsync("/test/throw-page");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("Something went wrong").And.NotContain(Sentinel).And.NotContain("   at ");
    }

    /// <summary>
    /// The real app plus a throwing endpoint mapped by the test host only (never in the app itself).
    /// It's appended after the app's own pipeline, so the exception passes through the app's error handling.
    /// </summary>
    private WebApplicationFactory<Program> WithThrowingEndpoint(string environment, string path = ThrowPath) =>
        factory.WithWebHostBuilder(builder => builder
            .UseEnvironment(environment)
            .ConfigureServices(services => services.AddTransient<IStartupFilter>(_ => new ThrowingEndpointFilter(path))));

    private sealed class ThrowingEndpointFilter(string path) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Map(path, branch => branch.Run(_ => throw new InvalidOperationException(Sentinel)));
        };
    }
}
