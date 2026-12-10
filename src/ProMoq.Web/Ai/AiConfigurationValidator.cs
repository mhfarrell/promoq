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
            providerVariable: "LLM_PROVIDER", keyVariable: "LLM_API_KEY", realProvider: AiProviderNames.Anthropic);

        CheckProvider(errors, embedding.Provider, embedding.ApiKey,
            providerVariable: "EMBEDDING_PROVIDER", keyVariable: "VOYAGE_API_KEY", realProvider: AiProviderNames.Voyage);

        if (AiProviderNames.Is(llm.Provider, AiProviderNames.Anthropic))
        {
            CheckClaudeSettings(errors, llm);
        }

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

        if (embedding.RateLimitWaitMinutes is < 1 or > EmbeddingOptions.MaxRateLimitWaitMinutes)
        {
            errors.Add($"Embedding:RateLimitWaitMinutes (VOYAGE_RATE_LIMIT_WAIT) must be between 1 and {EmbeddingOptions.MaxRateLimitWaitMinutes} minutes.");
        }
    }

    // Configured values are never echoed: they may hold a key pasted into the wrong variable.
    private static void CheckClaudeSettings(List<string> errors, LlmOptions llm)
    {
        if (string.IsNullOrWhiteSpace(llm.Model))
        {
            errors.Add("LLM_MODEL is empty. Set it to a Claude model ID, such as claude-opus-5-5.");
        }

        if (!LlmOptions.Efforts.Any(e => string.Equals(e, llm.Effort?.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add($"LLM_EFFORT is not a known effort level. Use one of {string.Join(", ", LlmOptions.Efforts)}.");
        }

        if (llm.MaxRetries is < 0 or > LlmOptions.MaxRetriesLimit)
        {
            errors.Add($"Llm:MaxRetries must be between 0 and {LlmOptions.MaxRetriesLimit}.");
        }

        if (llm.RequestTimeoutSeconds < 1)
        {
            errors.Add("Llm:RequestTimeoutSeconds must be at least 1.");
        }

        if (llm.MaxTokens is < LlmOptions.MinMaxTokens or > LlmOptions.MaxMaxTokens)
        {
            errors.Add($"Llm:MaxTokens must be between {LlmOptions.MinMaxTokens} and {LlmOptions.MaxMaxTokens}.");
        }
    }

    private static void CheckProvider(
        List<string> errors, string? provider, string? apiKey,
        string providerVariable, string keyVariable, string realProvider)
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
        }
    }
}
