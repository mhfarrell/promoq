using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace ProMoq.Web.Ai;

/// <summary>Voyage AI couldn't embed a request. The message carries the status, never the key or the texts.</summary>
public sealed class EmbeddingProviderException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// <see cref="IEmbeddingProvider"/> on Voyage AI's embeddings API (D1), as a typed <see cref="HttpClient"/>.
/// Splits the input into requests within <see cref="EmbeddingOptions.MaxTextsPerRequest"/> and
/// <see cref="EmbeddingOptions.MaxTokensPerRequest"/>, paces them with <see cref="VoyageRequestPacer"/>, and retries
/// 429 and 5xx answers with backoff, honouring <c>Retry-After</c> when Voyage sends it. Anything else, or running out
/// of attempts, throws: the caller decides what a failed call means (S2.2.2 retries the batch once). The response is
/// untrusted: it's checked for count, order and vector size before it's returned.
/// </summary>
public sealed partial class VoyageEmbeddingProvider : IEmbeddingProvider
{
    public const string BaseAddress = "https://api.voyageai.com/v1/";

    /// <summary>Attempts per request when Voyage answers 429 or 5xx: waits of 2, 4, 8, 16 and 32 s cover a rate-limit minute.</summary>
    public const int MaxAttempts = 6;

    /// <summary>Longest single wait, whatever <c>Retry-After</c> says.</summary>
    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(2);

    // Voyage averages about 5 characters per token; dense or numeric text runs lower, so estimate high.
    private const int CharsPerTokenEstimate = 3;

    // The retrieval prompt Voyage prepends for input_type, plus margin.
    private const int TokensPerTextOverhead = 16;

    private const int MaxErrorDetailLength = 300;

    private readonly HttpClient _http;
    private readonly EmbeddingOptions _options;
    private readonly VoyageRequestPacer _pacer;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<VoyageEmbeddingProvider> _logger;

    public VoyageEmbeddingProvider(
        HttpClient http,
        IOptions<EmbeddingOptions> options,
        VoyageRequestPacer pacer,
        TimeProvider timeProvider,
        ILogger<VoyageEmbeddingProvider> logger)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(options);
        _http = http;
        _options = options.Value;
        _pacer = pacer;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<IReadOnlyList<float[]>> EmbedAsync(
        IReadOnlyList<string> texts, EmbeddingInputType inputType, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (texts.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("Every text to embed must be non-empty.", nameof(texts));
        }

        var vectors = new List<float[]>(texts.Count);
        foreach (var (batch, tokens) in Batches(texts))
        {
            await _pacer.WaitAsync(tokens, cancellationToken);
            vectors.AddRange(await SendAsync(batch, inputType, cancellationToken));
        }

        return vectors;
    }

    /// <summary>A conservative token estimate for one text (Voyage counts on its side; this only sizes requests).</summary>
    public static int EstimateTokens(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return (text.Length + CharsPerTokenEstimate - 1) / CharsPerTokenEstimate + TokensPerTextOverhead;
    }

    private IEnumerable<(List<string> Texts, int Tokens)> Batches(IReadOnlyList<string> texts)
    {
        var maxTexts = Math.Clamp(_options.MaxTextsPerRequest, 1, EmbeddingOptions.VoyageMaxTextsPerRequest);

        // A request can't be larger than a minute's allowance, or the pacer could never fit it.
        var maxTokens = Math.Max(1, Math.Min(_options.MaxTokensPerRequest, _options.TokensPerMinute));

        var batch = new List<string>();
        var batchTokens = 0;
        foreach (var text in texts)
        {
            var tokens = EstimateTokens(text);
            if (batch.Count > 0 && (batch.Count == maxTexts || batchTokens + tokens > maxTokens))
            {
                yield return (batch, batchTokens);
                batch = [];
                batchTokens = 0;
            }

            batch.Add(text);
            batchTokens += tokens;
        }

        if (batch.Count > 0)
        {
            yield return (batch, batchTokens);
        }
    }

    private async Task<IReadOnlyList<float[]>> SendAsync(
        List<string> texts, EmbeddingInputType inputType, CancellationToken cancellationToken)
    {
        var body = new VoyageRequest(
            texts,
            _options.Model,
            inputType == EmbeddingInputType.Query ? "query" : "document",
            _options.Dimensions);

        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "embeddings")
            {
                Content = JsonContent.Create(body),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);

            using var response = await _http.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return await ReadVectorsAsync(response, texts.Count, cancellationToken);
            }

            var status = (int)response.StatusCode;
            if (IsTransient(response.StatusCode) && attempt < MaxAttempts)
            {
                var delay = RetryDelay(response, attempt);
                LogRetry(_logger, status, delay.TotalSeconds, attempt, MaxAttempts);
                await Task.Delay(delay, _timeProvider, cancellationToken);
                continue;
            }

            var detail = await ErrorDetailAsync(response, cancellationToken);
            throw new EmbeddingProviderException(
                $"Voyage AI answered {status} ({response.ReasonPhrase}) after {attempt} attempt(s). {detail}".TrimEnd());
        }
    }

    private static bool IsTransient(HttpStatusCode status) =>
        status is HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;

    /// <summary><c>Retry-After</c> (seconds or a date) when present, otherwise 2, 4, 8... seconds; never above the cap.</summary>
    private TimeSpan RetryDelay(HttpResponseMessage response, int attempt)
    {
        var retryAfter = response.Headers.RetryAfter;
        TimeSpan? requested = retryAfter?.Delta
            ?? (retryAfter?.Date is { } date ? date - _timeProvider.GetUtcNow() : null);

        var delay = requested ?? FirstRetryDelay * Math.Pow(2, attempt - 1);
        if (delay < TimeSpan.Zero)
        {
            delay = TimeSpan.Zero;
        }

        return delay > MaxRetryDelay ? MaxRetryDelay : delay;
    }

    private async Task<IReadOnlyList<float[]>> ReadVectorsAsync(
        HttpResponseMessage response, int expectedCount, CancellationToken cancellationToken)
    {
        VoyageResponse? parsed;
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            parsed = await JsonSerializer.DeserializeAsync<VoyageResponse>(stream, cancellationToken: cancellationToken);
        }
        catch (JsonException ex)
        {
            throw new EmbeddingProviderException("Voyage AI returned a response that isn't valid JSON.", ex);
        }

        var data = parsed?.Data
            ?? throw new EmbeddingProviderException("Voyage AI returned a response without embeddings.");
        if (data.Count != expectedCount)
        {
            throw new EmbeddingProviderException(
                $"Voyage AI returned {data.Count} embeddings for {expectedCount} texts.");
        }

        // Each embedding says which input it belongs to; every index must appear exactly once.
        var vectors = new float[expectedCount][];
        foreach (var item in data)
        {
            if (item.Index < 0 || item.Index >= expectedCount || vectors[item.Index] is not null || item.Embedding is null)
            {
                throw new EmbeddingProviderException("Voyage AI returned embeddings with missing or repeated indexes.");
            }

            vectors[item.Index] = item.Embedding;
        }

        try
        {
            EmbeddingChecks.EnsureValid(vectors, expectedCount, _options.Dimensions);
        }
        catch (InvalidDataException ex)
        {
            throw new EmbeddingProviderException("Voyage AI returned unusable embeddings: " + ex.Message, ex);
        }

        return vectors;
    }

    /// <summary>A short excerpt of Voyage's error body, with the key removed should it ever be echoed.</summary>
    private async Task<string> ErrorDetailAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string body;
        try
        {
            body = await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (HttpRequestException)
        {
            return string.Empty;
        }

        if (!string.IsNullOrEmpty(_options.ApiKey))
        {
            body = body.Replace(_options.ApiKey, "[redacted]", StringComparison.Ordinal);
        }

        body = body.ReplaceLineEndings(" ").Trim();
        return body.Length > MaxErrorDetailLength ? body[..MaxErrorDetailLength] + "..." : body;
    }

    [LoggerMessage(EventId = 1100, Level = LogLevel.Warning,
        Message = "Voyage AI answered {Status}; retrying in {DelaySeconds} s (attempt {Attempt} of {MaxAttempts})")]
    private static partial void LogRetry(ILogger logger, int status, double delaySeconds, int attempt, int maxAttempts);

    private sealed record VoyageRequest(
        [property: JsonPropertyName("input")] IReadOnlyList<string> Input,
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("input_type")] string InputType,
        [property: JsonPropertyName("output_dimension")] int OutputDimension);

    private sealed record VoyageResponse([property: JsonPropertyName("data")] List<VoyageEmbedding>? Data);

    private sealed record VoyageEmbedding(
        [property: JsonPropertyName("embedding")] float[]? Embedding,
        [property: JsonPropertyName("index")] int Index);
}
