using System.Collections.Concurrent;
using System.Text.Json;

namespace ProMoq.AiEvals.Reporting;

/// <summary>Which client a metered response came through.</summary>
public enum UsageSource
{
    ClaudeGenerator,
    ClaudeJudge,
    Voyage,
}

/// <summary>Tokens counted for one source. Voyage reports one total, counted as input.</summary>
public sealed record UsageTotals(int Calls, long InputTokens, long OutputTokens);

/// <summary>
/// Sums provider-reported token usage from successful responses, per source. Thread-safe: questions are generated in
/// parallel. Counts every billed reply, including retries, rejected questions and the judge.
/// </summary>
public sealed class UsageMeter
{
    private readonly ConcurrentDictionary<UsageSource, UsageTotals> _totals = new();

    public UsageTotals For(UsageSource source) => _totals.GetValueOrDefault(source, new UsageTotals(0, 0, 0));

    public void Add(UsageSource source, long input, long output) =>
        _totals.AddOrUpdate(source,
            _ => new UsageTotals(1, input, output),
            (_, t) => new UsageTotals(t.Calls + 1, t.InputTokens + input, t.OutputTokens + output));

    /// <summary>
    /// Reads <c>usage</c> from a response body: Claude's <c>input_tokens</c> (plus cache reads and writes) and
    /// <c>output_tokens</c>, or Voyage's <c>total_tokens</c>. Returns false when the body carries no usage.
    /// </summary>
    public static bool TryReadUsage(string body, out long input, out long output)
    {
        input = 0;
        output = 0;
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("usage", out var usage)
                || usage.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            input = Read(usage, "input_tokens") + Read(usage, "cache_creation_input_tokens")
                + Read(usage, "cache_read_input_tokens") + Read(usage, "total_tokens");
            output = Read(usage, "output_tokens");
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static long Read(JsonElement usage, string name) =>
        usage.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var n) ? n : 0;
}

/// <summary>Buffers each successful JSON response and adds its <c>usage</c> to the meter. The body stays readable.</summary>
public sealed class UsageMeteringHandler(UsageMeter meter, UsageSource source) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        if (response.IsSuccessStatusCode && response.Content is not null)
        {
            await response.Content.LoadIntoBufferAsync(cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (UsageMeter.TryReadUsage(body, out var input, out var output))
            {
                meter.Add(source, input, output);
            }
        }

        return response;
    }
}
