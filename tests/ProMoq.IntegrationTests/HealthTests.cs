using System.Net;
using FluentAssertions;

namespace ProMoq.IntegrationTests;

[Collection(PostgresAppCollection.Name)]
public class HealthTests(PostgresAppFactory factory)
{
    [Fact]
    public async Task S1_1_1_AC1_When_the_app_starts_then_health_live_returns_200()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/live");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task S1_1_1_AC1_When_the_app_starts_then_the_home_page_answers()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("ProMoq");
    }

    [Fact]
    public async Task Ready_returns_200_when_the_database_answers()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
