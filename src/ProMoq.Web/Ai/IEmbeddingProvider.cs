namespace ProMoq.Web.Ai;

/// <summary>Turns text into vectors for semantic search (D1, D5). Implementations: Fake now, Voyage AI in E2.</summary>
public interface IEmbeddingProvider
{
    /// <summary>Returns one vector per input text, in the same order, each <c>Embedding:Dimensions</c> long.</summary>
    Task<IReadOnlyList<float[]>> EmbedAsync(
        IReadOnlyList<string> texts, EmbeddingInputType inputType, CancellationToken cancellationToken);
}

/// <summary>Maps to Voyage's <c>input_type</c>: passages are embedded as documents, searches as queries.</summary>
public enum EmbeddingInputType
{
    Document,
    Query,
}
