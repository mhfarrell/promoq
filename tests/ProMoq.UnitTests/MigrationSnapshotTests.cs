using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using ProMoq.Web.Data;

namespace ProMoq.UnitTests;

public class MigrationSnapshotTests
{
    [Fact]
    public void S1_2_1_AC4_The_migration_snapshot_embedding_column_matches_the_model_dimensions()
    {
        // The startup check compares Embedding:Dimensions with PassageModel; this ties PassageModel to the migrations.
        var snapshotType = typeof(AppDbContext).Assembly.GetTypes()
            .Single(t => typeof(ModelSnapshot).IsAssignableFrom(t) && !t.IsAbstract);
        var snapshot = (ModelSnapshot)Activator.CreateInstance(snapshotType, nonPublic: true)!;

        var column = snapshot.Model.FindEntityType(typeof(Passage).FullName!)!.FindProperty(nameof(Passage.Embedding))!;

        column.GetColumnType().Should().Be($"vector({PassageModel.EmbeddingDimensions})");
    }
}
