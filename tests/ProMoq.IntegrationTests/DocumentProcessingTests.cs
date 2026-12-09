using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ProMoq.Tests.Shared;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;
using ProMoq.Web.Documents;

namespace ProMoq.IntegrationTests;

/// <summary>S2.2.1 and S2.2.2 through the real worker and Postgres. Batches are 2 pages (see the factory).</summary>
[Collection(PostgresAppCollection.Name)]
public class DocumentProcessingTests(PostgresAppFactory factory)
{
    private IServiceProvider Services => factory.Services;

    [Fact]
    [Trait("Story", "S2.2.1 AC1")]
    public async Task Every_passage_stores_its_document_page_position_and_text()
    {
        var id = await Services.UploadAcceptedAsync("ten-pages.pdf", DocumentTestSupport.ProsePdf(10, seed: 101));

        var summary = await Services.WaitUntilDoneAsync(id);
        var passages = await Services.PassagesAsync(id);

        summary.Should().Match<DocumentSummary>(s => s.Status == DocumentStatus.Ready && s.PageCount == 10 && s.PagesProcessed == 10);
        passages.Select(p => p.PageNumber).Distinct().Should().Equal(Enumerable.Range(1, 10));
        passages.Should().OnlyContain(p => p.DocumentId == id && !string.IsNullOrWhiteSpace(p.Text));
        foreach (var page in passages.GroupBy(p => p.PageNumber))
        {
            page.Select(p => p.Position).Should().Equal(Enumerable.Range(0, page.Count()));
            string.Join(" ", page.Select(p => p.Text)).Should().Contain($"Statement {101_000 + page.Key}-0 ");
        }
    }

    [Fact]
    [Trait("Story", "S2.2.1 AC2")]
    public async Task A_long_page_is_chunked_under_the_cap_on_paragraph_and_sentence_boundaries()
    {
        var paragraphs = Enumerable.Range(0, 6).Select(i => TestPdfs.Prose(200 + i, 4)).ToArray();
        var id = await Services.UploadAcceptedAsync("long-page.pdf", TestPdfs.WithParagraphs(paragraphs));

        await Services.WaitUntilDoneAsync(id);
        var passages = await Services.PassagesAsync(id);

        passages.Should().HaveCountGreaterThan(1)
            .And.OnlyContain(p => p.Text.Length <= PassageChunker.DefaultMaxChars)
            .And.OnlyContain(p => p.Text.StartsWith("Statement ", StringComparison.Ordinal) && p.Text.EndsWith('.'));
    }

    [Fact]
    [Trait("Story", "S2.2.1 AC3")]
    public async Task The_same_pdf_processed_twice_gives_identical_passages()
    {
        var pdf = TestPdfs.WithParagraphs(
            [TestPdfs.Prose(301, 12), TestPdfs.Prose(302, 2)],
            [TestPdfs.Prose(303, 20)],
            [TestPdfs.Prose(304, 1)]);

        var first = await Services.UploadAcceptedAsync("same.pdf", pdf);
        var second = await Services.UploadAcceptedAsync("same.pdf", pdf);
        await Services.WaitUntilDoneAsync(first);
        await Services.WaitUntilDoneAsync(second);

        var firstPassages = (await Services.PassagesAsync(first)).Select(p => (p.PageNumber, p.Position, p.Text)).ToList();
        var secondPassages = (await Services.PassagesAsync(second)).Select(p => (p.PageNumber, p.Position, p.Text)).ToList();
        firstPassages.Should().HaveCountGreaterThan(3);
        secondPassages.Should().Equal(firstPassages);
    }

    [Fact]
    [Trait("Story", "S2.2.1 AC1")]
    public async Task Hostile_passage_text_round_trips_unchanged()
    {
        const string hostile = "<script>alert('x')</script> '; DROP TABLE \"Passages\";-- {{ evil }}";
        var id = await Services.UploadAcceptedAsync("hostile-text.pdf", TestPdfs.WithPages(hostile));

        await Services.WaitUntilDoneAsync(id);

        (await Services.PassagesAsync(id)).Should().ContainSingle().Which.Text.Should().Be(hostile);
    }

    [Fact]
    [Trait("Story", "S2.2.2 AC1 AC3")]
    public async Task Every_passage_is_embedded_as_a_document_and_stores_its_vector()
    {
        var embedder = new ScriptedEmbedder(_ => false);
        using var host = factory.WithHost(embedder);

        var id = await host.Services.UploadAcceptedAsync("embedded.pdf", DocumentTestSupport.ProsePdf(5, seed: 401, sentencesPerPage: 15));
        var summary = await host.Services.WaitUntilDoneAsync(id);
        var passages = await host.Services.PassagesAsync(id);

        summary.Status.Should().Be(DocumentStatus.Ready);
        embedder.Requests.Should().HaveCount(3, "5 pages in batches of 2")
            .And.OnlyContain(r => r.InputType == EmbeddingInputType.Document);
        embedder.Requests.Sum(r => r.Count).Should().Be(passages.Count);

        var fake = new FakeEmbeddingProvider(Options.Create(new EmbeddingOptions()));
        var expected = await fake.EmbedAsync(passages.ConvertAll(p => p.Text), EmbeddingInputType.Document, CancellationToken.None);
        passages.Select(p => p.Embedding!.ToArray()).Should().BeEquivalentTo(expected, o => o.WithStrictOrdering());
    }

    [Fact]
    [Trait("Story", "S2.2.2 AC2")]
    public async Task A_batch_that_fails_once_is_retried_and_the_document_is_ready()
    {
        var embedder = new ScriptedEmbedder(call => call == 2);
        using var host = factory.WithHost(embedder);

        var id = await host.Services.UploadAcceptedAsync("flaky.pdf", DocumentTestSupport.ProsePdf(4, seed: 402));
        var summary = await host.Services.WaitUntilDoneAsync(id);

        summary.Status.Should().Be(DocumentStatus.Ready);
        embedder.Calls.Should().Be(3, "two batches, and the second was retried once");
        (await host.Services.PassagesAsync(id)).Should().OnlyContain(p => p.Embedding != null).And.NotBeEmpty();
    }

    [Fact]
    [Trait("Story", "S2.2.2 AC2")]
    public async Task A_batch_that_fails_twice_fails_the_document_and_leaves_no_passages()
    {
        // The first batch is saved, then the second fails twice: the saved batch must go too.
        var embedder = new ScriptedEmbedder(call => call >= 2);
        using var host = factory.WithHost(embedder);

        var id = await host.Services.UploadAcceptedAsync("outage.pdf", DocumentTestSupport.ProsePdf(6, seed: 403));
        var summary = await host.Services.WaitUntilDoneAsync(id);

        summary.Status.Should().Be(DocumentStatus.Failed);
        summary.FailureReason.Should().Be(DocumentMessages.EmbeddingFailed).And.Contain("Embedding");
        embedder.Calls.Should().Be(3, "batch one, then batch two and its one retry");
        (await host.Services.PassagesAsync(id)).Should().BeEmpty();
        (await factory.UploadFilesLeftAsync()).Should().Be(0);
    }

    [Fact]
    [Trait("Story", "S2.2.2 AC2")]
    public async Task A_provider_timeout_is_retried_like_any_failed_call()
    {
        // HttpClient reports a timeout as TaskCanceledException while the worker's own token is not cancelled.
        var embedder = new ScriptedEmbedder(call => call == 2, () => new TaskCanceledException("Simulated timeout."));
        using var host = factory.WithHost(embedder);

        var id = await host.Services.UploadAcceptedAsync("slow.pdf", DocumentTestSupport.ProsePdf(4, seed: 407));
        var summary = await host.Services.WaitUntilDoneAsync(id);

        summary.Status.Should().Be(DocumentStatus.Ready);
        embedder.Calls.Should().Be(3, "two batches, and the timed-out one was retried once");
    }

    [Fact]
    [Trait("Story", "S2.2.2 AC2")]
    public async Task Timeouts_on_the_retry_too_fail_the_document_as_an_embedding_failure()
    {
        var embedder = new ScriptedEmbedder(call => call >= 2, () => new TaskCanceledException("Simulated timeout."));
        using var host = factory.WithHost(embedder);

        var id = await host.Services.UploadAcceptedAsync("timeouts.pdf", DocumentTestSupport.ProsePdf(4, seed: 408));
        var summary = await host.Services.WaitUntilDoneAsync(id);

        summary.Status.Should().Be(DocumentStatus.Failed);
        summary.FailureReason.Should().Be(DocumentMessages.EmbeddingFailed);
        embedder.Calls.Should().Be(3, "batch one, then batch two and its one retry");
        (await host.Services.PassagesAsync(id)).Should().BeEmpty();
    }

    [Fact]
    [Trait("Story", "S2.1.2 AC3")]
    public async Task A_page_that_fails_to_parse_fails_the_document_and_removes_saved_batches()
    {
        // Batches of 2: pages 1-4 are embedded and saved, then page 5 can't be parsed.
        var pages = Enumerable.Range(1, 6).Select(page => TestPdfs.Prose(409_000 + page, 3)).ToArray();
        var embedder = new ScriptedEmbedder(_ => false);
        using var host = factory.WithHost(embedder);

        var id = await host.Services.UploadAcceptedAsync("broken-page.pdf", TestPdfs.WithDamagedPage(5, pages));
        var summary = await host.Services.WaitUntilDoneAsync(id);

        summary.Status.Should().Be(DocumentStatus.Failed);
        summary.FailureReason.Should().Be(DocumentMessages.DamagedPage(5));
        embedder.Calls.Should().Be(2, "pages 1-4 were saved before page 5 failed");
        (await host.Services.PassagesAsync(id)).Should().BeEmpty();
        (await factory.UploadFilesLeftAsync()).Should().Be(0);
    }

    [Fact]
    [Trait("Story", "S2.2.2 AC2")]
    public async Task Wrong_sized_vectors_count_as_a_failed_call()
    {
        var embedder = new WrongSizeEmbedder();
        using var host = factory.WithHost(embedder);

        var id = await host.Services.UploadAcceptedAsync("bad-vectors.pdf", DocumentTestSupport.ProsePdf(1, seed: 404));
        var summary = await host.Services.WaitUntilDoneAsync(id);

        summary.FailureReason.Should().Be(DocumentMessages.EmbeddingFailed);
        embedder.Calls.Should().Be(2);
    }

    [Fact]
    [Trait("Story", "S2.1.1 AC2")]
    public async Task While_processing_the_library_shows_progress_then_ready()
    {
        var embedder = new GatedEmbedder();
        using var host = factory.WithHost(embedder);

        var id = await host.Services.UploadAcceptedAsync("progress.pdf", DocumentTestSupport.ProsePdf(4, seed: 405));
        await embedder.SecondCallStarted.WaitAsync(TimeSpan.FromSeconds(30));
        var during = await host.Services.SummaryAsync(id);
        embedder.Release();
        var after = await host.Services.WaitUntilDoneAsync(id);

        during.Should().Match<DocumentSummary>(s =>
            s.Status == DocumentStatus.Processing && s.PageCount == 4 && s.PagesProcessed == PostgresAppFactory.PagesPerBatch);
        after.Should().Match<DocumentSummary>(s => s.Status == DocumentStatus.Ready && s.PagesProcessed == 4);
    }

    [Fact]
    [Trait("Story", "S2.1.1 AC2")]
    public async Task Overlapping_calls_on_one_library_instance_are_safe()
    {
        // A Blazor circuit keeps one scoped instance and polls the list while an upload runs.
        await using var scope = Services.CreateAsyncScope();
        var library = scope.ServiceProvider.GetRequiredService<IDocumentLibrary>();

        var upload = library.UploadAsync("overlap.pdf", new AsyncOnlyStream(DocumentTestSupport.ProsePdf(2, seed: 406)), CancellationToken.None);
        var lists = Enumerable.Range(0, 8).Select(_ => library.ListAsync(CancellationToken.None));
        var sources = Enumerable.Range(0, 8).Select(i => library.GetSourceAsync(i + 1, CancellationToken.None));
        await Task.WhenAll(lists.Cast<Task>().Concat(sources).Append(upload));

        (await Services.WaitUntilDoneAsync((await upload).DocumentId!.Value)).Status.Should().Be(DocumentStatus.Ready);
    }

    private sealed class WrongSizeEmbedder : IEmbeddingProvider
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<IReadOnlyList<float[]>> EmbedAsync(
            IReadOnlyList<string> texts, EmbeddingInputType inputType, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            IReadOnlyList<float[]> vectors = texts.Select(_ => new float[PassageModel.EmbeddingDimensions - 1]).ToArray();
            return Task.FromResult(vectors);
        }
    }
}
