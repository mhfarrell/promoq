using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace ProMoq.IntegrationTests;

/// <summary>The real app on a throwaway pgvector Postgres container, with both AI providers on Fake.</summary>
public sealed class PostgresAppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("pgvector/pgvector:pg17").Build();

    public string ConnectionString => _postgres.GetConnectionString();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", ConnectionString);
        builder.UseSetting("Llm:Provider", "Fake");
        builder.UseSetting("Embedding:Provider", "Fake");
    }

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _ = Server; // Start the app now, which applies migrations.
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresAppCollection : ICollectionFixture<PostgresAppFactory>
{
    public const string Name = "Postgres app";
}
