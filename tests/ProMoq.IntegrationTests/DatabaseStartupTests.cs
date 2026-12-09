using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pgvector;
using ProMoq.Web.Data;

namespace ProMoq.IntegrationTests;

[Collection(PostgresAppCollection.Name)]
public class DatabaseStartupTests(PostgresAppFactory factory)
{
    [Fact]
    public async Task S1_1_1_AC2_Given_a_healthy_database_when_the_app_starts_then_migrations_apply()
    {
        await using var db = CreateDbContext();

        (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
        (await db.Database.GetAppliedMigrationsAsync()).Should().NotBeEmpty();
    }

    [Fact]
    public async Task S1_1_1_AC2_Given_a_healthy_database_when_the_app_starts_then_the_vector_extension_is_enabled()
    {
        await using var db = CreateDbContext();

        var extensions = await db.Database
            .SqlQuery<string>($"SELECT extname AS \"Value\" FROM pg_extension")
            .ToListAsync();

        extensions.Should().Contain("vector");
    }

    [Fact]
    public async Task S1_1_1_AC2_Given_a_healthy_database_when_the_app_starts_then_the_schema_exists()
    {
        await using var db = CreateDbContext();

        var tables = await db.Database
            .SqlQuery<string>($"SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public'")
            .ToListAsync();

        tables.Should().Contain(["Documents", "Passages"]);
    }

    [Fact]
    public async Task S1_1_1_AC2_Then_the_embedding_column_has_the_model_dimensions()
    {
        await using var db = CreateDbContext();

        var columnType = await db.Database
            .SqlQuery<string>($"""
                SELECT format_type(a.atttypid, a.atttypmod) AS "Value"
                FROM pg_attribute a
                WHERE a.attrelid = '"Passages"'::regclass AND a.attname = 'Embedding'
                """)
            .SingleAsync();

        columnType.Should().Be($"vector({PassageModel.EmbeddingDimensions})");
    }

    [Fact]
    public async Task A_passage_embedding_round_trips_through_pgvector()
    {
        var embedding = Enumerable.Range(0, PassageModel.EmbeddingDimensions).Select(i => i / 1000f).ToArray();
        var document = new Document { Id = Guid.NewGuid(), Name = "round-trip.pdf", Status = DocumentStatus.Ready, CreatedAt = DateTimeOffset.UtcNow };
        document.Passages.Add(new Passage { PageNumber = 1, Position = 0, Text = "The femur is the longest bone.", Embedding = new Vector(embedding) });

        await using (var db = CreateDbContext())
        {
            db.Documents.Add(document);
            await db.SaveChangesAsync();
        }

        await using (var db = CreateDbContext())
        {
            var passage = await db.Passages.SingleAsync(p => p.DocumentId == document.Id);
            passage.Embedding.Should().NotBeNull();
            passage.Embedding!.ToArray().Should().Equal(embedding);
        }
    }

    private AppDbContext CreateDbContext() =>
        factory.Services.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();
}
