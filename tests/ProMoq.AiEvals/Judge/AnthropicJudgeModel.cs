using System.Globalization;
using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Core;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;

namespace ProMoq.AiEvals.Judge;

/// <summary>
/// Judge settings: the same key and model as the generator unless overridden (see README). The generated
/// <c>ToString</c> leaves out <see cref="ApiKey"/>, so formatting the settings (interpolation, a debugger, an assertion
/// failure message) never prints the key.
/// </summary>
public sealed record JudgeSettings(string ApiKey, string Model, int MaxTokens = 16_000, int TimeoutSeconds = 300, int MaxRetries = 2)
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append(CultureInfo.InvariantCulture,
            $"Model = {Model}, MaxTokens = {MaxTokens}, TimeoutSeconds = {TimeoutSeconds}, MaxRetries = {MaxRetries}");
        return true;
    }
}

/// <summary>
/// <see cref="IJudgeModel"/> on Claude through the Anthropic SDK, shaped like the app's own requests (structured
/// output, no temperature, no prefill, the server-side refusal fallback, explicit production base URL so environment
/// variables can't redirect the key).
/// Sends through its own named <see cref="HttpClient"/>, so the token meter can count the judge separately.
/// </summary>
public sealed class AnthropicJudgeModel(IHttpClientFactory httpClientFactory, JudgeSettings settings) : IJudgeModel
{
    public const string HttpClientName = "AiEvalJudge";

    public string Model => settings.Model;

    public async Task<string> CompleteAsync(
        string systemPrompt, string userMessage, IReadOnlyDictionary<string, JsonElement> schema, CancellationToken cancellationToken)
    {
        var request = new MessageCreateParams
        {
            Model = settings.Model,
            MaxTokens = settings.MaxTokens,
            System = systemPrompt,
            Messages = [new BetaUserMessageParam { Content = userMessage }],
            OutputConfig = new BetaOutputConfig
            {
                Effort = Effort.Medium,
                Format = new BetaJsonOutputFormat { Schema = schema.ToDictionary(p => p.Key, p => p.Value) },
            },
            // As the app does: a safety-classifier false positive on medical text is re-run on a fallback model
            // instead of ending in a refusal (which would grade the question as a fail on three checks at once).
            Fallbacks = new Default(),
            Betas = [ProMoq.Web.Ai.AnthropicQuestionGenerator.FallbackBeta],
        };

        BetaMessage response;
        try
        {
            using var client = new AnthropicClient
            {
                BaseUrl = EnvironmentUrl.Production,
                ApiKey = settings.ApiKey,
                HttpClient = httpClientFactory.CreateClient(HttpClientName),
                MaxRetries = settings.MaxRetries,
                Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds),
                OpenTelemetry = false,
            };
            response = await client.Beta.Messages.Create(request, cancellationToken);
        }
        catch (AnthropicException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new JudgeUnavailableException($"judge call failed ({ex.GetType().Name})", ex);
        }
        catch (Exception ex) when (ex is (OperationCanceledException or HttpRequestException) &&!cancellationToken.IsCancellationRequested)
        {
            throw new JudgeUnavailableException($"judge call failed ({ex.GetType().Name})", ex);
        }

        var stopReason = response.StopReason?.Raw() ?? "none";
        if (stopReason != "end_turn")
        {
            throw new JudgeUnavailableException($"judge reply unusable (stop reason {stopReason})");
        }

        var text = new StringBuilder();
        foreach (var block in response.Content)
        {
            // After a server-side fallback, only the fallback model's text is the answer.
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
}
