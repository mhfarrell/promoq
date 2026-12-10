using System.Diagnostics;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pgvector;
using ProMoq.Tests.Shared;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;
using ProMoq.Web.Documents;
using ProMoq.Web.Retrieval;

namespace ProMoq.IntegrationTests;

/// <summary>
/// S2.3.1 on Postgres with the real worker. A test that deletes a document never waits on it afterwards
/// (<see cref="DocumentTestSupport.WaitUntilDoneAsync"/> needs it listed); it waits on the next document instead.
/// </summary>
[Collection(PostgresAppCollection.Name)]
public class DocumentDeletionTests(PostgresAppFactory factory)
{
    private const string Unexpected = "failed unexpectedly";
    private const string StatusMayBeStale = "status may not be up to date";

    [Fact]
    [Trait("Story", "S2.3.1 AC1")]
    public async Task S2_3_1_AC1_Ready_and_failed_go()
    {
        var ready = await factory.Services.UploadAcceptedAsync("ready.pdf", DocumentTestSupport.ProsePdf(3, seed: 801));
        (await factory.Services.WaitUntilDoneAsync(ready)).Status.Should().Be(DocumentStatus.Ready);
        (await factory.Services.PassagesAsync(ready)).Should().NotBeEmpty();
        var failed = await SeedAsync(DocumentStatus.Failed);
        var kept = await SeedAsync(DocumentStatus.Ready);

        (await DeleteAsync(factory.Services, ready)).Should().Be(DocumentDeleteResult.Deleted);
        (await DeleteAsync(factory.Services, failed)).Should().Be(DocumentDeleteResult.Deleted);

        var listed = (await ListAsync(factory.Services)).Select(d => d.Id).ToList();
        listed.Should().NotContain([ready, failed]).And.Contain(kept);
        (await factory.Services.PassagesAsync(ready)).Should().BeEmpty("passages go with their document");
        (await factory.Services.PassagesAsync(kept)).Should().ContainSingle("other documents are untouched");
    }

    [Fact]
    [Trait("Story", "S2.3.1 AC4")]
    public async Task S2_3_1_AC4_Twice_already_gone()
    {
        var id = await SeedAsync(DocumentStatus.Ready);

        (await DeleteAsync(factory.Services, id)).Should().Be(DocumentDeleteResult.Deleted);
        (await DeleteAsync(factory.Services, id)).Should().Be(DocumentDeleteResult.AlreadyDeleted);
        (await DeleteAsync(factory.Services, Guid.NewGuid())).Should().Be(DocumentDeleteResult.AlreadyDeleted);
    }

    [Fact]
    [Trait("Story", "S2.3.1 AC4")]
    public async Task S2_3_1_AC4_Concurrent_one_wins()
    {
        // Two tabs confirming at once: one conditional delete each, so exactly one can remove the row.
        for (var round = 0; round < 5; round++)
        {
            var id = await SeedAsync(DocumentStatus.Ready);

            var results = await Task.WhenAll(DeleteAsync(factory.Services, id), DeleteAsync(factory.Services, id));

            results.Should().BeEquivalentTo([DocumentDeleteResult.Deleted, DocumentDeleteResult.AlreadyDeleted]);
        }
    }

    [Fact]
    [Trait("Story", "S2.3.1 AC2")]
    public async Task S2_3_1_AC2_Processing_cancelled()
    {
        var embedder = new GatedEmbedder();
        var logs = new CapturingLoggerProvider();
        using var host = Host(embedder, logs);

        var doomed = await host.Services.UploadAcceptedAsync("doomed.pdf", DocumentTestSupport.ProsePdf(4, seed: 802));
        await embedder.SecondCallStarted.WaitAsync(TimeSpan.FromSeconds(30));
        var next = await host.Services.UploadAcceptedAsync("next.pdf", DocumentTestSupport.ProsePdf(2, seed: 803));
        (await host.Services.PassagesAsync(doomed)).Should().NotBeEmpty("the first batch was saved");

        // Never released: only the delete can end the held batch.
        (await DeleteAsync(host.Services, doomed)).Should().Be(DocumentDeleteResult.Deleted);

        (await host.Services.WaitUntilDoneAsync(next)).Status.Should().Be(DocumentStatus.Ready, "the queue moves on");
        (await ListAsync(host.Services)).Should().NotContain(d => d.Id == doomed);
        (await host.Services.PassagesAsync(doomed)).Should().BeEmpty();
        (await factory.UploadFilesLeftAsync()).Should().Be(0, "the cancelled run removed its temp file");
        logs.Entries.Should().Contain(e => e.Contains($"Document {doomed} was deleted while processing"));
        logs.Entries.Where(e => e.Contains(doomed.ToString())).Should()
            .NotContain(e => e.Contains(Unexpected) || e.Contains(StatusMayBeStale));
    }

    [Fact]
    [Trait("Story", "S2.3.1 AC2")]
    public async Task S2_3_1_AC2_Vanished_mid_run()
    {
        // The row goes without the run being cancelled (the gap between a delete and its cancel): the next save
        // must find it gone and stop, not fail the document.
        var embedder = new GatedEmbedder();
        var logs = new CapturingLoggerProvider();
        using var host = Host(embedder, logs);

        var doomed = await host.Services.UploadAcceptedAsync("vanishing.pdf", DocumentTestSupport.ProsePdf(4, seed: 804));
        await embedder.SecondCallStarted.WaitAsync(TimeSpan.FromSeconds(30));
        var next = await host.Services.UploadAcceptedAsync("after.pdf", DocumentTestSupport.ProsePdf(2, seed: 805));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Documents
                .Where(d => d.Id == doomed)
                .ExecuteDeleteAsync();
        }

        embedder.Release();

        (await host.Services.WaitUntilDoneAsync(next)).Status.Should().Be(DocumentStatus.Ready);
        (await host.Services.PassagesAsync(doomed)).Should().BeEmpty("the held batch wasn't saved for a missing row");
        (await factory.UploadFilesLeftAsync()).Should().Be(0);
        logs.Entries.Should().Contain(e => e.Contains($"Document {doomed} was deleted; processing stopped"));
        logs.Entries.Where(e => e.Contains(doomed.ToString())).Should()
            .NotContain(e => e.Contains(Unexpected) || e.Contains(StatusMayBeStale));
    }

    [Fact]
    [Trait("Story", "S2.3.1 AC2")]
    public async Task S2_3_1_AC2_Queued_job_skipped()
    {
        var embedder = new GatedEmbedder();
        var logs = new CapturingLoggerProvider();
        using var host = Host(embedder, logs);

        var first = await host.Services.UploadAcceptedAsync("first.pdf", DocumentTestSupport.ProsePdf(4, seed: 806));
        await embedder.SecondCallStarted.WaitAsync(TimeSpan.FromSeconds(30));
        var queued = await host.Services.UploadAcceptedAsync("queued.pdf", DocumentTestSupport.ProsePdf(2, seed: 807));
        var last = await host.Services.UploadAcceptedAsync("last.pdf", DocumentTestSupport.ProsePdf(2, seed: 808));
        (await host.Services.SummaryAsync(queued)).Status.Should().Be(DocumentStatus.Pending);

        (await DeleteAsync(host.Services, queued)).Should().Be(DocumentDeleteResult.Deleted);

        File.Exists(TempFile(queued)).Should().BeFalse("a queued document's temp file goes at once");
        File.Exists(TempFile(last)).Should().BeTrue("other queued uploads are untouched");
        embedder.Release();
        (await host.Services.WaitUntilDoneAsync(first)).Status.Should().Be(DocumentStatus.Ready);
        (await host.Services.WaitUntilDoneAsync(last)).Status.Should().Be(DocumentStatus.Ready);
        (await host.Services.PassagesAsync(queued)).Should().BeEmpty();
        (await factory.UploadFilesLeftAsync()).Should().Be(0);
        logs.Entries.Should().Contain(e => e.Contains($"Document {queued} was deleted; processing stopped"));
        logs.Entries.Where(e => e.Contains(queued.ToString())).Should()
            .NotContain(e => e.Contains(Unexpected) || e.Contains(StatusMayBeStale));
    }

    [Fact]
    [Trait("Story", "S2.3.1 AC2, S2.2.4 AC1")]
    public async Task S2_3_1_AC2_Rate_wait_cancelled()
    {
        // Real Voyage provider on a stub: batch two gets a 429 whose 37 s wait is held and never released, so only
        // the delete can end it.
        var voyage = new StubVoyage(call => call == 2 ? StubVoyage.RateLimited(retryAfterSeconds: 37) : null);
        var clock = new HoldingTimeProvider(TimeSpan.FromSeconds(37));
        var logs = new CapturingLoggerProvider();
        using var host = VoyageHost(voyage, clock, logs);

        var doomed = await host.Services.UploadAcceptedAsync("throttled.pdf", DocumentTestSupport.ProsePdf(4, seed: 809));
        await clock.Held.WaitAsync(TimeSpan.FromSeconds(30));
        var next = await host.Services.UploadAcceptedAsync("unthrottled.pdf", DocumentTestSupport.ProsePdf(2, seed: 810));
        var timer = Stopwatch.StartNew();

        (await DeleteAsync(host.Services, doomed)).Should().Be(DocumentDeleteResult.Deleted);

        (await host.Services.WaitUntilDoneAsync(next)).Status.Should().Be(DocumentStatus.Ready, "the queue moves on");
        timer.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(15), "the held wait ended with the delete");
        (await host.Services.PassagesAsync(doomed)).Should().BeEmpty();
        (await factory.UploadFilesLeftAsync()).Should().Be(0);
        logs.Entries.Should().Contain(e => e.Contains($"Document {doomed} was deleted while processing"));
        logs.Entries.Where(e => e.Contains(doomed.ToString())).Should()
            .NotContain(e => e.Contains(Unexpected) || e.Contains(StatusMayBeStale) || e.Contains("couldn't wait out"));
    }

    [Fact]
    [Trait("Story", "S2.3.1 AC5")]
    public async Task S2_3_1_AC5_New_mock_uses_rest()
    {
        // A private vector space, so other tests' documents can't be picked.
        var embedding = new EmbeddingOptions { Provider = "Voyage", Model = $"t{Guid.NewGuid():N}" };
        var retriever = new PassageRetriever(
            factory.Services.GetRequiredService<IDbContextFactory<AppDbContext>>(),
            Options.Create(embedding),
            Options.Create(new RetrievalOptions()));
        var deleted = await SeedAsync(DocumentStatus.Ready, embedding.ModelKey, passages: 5);
        var remaining = await SeedAsync(DocumentStatus.Ready, embedding.ModelKey, passages: 5);
        var remainingPassages = (await factory.Services.PassagesAsync(remaining)).Select(p => p.Id).ToList();

        // What New mock showed when it opened.
        (await retriever.CountUsableAsync(CancellationToken.None)).Should().Be(10);
        (await DeleteAsync(factory.Services, deleted)).Should().Be(DocumentDeleteResult.Deleted);

        using var host = factory.WithMockHost(retriever);
        var mockId = await host.Services.StartMockAsync(5);
        var progress = await host.Services.WaitForAsync(mockId);

        progress.Status.Should().Be(MockStatus.Ready);
        progress.Passed.Should().BeGreaterThan(0);
        var cited = await CitedPassagesAsync(mockId);
        cited.Should().NotBeEmpty().And.BeSubsetOf(remainingPassages, "only the remaining Ready document is used");
    }

    private string TempFile(Guid documentId) =>
        Path.Combine(factory.UploadDirectory, documentId.ToString("N") + DocumentOptions.TempFileExtension);

    /// <summary>A host with <paramref name="embedder"/> whose logs are captured; its queue and worker are its own.</summary>
    private WebApplicationFactory<Program> Host(IEmbeddingProvider embedder, CapturingLoggerProvider logs) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddTransient(_ => embedder);
            services.AddSingleton<ILoggerProvider>(logs);
        }));

    /// <summary>
    /// A host on the real Voyage provider over <paramref name="voyage"/>, with <paramref name="clock"/> driving its
    /// waits only (wired as in <see cref="RateLimitTests"/>).
    /// </summary>
    private WebApplicationFactory<Program> VoyageHost(StubVoyage voyage, TimeProvider clock, CapturingLoggerProvider logs) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Embedding:Provider", "Voyage");
            builder.UseSetting("Embedding:ApiKey", Guid.NewGuid().ToString("N"));
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ILoggerProvider>(logs);
                services.AddSingleton(sp => new VoyageRequestPacer(sp.GetRequiredService<IOptions<EmbeddingOptions>>(), clock));
                services.AddHttpClient<VoyageEmbeddingProvider, VoyageEmbeddingProvider>((http, sp) => new VoyageEmbeddingProvider(
                        http,
                        sp.GetRequiredService<IOptions<EmbeddingOptions>>(),
                        sp.GetRequiredService<VoyageRequestPacer>(),
                        clock,
                        sp.GetRequiredService<ILogger<VoyageEmbeddingProvider>>()))
                    .ConfigurePrimaryHttpMessageHandler(() => voyage);
            });
        });

    private static async Task<DocumentDeleteResult> DeleteAsync(IServiceProvider services, Guid documentId)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDocumentLibrary>().DeleteAsync(documentId, CancellationToken.None);
    }

    private static async Task<IReadOnlyList<DocumentSummary>> ListAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDocumentLibrary>().ListAsync(CancellationToken.None);
    }

    private async Task<List<long>> CitedPassagesAsync(Guid mockId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.MockQuestionSources.AsNoTracking()
            .Where(s => db.MockQuestions.Any(q => q.Id == s.MockQuestionId && q.MockId == mockId))
            .Select(s => s.PassageId)
            .ToListAsync();
    }

    /// <summary>A document with one passage per page, each with a distinct non-zero vector stamped with the model key.</summary>
    private async Task<Guid> SeedAsync(DocumentStatus status, string? embeddingModel = null, int passages = 1)
    {
        var document = new Document { Id = Guid.NewGuid(), Name = $"{status}.pdf", Status = status, CreatedAt = DateTimeOffset.UtcNow };
        for (var i = 0; i < passages; i++)
        {
            var vector = new float[PassageModel.EmbeddingDimensions];
            vector[0] = 1;
            vector[1] = i;
            document.Passages.Add(new Passage
            {
                PageNumber = i + 1,
                Position = 0,
                Text = $"Seeded passage {i + 1}.",
                Embedding = new Vector(vector),
                EmbeddingModel = embeddingModel,
            });
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Documents.Add(document);
        await db.SaveChangesAsync();
        return document.Id;
    }
}
