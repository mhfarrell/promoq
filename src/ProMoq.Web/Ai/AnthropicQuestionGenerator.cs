using System.Text;
using Anthropic;
using Anthropic.Core;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Options;

namespace ProMoq.Web.Ai;

/// <summary>
/// Claude couldn't produce a usable answer: an API error, a refusal, a reply cut off at <c>max_tokens</c>, or output
/// that can't be parsed. The caller retries once, then skips the question (S3.2.1 AC4). The message never carries the
/// key, the prompt or the model's text.
/// </summary>
public sealed class QuestionGenerationException(
    string message, Exception? innerException = null, GenerationFailureCause cause = GenerationFailureCause.Other)
    : Exception(message, innerException)
{
    /// <summary>Why the call failed, when it's a cause the student can act on (S3.2.5); otherwise Other.</summary>
    public GenerationFailureCause Cause { get; } = cause;
}

/// <summary>
/// <see cref="IQuestionGenerator"/> on Claude, through the official Anthropic SDK (D2, D5). Prompts come from
/// <see cref="ClaudePrompts"/> (passages only as escaped data, S3.2.2 AC1), replies are constrained by structured
/// outputs and parsed by <see cref="ClaudeOutput"/> (S3.2.1 AC1), and only IDs and counts are logged (S3.2.2 AC3).
/// A singleton: it holds no HTTP state, and takes a pooled <see cref="HttpClient"/> from the factory for each call.
/// </summary>
public sealed partial class AnthropicQuestionGenerator : IQuestionGenerator
{
    /// <summary>The named <see cref="HttpClient"/> the SDK sends through.</summary>
    public const string HttpClientName = "Anthropic";

    /// <summary>
    /// Server-side refusal fallback: on a safety-classifier decline the API re-runs the request on the model
    /// Anthropic recommends for that category, inside the same call, so a false positive doesn't fail the question.
    /// The scalar <c>"default"</c> form needs this header (the array form needs <c>-2026-06-01</c>, and mixing them is
    /// a 400). A request whose fallback also declines still ends in <c>stop_reason</c> refusal, which throws.
    /// </summary>
    public const string FallbackBeta = "server-side-fallback-2026-07-01";

    private const string Generate = "generate";
    private const string Check = "check";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly LlmOptions _options;
    private readonly ILogger<AnthropicQuestionGenerator> _logger;

    public AnthropicQuestionGenerator(
        IHttpClientFactory httpClientFactory, IOptions<LlmOptions> options, ILogger<AnthropicQuestionGenerator> logger)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;

        // Never let the SDK fall back to ANTHROPIC_API_KEY or a profile: the configured key is the only one used.
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            throw new AiConfigurationException(
                "LLM_PROVIDER is Anthropic but LLM_API_KEY is empty. Startup validation should have stopped the app before this point.");
        }
    }

    public async Task<GeneratedQuestion> GenerateAsync(IReadOnlyList<SourcePassage> passages, CancellationToken cancellationToken)
    {
        var userMessage = ClaudePrompts.GenerationUserMessage(passages);
        var request = BuildRequest(ClaudePrompts.GenerationSystemPrompt, userMessage, ClaudeOutput.QuestionSchema);

        var (text, response) = await SendAsync(request, Generate, cancellationToken);
        var question = Parse(() => ClaudeOutput.ParseQuestion(text), Generate, response);

        LogGenerated(_logger, passages.Count, question.CitedPassageIds.Count, response.ID, ServedModel(response),
            response.Usage.InputTokens, response.Usage.OutputTokens);
        return question;
    }

    public async Task<QuestionCheck> CheckAsync(
        GeneratedQuestion question, IReadOnlyList<SourcePassage> citedPassages, CancellationToken cancellationToken)
    {
        var userMessage = ClaudePrompts.CheckUserMessage(question, citedPassages);
        var request = BuildRequest(ClaudePrompts.CheckSystemPrompt, userMessage, ClaudeOutput.CheckSchema);

        var (text, response) = await SendAsync(request, Check, cancellationToken);
        var check = Parse(() => ClaudeOutput.ParseCheck(text), Check, response);

        LogChecked(_logger, check.Passed, citedPassages.Count, response.ID, ServedModel(response),
            response.Usage.InputTokens, response.Usage.OutputTokens);
        return check;
    }

    /// <summary>
    /// One user turn after the system prompt. No temperature (sampling parameters are rejected on this model), no
    /// thinking setting (it can't be disabled; effort controls it), no tools or prefill (forced tool choice and
    /// prefill are 400s): structured outputs shape the reply instead.
    /// </summary>
    private MessageCreateParams BuildRequest(
        string systemPrompt, string userMessage, IReadOnlyDictionary<string, System.Text.Json.JsonElement> schema) =>
        new()
        {
            Model = _options.Model.Trim(),
            MaxTokens = _options.MaxTokens,
            System = systemPrompt,
            Messages = [new BetaUserMessageParam { Content = userMessage }],
            OutputConfig = new BetaOutputConfig
            {
                Effort = ToEffort(_options.Effort),
                Format = new BetaJsonOutputFormat { Schema = schema.ToDictionary(p => p.Key, p => p.Value) },
            },
            Fallbacks = new Default(),
            Betas = [FallbackBeta],
        };

    private async Task<(string Text, BetaMessage Response)> SendAsync(
        MessageCreateParams request, string operation, CancellationToken cancellationToken)
    {
        BetaMessage response;
        try
        {
            using var client = new AnthropicClient
            {
                // Explicit, so ANTHROPIC_BASE_URL in the host's environment can't send the key somewhere else.
                BaseUrl = EnvironmentUrl.Production,
                ApiKey = _options.ApiKey,
                HttpClient = _httpClientFactory.CreateClient(HttpClientName),
                MaxRetries = _options.MaxRetries,
                Timeout = TimeSpan.FromSeconds(_options.RequestTimeoutSeconds),

                // No SDK spans: ANTHROPIC_OPEN_TELEMETRY_* variables could otherwise switch on prompt and reply capture.
                OpenTelemetry = false,
            };
            response = await client.Beta.Messages.Create(request, cancellationToken);
        }
        catch (AnthropicException ex) when (!cancellationToken.IsCancellationRequested)
        {
            int? statusCode = ex is AnthropicApiException api ? (int)api.StatusCode : null;
            var status = statusCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "no response";
            var (errorType, apiMessage) = ex is AnthropicServiceException service ? ErrorOf(service) : (null, null);
            var cause = ClaudeErrors.Classify(statusCode, errorType, apiMessage);

            // Anthropic's message is API text (never the prompt, the reply or the key), so it's logged, cut to length.
            LogApiFailed(_logger, operation, status, errorType ?? "none", ClaudeErrors.ForLog(apiMessage), ex.GetType().Name);
            throw new QuestionGenerationException(
                $"The Claude API call failed ({ex.GetType().Name}, status {status}, {errorType ?? "no error type"}).", ex, cause);
        }
        catch (Exception ex) when (ex is (OperationCanceledException or HttpRequestException) && !cancellationToken.IsCancellationRequested)
        {
            // The SDK's own timeout, after its retries, surfaces as a TaskCanceledException. The caller didn't cancel,
            // so it's a failed call to retry or skip, not a shutdown.
            var reason = ex is OperationCanceledException ? "timed out" : "no response";
            LogApiFailed(_logger, operation, reason, "none", "none", ex.GetType().Name);
            throw new QuestionGenerationException($"The Claude API call failed ({reason}).", ex);
        }

        var stopReason = response.StopReason?.Raw() ?? "none";
        if (stopReason != "end_turn")
        {
            var problem = stopReason switch
            {
                "refusal" => $"Claude declined the request (stop reason refusal, category {RefusalCategory(response)})",
                "max_tokens" => "the reply was cut off at max_tokens",
                _ => $"the reply stopped early (stop reason {stopReason})",
            };
            LogUnusable(_logger, operation, problem, response.ID);
            throw new QuestionGenerationException($"Claude's {operation} reply can't be used: {problem}.");
        }

        return (ReplyText(response), response);
    }

    private T Parse<T>(Func<T> parse, string operation, BetaMessage response)
    {
        try
        {
            return parse();
        }
        catch (QuestionGenerationException ex)
        {
            LogUnusable(_logger, operation, ex.Message, response.ID);
            throw;
        }
    }

    /// <summary>
    /// The reply's text blocks after the last fallback marker, joined (thinking blocks are skipped). After a
    /// server-side fallback, only the fallback model's text is the answer.
    /// </summary>
    private static string ReplyText(BetaMessage response)
    {
        var text = new StringBuilder();
        foreach (var block in response.Content)
        {
            if (block.TryPickFallback(out _))
            {
                text.Clear();
            }
            else if (block.TryPickText(out var textBlock))
            {
                text.Append(textBlock.Text);
            }
        }

        return text.ToString();
    }

    private static string RefusalCategory(BetaMessage response)
    {
        var category = response.StopDetails?.Category?.Raw();
        return string.IsNullOrWhiteSpace(category) ? "unknown" : category;
    }

    /// <summary>
    /// Anthropic's <c>error.type</c> (raw, so a type this SDK version doesn't know still shows) and
    /// <c>error.message</c>; either is null when the body doesn't carry it.
    /// </summary>
    private static (string? Type, string? Message) ErrorOf(AnthropicServiceException ex)
    {
        string? type;
        try
        {
            type = ex.Type?.Raw();
        }
        catch (Exception e) when (e is AnthropicException or InvalidOperationException or System.Text.Json.JsonException)
        {
            type = null;
        }

        string? message;
        try
        {
            message = ex.ApiMessage;
        }
        catch (Exception e) when (e is AnthropicException or InvalidOperationException or System.Text.Json.JsonException)
        {
            message = null;
        }

        return (string.IsNullOrWhiteSpace(type) ? null : type, message);
    }

    private static string ServedModel(BetaMessage response) => response.Model.Raw() ?? "unknown";

    private static Effort ToEffort(string? effort) => effort?.Trim().ToLowerInvariant() switch
    {
        "low" => Effort.Low,
        "medium" => Effort.Medium,
        "high" => Effort.High,
        "xhigh" => Effort.Xhigh,
        "max" => Effort.Max,
        _ => throw new AiConfigurationException(
            $"LLM_EFFORT must be one of {string.Join(", ", LlmOptions.Efforts)}. Startup validation should have stopped the app before this point."),
    };

    [LoggerMessage(EventId = 3200, Level = LogLevel.Information,
        Message = "Claude generated a question from {PassageCount} passages citing {CitedCount} (message {MessageId}, model {Model}, {InputTokens} input and {OutputTokens} output tokens)")]
    private static partial void LogGenerated(
        ILogger logger, int passageCount, int citedCount, string messageId, string model, long inputTokens, long outputTokens);

    [LoggerMessage(EventId = 3201, Level = LogLevel.Information,
        Message = "Claude check passed: {Passed} for a question citing {CitedCount} passages (message {MessageId}, model {Model}, {InputTokens} input and {OutputTokens} output tokens)")]
    private static partial void LogChecked(
        ILogger logger, bool passed, int citedCount, string messageId, string model, long inputTokens, long outputTokens);

    [LoggerMessage(EventId = 3202, Level = LogLevel.Warning,
        Message = "Claude {Operation} reply can't be used: {Problem} (message {MessageId})")]
    private static partial void LogUnusable(ILogger logger, string operation, string problem, string messageId);

    [LoggerMessage(EventId = 3203, Level = LogLevel.Warning,
        Message = "Claude {Operation} call failed: status {Status}, error type {ApiErrorType}, message {ApiMessage} ({ExceptionType})")]
    private static partial void LogApiFailed(
        ILogger logger, string operation, string status, string apiErrorType, string apiMessage, string exceptionType);
}
