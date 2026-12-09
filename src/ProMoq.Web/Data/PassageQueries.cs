namespace ProMoq.Web.Data;

public static class PassageQueries
{
    /// <summary>
    /// Passages that retrieval may use: embedded, in a Ready document, and embedded by the active provider and model
    /// (<paramref name="embeddingModel"/>, the active <see cref="Ai.EmbeddingOptions.ModelKey"/>). A document that is
    /// still processing, or that failed, contributes nothing (S2.2.2, S3.1.1). Vectors from a different provider or
    /// model aren't comparable, so passages stamped with another key, or with none, are never returned (S3.1.1 AC4).
    /// </summary>
    public static IQueryable<Passage> RetrievablePassages(this AppDbContext db, string embeddingModel)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentException.ThrowIfNullOrWhiteSpace(embeddingModel);
        return db.Passages.Where(p =>
            p.Embedding != null
            && p.EmbeddingModel == embeddingModel
            && p.Document!.Status == DocumentStatus.Ready);
    }
}
