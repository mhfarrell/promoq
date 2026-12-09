using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pgvector;
using ProMoq.Tests.Shared;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;
using ProMoq.Web.Documents;

namespace ProMoq.IntegrationTests;

/// <summary>S2.2.3 (data side), the newest-first list, and which passages retrieval may use.</summary>
[Collection(PostgresAppCollection.Name)]
public class DocumentSourceTests(PostgresAppFactory factory)
{
    private IServiceProvider Services => factory.Services;

    [Fact]
    [Trait("Story", "S2.2.3 AC1")]
    public async Task A_passage_comes_with_its_page_neighbours_in_position_order()
    {
        // Page 2 holds three paragraphs too long to share a passage.
        var pdf = TestPdfs.WithParagraphs(
            [TestPdfs.Prose(501, 2)],
            [TestPdfs.Prose(502, 9), TestPdfs.Prose(503, 9), TestPdfs.Prose(504, 9)]);
        var id = await Services.UploadAcceptedAsync("Gray's <Anatomy> & Co.pdf", pdf);
        await Services.WaitUntilDoneAsync(id);
        var pageTwo = (await Services.PassagesAsync(id)).Where(p => p.PageNumber == 2).ToList();
        pageTwo.Should().HaveCount(3);

        var view = await GetSourceAsync(pageTwo[1].Id);

        view.Should().NotBeNull();
        view!.PassageId.Should().Be(pageTwo[1].Id);
        view.DocumentId.Should().Be(id);
        view.DocumentName.Should().Be("Gray's <Anatomy> & Co.pdf");
        view.PageNumber.Should().Be(2);
        view.PagePassages.Should().Equal(
            pageTwo.Select(p => new PagePassage(p.Id, p.Position, p.Text, p.Id == pageTwo[1].Id)));
        view.PagePassages.Should().ContainSingle(p => p.IsTarget);
    }

    [Theory]
    [Trait("Story", "S2.2.3 AC3")]
    [InlineData(long.MaxValue)]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task An_unknown_passage_gives_null_not_an_error(long passageId)
    {
        (await GetSourceAsync(passageId)).Should().BeNull();
    }

    [Fact]
    [Trait("Story", "S2.2.2 AC3")]
    public async Task Only_passages_of_ready_documents_are_retrievable()
    {
        var ready = await Seed(DocumentStatus.Ready);
        var processing = await Seed(DocumentStatus.Processing);
        var failed = await Seed(DocumentStatus.Failed);
        Guid[] seeded = [ready, processing, failed];

        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var documents = await db.RetrievablePassages(AiProviderNames.Fake)
            .Where(p => seeded.Contains(p.DocumentId))
            .Select(p => p.DocumentId).Distinct().ToListAsync();

        documents.Should().Equal(ready);
    }

    private async Task<SourcePassageView?> GetSourceAsync(long passageId)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDocumentLibrary>().GetSourceAsync(passageId, CancellationToken.None);
    }

    /// <summary>A document in the given state with one embedded passage (a later host startup fails a Processing one).</summary>
    private async Task<Guid> Seed(DocumentStatus status)
    {
        var document = new Document { Id = Guid.NewGuid(), Name = $"{status}.pdf", Status = status, CreatedAt = DateTimeOffset.UtcNow };
        document.Passages.Add(new Passage
        {
            PageNumber = 1,
            Position = 0,
            Text = "Seeded passage.",
            Embedding = new Vector(new float[PassageModel.EmbeddingDimensions]),
            EmbeddingModel = AiProviderNames.Fake,
        });

        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Documents.Add(document);
        await db.SaveChangesAsync();
        return document.Id;
    }
}
