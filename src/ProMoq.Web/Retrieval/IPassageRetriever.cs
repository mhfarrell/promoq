namespace ProMoq.Web.Retrieval;

/// <summary>
/// Semantic retrieval over every usable passage (F3.1). "Usable" means: embedded, in a Ready document, and embedded
/// by the active provider and model (<see cref="Data.PassageQueries.RetrievablePassages"/>). All queries go through
/// EF Core / pgvector with parameters; no string-built SQL.
/// </summary>
public interface IPassageRetriever
{
    /// <summary>How many usable passages exist (S3.1.2 AC2: "N questions possible").</summary>
    Task<int> CountUsableAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Picks up to <paramref name="count"/> distinct usable passage IDs at random across all Ready documents
    /// (S3.1.2). Returns fewer only when fewer usable passages exist. The randomness comes from the
    /// <see cref="Random"/> passed in, so a seeded instance gives a repeatable selection (AC3).
    /// </summary>
    Task<IReadOnlyList<long>> PickSeedsAsync(int count, Random random, CancellationToken cancellationToken);

    /// <summary>
    /// The seed passage plus up to <see cref="RetrievalOptions.MaxRelated"/> related usable passages from any
    /// document, ranked by cosine similarity to the seed's stored vector, nearest first, never including the seed
    /// itself (S3.1.1). The seed is element 0. Empty if the seed isn't usable.
    /// </summary>
    Task<IReadOnlyList<RetrievedPassage>> FindRelatedAsync(long seedPassageId, CancellationToken cancellationToken);
}

/// <summary>A passage returned by retrieval. <see cref="Similarity"/> is 1 − cosine distance (1 for the seed).</summary>
public sealed record RetrievedPassage(long Id, Guid DocumentId, int PageNumber, string Text, double Similarity);

/// <summary>Retrieval settings, bound from the <c>Retrieval</c> section.</summary>
public class RetrievalOptions
{
    public const string SectionName = "Retrieval";

    /// <summary>Related passages returned besides the seed (S3.1.1 AC3: "e.g. 6").</summary>
    public int MaxRelated { get; set; } = 6;
}
