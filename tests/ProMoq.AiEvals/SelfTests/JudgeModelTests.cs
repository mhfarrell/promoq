using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using FluentAssertions;
using ProMoq.AiEvals.Judge;
using ProMoq.Web.Ai;

namespace ProMoq.AiEvals.SelfTests;

/// <summary>
/// The real judge adapter (<see cref="AnthropicJudgeModel"/>) against a stub handler: the refusal fallback, and that
/// every failure path becomes <see cref="JudgeUnavailableException"/> and so an ungraded verdict, never a pass. No
/// request leaves the process.
/// </summary>
public class JudgeModelTests
{
    private const string Verdict =
        """{"correct_options": ["A"], "defensible_options": ["A"], "passages": [{"id": 11, "supports_marked_answer": true}], "reason": "none"}""";

    private static readonly JudgeInput Input = new(
        "Which nerve supplies the deltoid?",
        ["Axillary nerve", "Radial nerve", "Ulnar nerve", "Median nerve"],
        0,
        [new SourcePassage(11, "The axillary nerve supplies the deltoid.")],
        []);

    [Fact]
    public async Task Judge_Sends_FallbackBeta()
    {
        var handler = new StubHandler(_ => Ok(Message("end_turn", Text(Verdict))));

        await Model(handler).CompleteAsync(ClaudeJudge.SystemPrompt, "msg", ClaudeJudge.Schema, CancellationToken.None);

        var request = handler.Requests.Should().ContainSingle().Subject;
        request.Headers.Should().Contain(h => h.Key == "anthropic-beta" && h.Value.Contains(AnthropicQuestionGenerator.FallbackBeta));
        JsonNode.Parse(request.Body)!["fallbacks"]!.GetValue<string>().Should().Be("default");
    }

    [Fact]
    public async Task Judge_ReadsAfter_Fallback()
    {
        var fallback = new JsonObject
        {
            ["type"] = "fallback",
            ["from"] = new JsonObject { ["model"] = "claude-opus-5-5" },
            ["to"] = new JsonObject { ["model"] = "claude-opus-4-8" },
        };
        var handler = new StubHandler(_ => Ok(Message("end_turn", Text("I can't help with that. {\"correct"), fallback, Text(Verdict))));

        var text = await Model(handler).CompleteAsync(ClaudeJudge.SystemPrompt, "msg", ClaudeJudge.Schema, CancellationToken.None);

        text.Should().Be(Verdict);
    }

    [Theory]
    [InlineData("refusal")]
    [InlineData("max_tokens")]
    [InlineData("http400")]
    [InlineData("http500")]
    [InlineData("network")]
    public async Task Judge_Failure_Ungraded(string failure)
    {
        Func<HttpRequestMessage, HttpResponseMessage> reply = failure switch
        {
            "refusal" => _ => Ok(Message("refusal", Text(Verdict))),
            "max_tokens" => _ => Ok(Message("max_tokens", Text("""{"correct_options": ["""))),
            "http400" => _ => Error(HttpStatusCode.BadRequest, "invalid_request_error"),
            "http500" => _ => Error(HttpStatusCode.InternalServerError, "api_error"),
            _ => _ => throw new HttpRequestException("connection refused"),
        };

        var complete = () => Model(new StubHandler(reply))
            .CompleteAsync(ClaudeJudge.SystemPrompt, "msg", ClaudeJudge.Schema, CancellationToken.None);
        var verdict = await new ClaudeJudge(Model(new StubHandler(reply))).GradeAsync(Input, CancellationToken.None);

        await complete.Should().ThrowAsync<JudgeUnavailableException>();
        verdict.Graded.Should().BeFalse();
    }

    [Fact]
    public void Settings_ToString_NoKey()
    {
        var text = new JudgeSettings("placeholder-value", "model-x").ToString();

        text.Should().Contain("model-x").And.Contain("JudgeSettings");
        text.Should().NotContain("placeholder-value").And.NotContain("ApiKey");
    }

    private static AnthropicJudgeModel Model(StubHandler handler) =>
        new(new StubFactory(handler), new JudgeSettings("placeholder", "claude-opus-5-5", MaxRetries: 0));

    private static JsonObject Text(string text) => new() { ["type"] = "text", ["text"] = text };

    private static string Message(string stopReason, params JsonObject[] content) => new JsonObject
    {
        ["id"] = "msg_unit",
        ["type"] = "message",
        ["role"] = "assistant",
        ["model"] = "claude-opus-5-5",
        ["content"] = new JsonArray([.. content]),
        ["stop_reason"] = stopReason,
        ["stop_sequence"] = null,
        ["usage"] = new JsonObject { ["input_tokens"] = 120, ["output_tokens"] = 80 },
    }.ToJsonString();

    private static HttpResponseMessage Ok(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Error(HttpStatusCode status, string type) => new(status)
    {
        Content = new StringContent(
            new JsonObject
            {
                ["type"] = "error",
                ["error"] = new JsonObject { ["type"] = type, ["message"] = "stub" },
            }.ToJsonString(),
            Encoding.UTF8,
            "application/json"),
    };

    private sealed record SentRequest(IReadOnlyList<KeyValuePair<string, IEnumerable<string>>> Headers, string Body);

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public List<SentRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new SentRequest([.. request.Headers], body));
            var response = reply(request);
            response.RequestMessage = request;
            return response;
        }
    }

    /// <summary>A new client per call, as the SDK may dispose it with the <c>AnthropicClient</c>.</summary>
    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
