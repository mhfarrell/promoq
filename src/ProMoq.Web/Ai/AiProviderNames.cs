namespace ProMoq.Web.Ai;

/// <summary>Accepted values for <c>LLM_PROVIDER</c> and <c>EMBEDDING_PROVIDER</c> (matched ignoring case).</summary>
public static class AiProviderNames
{
    public const string Fake = "Fake";

    /// <summary>Claude, for <see cref="IQuestionGenerator"/>.</summary>
    public const string Anthropic = "Anthropic";

    /// <summary>Voyage AI, for <see cref="IEmbeddingProvider"/>.</summary>
    public const string Voyage = "Voyage";

    internal static bool Is(string? value, string name) =>
        string.Equals(value?.Trim(), name, StringComparison.OrdinalIgnoreCase);
}
