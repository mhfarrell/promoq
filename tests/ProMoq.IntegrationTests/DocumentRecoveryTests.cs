using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pgvector;
using ProMoq.Web.Data;
using ProMoq.Web.Documents;

namespace ProMoq.IntegrationTests;

/// <summary>The queue lives in memory, so a restart must not leave documents stuck or files behind.</summary>
[Collection(PostgresAppCollection.Name)]
public class DocumentRecoveryTests(PostgresAppFactory factory)
{
    [Fact]
    [Trait("Story", "S2.1.2 AC3 AC5")]
    public async Task Startup_fails_interrupted_documents_and_removes_their_passages_and_files()
    {
        var processing = await Seed(DocumentStatus.Processing, withPassage: true);
        var pending = await Seed(DocumentStatus.Pending, withPassage: false);
        var ready = await Seed(DocumentStatus.Ready, withPassage: true);
        var leftover = Path.Combine(factory.UploadDirectory, Guid.NewGuid().ToString("N") + DocumentOptions.TempFileExtension);
        await File.WriteAllTextAsync(leftover, "%PDF-1.7 left over from a crash");

        using (var restarted = factory.WithHost())
        {
            _ = restarted.Server; // Startup runs the recovery before serving.
        }

        foreach (var id in new[] { processing, pending })
        {
            var summary = await factory.Services.SummaryAsync(id);
            summary.Status.Should().Be(DocumentStatus.Failed);
            summary.FailureReason.Should().Be(DocumentMessages.Interrupted);
            (await factory.Services.PassagesAsync(id)).Should().BeEmpty();
        }

        (await factory.Services.SummaryAsync(ready)).Status.Should().Be(DocumentStatus.Ready);
        (await factory.Services.PassagesAsync(ready)).Should().ContainSingle();
        File.Exists(leftover).Should().BeFalse();
    }

    [Fact]
    [Trait("Story", "S2.1.2 AC5")]
    public async Task Shutting_down_mid_document_deletes_its_file_and_the_next_start_fails_it()
    {
        var embedder = new GatedEmbedder();
        Guid id;
        using (var host = factory.WithHost(embedder))
        {
            id = await host.Services.UploadAcceptedAsync("cut-short.pdf", DocumentTestSupport.ProsePdf(4, seed: 701));
            await embedder.SecondCallStarted.WaitAsync(TimeSpan.FromSeconds(30));
            (await host.Services.PassagesAsync(id)).Should().NotBeEmpty("the first batch was saved");
        } // Disposing stops the host, which cancels the held batch.

        (await factory.UploadFilesLeftAsync()).Should().Be(0);
        (await factory.Services.SummaryAsync(id)).Status.Should().Be(DocumentStatus.Processing);

        using (var restarted = factory.WithHost())
        {
            _ = restarted.Server;
        }

        var summary = await factory.Services.SummaryAsync(id);
        summary.Status.Should().Be(DocumentStatus.Failed);
        summary.FailureReason.Should().Be(DocumentMessages.Interrupted);
        (await factory.Services.PassagesAsync(id)).Should().BeEmpty();
    }

    private async Task<Guid> Seed(DocumentStatus status, bool withPassage)
    {
        var document = new Document { Id = Guid.NewGuid(), Name = $"{status}.pdf", Status = status, CreatedAt = DateTimeOffset.UtcNow };
        if (withPassage)
        {
            document.Passages.Add(new Passage
            {
                PageNumber = 1,
                Position = 0,
                Text = "Seeded passage.",
                Embedding = new Vector(new float[PassageModel.EmbeddingDimensions]),
            });
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Documents.Add(document);
        await db.SaveChangesAsync();
        return document.Id;
    }
}
