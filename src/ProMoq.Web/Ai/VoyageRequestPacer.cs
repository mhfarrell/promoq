using Microsoft.Extensions.Options;

namespace ProMoq.Web.Ai;

/// <summary>
/// Keeps requests to Voyage within <see cref="EmbeddingOptions.RequestsPerMinute"/> and
/// <see cref="EmbeddingOptions.TokensPerMinute"/> over a sliding minute, so the app slows down before Voyage answers
/// 429. A singleton: Voyage's limits apply to the whole organisation, whichever caller embeds.
/// </summary>
public sealed class VoyageRequestPacer(IOptions<EmbeddingOptions> options, TimeProvider timeProvider)
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly EmbeddingOptions _options = options.Value;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Queue<(DateTimeOffset SentAt, int Tokens)> _sent = new();
    private long _tokensInWindow;

    /// <summary>Waits until a request of <paramref name="estimatedTokens"/> fits, then counts it as sent.</summary>
    public async Task WaitAsync(int estimatedTokens, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            while (true)
            {
                var now = timeProvider.GetUtcNow();
                while (_sent.Count > 0 && now - _sent.Peek().SentAt >= Window)
                {
                    _tokensInWindow -= _sent.Dequeue().Tokens;
                }

                var requestsFit = _sent.Count < _options.RequestsPerMinute;

                // An empty window always admits one request, so an estimate above the limit can't wait forever.
                var tokensFit = _sent.Count == 0 || _tokensInWindow + estimatedTokens <= _options.TokensPerMinute;
                if (requestsFit && tokensFit)
                {
                    _sent.Enqueue((now, estimatedTokens));
                    _tokensInWindow += estimatedTokens;
                    return;
                }

                // Wait for the oldest request to leave the window, then check again.
                await Task.Delay(_sent.Peek().SentAt + Window - now, timeProvider, cancellationToken);
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
