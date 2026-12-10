using Microsoft.Extensions.Options;

namespace ProMoq.Web.Ai;

/// <summary>
/// Keeps requests to Voyage within a requests-per-minute and a tokens-per-minute limit over a sliding minute, so the
/// app slows down before Voyage answers 429. The limits start at <see cref="EmbeddingOptions.RequestsPerMinute"/> and
/// <see cref="EmbeddingOptions.TokensPerMinute"/>, and <see cref="SlowDown"/> lowers them when Voyage answers 429
/// anyway (S2.2.4). After each full minute with no 429 they double again, up to their ceiling: the configured values,
/// or lower limits Voyage stated, which hold until the app restarts. A singleton: Voyage's limits apply to the whole
/// organisation, whichever caller embeds.
/// </summary>
public sealed class VoyageRequestPacer
{
    /// <summary>Voyage's lowest published limits (an account with no payment method): the floor when no figures are stated.</summary>
    public const int LowestRequestsPerMinute = 3;

    /// <inheritdoc cref="LowestRequestsPerMinute"/>
    public const int LowestTokensPerMinute = 10_000;

    /// <summary>Each full quiet period this long (no 429) doubles a lowered limit, up to its ceiling.</summary>
    public static readonly TimeSpan RecoveryStep = TimeSpan.FromMinutes(1);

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

    // What recovery climbs back to: the configured limits, lowered for good by limits Voyage states.
    private int _requestsCeiling;
    private int _tokensCeiling;

    // The last 429, or the last recovery step since it.
    private DateTimeOffset _quietSince;

    public VoyageRequestPacer(IOptions<EmbeddingOptions> options, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        _timeProvider = timeProvider;

        // Floors of 1 keep the window check sound: an empty window always admits a request.
        _requestsPerMinute = _requestsCeiling = Math.Max(1, options.Value.RequestsPerMinute);
        _tokensPerMinute = _tokensCeiling = Math.Max(1, options.Value.TokensPerMinute);
        _quietSince = timeProvider.GetUtcNow();
    }

    /// <summary>The requests per minute now allowed.</summary>
    public int RequestsPerMinute
    {
        get
        {
            lock (_lock)
            {
                Recover(_timeProvider.GetUtcNow());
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
                Recover(_timeProvider.GetUtcNow());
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
                    Recover(now);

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
    /// Voyage answered 429: lowers the limits. Figures Voyage stated in its answer are used as they are, and become the
    /// ceiling until the app restarts. Without them, each limit drops to half of what was sent in the last minute, but
    /// no lower than Voyage's lowest published limits, and recovers after quiet minutes. Never raises a limit. Returns
    /// the limits now in force.
    /// </summary>
    public (int RequestsPerMinute, int TokensPerMinute) SlowDown(int? statedRequestsPerMinute, int? statedTokensPerMinute)
    {
        lock (_lock)
        {
            var now = _timeProvider.GetUtcNow();
            Prune(now);
            Recover(now);

            if (statedRequestsPerMinute is > 0 || statedTokensPerMinute is > 0)
            {
                if (statedRequestsPerMinute is int requests and > 0)
                {
                    _requestsCeiling = Math.Min(_requestsCeiling, requests);
                    _requestsPerMinute = Math.Min(_requestsPerMinute, requests);
                }

                if (statedTokensPerMinute is int tokens and > 0)
                {
                    _tokensCeiling = Math.Min(_tokensCeiling, tokens);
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

            _quietSince = now;
            return (_requestsPerMinute, _tokensPerMinute);
        }
    }

    /// <summary>Doubles lowered limits once per full <see cref="RecoveryStep"/> since the last 429, up to their ceilings.</summary>
    private void Recover(DateTimeOffset now)
    {
        if (_requestsPerMinute >= _requestsCeiling && _tokensPerMinute >= _tokensCeiling)
        {
            return;
        }

        var quietSteps = (now - _quietSince).Ticks / RecoveryStep.Ticks;
        if (quietSteps < 1)
        {
            return;
        }

        _quietSince += TimeSpan.FromTicks(RecoveryStep.Ticks * quietSteps);

        // 31 doublings take any positive int past int.MaxValue, so more are never needed.
        var doublings = (int)Math.Min(quietSteps, 31);
        _requestsPerMinute = (int)Math.Min(_requestsCeiling, (long)_requestsPerMinute << doublings);
        _tokensPerMinute = (int)Math.Min(_tokensCeiling, (long)_tokensPerMinute << doublings);
    }

    private void Prune(DateTimeOffset now)
    {
        while (_sent.Count > 0 && now - _sent.Peek().SentAt >= Window)
        {
            _tokensInWindow -= _sent.Dequeue().Tokens;
        }
    }
}
