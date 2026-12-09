namespace ProMoq.Web.Ai;

/// <summary>The AI configuration can't be used. The message names the <c>.env</c> variables to fix; never a key.</summary>
public sealed class AiConfigurationException(string message) : InvalidOperationException(message)
{
    public static AiConfigurationException FromErrors(IEnumerable<string> errors) =>
        new("Invalid AI provider configuration:" + Environment.NewLine + "- " +
            string.Join(Environment.NewLine + "- ", errors));
}

/// <summary>Startup checks for <c>Llm:*</c> and <c>Embedding:*</c>. Pure, so each rule is unit-testable.</summary>
public static class AiConfigurationValidator
{
    /// <summary>Returns every problem found; empty when the configuration is usable. No message contains a key.</summary>
    /// <param name="llm">The bound <c>Llm</c> section.</param>
    /// <param name="embedding">The bound <c>Embedding</c> section.</param>
    /// <param name="modelEmbeddingDimensions">The EF model's vector size (<see cref="Data.PassageModel.EmbeddingDimensions"/>).</param>
    public static IReadOnlyList<string> FindErrors(LlmOptions llm, EmbeddingOptions embedding, int modelEmbeddingDimensions)
    {
        ArgumentNullException.ThrowIfNull(llm);
        ArgumentNullException.ThrowIfNull(embedding);

        var errors = new List<string>();

        CheckProvider(errors, llm.Provider, llm.ApiKey,
            providerVariable: "LLM_PROVIDER", keyVariable: "LLM_API_KEY",
            realProvider: AiProviderNames.Anthropic, arrivesIn: "E3 (question generation)");

        CheckProvider(errors, embedding.Provider, embedding.ApiKey,
            providerVariable: "EMBEDDING_PROVIDER", keyVariable: "VOYAGE_API_KEY",
            realProvider: AiProviderNames.Voyage, arrivesIn: "E2 (study material)");

        if (embedding.Dimensions != modelEmbeddingDimensions)
        {
            errors.Add(
                $"EMBEDDING_DIMENSIONS is {embedding.Dimensions} but the database model's embedding column is " +
                $"vector({modelEmbeddingDimensions}). Set EMBEDDING_DIMENSIONS={modelEmbeddingDimensions}, or change " +
                "PassageModel.EmbeddingDimensions with a new migration and re-embed every passage.");
        }

        return errors;
    }

    private static void CheckProvider(
        List<string> errors, string? provider, string? apiKey,
        string providerVariable, string keyVariable, string realProvider, string arrivesIn)
    {
        if (AiProviderNames.Is(provider, AiProviderNames.Fake))
        {
            return;
        }

        if (!AiProviderNames.Is(provider, realProvider))
        {
            errors.Add(
                $"{providerVariable} is not a known provider (its value is not shown, in case it holds a key). " +
                $"Use {AiProviderNames.Fake} or {realProvider}.");
            return;
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            errors.Add(
                $"{providerVariable} is {realProvider} but {keyVariable} is empty. " +
                $"Set {keyVariable} in .env, or set {providerVariable}={AiProviderNames.Fake}.");
            return;
        }

        // Never fall back to Fake silently: a real provider that was asked for must be the one that runs.
        errors.Add(
            $"{providerVariable}={realProvider} is not available yet: its client arrives in {arrivesIn}. " +
            $"Set {providerVariable}={AiProviderNames.Fake} for now.");
    }
}
