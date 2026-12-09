namespace ProMoq.Tests.Shared;

/// <summary>
/// A clock that never sleeps: each timer fires at once and moves the clock forward by its due time, recording it.
/// Lets tests check waits (Retry-After, backoff, pacing) without real delays.
/// </summary>
public sealed class InstantTimeProvider : TimeProvider
{
    private readonly object _lock = new();
    private readonly List<TimeSpan> _delays = [];
    private DateTimeOffset _now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    public IReadOnlyList<TimeSpan> Delays
    {
        get
        {
            lock (_lock)
            {
                return _delays.ToArray();
            }
        }
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_lock)
        {
            return _now;
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (dueTime == Timeout.InfiniteTimeSpan)
        {
            return new NoTimer();
        }

        lock (_lock)
        {
            _delays.Add(dueTime);
            _now += dueTime;
        }

        ThreadPool.QueueUserWorkItem(_ => callback(state));
        return new NoTimer();
    }
}

/// <summary>
/// Like <see cref="InstantTimeProvider"/>, except that the first timer due in exactly <c>hold</c> doesn't fire until
/// <see cref="Release"/>, so a test can look at the app mid-wait, or cancel the wait. Every other timer fires at once.
/// </summary>
public sealed class HoldingTimeProvider(TimeSpan hold) : TimeProvider
{
    private readonly object _lock = new();
    private readonly TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private DateTimeOffset _now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
    private (TimerCallback Callback, object? State)? _heldTimer;
    private bool _holdUsed;

    /// <summary>Completes when the timer to hold has been created (the app is now waiting on it).</summary>
    public Task Held => _held.Task;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_lock)
        {
            return _now;
        }
    }

    /// <summary>Moves the clock past the held wait and fires its timer.</summary>
    public void Release()
    {
        (TimerCallback Callback, object? State) timer;
        lock (_lock)
        {
            timer = _heldTimer ?? throw new InvalidOperationException("No timer is held.");
            _heldTimer = null;
            _now += hold;
        }

        ThreadPool.QueueUserWorkItem(_ => timer.Callback(timer.State));
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (dueTime == Timeout.InfiniteTimeSpan)
        {
            return new NoTimer();
        }

        lock (_lock)
        {
            if (!_holdUsed && dueTime == hold)
            {
                _holdUsed = true;
                _heldTimer = (callback, state);
                _held.SetResult();
                return new NoTimer();
            }

            _now += dueTime;
        }

        ThreadPool.QueueUserWorkItem(_ => callback(state));
        return new NoTimer();
    }
}

/// <summary>A timer handle for the test clocks, which schedule callbacks themselves.</summary>
internal sealed class NoTimer : ITimer
{
    public bool Change(TimeSpan dueTime, TimeSpan period) => true;

    public void Dispose()
    {
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
