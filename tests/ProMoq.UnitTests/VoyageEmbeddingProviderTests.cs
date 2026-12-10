using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Moq.Protected;
using ProMoq.Tests.Shared;
using ProMoq.Web.Ai;

namespace ProMoq.UnitTests;

[Trait("Story", "S2.2.2 AC1 AC2")]
public class VoyageEmbeddingProviderTests
{
    private const int Dimensions = 4;

    // Generated at run time so no key-like literal sits in the source.
    private readonly string _apiKey = Guid.NewGuid().ToString("N");
    private readonly List<Captured> _requests = [];
    private readonly InstantTimeProvider _time = new();
    private readonly Mock<HttpMessageHandler> _handler = new();

    // The pacer of the provider last built by Create.
    private VoyageRequestPacer _pacer = null!;

    // Voyage's 429 for an account with no payment method (live run, 9 Dec 2026), cut after the limits.
    private const string NoPaymentMethodBody =
        "{\"detail\":\"You have not yet added your payment method in the billing page and will have reduced rate limits of 3 RPM and 10K TPM.\"}";

    // A payment-method 429 that states no RPM or TPM figures (made up, to exercise the lowest-published fallback).
    private const string NoPaymentFiguresBody =
        "{\"detail\":\"You have not yet added your payment method in the billing page and will have reduced rate limits.\"}";

    // A 429 that states limits without mentioning a payment method (made up: Voyage's other wording isn't known).
    private const string StatedLimitsBody =
        "{\"detail\":\"Rate limit reached: this organization may send 3 RPM and 10K TPM.\"}";

    [Fact]
    public async Task Sends_model_input_type_document_and_output_dimension_with_the_key_as_bearer()
    {
        RespondWith(EmbeddingsFor);
        var provider = Create();

        await provider.EmbedAsync(["alpha", "beta"], EmbeddingInputType.Document, CancellationToken.None);

        var request = _requests.Should().ContainSingle().Subject;
        request.Method.Should().Be(HttpMethod.Post);
        request.Uri.Should().Be(new Uri("https://api.voyageai.com/v1/embeddings"));
        request.Authorization.Should().Be("Bearer " + _apiKey);
        var body = JsonNode.Parse(request.Body)!;
        body["input"]!.AsArray().Select(n => n!.GetValue<string>()).Should().Equal("alpha", "beta");
        body["model"]!.GetValue<string>().Should().Be("voyage-4");
        body["input_type"]!.GetValue<string>().Should().Be("document");
        body["output_dimension"]!.GetValue<int>().Should().Be(Dimensions);
    }

    [Fact]
    public async Task Queries_are_sent_with_input_type_query()
    {
        RespondWith(EmbeddingsFor);

        await Create().EmbedAsync(["where is the femur?"], EmbeddingInputType.Query, CancellationToken.None);

        JsonNode.Parse(_requests.Single().Body)!["input_type"]!.GetValue<string>().Should().Be("query");
    }

    [Fact]
    public async Task Vectors_come_back_in_input_order_even_when_the_response_is_shuffled()
    {
        RespondWith(body => EmbeddingsFor(body, reverse: true));

        var vectors = await Create().EmbedAsync(Texts(5), EmbeddingInputType.Document, CancellationToken.None);

        vectors.Select(v => v[0]).Should().Equal(0f, 1f, 2f, 3f, 4f);
    }

    [Fact]
    public async Task Large_inputs_are_split_within_the_texts_per_request_limit()
    {
        RespondWith(EmbeddingsFor);

        var vectors = await Create(o => o.MaxTextsPerRequest = 100)
            .EmbedAsync(Texts(250), EmbeddingInputType.Document, CancellationToken.None);

        _requests.Select(r => InputCount(r.Body)).Should().Equal(100, 100, 50);
        vectors.Select(v => v[0]).Should().Equal(Enumerable.Range(0, 250).Select(i => (float)i));
    }

    [Fact]
    public async Task Large_inputs_are_split_within_the_tokens_per_request_limit()
    {
        RespondWith(EmbeddingsFor);
        var text = new string('x', 2_985); // Estimated at 1,011 tokens.
        VoyageEmbeddingProvider.EstimateTokens(text).Should().Be(1_011);

        await Create(o => o.MaxTokensPerRequest = 4_100)
            .EmbedAsync(Enumerable.Repeat(text, 10).ToArray(), EmbeddingInputType.Document, CancellationToken.None);

        _requests.Select(r => InputCount(r.Body)).Should().Equal(4, 4, 2);
    }

    [Fact]
    public void The_defaults_stay_within_Voyage_published_request_limits()
    {
        var options = new EmbeddingOptions();

        options.MaxTextsPerRequest.Should().BeInRange(1, 1_000);
        options.MaxTokensPerRequest.Should().BeLessThanOrEqualTo(320_000);
        options.RequestsPerMinute.Should().Be(2_000);
        options.TokensPerMinute.Should().Be(8_000_000);
        options.RateLimitWaitMinutes.Should().Be(10);
    }

    [Fact]
    public async Task A_rate_limited_request_waits_for_Retry_After_then_succeeds()
    {
        RespondWith(
            _ => Status(HttpStatusCode.TooManyRequests, retryAfterSeconds: 7),
            EmbeddingsFor);

        var vectors = await Create().EmbedAsync(Texts(2), EmbeddingInputType.Document, CancellationToken.None);

        vectors.Should().HaveCount(2);
        _requests.Should().HaveCount(2);
        _time.Delays.Should().Equal(TimeSpan.FromSeconds(7));
    }

    [Fact]
    public async Task A_Retry_After_date_is_honoured_and_a_huge_one_is_capped()
    {
        RespondWith(
            _ => Status(HttpStatusCode.TooManyRequests, retryAfterDate: _time.GetUtcNow().AddSeconds(30)),
            _ => Status(HttpStatusCode.TooManyRequests, retryAfterSeconds: 3_600),
            EmbeddingsFor);

        await Create().EmbedAsync(Texts(1), EmbeddingInputType.Document, CancellationToken.None);

        _time.Delays.Should().Equal(TimeSpan.FromSeconds(30), VoyageEmbeddingProvider.MaxRetryDelay);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task Without_Retry_After_the_wait_doubles(HttpStatusCode transient)
    {
        RespondWith(
            _ => Status(transient),
            _ => Status(transient),
            _ => Status(transient),
            EmbeddingsFor);

        await Create().EmbedAsync(Texts(1), EmbeddingInputType.Document, CancellationToken.None);

        _time.Delays.Should().Equal(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task An_empty_text_is_rejected_before_any_request(string? text)
    {
        RespondWith(EmbeddingsFor);

        var act = () => Create().EmbedAsync(["text-0", text!], EmbeddingInputType.Document, CancellationToken.None);

        (await act.Should().ThrowAsync<ArgumentException>()).Which.ParamName.Should().Be("texts");
        _requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Server_errors_fail_at_last_try()
    {
        RespondWith(_ => Status(HttpStatusCode.InternalServerError));

        var act = () => Create().EmbedAsync(Texts(1), EmbeddingInputType.Document, CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<EmbeddingProviderException>()).Which;
        thrown.Should().NotBeOfType<EmbeddingRateLimitedException>();
        thrown.Message.Should().Contain("500");
        _requests.Should().HaveCount(VoyageEmbeddingProvider.MaxAttempts);
    }

    [Fact]
    [Trait("Story", "S2.2.4 AC1")]
    public async Task S2_2_4_AC1_More_429s_than_tries()
    {
        var answers = Enumerable.Repeat<Func<string, HttpResponseMessage>>(
            _ => Status(HttpStatusCode.TooManyRequests, retryAfterSeconds: 5), VoyageEmbeddingProvider.MaxAttempts * 2);
        RespondWith([.. answers, EmbeddingsFor]);

        var vectors = await Create().EmbedAsync(Texts(2), EmbeddingInputType.Document, CancellationToken.None);

        vectors.Select(v => v[0]).Should().Equal(0f, 1f);
        _requests.Should().HaveCount(VoyageEmbeddingProvider.MaxAttempts * 2 + 1);
    }

    [Fact]
    [Trait("Story", "S2.2.4 AC1")]
    public async Task S2_2_4_AC1_429_spares_5xx_tries()
    {
        // Five 500s leave one try; a 429 must not use it up.
        var serverErrors = Enumerable.Repeat<Func<string, HttpResponseMessage>>(
            _ => Status(HttpStatusCode.InternalServerError), VoyageEmbeddingProvider.MaxAttempts - 1);
        RespondWith([.. serverErrors, _ => Status(HttpStatusCode.TooManyRequests, retryAfterSeconds: 1), EmbeddingsFor]);

        var vectors = await Create().EmbedAsync(Texts(1), EmbeddingInputType.Document, CancellationToken.None);

        vectors.Should().ContainSingle();
        _requests.Should().HaveCount(VoyageEmbeddingProvider.MaxAttempts + 1);
    }

    [Fact]
    [Trait("Story", "S2.2.4 AC1")]
    public async Task S2_2_4_AC1_Stated_limits_resize()
    {
        // 30 texts of 350 estimated tokens: 10,500 in one request, over the 10K TPM Voyage states.
        RespondWith(_ => Status(HttpStatusCode.TooManyRequests, body: StatedLimitsBody), EmbeddingsFor);
        var texts = Enumerable.Range(0, 30).Select(i => new string('x', 1_000 - $"-{i}".Length) + $"-{i}").ToArray();
        VoyageEmbeddingProvider.EstimateTokens(texts[0]).Should().Be(350);

        var vectors = await Create().EmbedAsync(texts, EmbeddingInputType.Document, CancellationToken.None);

        vectors.Select(v => v[0]).Should().Equal(Enumerable.Range(0, 30).Select(i => (float)i));
        _requests.Select(r => InputCount(r.Body)).Should().Equal(30, 28, 2);
        (_pacer.RequestsPerMinute, _pacer.TokensPerMinute).Should().Be((3, 10_000));
        _time.Delays.Should().Equal(
            new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(58), TimeSpan.FromSeconds(60) },
            "a 2 s backoff, then each request waits for the minute's tokens to clear");
    }

    [Fact]
    [Trait("Story", "S2.2.4 AC1")]
    public async Task S2_2_4_AC1_Observed_429s_slow()
    {
        RespondWith(_ => Status(HttpStatusCode.TooManyRequests), EmbeddingsFor);

        await Create(o => o.MaxTextsPerRequest = 1).EmbedAsync(Texts(5), EmbeddingInputType.Document, CancellationToken.None);

        _requests.Should().HaveCount(6);
        _time.Delays.Should().Equal(
            new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(58) },
            "a 2 s backoff, then no more than 3 requests until a minute passes with no 429");
        _pacer.RequestsPerMinute.Should().Be(
            2 * VoyageRequestPacer.LowestRequestsPerMinute, "one quiet minute doubles the lowered limit");
    }

    [Fact]
    [Trait("Story", "S2.2.4 AC1")]
    public async Task S2_2_4_AC1_Zero_wait_backs_off()
    {
        var zeroWaits = Enumerable.Repeat<Func<string, HttpResponseMessage>>(
            _ => Status(HttpStatusCode.TooManyRequests, retryAfterSeconds: 0), 3);
        RespondWith([.. zeroWaits, EmbeddingsFor]);

        await Create().EmbedAsync(Texts(1), EmbeddingInputType.Document, CancellationToken.None);

        _time.Delays.Should().Equal(
            new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(46) },
            "Retry-After: 0 still waits the growing backoff, then the 3-a-minute pacing holds the fourth request");
    }

    [Theory]
    [Trait("Story", "S2.2.4 AC2")]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(60)] // Over 40 backoffs: overflows TimeSpan unless the exponent is capped.
    public async Task S2_2_4_AC2_Gives_up_after_wait(int minutes)
    {
        RespondWith(_ => Status(HttpStatusCode.TooManyRequests));
        var start = _time.GetUtcNow();

        var act = () => Create(o => o.RateLimitWaitMinutes = minutes)
            .EmbedAsync(Texts(1), EmbeddingInputType.Document, CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<EmbeddingRateLimitedException>()).Which;
        thrown.NoPaymentMethod.Should().BeFalse();
        thrown.Message.Should().Contain("429");
        (_time.GetUtcNow() - start).Should().BeGreaterThanOrEqualTo(TimeSpan.FromMinutes(minutes))
            .And.BeLessThanOrEqualTo(TimeSpan.FromMinutes(minutes + 1), "the last try is at the end of the wait, give or take pacing");
    }

    [Fact]
    [Trait("Story", "S2.2.4 AC2")]
    public async Task S2_2_4_AC2_Success_resets_wait()
    {
        // Each text is rate-limited for 9 minutes (18 in all): every streak is shorter than the 10-minute wait.
        var start = _time.GetUtcNow();
        RespondWith(body =>
        {
            var limitedFor = TimeSpan.FromMinutes(body.Contains("text-0", StringComparison.Ordinal) ? 9 : 18);
            return _time.GetUtcNow() - start < limitedFor ? Status(HttpStatusCode.TooManyRequests) : EmbeddingsFor(body);
        });

        var vectors = await Create(o => o.MaxTextsPerRequest = 1)
            .EmbedAsync(Texts(2), EmbeddingInputType.Document, CancellationToken.None);

        vectors.Should().HaveCount(2);
        (_time.GetUtcNow() - start).Should().BeGreaterThanOrEqualTo(TimeSpan.FromMinutes(18));
    }

    [Fact]
    [Trait("Story", "S2.2.4 AC2")]
    public async Task S2_2_4_AC2_Last_wait_is_clamped()
    {
        // Retry-After 50 s in a 1-minute window: the second wait is cut to the 10 s left, so it gives up at 1:00 exactly.
        RespondWith(_ => Status(HttpStatusCode.TooManyRequests, retryAfterSeconds: 50));
        var start = _time.GetUtcNow();

        var act = () => Create(o => o.RateLimitWaitMinutes = 1)
            .EmbedAsync(Texts(1), EmbeddingInputType.Document, CancellationToken.None);

        await act.Should().ThrowAsync<EmbeddingRateLimitedException>();
        (_time.GetUtcNow() - start).Should().Be(TimeSpan.FromMinutes(1));
        _time.Delays.Should().Equal(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(10));
    }

    [Theory]
    [Trait("Story", "S2.2.4 AC3")]
    [InlineData(2_000, 8_000_000)]
    [InlineData(3, 8_000_000)]
    [InlineData(2_000, 10_000)]
    public async Task S2_2_4_AC3_Fails_fast(int requestsPerMinute, int tokensPerMinute)
    {
        // Either configured figure above Voyage's stated 3 RPM / 10K TPM is enough.
        RespondWith(_ => Status(HttpStatusCode.TooManyRequests, body: NoPaymentMethodBody), EmbeddingsFor);
        var logs = new ConcurrentQueue<string>();
        using var loggers = LoggerFactory.Create(b => b.AddProvider(new CollectingLoggerProvider(logs)));

        var act = () => Create(o => { o.RequestsPerMinute = requestsPerMinute; o.TokensPerMinute = tokensPerMinute; },
                logger: loggers.CreateLogger<VoyageEmbeddingProvider>())
            .EmbedAsync(Texts(1), EmbeddingInputType.Document, CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<EmbeddingRateLimitedException>()).Which;
        thrown.NoPaymentMethod.Should().BeTrue();
        thrown.FailedFast.Should().BeTrue();
        thrown.Message.Should().Contain("payment method", "Voyage's text is kept for the logs");
        _requests.Should().ContainSingle("it fails at the first 429");
        _time.Delays.Should().BeEmpty();
        (_pacer.RequestsPerMinute, _pacer.TokensPerMinute).Should().Be((requestsPerMinute, tokensPerMinute), "the pacing is unchanged");
        logs.Should().Contain(l => l.Contains("429", StringComparison.Ordinal) && l.Contains("3 RPM and 10K TPM", StringComparison.Ordinal));
        string.Join(Environment.NewLine, logs).Should().NotContain(_apiKey);
    }

    [Theory]
    [Trait("Story", "S2.2.4 AC3")]
    [InlineData(3, 10_000)]
    [InlineData(2, 5_000)]
    public async Task S2_2_4_AC3_Low_pacing_waits(int requestsPerMinute, int tokensPerMinute)
    {
        // Pacing already within the stated limits: the 429 is waited out like any other.
        RespondWith(_ => Status(HttpStatusCode.TooManyRequests, body: NoPaymentMethodBody), EmbeddingsFor);

        var vectors = await Create(o => { o.RequestsPerMinute = requestsPerMinute; o.TokensPerMinute = tokensPerMinute; })
            .EmbedAsync(Texts(1), EmbeddingInputType.Document, CancellationToken.None);

        vectors.Should().ContainSingle();
        _requests.Should().HaveCount(2);
        _time.Delays.Should().Equal(TimeSpan.FromSeconds(2));
    }

    [Fact]
    [Trait("Story", "S2.2.4 AC2 AC3")]
    public async Task S2_2_4_AC2_Slow_no_payment()
    {
        // Pacing already within the stated limits, but the payment-method 429 never stops: the window runs out.
        RespondWith(_ => Status(HttpStatusCode.TooManyRequests, body: NoPaymentMethodBody));

        var act = () => Create(o => { o.RequestsPerMinute = 3; o.TokensPerMinute = 10_000; o.RateLimitWaitMinutes = 1; })
            .EmbedAsync(Texts(1), EmbeddingInputType.Document, CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<EmbeddingRateLimitedException>()).Which;
        thrown.NoPaymentMethod.Should().BeTrue();
        thrown.FailedFast.Should().BeFalse();
        _requests.Should().HaveCountGreaterThan(1, "the 429s were waited out first");
    }

    [Fact]
    [Trait("Story", "S2.2.4 AC3")]
    public async Task S2_2_4_AC3_Unstated_fails_fast()
    {
        // No figures stated: default pacing is compared with Voyage's lowest published limits, and is above them.
        RespondWith(_ => Status(HttpStatusCode.TooManyRequests, body: NoPaymentFiguresBody), EmbeddingsFor);

        var act = () => Create().EmbedAsync(Texts(1), EmbeddingInputType.Document, CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<EmbeddingRateLimitedException>()).Which;
        thrown.NoPaymentMethod.Should().BeTrue();
        thrown.FailedFast.Should().BeTrue();
        _requests.Should().ContainSingle();
        _time.Delays.Should().BeEmpty();
    }

    [Fact]
    [Trait("Story", "S2.2.4 AC3")]
    public async Task S2_2_4_AC3_Unstated_low_waits()
    {
        // No figures stated, and pacing at Voyage's lowest published limits: the 429 is waited out.
        RespondWith(_ => Status(HttpStatusCode.TooManyRequests, body: NoPaymentFiguresBody), EmbeddingsFor);

        var vectors = await Create(o => { o.RequestsPerMinute = 3; o.TokensPerMinute = 10_000; })
            .EmbedAsync(Texts(1), EmbeddingInputType.Document, CancellationToken.None);

        vectors.Should().ContainSingle();
        _requests.Should().HaveCount(2);
        _time.Delays.Should().Equal(TimeSpan.FromSeconds(2));
    }

    [Theory]
    [Trait("Story", "S2.2.4")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Key_is_redacted_in_429_detail(bool escaped)
    {
        // The key in Voyage's detail, plain or with its first character \u-escaped, which a check on the raw body misses.
        var key = escaped ? $"\\u{(int)_apiKey[0]:x4}{_apiKey[1..]}" : _apiKey;
        var body = $"{{\"detail\":\"Key {key} is over its rate limit.\"}}";
        RespondWith(_ => Status(HttpStatusCode.TooManyRequests, body: body), EmbeddingsFor, _ => Status(HttpStatusCode.TooManyRequests, body: body));
        var logs = new ConcurrentQueue<string>();
        using var loggers = LoggerFactory.Create(b => b.AddProvider(new CollectingLoggerProvider(logs)));

        // Text 0: a 429, then a success. Text 1: 429s until the 1-minute window runs out.
        var act = () => Create(o => { o.MaxTextsPerRequest = 1; o.RateLimitWaitMinutes = 1; }, logger: loggers.CreateLogger<VoyageEmbeddingProvider>())
            .EmbedAsync(Texts(2), EmbeddingInputType.Document, CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<EmbeddingRateLimitedException>()).Which;
        thrown.Message.Should().Contain("[redacted]").And.NotContain(_apiKey);
        string.Join(Environment.NewLine, logs).Should().Contain("[redacted]").And.NotContain(_apiKey);
    }

    [Fact]
    [Trait("Story", "S2.2.4 AC4")]
    public async Task S2_2_4_AC4_Cancel_ends_429_wait()
    {
        RespondWith(_ => Status(HttpStatusCode.TooManyRequests, retryAfterSeconds: 30), EmbeddingsFor);
        var clock = new HoldingTimeProvider(TimeSpan.FromSeconds(30));
        using var shutdown = new CancellationTokenSource();

        var embedding = Create(time: clock).EmbedAsync(Texts(1), EmbeddingInputType.Document, shutdown.Token);
        await clock.Held.WaitAsync(TimeSpan.FromSeconds(10));
        await shutdown.CancelAsync();

        var act = () => embedding.WaitAsync(TimeSpan.FromSeconds(10));
        await act.Should().ThrowAsync<OperationCanceledException>();
        _requests.Should().ContainSingle("the wait ended without another request");
    }

    [Theory]
    [InlineData("reduced rate limits of 3 RPM and 10K TPM.", "RPM", 3)]
    [InlineData("reduced rate limits of 3 RPM and 10K TPM.", "TPM", 10_000)]
    [InlineData("limits: 2,000 rpm, 1.5M tpm", "RPM", 2_000)]
    [InlineData("limits: 2,000 rpm, 1.5M tpm", "TPM", 1_500_000)]
    [InlineData("Rate limit exceeded.", "RPM", null)]
    [InlineData("0 RPM", "RPM", null)]
    [InlineData("99999999999999 TPM", "TPM", null)]
    public void Stated_limits_are_parsed(string detail, string unit, int? expected)
    {
        VoyageEmbeddingProvider.StatedLimit(detail, unit).Should().Be(expected);
    }

    [Fact]
    public async Task A_client_error_fails_at_once_and_never_reveals_the_key()
    {
        RespondWith(_ => Status(HttpStatusCode.Unauthorized, body: $"{{\"detail\":\"Provided API key {_apiKey} is invalid.\"}}"));

        var act = () => Create().EmbedAsync(Texts(1), EmbeddingInputType.Document, CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<EmbeddingProviderException>()).Which;
        thrown.Message.Should().Contain("401").And.Contain("[redacted]").And.NotContain(_apiKey);
        _requests.Should().ContainSingle();
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"data\":null}")]
    [InlineData("{\"data\":[{\"embedding\":[1,2,3,4],\"index\":0}]}")]
    [InlineData("{\"data\":[{\"embedding\":[1,2,3,4],\"index\":0},{\"embedding\":[1,2,3,4],\"index\":0}]}")]
    [InlineData("{\"data\":[{\"embedding\":[1,2,3],\"index\":0},{\"embedding\":[1,2,3],\"index\":1}]}")]
    [InlineData("{\"data\":[{\"embedding\":[1,2,3,4],\"index\":0},{\"embedding\":[1,2,3,4],\"index\":7}]}")]
    public async Task A_malformed_response_fails(string json)
    {
        RespondWith(_ => Json(json));

        var act = () => Create().EmbedAsync(Texts(2), EmbeddingInputType.Document, CancellationToken.None);

        await act.Should().ThrowAsync<EmbeddingProviderException>();
    }

    [Fact]
    public async Task Requests_are_paced_to_the_requests_per_minute_limit()
    {
        RespondWith(EmbeddingsFor);

        await Create(o => { o.RequestsPerMinute = 2; o.MaxTextsPerRequest = 1; })
            .EmbedAsync(Texts(3), EmbeddingInputType.Document, CancellationToken.None);

        _requests.Should().HaveCount(3);
        _time.Delays.Should().Equal(new[] { TimeSpan.FromMinutes(1) }, "the third request waits for the first to leave the minute");
    }

    [Fact]
    public async Task Requests_are_paced_to_the_tokens_per_minute_limit()
    {
        RespondWith(EmbeddingsFor);
        var text = new string('x', 2_985); // Estimated at 1,011 tokens.

        await Create(o => o.TokensPerMinute = 2_500)
            .EmbedAsync(Enumerable.Repeat(text, 3).ToArray(), EmbeddingInputType.Document, CancellationToken.None);

        _requests.Select(r => InputCount(r.Body)).Should().Equal(2, 1);
        _time.Delays.Should().Equal(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Empty_input_sends_nothing()
    {
        var vectors = await Create().EmbedAsync([], EmbeddingInputType.Document, CancellationToken.None);

        vectors.Should().BeEmpty();
        _requests.Should().BeEmpty();
    }

    [Fact]
    public async Task The_key_never_reaches_the_logs_even_at_trace_level()
    {
        RespondWith(_ => Status(HttpStatusCode.TooManyRequests, retryAfterSeconds: 0), EmbeddingsFor);
        var logs = new ConcurrentQueue<string>();
        var services = new ServiceCollection()
            .AddLogging(b => b.SetMinimumLevel(LogLevel.Trace).AddProvider(new CollectingLoggerProvider(logs)))
            .AddSingleton<TimeProvider>(_time)
            .AddAiProviders(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Embedding:Provider"] = "Voyage",
                ["Embedding:ApiKey"] = _apiKey,
                ["Embedding:Dimensions"] = Dimensions.ToString(System.Globalization.CultureInfo.InvariantCulture),
            }).Build());
        services.AddHttpClient<VoyageEmbeddingProvider>().ConfigurePrimaryHttpMessageHandler(() => _handler.Object);
        await using var provider = services.BuildServiceProvider();

        await provider.GetRequiredService<IEmbeddingProvider>().EmbedAsync(["text"], EmbeddingInputType.Document, CancellationToken.None);

        _requests.Should().HaveCount(2);
        _requests.Should().OnlyContain(r => r.Authorization == "Bearer " + _apiKey, "the key is sent");
        logs.Should().NotBeEmpty().And.Contain(l => l.Contains("429", StringComparison.Ordinal));
        string.Join(Environment.NewLine, logs).Should().NotContain(_apiKey);
    }

    private VoyageEmbeddingProvider Create(
        Action<EmbeddingOptions>? configure = null, TimeProvider? time = null, ILogger<VoyageEmbeddingProvider>? logger = null)
    {
        var options = new EmbeddingOptions { Provider = "Voyage", ApiKey = _apiKey, Dimensions = Dimensions };
        configure?.Invoke(options);
        var wrapped = Options.Create(options);
        var clock = time ?? _time;
        var http = new HttpClient(_handler.Object) { BaseAddress = new Uri(VoyageEmbeddingProvider.BaseAddress) };
        _pacer = new VoyageRequestPacer(wrapped, clock);
        return new VoyageEmbeddingProvider(
            http, wrapped, _pacer, clock, logger ?? NullLogger<VoyageEmbeddingProvider>.Instance);
    }

    /// <summary>Answers call n with responders[n], repeating the last one; records every request.</summary>
    private void RespondWith(params Func<string, HttpResponseMessage>[] responders)
    {
        _handler.Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .Returns(async (HttpRequestMessage request, CancellationToken cancellationToken) =>
            {
                var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                int call;
                lock (_requests)
                {
                    _requests.Add(new Captured(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), body));
                    call = _requests.Count;
                }

                return responders[Math.Min(call, responders.Length) - 1](body);
            });
    }

    /// <summary>A valid answer: vector i of the request is filled with the number in text i ("text-7" gives 7s).</summary>
    private static HttpResponseMessage EmbeddingsFor(string requestBody) => EmbeddingsFor(requestBody, reverse: false);

    private static HttpResponseMessage EmbeddingsFor(string requestBody, bool reverse)
    {
        var inputs = JsonNode.Parse(requestBody)!["input"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        var data = inputs.Select((text, index) =>
        {
            var value = float.TryParse(text.Split('-').Last(), out var parsed) ? parsed : 0.5f;
            return new { @object = "embedding", embedding = Enumerable.Repeat(value, Dimensions).ToArray(), index };
        }).ToList();
        if (reverse)
        {
            data.Reverse();
        }

        return Json(JsonSerializer.Serialize(new { @object = "list", data, model = "voyage-4", usage = new { total_tokens = 10 } }));
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Status(
        HttpStatusCode status, int? retryAfterSeconds = null, DateTimeOffset? retryAfterDate = null, string body = "{}")
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (retryAfterSeconds is not null)
        {
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(retryAfterSeconds.Value));
        }
        else if (retryAfterDate is not null)
        {
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(retryAfterDate.Value);
        }

        return response;
    }

    private static string[] Texts(int count) => Enumerable.Range(0, count).Select(i => $"text-{i}").ToArray();

    private static int InputCount(string body) => JsonNode.Parse(body)!["input"]!.AsArray().Count;

    private sealed record Captured(HttpMethod Method, Uri Uri, string? Authorization, string Body);

    private sealed class CollectingLoggerProvider(ConcurrentQueue<string> entries) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new Collector(categoryName, entries);

        public void Dispose()
        {
        }

        private sealed class Collector(string category, ConcurrentQueue<string> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var values = state is IEnumerable<KeyValuePair<string, object?>> pairs
                    ? string.Join(" ", pairs.Select(p => $"{p.Key}={p.Value}"))
                    : string.Empty;
                entries.Enqueue($"{category} | {formatter(state, exception)} | {values} | {exception}");
            }
        }
    }
}
