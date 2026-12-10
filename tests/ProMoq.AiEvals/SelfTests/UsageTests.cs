using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ProMoq.AiEvals.Judge;
using ProMoq.AiEvals.Reporting;
using ProMoq.Web.Ai;

namespace ProMoq.AiEvals.SelfTests;

/// <summary>
/// Token metering: usage parsing, and that the real Claude generator, the real Voyage provider and the judge each
/// send through a metered client. Every response comes from a stub handler; no request leaves the process.
/// </summary>
public class UsageTests
{
    [Fact]
    public void Usage_Reads_Claude()
    {
        var found = UsageMeter.TryReadUsage(
            """{"usage": {"input_tokens": 120, "cache_read_input_tokens": 30, "output_tokens": 80}}""", out var input, out var output);

        found.Should().BeTrue();
        (input, output).Should().Be((150L, 80L));
    }

    [Fact]
    public void Usage_Reads_Voyage()
    {
        UsageMeter.TryReadUsage("""{"data": [], "usage": {"total_tokens": 10}}""", out var input, out var output).Should().BeTrue();
        (input, output).Should().Be((10L, 0L));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("""{"usage": 5}""")]
    public void Usage_Absent_NotCounted(string body) =>
        UsageMeter.TryReadUsage(body, out _, out _).Should().BeFalse();

    [Fact]
    public void Meter_Sums_PerSource()
    {
        var meter = new UsageMeter();
        meter.Add(UsageSource.ClaudeJudge, 10, 2);
        meter.Add(UsageSource.ClaudeJudge, 5, 1);

        meter.For(UsageSource.ClaudeJudge).Should().Be(new UsageTotals(2, 15, 3));
        meter.For(UsageSource.Voyage).Should().Be(new UsageTotals(0, 0, 0));
    }

    [Fact]
    public async Task Metering_Covers_All_Clients()
    {
        var meter = new UsageMeter();
        using var provider = BuildServices(meter);
        var question = new GeneratedQuestion("Stem?", ["A1", "B1", "C1", "D1"], 0, "Because.", [1]);

        var check = await provider.GetRequiredService<IQuestionGenerator>()
            .CheckAsync(question, [new SourcePassage(1, "Text.")], CancellationToken.None);
        var vectors = await provider.GetRequiredService<IEmbeddingProvider>()
            .EmbedAsync(["probe"], EmbeddingInputType.Query, CancellationToken.None);
        var judgeText = await new AnthropicJudgeModel(provider.GetRequiredService<IHttpClientFactory>(), new JudgeSettings("placeholder", "claude-opus-5-5"))
            .CompleteAsync(ClaudeJudge.SystemPrompt, "msg", ClaudeJudge.Schema, CancellationToken.None);

        check.Passed.Should().BeTrue();
        vectors.Should().ContainSingle();
        judgeText.Should().Contain("correct_options");
        meter.For(UsageSource.ClaudeGenerator).Should().Be(new UsageTotals(1, 120, 80));
        meter.For(UsageSource.Voyage).Should().Be(new UsageTotals(1, 10, 0));
        meter.For(UsageSource.ClaudeJudge).Should().Be(new UsageTotals(1, 120, 80));
    }

    private static ServiceProvider BuildServices(UsageMeter meter)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Llm:Provider"] = AiProviderNames.Anthropic,
            ["Llm:ApiKey"] = "placeholder",
            ["Embedding:Provider"] = AiProviderNames.Voyage,
            ["Embedding:ApiKey"] = "placeholder",
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAiProviders(configuration);
        AiEvalAppFactory.AddUsageMetering(services, meter);
        services.ConfigureHttpClientDefaults(b => b.ConfigurePrimaryHttpMessageHandler(() => new StubHandler()));
        return services.BuildServiceProvider();
    }

    /// <summary>Canned Voyage and Claude replies, chosen by host and request body.</summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            string reply;
            if (request.RequestUri!.Host.Contains("voyageai", StringComparison.Ordinal))
            {
                var embedding = Enumerable.Repeat(0.5f, ProMoq.Web.Data.PassageModel.EmbeddingDimensions).ToArray();
                reply = JsonSerializer.Serialize(new
                {
                    @object = "list",
                    data = new[] { new { @object = "embedding", embedding, index = 0 } },
                    model = "voyage-4",
                    usage = new { total_tokens = 10 },
                });
            }
            else
            {
                var text = body.Contains("correct_options", StringComparison.Ordinal)
                    ? """{"correct_options": ["A"], "passages": [], "reason": "none"}"""
                    : """{"answer": "yes", "problem": "none"}""";
                reply = Message(text);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(reply, Encoding.UTF8, "application/json"),
                RequestMessage = request,
            };
        }

        private static string Message(string text) => new JsonObject
        {
            ["id"] = "msg_unit",
            ["type"] = "message",
            ["role"] = "assistant",
            ["model"] = "claude-opus-5-5",
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
            ["stop_reason"] = "end_turn",
            ["stop_sequence"] = null,
            ["usage"] = new JsonObject { ["input_tokens"] = 120, ["output_tokens"] = 80 },
        }.ToJsonString();
    }
}
