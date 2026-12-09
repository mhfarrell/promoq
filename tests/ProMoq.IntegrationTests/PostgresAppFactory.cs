using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace ProMoq.IntegrationTests;

/// <summary>
/// The real app on a throwaway pgvector Postgres container, with both AI providers on Fake. Uploads go to a temp
/// directory of its own, and processing runs in batches of <see cref="PagesPerBatch"/> pages so small test PDFs
/// still span several batches.
/// </summary>
public sealed class PostgresAppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const int PagesPerBatch = 2;

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("pgvector/pgvector:pg17").Build();

    public string ConnectionString => _postgres.GetConnectionString();

    public string UploadDirectory { get; } = Directory.CreateTempSubdirectory("promoq-it-uploads-").FullName;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", ConnectionString);
        builder.UseSetting("Llm:Provider", "Fake");
        builder.UseSetting("Embedding:Provider", "Fake");
        builder.UseSetting("Documents:UploadDirectory", UploadDirectory);
        builder.UseSetting("Documents:PagesPerBatch", PagesPerBatch.ToString(System.Globalization.CultureInfo.InvariantCulture));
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
        try
        {
            Directory.Delete(UploadDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: it's under the system temp directory.
        }
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresAppCollection : ICollectionFixture<PostgresAppFactory>
{
    public const string Name = "Postgres app";
}
