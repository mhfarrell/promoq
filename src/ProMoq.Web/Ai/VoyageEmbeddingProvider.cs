using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace ProMoq.Web.Ai;

/// <summary>Voyage AI couldn't embed a request. The message carries the status, never the key or the texts.</summary>
public class EmbeddingProviderException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// Voyage AI's rate limit can't be waited out (S2.2.4): either 429s went on for the whole rate-limit window
/// (<see cref="EmbeddingOptions.RateLimitWaitMinutes"/>) with no request succeeding, or a 429 said the account has no
/// payment method while the configured pacing is above its reduced limits, which fails at once. The message holds
/// Voyage's own text, for the logs only: show users a fixed message instead. Not worth retrying.
/// </summary>
public sealed class EmbeddingRateLimitedException(bool noPaymentMethod, string message, bool failedFast = false)
    : EmbeddingProviderException(message)
{
    /// <summary>Voyage said the account has no payment method, so it runs on reduced limits.</summary>
    public bool NoPaymentMethod { get; } = noPaymentMethod;

    /// <summary>
    /// It failed at the first 429 (no payment method, configured pacing above the stated limits) rather than after
    /// waiting out the whole window.
    /// </summary>
    public bool FailedFast { get; } = failedFast;
}

/// <summary>
/// <see cref="IEmbeddingProvider"/> on Voyage AI's embeddings API (D1), as a typed <see cref="HttpClient"/>.
/// Splits the input into requests within <see cref="EmbeddingOptions.MaxTextsPerRequest"/>, the per-request token cap
/// and the pacer's tokens per minute, and paces every request with <see cref="VoyageRequestPacer"/>.
/// <para>
/// A 429 is usually a wait, not a failure (S2.2.4): it slows the pacer (to the limits Voyage states, when it states
/// them), waits for <c>Retry-After</c> but at least the backoff, and re-forms the request within the new limits. It
/// throws <see cref="EmbeddingRateLimitedException"/> only when 429s go on for
/// <see cref="EmbeddingOptions.RateLimitWaitMinutes"/> with no request succeeding, or at once when a 429 says the
/// account has no payment method and the configured pacing is above the limits Voyage states (the user can add a
/// payment method or lower the pacing, which beats crawling for hours). A 5xx is retried with backoff up to
/// <see cref="MaxAttempts"/>; anything else throws at once. The caller decides what a failed call means (S2.2.2
/// retries the batch once). The response is untrusted: it's checked for count, order and vector size before it's
/// returned, and error text is parsed defensively.
/// </para>
/// </summary>
public sealed partial class VoyageEmbeddingProvider : IEmbeddingProvider
{
    public const string BaseAddress = "https://api.voyageai.com/v1/";

    /// <summary>Attempts per request when Voyage answers 5xx: waits of 2, 4, 8, 16 and 32 s. 429s don't count (S2.2.4).</summary>
    public const int MaxAttempts = 6;

    /// <summary>Longest single wait, whatever <c>Retry-After</c> says.</summary>
    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(2);

    // 2 s doubled 5 times passes the 60 s cap; a higher exponent would only risk overflowing TimeSpan.
    private const int MaxBackoffDoublings = 6;

    // Voyage averages about 5 characters per token; dense or numeric text runs lower, so estimate high.
    private const int CharsPerTokenEstimate = 3;

    // The retrieval prompt Voyage prepends for input_type, plus margin.
    private const int TokensPerTextOverhead = 16;

    private const int MaxErrorDetailLength = 300;

    // An error body is read for its detail only: anything past this is dropped before it's parsed.
    private const int MaxErrorBodyLength = 8_192;

    private readonly HttpClient _http;
    private readonly EmbeddingOptions _options;
    private readonly VoyageRequestPacer _pacer;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<VoyageEmbeddingProvider> _logger;
    private readonly TimeSpan _rateLimitWait;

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
        _rateLimitWait = TimeSpan.FromMinutes(
            Math.Clamp(_options.RateLimitWaitMinutes, 1, EmbeddingOptions.MaxRateLimitWaitMinutes));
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
        var rateLimit = new RateLimitStreak();
        var failedAttempts = 0;
        var next = 0;
        while (next < texts.Count)
        {
            // Sized from the pacer's current limits, so after a 429 has lowered them the request re-forms smaller.
            var (count, tokens) = NextBatch(texts, next);
            await _pacer.WaitAsync(tokens, cancellationToken);

            using var request = CreateRequest(texts, next, count, inputType);
            using var response = await _http.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                vectors.AddRange(await ReadVectorsAsync(response, count, cancellationToken));
                next += count;
                failedAttempts = 0;
                rateLimit.Reset();
                continue;
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                await WaitOutRateLimitAsync(response, rateLimit, cancellationToken);
                continue;
            }

            failedAttempts++;
            var status = (int)response.StatusCode;
            if (IsTransient(response.StatusCode) && failedAttempts < MaxAttempts)
            {
                var delay = RetryDelay(response, failedAttempts);
                LogRetry(_logger, status, delay.TotalSeconds, failedAttempts, MaxAttempts);
                await Task.Delay(delay, _timeProvider, cancellationToken);
                continue;
            }

            var detail = Excerpt(await ReadErrorBodyAsync(response, cancellationToken));
            throw new EmbeddingProviderException(
                $"Voyage AI answered {status} ({response.ReasonPhrase}) after {failedAttempts} attempt(s). {detail}".TrimEnd());
        }

        return vectors;
    }

    /// <summary>A conservative token estimate for one text (Voyage counts on its side; this only sizes requests).</summary>
    public static int EstimateTokens(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return (text.Length + CharsPerTokenEstimate - 1) / CharsPerTokenEstimate + TokensPerTextOverhead;
    }

    /// <summary>
    /// A limit Voyage states in its error text, such as <c>3 RPM</c> or <c>10K TPM</c> (S2.2.4). Null when it isn't
    /// there or can't be read. The text is untrusted: the match is bounded and the value must fit an int.
    /// </summary>
    public static int? StatedLimit(string detail, string unit)
    {
        ArgumentNullException.ThrowIfNull(detail);
        var pattern = unit switch
        {
            "RPM" => RequestsPerMinutePattern(),
            "TPM" => TokensPerMinutePattern(),
            _ => throw new ArgumentOutOfRangeException(nameof(unit), "Use RPM or TPM."),
        };

        Match match;
        try
        {
            match = pattern.Match(detail);
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }

        if (!match.Success || !decimal.TryParse(
                match.Groups["value"].Value.Replace(",", string.Empty, StringComparison.Ordinal),
                NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
        {
            return null;
        }

        value *= match.Groups["scale"].Value.ToUpperInvariant() switch
        {
            "K" => 1_000m,
            "M" => 1_000_000m,
            _ => 1m,
        };
        return value is >= 1 and <= int.MaxValue ? (int)value : null;
    }

    /// <summary>The next request from <paramref name="start"/>: within the text cap, the token cap and the pacer's TPM.</summary>
    private (int Count, int Tokens) NextBatch(IReadOnlyList<string> texts, int start)
    {
        var maxTexts = Math.Clamp(_options.MaxTextsPerRequest, 1, EmbeddingOptions.VoyageMaxTextsPerRequest);

        // A request can't be larger than a minute's allowance, or the pacer could never fit it and Voyage would refuse it.
        var maxTokens = Math.Max(1, Math.Min(_options.MaxTokensPerRequest, _pacer.TokensPerMinute));

        var count = 0;
        var tokens = 0;
        for (var i = start; i < texts.Count; i++)
        {
            var textTokens = EstimateTokens(texts[i]);
            if (count > 0 && (count == maxTexts || tokens + textTokens > maxTokens))
            {
                break;
            }

            count++;
            tokens += textTokens;
        }

        return (count, tokens);
    }

    private HttpRequestMessage CreateRequest(IReadOnlyList<string> texts, int start, int count, EmbeddingInputType inputType)
    {
        var input = new List<string>(count);
        for (var i = start; i < start + count; i++)
        {
            input.Add(texts[i]);
        }

        var body = new VoyageRequest(
            input,
            _options.Model,
            inputType == EmbeddingInputType.Query ? "query" : "document",
            _options.Dimensions);
        var request = new HttpRequestMessage(HttpMethod.Post, "embeddings") { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        return request;
    }

    /// <summary>
    /// S2.2.4: slows the pacer (to the limits Voyage states, when it does), then waits for <c>Retry-After</c> but at
    /// least the backoff, never past the end of the window. Throws <see cref="EmbeddingRateLimitedException"/> once 429s
    /// have gone on for the whole window with no request succeeding, or at once, with the pacer untouched, when the 429
    /// says the account has no payment method and the configured pacing is above the limits Voyage states. Voyage's
    /// text goes to the logs and the exception only.
    /// </summary>
    private async Task WaitOutRateLimitAsync(
        HttpResponseMessage response, RateLimitStreak streak, CancellationToken cancellationToken)
    {
        var detail = RateLimitDetail(await ReadErrorBodyAsync(response, cancellationToken));
        var statedRequests = StatedLimit(detail, "RPM");
        var statedTokens = StatedLimit(detail, "TPM");

        if (MentionsPaymentMethod(detail) && PacingIsAbove(statedRequests, statedTokens))
        {
            var (configuredRequests, configuredTokens) = ConfiguredPacing();
            LogNoPaymentMethod(_logger, configuredRequests, configuredTokens, Excerpt(detail));
            throw new EmbeddingRateLimitedException(
                noPaymentMethod: true,
                string.Create(CultureInfo.InvariantCulture,
                    $"Voyage AI answered 429: the account has no payment method, and the configured pacing ({configuredRequests} requests and {configuredTokens} tokens a minute) is above its limits. {Excerpt(detail)}")
                    .TrimEnd(),
                failedFast: true);
        }

        var elapsed = streak.Record(_timeProvider.GetUtcNow(), detail);
        var (requestsPerMinute, tokensPerMinute) = _pacer.SlowDown(statedRequests, statedTokens);

        if (elapsed >= _rateLimitWait)
        {
            throw new EmbeddingRateLimitedException(
                streak.NoPaymentMethod,
                string.Create(CultureInfo.InvariantCulture,
                    $"Voyage AI answered 429 {streak.Count} time(s) over {elapsed.TotalMinutes:0.#} min with no request succeeding. {Excerpt(detail)}")
                    .TrimEnd());
        }

        // Retry-After, but never less than the backoff, so "Retry-After: 0" can't make the retries hammer Voyage.
        var remaining = _rateLimitWait - elapsed;
        var delay = RetryDelay(response, streak.Count);
        var floor = Backoff(streak.Count);
        if (delay < floor)
        {
            delay = floor;
        }

        if (delay > remaining)
        {
            delay = remaining;
        }

        LogRateLimited(_logger, delay.TotalSeconds, remaining.TotalSeconds, requestsPerMinute, tokensPerMinute, Excerpt(detail));
        await Task.Delay(delay, _timeProvider, cancellationToken);
    }

    private static bool IsTransient(HttpStatusCode status) =>
        status is HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;

    /// <summary>
    /// S2.2.4: a 429 that says the account has no payment method (Voyage's wording when it applies reduced limits).
    /// </summary>
    private static bool MentionsPaymentMethod(string detail) =>
        detail.Contains("payment method", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether the configured pacing asks for more than Voyage's stated limits (or, when a figure isn't stated, more
    /// than Voyage's lowest published one). Compares the configuration, never the pacer's current limits.
    /// </summary>
    private bool PacingIsAbove(int? statedRequestsPerMinute, int? statedTokensPerMinute)
    {
        var (requests, tokens) = ConfiguredPacing();
        return requests > (statedRequestsPerMinute ?? VoyageRequestPacer.LowestRequestsPerMinute)
            || tokens > (statedTokensPerMinute ?? VoyageRequestPacer.LowestTokensPerMinute);
    }

    /// <summary>The configured pacing, with the pacer's minimum of 1.</summary>
    private (int RequestsPerMinute, int TokensPerMinute) ConfiguredPacing() =>
        (Math.Max(1, _options.RequestsPerMinute), Math.Max(1, _options.TokensPerMinute));

    /// <summary><c>Retry-After</c> (seconds or a date) when present, otherwise the backoff; never above the cap.</summary>
    private TimeSpan RetryDelay(HttpResponseMessage response, int attempt)
    {
        var retryAfter = response.Headers.RetryAfter;
        TimeSpan? requested = retryAfter?.Delta
            ?? (retryAfter?.Date is { } date ? date - _timeProvider.GetUtcNow() : null);

        var delay = requested ?? Backoff(attempt);
        if (delay < TimeSpan.Zero)
        {
            delay = TimeSpan.Zero;
        }

        return delay > MaxRetryDelay ? MaxRetryDelay : delay;
    }

    /// <summary>2, 4, 8... seconds for attempt 1, 2, 3...; never above the cap, and safe for any attempt number.</summary>
    private static TimeSpan Backoff(int attempt)
    {
        var delay = FirstRetryDelay * Math.Pow(2, Math.Clamp(attempt - 1, 0, MaxBackoffDoublings));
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

    /// <summary>Voyage's error body, with the key removed should it ever be echoed, cut to a bounded length.</summary>
    private async Task<string> ReadErrorBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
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

        body = Redact(body);
        return body.Length > MaxErrorBodyLength ? body[..MaxErrorBodyLength] : body;
    }

    /// <summary>The <c>detail</c> string of a JSON error body (Voyage's format), otherwise the body as it is.</summary>
    private string RateLimitDetail(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("detail", out var detail)
                && detail.ValueKind == JsonValueKind.String)
            {
                // Redacted again: JSON escapes could have hidden the key from the check on the raw body.
                return Redact(detail.GetString() ?? string.Empty);
            }
        }
        catch (JsonException)
        {
            // Not JSON: use the text as it is.
        }

        return body;
    }

    private string Redact(string text) =>
        string.IsNullOrEmpty(_options.ApiKey) ? text : text.Replace(_options.ApiKey, "[redacted]", StringComparison.Ordinal);

    /// <summary>One line of error text, short enough for a log entry or an exception message.</summary>
    private static string Excerpt(string text)
    {
        text = text.ReplaceLineEndings(" ").Trim();
        return text.Length > MaxErrorDetailLength ? text[..MaxErrorDetailLength] + "..." : text;
    }

    [GeneratedRegex(@"(?<value>\d[\d,]{0,15}(?:\.\d{1,3})?)\s?(?<scale>[KM])?\s?RPM\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex RequestsPerMinutePattern();

    [GeneratedRegex(@"(?<value>\d[\d,]{0,15}(?:\.\d{1,3})?)\s?(?<scale>[KM])?\s?TPM\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex TokensPerMinutePattern();

    [LoggerMessage(EventId = 1100, Level = LogLevel.Warning,
        Message = "Voyage AI answered {Status}; retrying in {DelaySeconds} s (attempt {Attempt} of {MaxAttempts})")]
    private static partial void LogRetry(ILogger logger, int status, double delaySeconds, int attempt, int maxAttempts);

    [LoggerMessage(EventId = 1101, Level = LogLevel.Warning,
        Message = "Voyage AI answered 429 (rate limited); retrying in {DelaySeconds} s, giving up if 429s go on for {RemainingSeconds} s more. " +
            "Pacing is now {RequestsPerMinute} requests and {TokensPerMinute} estimated tokens a minute. Voyage said: {Detail}")]
    private static partial void LogRateLimited(
        ILogger logger, double delaySeconds, double remainingSeconds, int requestsPerMinute, int tokensPerMinute, string detail);

    [LoggerMessage(EventId = 1102, Level = LogLevel.Warning,
        Message = "Voyage AI answered 429 saying the account has no payment method, and the configured pacing ({RequestsPerMinute} requests " +
            "and {TokensPerMinute} estimated tokens a minute) is above its limits; failing now instead of waiting. Voyage said: {Detail}")]
    private static partial void LogNoPaymentMethod(ILogger logger, int requestsPerMinute, int tokensPerMinute, string detail);

    /// <summary>The 429s since the last successful request: when they started, how many, and what Voyage said.</summary>
    private sealed class RateLimitStreak
    {
        private DateTimeOffset? _since;

        public int Count { get; private set; }

        public bool NoPaymentMethod { get; private set; }

        /// <summary>Counts a 429 and returns how long the streak has lasted.</summary>
        public TimeSpan Record(DateTimeOffset now, string detail)
        {
            _since ??= now;
            Count++;
            NoPaymentMethod |= MentionsPaymentMethod(detail);
            return now - _since.Value;
        }

        public void Reset()
        {
            _since = null;
            Count = 0;
            NoPaymentMethod = false;
        }
    }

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
