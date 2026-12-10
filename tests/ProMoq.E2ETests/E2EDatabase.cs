using Npgsql;
using Testcontainers.PostgreSql;

namespace ProMoq.E2ETests;

/// <summary>
/// One pgvector Postgres container for the whole run. Each fixture gets a database of its own on it (the app's startup
/// migration creates it), so no fixture sees another's documents, mocks or attempts.
/// </summary>
[SetUpFixture]
public sealed class E2EDatabase
{
    private static PostgreSqlContainer? _postgres;

    [OneTimeSetUp]
    public async Task StartAsync()
    {
        _postgres = new PostgreSqlBuilder("pgvector/pgvector:pg17").Build();
        await _postgres.StartAsync();
    }

    [OneTimeTearDown]
    public async Task StopAsync()
    {
        if (_postgres is not null)
        {
            await _postgres.DisposeAsync();
        }
    }

    /// <summary>A connection string for a database named <paramref name="database"/> (created on first use).</summary>
    public static string ConnectionString(string database)
    {
        var container = _postgres ?? throw new InvalidOperationException("The Postgres container hasn't started.");
        return new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Database = database }.ConnectionString;
    }
}
