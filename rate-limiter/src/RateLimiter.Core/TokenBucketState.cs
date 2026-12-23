namespace RateLimiter.Core;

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

    public bool IsIdle(TimeSpan now)
    {
        Refill(now);
        return _credit == _capacity;
    }

    private void Refill(TimeSpan now)
    {
        var elapsed = Math.Min((now - _lastRefill).Ticks, _capacity);
        _credit = Math.Min(_capacity, _credit + elapsed);
        _lastRefill = now;
    }
}
