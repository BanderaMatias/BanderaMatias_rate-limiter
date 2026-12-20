namespace RateLimiter.Core;

/// <summary>
/// Sliding window counter (the hybrid of fixed window and sliding log described in the book).
/// Counts requests in fixed windows and estimates the count over the last <c>Window</c> as
/// <c>current + previous * (fraction of the previous window still inside the sliding window)</c>.
/// A request is allowed while that estimate is below <c>Limit</c>.
/// </summary>
/// <remarks>
/// O(1) memory per key, and no burst of 2x the limit at a fixed-window boundary. The trade-off is
/// that it assumes requests in the previous window were evenly spread, so it can be slightly off.
/// Windows are aligned to the limiter's start time, not to the wall clock.
/// </remarks>
internal sealed class SlidingWindowCounterState(RateLimitPolicy policy, TimeSpan now) : IKeyState
{
    private long _windowIndex = now.Ticks / policy.Window.Ticks;
    private int _current;
    private int _previous;

    public RateLimitDecision TryAcquire(TimeSpan now)
    {
        Advance(now);

        var estimate = Estimate(now);
        if (estimate < policy.Limit)
        {
            _current++;
            // Further requests fit while estimate + 1 + k < Limit.
            var remaining = (int)Math.Ceiling(policy.Limit - (estimate + 1));
            return new RateLimitDecision(true, policy.Limit, Math.Max(0, remaining), TimeSpan.Zero);
        }

        return new RateLimitDecision(false, policy.Limit, 0, TimeUntilAllowed(now));
    }

    public bool IsIdle(TimeSpan now)
    {
        Advance(now);
        return _current == 0 && _previous == 0;
    }

    /// <summary>Rolls the counters forward if <paramref name="now"/> is in a later fixed window.</summary>
    private void Advance(TimeSpan now)
    {
        var index = now.Ticks / policy.Window.Ticks;
        if (index == _windowIndex)
        {
            return;
        }

        // Only the window immediately before the current one overlaps the sliding window.
        _previous = index == _windowIndex + 1 ? _current : 0;
        _current = 0;
        _windowIndex = index;
    }

    private double Estimate(TimeSpan now)
    {
        var previousWeight = 1 - ElapsedInWindow(now) / policy.Window.Ticks;
        return _current + _previous * previousWeight;
    }

    private double ElapsedInWindow(TimeSpan now) => now.Ticks - _windowIndex * policy.Window.Ticks;

    /// <summary>
    /// Solves <c>Estimate(now + t) &lt; Limit</c> for the smallest t, assuming no other requests arrive.
    /// Only called when the current estimate is at or over the limit.
    /// </summary>
    private TimeSpan TimeUntilAllowed(TimeSpan now)
    {
        double window = policy.Window.Ticks;
        double limit = policy.Limit;
        var elapsed = ElapsedInWindow(now);

        double waitTicks;
        if (_current >= limit)
        {
            // The current window alone is full: wait for it to end, then until enough of it
            // (now the previous window) has slid out: current * (1 - t / window) < limit.
            waitTicks = (window - elapsed) + window * (1 - limit / _current);
        }
        else
        {
            // Wait until enough of the previous window has slid out:
            // current + previous * (1 - (elapsed + t) / window) < limit.
            waitTicks = window * (1 - (limit - _current) / _previous) - elapsed;
        }

        // The inequality is strict, so round to the first whole tick past the boundary.
        return TimeSpan.FromTicks((long)Math.Floor(waitTicks) + 1);
    }
}
