namespace ProMoq.Web.Ai;

/// <summary>Claude settings, bound from the <c>Llm</c> section (<c>Llm__Provider</c>, ...).</summary>
public class LlmOptions
{
    public const string SectionName = "Llm";

    /// <summary>The values <see cref="Effort"/> accepts (Claude's <c>output_config.effort</c>).</summary>
    public static IReadOnlyList<string> Efforts { get; } = ["low", "medium", "high", "xhigh", "max"];

    /// <summary>Bounds checked at startup for <see cref="MaxRetries"/>.</summary>
    public const int MaxRetriesLimit = 5;

    /// <summary>Bounds checked at startup for <see cref="MaxTokens"/> (claude-opus-5-5 allows 128K output).</summary>
    public const int MinMaxTokens = 1_024;

    public const int MaxMaxTokens = 128_000;

    /// <summary><c>Fake</c> or <c>Anthropic</c>.</summary>
    public string Provider { get; set; } = "Fake";

    public string? ApiKey { get; set; }

    public string Model { get; set; } = "claude-opus-5-5";

    /// <summary>
    /// How much Claude thinks (<c>LLM_EFFORT</c>): one of <see cref="Efforts"/>. Thinking can't be turned off on
    /// claude-opus-5-5, so effort is the one control of depth, latency and cost. Sent on every request, so a change
    /// in the model's own default can't silently change the questions.
    /// </summary>
    public string Effort { get; set; } = "medium";

    /// <summary>
    /// Transport retries inside the Anthropic SDK, per call. The SDK retries only failures that clear on their own
    /// and that no prompt change fixes: connection errors, its own timeout, 408, 409, 429 and 5xx (529 overloaded
    /// included), with a short exponential backoff that honours the API's retry-after. That is separate from the
    /// pipeline's "retry once" (S3.2.1 AC4), which covers what is left: invalid output, refusals and other API
    /// errors. 2 (the SDK's own default, set here on purpose) rides out a rate-limit or overload blip without
    /// failing the question, and bounds one question at (1 + 2) x 2 = 6 HTTP attempts. Failed 429 and 5xx attempts
    /// produce no tokens; a timed-out attempt may still be billed, so <see cref="RequestTimeoutSeconds"/> is generous.
    /// </summary>
    public int MaxRetries { get; set; } = 2;

    /// <summary>
    /// Longest single attempt, in seconds, enforced by the SDK (retries get their own). Sized for
    /// <see cref="MaxTokens"/> of thinking plus answer at Opus speed, so a slow but valid answer isn't cut off and paid
    /// for twice.
    /// </summary>
    public int RequestTimeoutSeconds { get; set; } = 300;

    /// <summary>
    /// <c>max_tokens</c> per request. Thinking counts toward it, so it is far above the few hundred tokens a question
    /// needs; a reply cut off here (<c>stop_reason</c> max_tokens) is invalid output.
    /// </summary>
    public int MaxTokens { get; set; } = 16_000;
}
