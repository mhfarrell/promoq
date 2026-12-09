using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using ProMoq.Web.Documents;
using Testcontainers.PostgreSql;

namespace ProMoq.IntegrationTests;

/// <summary>
/// Liveness must not depend on the database. Uses its own container (not the shared one) and stops it
/// after the app has started and migrated. Startup deletes leftover temp uploads, so the host gets an upload folder of
/// its own rather than the default one a locally running app may be using.
/// </summary>
public sealed class HealthWhenDatabaseDownTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("pgvector/pgvector:pg17")
        .WithPassword(Guid.NewGuid().ToString("N")) // Unique, so a reused port can't reach another test database.
        .Build();
    private readonly string _uploadDirectory = Directory.CreateTempSubdirectory("promoq-it-health-").FullName;
    private WebApplicationFactory<Program>? _app;

    private string LeftoverUpload => Path.Combine(_uploadDirectory, "leftover" + DocumentOptions.TempFileExtension);

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        var connectionString = _postgres.GetConnectionString() + ";Timeout=3;Command Timeout=3";
        await File.WriteAllBytesAsync(LeftoverUpload, [1]);
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Default", connectionString)
            .UseSetting("Llm:Provider", "Fake")
            .UseSetting("Embedding:Provider", "Fake")
            .UseSetting("Documents:UploadDirectory", _uploadDirectory));
        _ = _app.Server; // Starts the app, which migrates the database.
        await _postgres.StopAsync();
    }

    public async Task DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }

        await _postgres.DisposeAsync();
        Directory.Delete(_uploadDirectory, recursive: true);
    }

    [Fact]
    public async Task S1_1_1_AC1_Given_the_database_is_down_then_ready_is_503_and_live_is_200()
    {
        using var client = _app!.CreateClient();

        var ready = await client.GetAsync("/health/ready");
        var live = await client.GetAsync("/health/live");

        ready.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, "the database is down");
        live.StatusCode.Should().Be(HttpStatusCode.OK, "liveness doesn't depend on the database");
    }

    [Fact]
    public void Startup_clears_leftover_uploads_in_its_own_folder_only()
    {
        // Gone from the test's folder, so startup cleaned there and not in the default folder.
        File.Exists(LeftoverUpload).Should().BeFalse();
    }
}
