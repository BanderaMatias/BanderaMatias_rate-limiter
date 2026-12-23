namespace RateLimiter.Core;

/// <summary>
/// Thread-safe, in-memory rate limiter with one token bucket per key (a client IP, an API key, ...).
/// Allows bursts of up to <c>limit</c> requests, and <c>limit</c> requests per <c>window</c> on average.
/// </summary>
/// <remarks>
/// All keys share one lock. Each check is a dictionary lookup plus a few arithmetic operations,
/// so the lock is held for well under a microsecond; sharding it would only pay off at a request
/// rate where a single process is the wrong architecture anyway (see DESIGN.md).
/// </remarks>
public sealed class KeyedRateLimiter
{
    private readonly RateLimitPolicy _policy;
    private readonly TimeProvider _time;
    private readonly long _startTimestamp;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, TokenBucketState> _states = [];
    private TimeSpan _lastSweep;

    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="limit"/> or <paramref name="window"/> is not positive, or the rate is above one request per tick (100 ns).
    /// </exception>
    public KeyedRateLimiter(int limit, TimeSpan window, TimeProvider? time = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(window, TimeSpan.Zero);
        if (window.Ticks < limit)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), $"{limit} requests per {window} is more than one per tick.");
        }

        _policy = new RateLimitPolicy(limit, window);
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
                state = new TokenBucketState(_policy, now);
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
}
