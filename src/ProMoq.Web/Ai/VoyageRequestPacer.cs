using Microsoft.Extensions.Options;

namespace ProMoq.Web.Ai;

/// <summary>
/// Keeps requests to Voyage within a requests-per-minute and a tokens-per-minute limit over a sliding minute, so the
/// app slows down before Voyage answers 429. The limits start at <see cref="EmbeddingOptions.RequestsPerMinute"/> and
/// <see cref="EmbeddingOptions.TokensPerMinute"/>, and <see cref="SlowDown"/> lowers them when Voyage answers 429
/// anyway (S2.2.4). A singleton: Voyage's limits apply to the whole organisation, whichever caller embeds, so a lowered
/// limit stays lowered until the app restarts. Limits only ever go down, never above the configured values.
/// </summary>
public sealed class VoyageRequestPacer
{
    /// <summary>Voyage's lowest published limits (an account with no payment method): the floor when no figures are stated.</summary>
    public const int LowestRequestsPerMinute = 3;

    /// <inheritdoc cref="LowestRequestsPerMinute"/>
    public const int LowestTokensPerMinute = 10_000;

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _timeProvider;

    // One waiter at a time, in arrival order. Held across waits, so the limits have their own lock.
    private readonly SemaphoreSlim _gate = new(1, 1);

    // Guards everything below. Never held across an await.
    private readonly object _lock = new();
    private readonly Queue<(DateTimeOffset SentAt, int Tokens)> _sent = new();
    private long _tokensInWindow;
    private int _requestsPerMinute;
    private int _tokensPerMinute;

    public VoyageRequestPacer(IOptions<EmbeddingOptions> options, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        _timeProvider = timeProvider;

        // Floors of 1 keep the window check sound: an empty window always admits a request.
        _requestsPerMinute = Math.Max(1, options.Value.RequestsPerMinute);
        _tokensPerMinute = Math.Max(1, options.Value.TokensPerMinute);
    }

    /// <summary>The requests per minute now allowed.</summary>
    public int RequestsPerMinute
    {
        get
        {
            lock (_lock)
            {
                return _requestsPerMinute;
            }
        }
    }

    /// <summary>The estimated tokens per minute now allowed; also the most one request may carry.</summary>
    public int TokensPerMinute
    {
        get
        {
            lock (_lock)
            {
                return _tokensPerMinute;
            }
        }
    }

    /// <summary>Waits until a request of <paramref name="estimatedTokens"/> fits, then counts it as sent.</summary>
    public async Task WaitAsync(int estimatedTokens, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            while (true)
            {
                TimeSpan wait;
                lock (_lock)
                {
                    var now = _timeProvider.GetUtcNow();
                    Prune(now);

                    var requestsFit = _sent.Count < _requestsPerMinute;

                    // An empty window always admits one request, so an estimate above the limit can't wait forever.
                    var tokensFit = _sent.Count == 0 || _tokensInWindow + estimatedTokens <= _tokensPerMinute;
                    if (requestsFit && tokensFit)
                    {
                        _sent.Enqueue((now, estimatedTokens));
                        _tokensInWindow += estimatedTokens;
                        return;
                    }

                    // Wait for the oldest request to leave the window, then check again (the limits may have changed).
                    wait = _sent.Peek().SentAt + Window - now;
                }

                await Task.Delay(wait, _timeProvider, cancellationToken);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Voyage answered 429: lowers the limits for the rest of the app's run. Figures Voyage stated in its answer are
    /// used as they are. Without them, each limit drops to half of what was sent in the last minute, but no lower than
    /// Voyage's lowest published limits. Never raises a limit. Returns the limits now in force.
    /// </summary>
    public (int RequestsPerMinute, int TokensPerMinute) SlowDown(int? statedRequestsPerMinute, int? statedTokensPerMinute)
    {
        lock (_lock)
        {
            Prune(_timeProvider.GetUtcNow());

            if (statedRequestsPerMinute is > 0 || statedTokensPerMinute is > 0)
            {
                if (statedRequestsPerMinute is int requests and > 0)
                {
                    _requestsPerMinute = Math.Min(_requestsPerMinute, requests);
                }

                if (statedTokensPerMinute is int tokens and > 0)
                {
                    _tokensPerMinute = Math.Min(_tokensPerMinute, tokens);
                }
            }
            else
            {
                var halfRequests = Math.Min(_requestsPerMinute, _sent.Count) / 2;
                var halfTokens = (int)(Math.Min(_tokensPerMinute, _tokensInWindow) / 2);
                _requestsPerMinute = Math.Min(_requestsPerMinute, Math.Max(LowestRequestsPerMinute, halfRequests));
                _tokensPerMinute = Math.Min(_tokensPerMinute, Math.Max(LowestTokensPerMinute, halfTokens));
            }

            return (_requestsPerMinute, _tokensPerMinute);
        }
    }

    private void Prune(DateTimeOffset now)
    {
        while (_sent.Count > 0 && now - _sent.Peek().SentAt >= Window)
        {
            _tokensInWindow -= _sent.Dequeue().Tokens;
        }
    }
}
