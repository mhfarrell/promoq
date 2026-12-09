using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pgvector;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;
using ProMoq.Web.Retrieval;

namespace ProMoq.IntegrationTests;

/// <summary>
/// F3.1 retrieval and seeds. The database is shared with the other tests in the collection, so each test gets a
/// private vector space: a unique embedding model key, stamped on the passages it inserts and given to its own
/// <see cref="PassageRetriever"/>. Vectors are hand-crafted, since the Fake embedder's are hash-based.
/// </summary>
[Collection(PostgresAppCollection.Name)]
public class RetrievalTests(PostgresAppFactory factory)
{
    [Fact]
    [Trait("Story", "S3.1.1 AC1")]
    public async Task S3_1_1_AC1_other_doc_ranked()
    {
        var space = new Space(factory);
        var first = await space.AddDocumentAsync(DocumentStatus.Ready, Vec(1, 0), Vec(0.6f, 0.4f));
        // Magnitudes differ on purpose: Euclidean or inner-product ranking would give a different order.
        var second = await space.AddDocumentAsync(DocumentStatus.Ready, Vec(1, 9), Vec(9, 1));
        var seed = first.Passages[0];

        var results = await space.Retriever().FindRelatedAsync(seed, CancellationToken.None);

        results.Select(r => r.Id).Should().Equal(seed, second.Passages[1], first.Passages[1], second.Passages[0]);
        results[0].Similarity.Should().Be(1d);
        results.Skip(1).Select(r => r.Similarity).Should().BeInDescendingOrder();
        results[1].DocumentId.Should().Be(second.Id);
        results[1].Similarity.Should().BeApproximately(0.9 / Math.Sqrt(0.82), 1e-4);
        results[1].Text.Should().Be(space.TextOf(second.Passages[1]));
        results[1].PageNumber.Should().Be(2);
    }

    [Fact]
    [Trait("Story", "S3.1.1 AC2")]
    public async Task S3_1_1_AC2_not_ready_excluded()
    {
        var space = new Space(factory);
        var ready = await space.AddDocumentAsync(DocumentStatus.Ready, Vec(1, 0), Vec(0, 1));
        var processing = await space.AddDocumentAsync(DocumentStatus.Processing, Vec(1, 0));
        var failed = await space.AddDocumentAsync(DocumentStatus.Failed, Vec(1, 0));
        var pending = await space.AddDocumentAsync(DocumentStatus.Pending, Vec(1, 0));
        var retriever = space.Retriever();

        var results = await retriever.FindRelatedAsync(ready.Passages[0], CancellationToken.None);

        results.Select(r => r.Id).Should().Equal(ready.Passages[0], ready.Passages[1]);
        (await retriever.FindRelatedAsync(processing.Passages[0], CancellationToken.None)).Should().BeEmpty();
        (await retriever.FindRelatedAsync(failed.Passages[0], CancellationToken.None)).Should().BeEmpty();
        (await retriever.FindRelatedAsync(pending.Passages[0], CancellationToken.None)).Should().BeEmpty();
        (await retriever.CountUsableAsync(CancellationToken.None)).Should().Be(2);
    }

    [Fact]
    [Trait("Story", "S3.1.1 AC3")]
    public async Task S3_1_1_AC3_limit_respected()
    {
        var space = new Space(factory);
        var document = await space.AddDocumentAsync(
            DocumentStatus.Ready, Enumerable.Range(0, 10).Select(i => Vec(1, i * 0.1f)).ToArray());
        var seed = document.Passages[0];

        var results = await space.Retriever(maxRelated: 3).FindRelatedAsync(seed, CancellationToken.None);

        results.Should().HaveCount(4);
        results[0].Id.Should().Be(seed);
        results.Skip(1).Select(r => r.Id).Should().NotContain(seed)
            .And.Equal(document.Passages[1], document.Passages[2], document.Passages[3]);
    }

    [Fact]
    [Trait("Story", "S3.1.1 AC3")]
    public async Task S3_1_1_AC3_ranked_in_sql_with_params()
    {
        var seedVector = new Vector(Vec(0.7071234f, 0.3141592f));
        var dbFactory = factory.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await dbFactory.CreateDbContextAsync();

        var sql = PassageRetriever.RelatedQuery(db.RetrievablePassages("any-model"), 42, seedVector, 3).ToQueryString();

        // ToQueryString lists parameter values in leading "--" comment lines; only the statement itself is checked.
        var statement = string.Join('\n', sql.Split('\n').Where(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal)));
        statement.Should().MatchRegex(@"<=> @\w+", "ranking uses the pgvector cosine operator on a parameter")
            .And.MatchRegex(@"LIMIT @\w+", "the limit is a parameter")
            .And.NotContain("0.7071234").And.NotContain("0.3141592").And.NotContain("42");
    }

    [Fact]
    [Trait("Story", "S3.1.1 AC3")]
    public async Task S3_1_1_AC3_unknown_seed_empty()
    {
        var results = await new Space(factory).Retriever().FindRelatedAsync(long.MaxValue, CancellationToken.None);

        results.Should().BeEmpty();
    }

    [Fact]
    [Trait("Story", "S3.1.1 AC4")]
    public async Task S3_1_1_AC4_other_model_excluded()
    {
        var space = new Space(factory);
        var other = new Space(factory);
        var active = await space.AddDocumentAsync(DocumentStatus.Ready, Vec(1, 0), Vec(0, 1));
        var otherModel = await other.AddDocumentAsync(DocumentStatus.Ready, Vec(1, 0));
        var unstamped = await space.AddDocumentAsync(DocumentStatus.Ready, embeddingModel: null, Vec(1, 0));
        var retriever = space.Retriever();

        var results = await retriever.FindRelatedAsync(active.Passages[0], CancellationToken.None);

        results.Select(r => r.Id).Should().Equal(active.Passages[0], active.Passages[1]);
        (await retriever.FindRelatedAsync(otherModel.Passages[0], CancellationToken.None)).Should().BeEmpty();
        (await retriever.FindRelatedAsync(unstamped.Passages[0], CancellationToken.None)).Should().BeEmpty();
        (await retriever.CountUsableAsync(CancellationToken.None)).Should().Be(2);
    }

    [Fact]
    [Trait("Story", "S3.1.1 AC4")]
    public async Task S3_1_1_AC4_processor_stamps_key()
    {
        var id = await factory.Services.UploadAcceptedAsync("stamped.pdf", DocumentTestSupport.ProsePdf(3, seed: 31));
        (await factory.Services.WaitUntilDoneAsync(id)).Status.Should().Be(DocumentStatus.Ready);

        var passages = await factory.Services.PassagesAsync(id);

        passages.Should().NotBeEmpty();
        passages.Should().OnlyContain(p => p.EmbeddingModel == AiProviderNames.Fake);
    }

    [Fact]
    [Trait("Story", "S3.1.1 AC3")]
    public async Task S3_1_1_retriever_from_di()
    {
        var id = await factory.Services.UploadAcceptedAsync("wired.pdf", DocumentTestSupport.ProsePdf(2, seed: 32));
        (await factory.Services.WaitUntilDoneAsync(id)).Status.Should().Be(DocumentStatus.Ready);
        var seed = (await factory.Services.PassagesAsync(id))[0].Id;

        await using var scope = factory.Services.CreateAsyncScope();
        var retriever = scope.ServiceProvider.GetRequiredService<IPassageRetriever>();
        var results = await retriever.FindRelatedAsync(seed, CancellationToken.None);

        scope.ServiceProvider.GetRequiredService<IOptions<RetrievalOptions>>().Value.MaxRelated.Should().Be(6);
        results.Should().NotBeEmpty().And.HaveCountLessThanOrEqualTo(7);
        results[0].Id.Should().Be(seed);
        results.Skip(1).Select(r => r.Id).Should().NotContain(seed).And.OnlyHaveUniqueItems();
    }

    [Fact]
    [Trait("Story", "S3.1.2 AC1")]
    public async Task S3_1_2_AC1_distinct_spread()
    {
        var space = new Space(factory);
        var documents = new List<SeededDocument>();
        for (var d = 0; d < 3; d++)
        {
            documents.Add(await space.AddDocumentAsync(
                DocumentStatus.Ready, Enumerable.Range(0, 10).Select(i => Vec(1, i)).ToArray()));
        }

        await space.AddDocumentAsync(DocumentStatus.Failed, Vec(1, 0), Vec(0, 1));

        var seeds = await space.Retriever().PickSeedsAsync(12, new Random(42), CancellationToken.None);

        var usable = documents.SelectMany(d => d.Passages).ToList();
        seeds.Should().HaveCount(12).And.OnlyHaveUniqueItems().And.BeSubsetOf(usable);
        documents.Should().OnlyContain(d => d.Passages.Intersect(seeds).Any());
        seeds.Should().NotEqual(usable.Take(12), "the picks are shuffled, not the first rows");
    }

    [Fact]
    [Trait("Story", "S3.1.2 AC2")]
    public async Task S3_1_2_AC2_fewer_than_n()
    {
        var space = new Space(factory);
        var ready = await space.AddDocumentAsync(DocumentStatus.Ready, Vec(1, 0), Vec(0, 1), Vec(1, 1), Vec(1, 2));
        await space.AddDocumentAsync(DocumentStatus.Processing, Vec(1, 0), Vec(0, 1));
        await space.AddDocumentAsync(DocumentStatus.Ready, embeddingModel: null, Vec(1, 0));
        var retriever = space.Retriever();

        var seeds = await retriever.PickSeedsAsync(10, new Random(1), CancellationToken.None);

        seeds.Should().BeEquivalentTo(ready.Passages);
        (await retriever.CountUsableAsync(CancellationToken.None)).Should().Be(4);
        (await retriever.PickSeedsAsync(0, new Random(1), CancellationToken.None)).Should().BeEmpty();
    }

    [Fact]
    [Trait("Story", "S3.1.2 AC3")]
    public async Task S3_1_2_AC3_seeded_repeatable()
    {
        var space = new Space(factory);
        await space.AddDocumentAsync(DocumentStatus.Ready, Enumerable.Range(0, 15).Select(i => Vec(1, i)).ToArray());
        await space.AddDocumentAsync(DocumentStatus.Ready, Enumerable.Range(0, 15).Select(i => Vec(i, 1)).ToArray());
        var retriever = space.Retriever();

        var first = await retriever.PickSeedsAsync(8, new Random(7), CancellationToken.None);
        var second = await retriever.PickSeedsAsync(8, new Random(7), CancellationToken.None);
        var other = await retriever.PickSeedsAsync(8, new Random(8), CancellationToken.None);

        second.Should().Equal(first);
        other.Should().NotEqual(first);
    }

    /// <summary>A vector with the given leading components and zeros elsewhere.</summary>
    private static float[] Vec(params float[] leading)
    {
        var vector = new float[PassageModel.EmbeddingDimensions];
        leading.CopyTo(vector, 0);
        return vector;
    }

    private sealed record SeededDocument(Guid Id, long[] Passages);

    /// <summary>A private embedding model key and helpers to insert passages stamped with it.</summary>
    private sealed class Space(PostgresAppFactory factory)
    {
        private readonly Dictionary<long, string> _texts = [];

        private EmbeddingOptions Embedding { get; } = new() { Provider = "Voyage", Model = $"t{Guid.NewGuid():N}" };

        public string TextOf(long passageId) => _texts[passageId];

        public PassageRetriever Retriever(int maxRelated = 6) => new(
            factory.Services.GetRequiredService<IDbContextFactory<AppDbContext>>(),
            Options.Create(Embedding),
            Options.Create(new RetrievalOptions { MaxRelated = maxRelated }));

        public Task<SeededDocument> AddDocumentAsync(DocumentStatus status, params float[][] vectors) =>
            AddDocumentAsync(status, Embedding.ModelKey, vectors);

        /// <summary>One passage per vector, each on its own page (page = index + 1).</summary>
        public async Task<SeededDocument> AddDocumentAsync(DocumentStatus status, string? embeddingModel, params float[][] vectors)
        {
            var document = new Document { Id = Guid.NewGuid(), Name = "seeded.pdf", Status = status, CreatedAt = DateTimeOffset.UtcNow };
            for (var i = 0; i < vectors.Length; i++)
            {
                document.Passages.Add(new Passage
                {
                    PageNumber = i + 1,
                    Position = 0,
                    Text = $"Passage {i + 1} of {document.Id}.",
                    Embedding = new Vector(vectors[i]),
                    EmbeddingModel = embeddingModel,
                });
            }

            var dbFactory = factory.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
            await using var db = await dbFactory.CreateDbContextAsync();
            db.Documents.Add(document);
            await db.SaveChangesAsync();

            var passages = document.Passages.OrderBy(p => p.PageNumber).ToList();
            foreach (var passage in passages)
            {
                _texts[passage.Id] = passage.Text;
            }

            return new SeededDocument(document.Id, passages.Select(p => p.Id).ToArray());
        }
    }
}
