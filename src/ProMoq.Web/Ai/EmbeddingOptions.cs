namespace ProMoq.Web.Ai;

/// <summary>
/// Voyage AI settings, bound from the <c>Embedding</c> section (<c>Embedding__Provider</c>, ...). Request and rate
/// limits default to Voyage's published figures for <c>voyage-4</c> at usage tier 1
/// (https://docs.voyageai.com/reference/embeddings-api, https://docs.voyageai.com/docs/rate-limits, Dec 2026).
/// </summary>
public class EmbeddingOptions
{
    public const string SectionName = "Embedding";

    /// <summary>Voyage's cap on texts per request.</summary>
    public const int VoyageMaxTextsPerRequest = 1_000;

    /// <summary><c>Fake</c> or <c>Voyage</c>.</summary>
    public string Provider { get; set; } = "Fake";

    public string? ApiKey { get; set; }

    public string Model { get; set; } = "voyage-4";

    /// <summary>Must equal <see cref="Data.PassageModel.EmbeddingDimensions"/>. Sent as <c>output_dimension</c>.</summary>
    public int Dimensions { get; set; } = Data.PassageModel.EmbeddingDimensions;

    /// <summary>
    /// Texts per request. Voyage allows 1,000; fewer keeps each response small (1,024 floats per text) and a failed
    /// request cheap to repeat.
    /// </summary>
    public int MaxTextsPerRequest { get; set; } = 100;

    /// <summary>Estimated tokens per request. Voyage allows 320K for voyage-4 (120K for voyage-4-large).</summary>
    public int MaxTokensPerRequest { get; set; } = 320_000;

    /// <summary>Requests per minute this app may send (tier 1: 2,000).</summary>
    public int RequestsPerMinute { get; set; } = 2_000;

    /// <summary>Estimated tokens per minute this app may send (voyage-4, tier 1: 8M).</summary>
    public int TokensPerMinute { get; set; } = 8_000_000;

    /// <summary>Longest stored <see cref="ModelKey"/>, in characters.</summary>
    public const int ModelKeyMaxLength = 100;

    /// <summary>
    /// Identifies the vector space: <c>Fake</c> for the Fake provider (any casing), otherwise
    /// <c>Voyage:{Model}:{Dimensions}</c> (e.g. <c>Voyage:voyage-4:1024</c>), with the provider's canonical name so the
    /// casing or spacing of <c>EMBEDDING_PROVIDER</c> never changes the key. Stamped on every passage when it's embedded
    /// and compared exactly at retrieval (S3.1.1 AC4).
    /// </summary>
    public string ModelKey => AiProviderNames.Is(Provider, AiProviderNames.Fake)
        ? AiProviderNames.Fake
        : $"{AiProviderNames.Voyage}:{Model.Trim()}:{Dimensions}";

    /// <summary>How long one HTTP request may take.</summary>
    public int RequestTimeoutSeconds { get; set; } = 120;

    /// <summary>Longest <see cref="RateLimitWaitMinutes"/> allowed: a day.</summary>
    public const int MaxRateLimitWaitMinutes = 1_440;

    /// <summary>
    /// Minutes Voyage may keep answering 429 with no request succeeding before document embedding gives up (S2.2.4,
    /// <c>VOYAGE_RATE_LIMIT_WAIT</c>). The clock starts at the first 429 after a success and resets on the next success.
    /// Query embeddings use the much shorter <see cref="VoyageEmbeddingProvider.QueryRateLimitWait"/>.
    /// </summary>
    public int RateLimitWaitMinutes { get; set; } = 10;
}
