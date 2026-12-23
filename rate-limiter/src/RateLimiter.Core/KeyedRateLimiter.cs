namespace RateLimiter.Core;

public sealed class KeyedRateLimiter
{
    private readonly RateLimitPolicy _policy;
    private readonly TimeProvider _time;
    private readonly long _startTimestamp;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, TokenBucketState> _states = [];
    private TimeSpan _lastSweep;

    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="limit"/> o <paramref name="window"/> no es positivo, o el ritmo supera una request por tick (100 ns).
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

    /// <summary>Cantidad de claves con estado guardado. Se expone para testear el desalojo.</summary>
    internal int TrackedKeys
    {
        get { lock (_lock) return _states.Count; }
    }

    /// <summary>Registra una request de <paramref name="key"/> si está dentro del límite.</summary>
    public RateLimitDecision TryAcquire(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        lock (_lock)
        {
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
    /// Descarta el estado de las claves que llevan inactivas lo suficiente como para ser iguales a una nueva.
    /// Corre en línea, como máximo una vez por ventana.
    /// </summary>
    private void EvictIdleKeys(TimeSpan now)
    {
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
