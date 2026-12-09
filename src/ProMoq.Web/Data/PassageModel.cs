namespace ProMoq.Web.Data;

/// <summary>Database-level facts about passages that the rest of the app must agree with.</summary>
public static class PassageModel
{
    /// <summary>
    /// Size of the <c>Passages.Embedding</c> <c>vector(N)</c> column. Fixed by the migration: changing it
    /// needs a new migration and re-embedding. The app compares <c>Embedding:Dimensions</c> with this at startup.
    /// </summary>
    public const int EmbeddingDimensions = 1024;

    /// <summary>The PostgreSQL column type for embeddings, e.g. <c>vector(1024)</c>.</summary>
    public static string EmbeddingColumnType => $"vector({EmbeddingDimensions})";
}
