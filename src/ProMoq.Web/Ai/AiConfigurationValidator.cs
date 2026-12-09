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
    /// <summary>Voyage's token cap per request for voyage-4. Other models may need a lower value (voyage-4-large: 120K, unverified); this bound is not model-aware.</summary>
    private const int VoyageMaxTokensPerRequest = 320_000;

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
            realProvider: AiProviderNames.Voyage, arrivesIn: null);

        if (AiProviderNames.Is(embedding.Provider, AiProviderNames.Voyage))
        {
            CheckVoyageLimits(errors, embedding);
        }

        if (embedding.Dimensions != modelEmbeddingDimensions)
        {
            errors.Add(
                $"EMBEDDING_DIMENSIONS is {embedding.Dimensions} but the database model's embedding column is " +
                $"vector({modelEmbeddingDimensions}). Set EMBEDDING_DIMENSIONS={modelEmbeddingDimensions}, or change " +
                "PassageModel.EmbeddingDimensions with a new migration and re-embed every passage.");
        }

        return errors;
    }

    private static void CheckVoyageLimits(List<string> errors, EmbeddingOptions embedding)
    {
        if (embedding.MaxTextsPerRequest is < 1 or > EmbeddingOptions.VoyageMaxTextsPerRequest)
        {
            errors.Add($"Embedding:MaxTextsPerRequest must be between 1 and {EmbeddingOptions.VoyageMaxTextsPerRequest} (Voyage's limit).");
        }

        if (embedding.MaxTokensPerRequest is < 1 or > VoyageMaxTokensPerRequest)
        {
            errors.Add($"Embedding:MaxTokensPerRequest must be between 1 and {VoyageMaxTokensPerRequest} (Voyage's limit for voyage-4; other models, such as voyage-4-large, may need a lower value).");
        }

        if (embedding.RequestsPerMinute < 1 || embedding.TokensPerMinute < 1 || embedding.RequestTimeoutSeconds < 1)
        {
            errors.Add("Embedding:RequestsPerMinute, TokensPerMinute and RequestTimeoutSeconds must be at least 1.");
        }
    }

    /// <param name="arrivesIn">The epic that brings the real client, or null when it exists.</param>
    private static void CheckProvider(
        List<string> errors, string? provider, string? apiKey,
        string providerVariable, string keyVariable, string realProvider, string? arrivesIn)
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

        if (arrivesIn is null)
        {
            return; // Implemented, with a key.
        }

        // Never fall back to Fake silently: a real provider that was asked for must be the one that runs.
        errors.Add(
            $"{providerVariable}={realProvider} is not available yet: its client arrives in {arrivesIn}. " +
            $"Set {providerVariable}={AiProviderNames.Fake} for now.");
    }
}
