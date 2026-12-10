using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ProMoq.Tests.Shared;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;
using ProMoq.Web.Documents;

namespace ProMoq.IntegrationTests;

/// <summary>
/// S2.2.4 through the real worker and Postgres. Where Voyage itself matters, the real Voyage provider runs on a stubbed
/// HTTP handler and a test clock, so rate-limit waits take no real time. Batches are 2 pages (see the factory).
/// </summary>
[Collection(PostgresAppCollection.Name)]
public class RateLimitTests(PostgresAppFactory factory)
{
    // Voyage's 429 for an account with no payment method (live run, 9 Dec 2026), cut after the limits.
    private const string NoPaymentMethodBody =
        "{\"detail\":\"You have not yet added your payment method in the billing page and will have reduced rate limits of 3 RPM and 10K TPM.\"}";

    // Generated at run time so no key-like literal sits in the source.
    private readonly string _apiKey = Guid.NewGuid().ToString("N");

    [Fact]
    [Trait("Story", "S2.2.4 AC1")]
    public async Task S2_2_4_AC1_Wait_keeps_passages()
    {
        // Batch one is embedded and saved; batch two gets a 429 and its 37 s wait is held until the test releases it.
        var voyage = new StubVoyage(call => call == 2 ? StubVoyage.RateLimited(retryAfterSeconds: 37) : null);
        var clock = new HoldingTimeProvider(TimeSpan.FromSeconds(37));
        using var host = WithVoyage(voyage, clock);

        var id = await host.Services.UploadAcceptedAsync("rate-limited.pdf", DocumentTestSupport.ProsePdf(4, seed: 410));
        await clock.Held.WaitAsync(TimeSpan.FromSeconds(30));
        var during = await host.Services.SummaryAsync(id);
        var kept = await host.Services.PassagesAsync(id);
        clock.Release();
        var after = await host.Services.WaitUntilDoneAsync(id);

        during.Should().Match<DocumentSummary>(s =>
            s.Status == DocumentStatus.Processing && s.PagesProcessed == PostgresAppFactory.PagesPerBatch);
        kept.Should().NotBeEmpty().And.OnlyContain(p => p.PageNumber <= PostgresAppFactory.PagesPerBatch);
        after.Should().Match<DocumentSummary>(s => s.Status == DocumentStatus.Ready && s.PagesProcessed == 4);
        (await host.Services.PassagesAsync(id)).Select(p => p.PageNumber).Distinct().Should().Equal(1, 2, 3, 4);
        voyage.Calls.Should().Be(3, "batch one, batch two's 429, then batch two again");
    }

    [Fact]
    [Trait("Story", "S2.2.4 AC1")]
    public async Task S2_2_4_AC1_Retry_kept_after_429()
    {
        // Batch two: a 429 (waited out), then a 400 (a real failure), then S2.2.2's one retry, which succeeds.
        var voyage = new StubVoyage(call => call switch
        {
            2 => StubVoyage.RateLimited(retryAfterSeconds: 5),
            3 => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{}") },
            _ => null,
        });
        using var host = WithVoyage(voyage, new InstantTimeProvider());

        var id = await host.Services.UploadAcceptedAsync("retry-kept.pdf", DocumentTestSupport.ProsePdf(4, seed: 413));
        var summary = await host.Services.WaitUntilDoneAsync(id);

        summary.Status.Should().Be(DocumentStatus.Ready);
        voyage.Calls.Should().Be(4, "batch one, then batch two's 429, its 400, and its one retry");
    }

    [Fact]
    [Trait("Story", "S2.2.4 AC1 AC2")]
    public async Task S2_2_4_AC2_No_retry_then_fails()
    {
        // The provider has already waited out the window, so S2.2.2's one retry isn't spent on it.
        var embedder = new ScriptedEmbedder(
            call => call >= 2, () => new EmbeddingRateLimitedException(false, "Voyage AI answered 429 for 10 min."));
        using var host = factory.WithHost(embedder);

        var id = await host.Services.UploadAcceptedAsync("throttled.pdf", DocumentTestSupport.ProsePdf(4, seed: 411));
        var summary = await host.Services.WaitUntilDoneAsync(id);

        summary.Status.Should().Be(DocumentStatus.Failed);
        summary.FailureReason.Should().Be(DocumentMessages.RateLimited);
        embedder.Calls.Should().Be(2, "batch one, then batch two once, with no S2.2.2 retry");
        (await host.Services.PassagesAsync(id)).Should().BeEmpty();
        (await factory.UploadFilesLeftAsync()).Should().Be(0);
    }

    [Fact]
    [Trait("Story", "S2.2.4 AC2")]
    public async Task S2_2_4_AC2_Window_runs_out()
    {
        // Batch one is saved, then 429s with no payment-method text outlast the 10-minute wait (on the instant clock).
        var voyage = new StubVoyage(call => call >= 2 ? StubVoyage.RateLimited() : null);
        using var host = WithVoyage(voyage, new InstantTimeProvider());

        var id = await host.Services.UploadAcceptedAsync("window.pdf", DocumentTestSupport.ProsePdf(4, seed: 414));
        var summary = await host.Services.WaitUntilDoneAsync(id);

        summary.Status.Should().Be(DocumentStatus.Failed);
        summary.FailureReason.Should().Be(DocumentMessages.RateLimited);
        (await host.Services.PassagesAsync(id)).Should().BeEmpty();
        voyage.Calls.Should().BeGreaterThan(VoyageEmbeddingProvider.MaxAttempts + 1, "429s don't run out of tries");
    }

    [Fact]
    [Trait("Story", "S2.2.4 AC3")]
    public async Task S2_2_4_AC3_No_payment_fails()
    {
        // Default pacing is above the 3 RPM / 10K TPM the 429 states: batch one is saved, then batch two fails at once.
        var voyage = new StubVoyage(call => call >= 2 ? StubVoyage.RateLimited(body: NoPaymentMethodBody) : null);
        var logs = new CapturingLoggerProvider();
        using var host = WithVoyage(voyage, new InstantTimeProvider(), logs);

        var id = await host.Services.UploadAcceptedAsync("no-payment.pdf", DocumentTestSupport.ProsePdf(4, seed: 412));
        var summary = await host.Services.WaitUntilDoneAsync(id);

        summary.Status.Should().Be(DocumentStatus.Failed);
        summary.FailureReason.Should().Be(DocumentMessages.NoPaymentMethod).And.NotContain("RPM", "Voyage's text goes to the logs only");
        (await host.Services.PassagesAsync(id)).Should().BeEmpty();
        voyage.Calls.Should().Be(2, "batch one, then batch two's 429, with no wait and no S2.2.2 retry");
        logs.Entries.Should().Contain(e => e.Contains("3 RPM and 10K TPM", StringComparison.Ordinal));
        string.Join(Environment.NewLine, logs.Entries).Should().NotContain(_apiKey);
    }

    [Fact]
    [Trait("Story", "S2.2.4 AC2 AC3")]
    public async Task S2_2_4_AC2_Slow_no_payment()
    {
        // Pacing already at the stated 3 RPM / 10K TPM, so the payment-method 429s are waited out until the window ends.
        var voyage = new StubVoyage(call => call >= 2 ? StubVoyage.RateLimited(body: NoPaymentMethodBody) : null);
        using var host = WithVoyage(voyage, new InstantTimeProvider(), settings: new()
        {
            ["Embedding:RequestsPerMinute"] = "3",
            ["Embedding:TokensPerMinute"] = "10000",
            ["Embedding:RateLimitWaitMinutes"] = "1",
        });

        var id = await host.Services.UploadAcceptedAsync("slow-no-payment.pdf", DocumentTestSupport.ProsePdf(4, seed: 415));
        var summary = await host.Services.WaitUntilDoneAsync(id);

        summary.Status.Should().Be(DocumentStatus.Failed);
        summary.FailureReason.Should().Be(DocumentMessages.NoPaymentMethodSlow).And.NotContain("pacing");
        (await host.Services.PassagesAsync(id)).Should().BeEmpty();
        voyage.Calls.Should().BeGreaterThan(2, "the 429s were waited out, not failed at once");
    }

    /// <summary>A host on the real Voyage provider, with <paramref name="clock"/> driving its waits only (not the rest of the app).</summary>
    private WebApplicationFactory<Program> WithVoyage(
        StubVoyage voyage, TimeProvider clock, CapturingLoggerProvider? logs = null, Dictionary<string, string>? settings = null) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Embedding:Provider", "Voyage");
            builder.UseSetting("Embedding:ApiKey", _apiKey);
            foreach (var (key, value) in settings ?? [])
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureTestServices(services =>
            {
                if (logs is not null)
                {
                    services.AddSingleton<ILoggerProvider>(logs);
                }

                services.AddSingleton(sp => new VoyageRequestPacer(sp.GetRequiredService<IOptions<EmbeddingOptions>>(), clock));
                // Same client name as the app's registration, so its base address and timeout still apply.
                services.AddHttpClient<VoyageEmbeddingProvider, VoyageEmbeddingProvider>((http, sp) => new VoyageEmbeddingProvider(
                        http,
                        sp.GetRequiredService<IOptions<EmbeddingOptions>>(),
                        sp.GetRequiredService<VoyageRequestPacer>(),
                        clock,
                        sp.GetRequiredService<ILogger<VoyageEmbeddingProvider>>()))
                    .ConfigurePrimaryHttpMessageHandler(() => voyage);
            });
        });
}

/// <summary>
/// Voyage's embeddings endpoint, stubbed: answers call n (1-based) with <c>answer(n)</c>, or with valid embeddings for
/// every input when that's null. Counts every call.
/// </summary>
internal sealed class StubVoyage(Func<int, HttpResponseMessage?> answer) : HttpMessageHandler
{
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public static HttpResponseMessage RateLimited(int? retryAfterSeconds = null, string body = "{}")
    {
        var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        if (retryAfterSeconds is int seconds)
        {
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
        }

        return response;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var call = Interlocked.Increment(ref _calls);
        if (answer(call) is { } scripted)
        {
            return scripted;
        }

        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
        var count = body.RootElement.GetProperty("input").GetArrayLength();
        var data = Enumerable.Range(0, count).Select(index => new { embedding = UnitVector(index), index }).ToList();
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { data }) };
    }

    private static float[] UnitVector(int index)
    {
        var vector = new float[PassageModel.EmbeddingDimensions];
        vector[index % vector.Length] = 1f;
        return vector;
    }
}
