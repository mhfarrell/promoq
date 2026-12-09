namespace ProMoq.Web.Data;

public static class PassageQueries
{
    /// <summary>
    /// Passages that retrieval may use: embedded, and in a Ready document. A document that is still processing, or
    /// that failed, contributes nothing (S2.2.2, S3.1.1).
    /// E3 prerequisite (S3.1.1): retrieval must also match the active embedding provider and model, because vectors
    /// from a different provider or model aren't comparable. Passages don't record that yet, so it isn't filtered here.
    /// </summary>
    public static IQueryable<Passage> RetrievablePassages(this AppDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Passages.Where(p => p.Embedding != null && p.Document!.Status == DocumentStatus.Ready);
    }
}
