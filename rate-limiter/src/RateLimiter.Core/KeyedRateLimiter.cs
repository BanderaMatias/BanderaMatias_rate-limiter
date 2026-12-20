namespace RateLimiter.Core;

/// <summary>
/// Thread-safe, in-memory rate limiter that keeps independent state per key
/// (a client IP, an API key, ...). Allows <c>limit</c> requests per <c>window</c> using the chosen algorithm.
/// </summary>
/// <remarks>
/// All keys share one lock. Each check is a dictionary lookup plus a few arithmetic operations,
/// so the lock is held for well under a microsecond; sharding it would only pay off at a request
/// rate where a single process is the wrong architecture anyway (see DESIGN.md).
/// </remarks>
public sealed class KeyedRateLimiter
{
    private readonly RateLimitPolicy _policy;
    private readonly RateLimitAlgorithm _algorithm;
    private readonly TimeProvider _time;
    private readonly long _startTimestamp;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, IKeyState> _states = [];
    private TimeSpan _lastSweep;

    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="limit"/> or <paramref name="window"/> is not positive, or the rate is above one request per tick (100 ns).
    /// </exception>
    public KeyedRateLimiter(RateLimitAlgorithm algorithm, int limit, TimeSpan window, TimeProvider? time = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(window, TimeSpan.Zero);
        if (window.Ticks < limit)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), $"{limit} requests per {window} is more than one per tick.");
        }
        if (!Enum.IsDefined(algorithm))
        {
            throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Unknown algorithm.");
        }

        _policy = new RateLimitPolicy(limit, window);
        _algorithm = algorithm;
        _time = time ?? TimeProvider.System;
        _startTimestamp = _time.GetTimestamp();
    }

    /// <summary>Number of keys currently holding state. Exposed for tests of the eviction logic.</summary>
    internal int TrackedKeys
    {
        get { lock (_lock) return _states.Count; }
    }

    /// <summary>Records a request for <paramref name="key"/> if it is within the limit.</summary>
    public RateLimitDecision TryAcquire(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        lock (_lock)
        {
            // Monotonic time since construction: immune to wall-clock adjustments.
            var now = _time.GetElapsedTime(_startTimestamp);

            if (now - _lastSweep >= _policy.Window)
            {
                EvictIdleKeys(now);
            }

            if (!_states.TryGetValue(key, out var state))
            {
                state = NewState(now);
                _states.Add(key, state);
            }

            return state.TryAcquire(now);
        }
    }

    /// <summary>
    /// Drops the state of keys that have been quiet long enough to be indistinguishable from a new key,
    /// so memory stays proportional to active clients and eviction never changes a decision.
    /// Runs inline, at most once per window, instead of on a background timer: no extra thread, no lifecycle to manage.
    /// </summary>
    private void EvictIdleKeys(TimeSpan now)
    {
        // Removing while enumerating is allowed for Dictionary<K,V> since .NET Core 3.0.
        foreach (var (key, state) in _states)
        {
            if (state.IsIdle(now))
            {
                _states.Remove(key);
            }
        }
        _lastSweep = now;
    }

    private IKeyState NewState(TimeSpan now) => _algorithm switch
    {
        RateLimitAlgorithm.TokenBucket => new TokenBucketState(_policy, now),
        RateLimitAlgorithm.SlidingWindowCounter => new SlidingWindowCounterState(_policy, now),
        _ => throw new InvalidOperationException($"Unknown algorithm {_algorithm}."),
    };
}

internal sealed record RateLimitPolicy(int Limit, TimeSpan Window)
{
    /// <summary>Refill time of one token. Integer division: at most 1 tick per token faster than exact.</summary>
    public long TicksPerToken => Window.Ticks / Limit;
}

/// <summary>Per-key algorithm state. Not thread-safe: <see cref="KeyedRateLimiter"/> serializes access.</summary>
/// <remarks><c>now</c> is monotonic time and never decreases between calls.</remarks>
internal interface IKeyState
{
    RateLimitDecision TryAcquire(TimeSpan now);

    /// <summary>True when this state would make the same decisions as a brand-new one.</summary>
    bool IsIdle(TimeSpan now);
}
