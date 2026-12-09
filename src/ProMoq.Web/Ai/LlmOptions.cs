namespace ProMoq.Web.Ai;

/// <summary>Claude settings, bound from the <c>Llm</c> section (<c>Llm__Provider</c>, ...).</summary>
public class LlmOptions
{
    public const string SectionName = "Llm";

    /// <summary><c>Fake</c> or <c>Anthropic</c>.</summary>
    public string Provider { get; set; } = "Fake";

    public string? ApiKey { get; set; }

    public string Model { get; set; } = "claude-opus-5-5";
}
