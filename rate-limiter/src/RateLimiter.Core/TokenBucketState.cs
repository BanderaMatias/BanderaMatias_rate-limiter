namespace RateLimiter.Core;

/// <summary>
/// Token bucket: holds up to <c>Limit</c> tokens, each request takes one, and one token
/// is added every <c>Window / Limit</c>. A new key starts with a full bucket, so bursts of
/// up to <c>Limit</c> requests are allowed; the long-run rate is <c>Limit</c> per <c>Window</c>.
/// Not thread-safe: <see cref="KeyedRateLimiter"/> serializes access.
/// </summary>
/// <remarks>
/// Tokens are stored as "credit" measured in ticks of refill time (one token = <c>_ticksPerToken</c>)
/// rather than as a double, so refill, consumption and retry-after are exact integer arithmetic.
/// <c>now</c> is monotonic time and never decreases between calls.
/// </remarks>
internal sealed class TokenBucketState(RateLimitPolicy policy, TimeSpan now)
{
    private readonly long _ticksPerToken = policy.TicksPerToken;
    private readonly long _capacity = policy.TicksPerToken * policy.Limit;
    private long _credit = policy.TicksPerToken * policy.Limit;
    private TimeSpan _lastRefill = now;

    public RateLimitDecision TryAcquire(TimeSpan now)
    {
        Refill(now);

        if (_credit >= _ticksPerToken)
        {
            _credit -= _ticksPerToken;
            return new RateLimitDecision(true, policy.Limit, (int)(_credit / _ticksPerToken), TimeSpan.Zero);
        }

        var retryAfter = TimeSpan.FromTicks(_ticksPerToken - _credit);
        return new RateLimitDecision(false, policy.Limit, 0, retryAfter);
    }

    /// <summary>True when the bucket is full again, so it would decide exactly like a brand-new one.</summary>
    public bool IsIdle(TimeSpan now)
    {
        Refill(now);
        return _credit == _capacity;
    }

    private void Refill(TimeSpan now)
    {
        // Elapsed time is credit; cap first so a long idle period cannot overflow.
        var elapsed = Math.Min((now - _lastRefill).Ticks, _capacity);
        _credit = Math.Min(_capacity, _credit + elapsed);
        _lastRefill = now;
    }
}
