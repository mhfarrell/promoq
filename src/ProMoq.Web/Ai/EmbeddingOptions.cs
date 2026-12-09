namespace ProMoq.Web.Ai;

/// <summary>Voyage AI settings, bound from the <c>Embedding</c> section (<c>Embedding__Provider</c>, ...).</summary>
public class EmbeddingOptions
{
    public const string SectionName = "Embedding";

    /// <summary><c>Fake</c> or <c>Voyage</c>.</summary>
    public string Provider { get; set; } = "Fake";

    public string? ApiKey { get; set; }

    public string Model { get; set; } = "voyage-4";

    /// <summary>Must equal <see cref="Data.PassageModel.EmbeddingDimensions"/>.</summary>
    public int Dimensions { get; set; } = Data.PassageModel.EmbeddingDimensions;
}
