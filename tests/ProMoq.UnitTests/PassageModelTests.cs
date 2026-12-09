using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using ProMoq.Web.Data;

namespace ProMoq.UnitTests;

public class PassageModelTests
{
    [Fact]
    public void Embedding_column_type_comes_from_the_dimensions_constant()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=unused", npgsql => npgsql.UseVector())
            .Options;
        using var db = new AppDbContext(options);

        var model = db.GetService<IDesignTimeModel>().Model;
        var column = model.FindEntityType(typeof(Passage))!.FindProperty(nameof(Passage.Embedding))!;

        column.GetColumnType().Should().Be($"vector({PassageModel.EmbeddingDimensions})");
    }
}
