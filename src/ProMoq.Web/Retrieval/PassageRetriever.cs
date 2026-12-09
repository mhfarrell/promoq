using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;

namespace ProMoq.Web.Retrieval;

/// <summary>
/// <see cref="IPassageRetriever"/> over Postgres and pgvector. Every query starts from
/// <see cref="PassageQueries.RetrievablePassages"/> with the active <see cref="EmbeddingOptions.ModelKey"/>, and is
/// built with EF Core LINQ, so every value goes in as a parameter.
/// </summary>
public sealed class PassageRetriever(
    IDbContextFactory<AppDbContext> dbFactory,
    IOptions<EmbeddingOptions> embeddingOptions,
    IOptions<RetrievalOptions> retrievalOptions) : IPassageRetriever
{
    private readonly string _embeddingModel = embeddingOptions.Value.ModelKey;
    private readonly int _maxRelated = retrievalOptions.Value.MaxRelated;

    public async Task<int> CountUsableAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.RetrievablePassages(_embeddingModel).CountAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<long>> PickSeedsAsync(int count, Random random, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentNullException.ThrowIfNull(random);
        if (count == 0)
        {
            return [];
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        // IDs only (8 bytes each), in a stable order so a seeded Random gives the same picks every time (S3.1.2 AC3).
        // Shuffled here rather than with ORDER BY random(), which the caller's Random couldn't control.
        var ids = await db.RetrievablePassages(_embeddingModel)
            .OrderBy(p => p.Id)
            .Select(p => p.Id)
            .ToArrayAsync(cancellationToken);

        random.Shuffle(ids);
        return ids.Length <= count ? ids : ids[..count];
    }

    public async Task<IReadOnlyList<RetrievedPassage>> FindRelatedAsync(long seedPassageId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var usable = db.RetrievablePassages(_embeddingModel).AsNoTracking();

        var seed = await usable
            .Where(p => p.Id == seedPassageId)
            .Select(p => new { p.Id, p.DocumentId, p.PageNumber, p.Text, p.Embedding })
            .SingleOrDefaultAsync(cancellationToken);
        if (seed?.Embedding is null)
        {
            return [];
        }

        // Deliberate deviation from D1: rank by the seed's stored vector rather than re-embedding its text as a Query.
        var related = await RelatedQuery(usable, seedPassageId, seed.Embedding, _maxRelated).ToListAsync(cancellationToken);

        var results = new List<RetrievedPassage>(related.Count + 1)
        {
            new(seed.Id, seed.DocumentId, seed.PageNumber, seed.Text, 1d),
        };
        results.AddRange(related.Select(p => new RetrievedPassage(p.Id, p.DocumentId, p.PageNumber, p.Text, 1d - p.Distance)));
        return results;
    }

    /// <summary>
    /// The nearest passages to <paramref name="seedVector"/> by pgvector cosine distance, ranked in the database.
    /// Public so a test can check the SQL it translates to (S3.1.1 AC3).
    /// </summary>
    public static IQueryable<RelatedRow> RelatedQuery(
        IQueryable<Passage> usable, long seedPassageId, Vector seedVector, int maxRelated) =>
        usable
            .Where(p => p.Id != seedPassageId)
            .OrderBy(p => p.Embedding!.CosineDistance(seedVector))
            .ThenBy(p => p.Id)
            .Take(maxRelated)
            .Select(p => new RelatedRow(
                p.Id, p.DocumentId, p.PageNumber, p.Text, p.Embedding!.CosineDistance(seedVector)));

    /// <summary>One related passage and its cosine distance from the seed.</summary>
    public sealed record RelatedRow(long Id, Guid DocumentId, int PageNumber, string Text, double Distance);
}
