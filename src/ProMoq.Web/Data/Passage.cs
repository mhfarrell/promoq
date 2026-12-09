using Pgvector;

namespace ProMoq.Web.Data;

/// <summary>A chunk of text from one page of a <see cref="Document"/>, with its embedding.</summary>
public class Passage
{
    public long Id { get; set; }

    public Guid DocumentId { get; set; }

    public Document? Document { get; set; }

    public int PageNumber { get; set; }

    /// <summary>Order of the passage within its page.</summary>
    public int Position { get; set; }

    public required string Text { get; set; }

    /// <summary>Null until the passage has been embedded. Column size: <see cref="PassageModel.EmbeddingDimensions"/>.</summary>
    public Vector? Embedding { get; set; }

    /// <summary>
    /// Which provider and model produced <see cref="Embedding"/> (<see cref="Ai.EmbeddingOptions.ModelKey"/>).
    /// Vectors from different models aren't comparable, so retrieval only returns passages whose key matches the
    /// active one (S3.1.1 AC4). Null for passages embedded before E3: never retrievable.
    /// </summary>
    public string? EmbeddingModel { get; set; }
}
