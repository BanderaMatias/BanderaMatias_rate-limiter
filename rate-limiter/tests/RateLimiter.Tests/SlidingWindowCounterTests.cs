using Microsoft.Extensions.Time.Testing;
using RateLimiter.Core;

namespace RateLimiter.Tests;

public sealed class SlidingWindowCounterTests
{
    private readonly FakeTimeProvider _time = new();

    private KeyedRateLimiter Create(int limit, TimeSpan window) =>
        new(RateLimitAlgorithm.SlidingWindowCounter, limit, window, _time);

    [Fact]
    public void ReproducesTheBookExample()
    {
        // 7 requests per minute; 5 requests in the previous minute, 3 so far in this one,
        // and we are 30% into the current minute: 3 + 5 * 0.7 = 6.5 < 7, so one more fits.
        var limiter = Create(7, TimeSpan.FromMinutes(1));
        for (var i = 0; i < 5; i++)
        {
            Assert.True(limiter.TryAcquire("c").Allowed);
        }

        _time.Advance(TimeSpan.FromSeconds(60 + 18));
        for (var i = 0; i < 3; i++)
        {
            Assert.True(limiter.TryAcquire("c").Allowed);
        }

        Assert.True(limiter.TryAcquire("c").Allowed);  // estimate 6.5
        Assert.False(limiter.TryAcquire("c").Allowed); // estimate 7.5
    }

    [Fact]
    public void PreventsTheDoubleBurstAtAFixedWindowBoundary()
    {
        // A fixed-window counter would allow 10 at the end of one window and 10 more at the
        // start of the next: 20 requests in 100 ms.
        var limiter = Create(10, TimeSpan.FromSeconds(1));
        _time.Advance(TimeSpan.FromMilliseconds(900));
        for (var i = 0; i < 10; i++)
        {
            Assert.True(limiter.TryAcquire("c").Allowed);
        }

        _time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.False(limiter.TryAcquire("c").Allowed);

        // Halfway through the new window half of the previous one has slid out: 5 more fit.
        _time.Advance(TimeSpan.FromMilliseconds(500));
        var allowed = Enumerable.Range(0, 10).Count(_ => limiter.TryAcquire("c").Allowed);
        Assert.Equal(5, allowed);
    }

    [Fact]
    public void ReportsRemainingRequests()
    {
        var limiter = Create(3, TimeSpan.FromSeconds(1));

        Assert.Equal(2, limiter.TryAcquire("c").Remaining);
        Assert.Equal(1, limiter.TryAcquire("c").Remaining);
        Assert.Equal(0, limiter.TryAcquire("c").Remaining);
        Assert.Equal(0, limiter.TryAcquire("c").Remaining);
    }

    [Fact]
    public void WhenTheCurrentWindowIsFullRetryAfterSpansIntoTheNextWindow()
    {
        var limiter = Create(2, TimeSpan.FromSeconds(1));
        limiter.TryAcquire("c");
        limiter.TryAcquire("c");

        var rejected = limiter.TryAcquire("c");

        // At the start of the next window the estimate is still 2 * 100% = 2; one tick later it is below 2.
        Assert.False(rejected.Allowed);
        Assert.Equal(TimeSpan.FromSeconds(1) + TimeSpan.FromTicks(1), rejected.RetryAfter);

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(limiter.TryAcquire("c").Allowed);
        _time.Advance(TimeSpan.FromTicks(1));
        Assert.True(limiter.TryAcquire("c").Allowed);
    }

    [Fact]
    public void WhenThePreviousWindowDominatesRetryAfterWaitsForItToSlideOut()
    {
        // Continue the book example: after the 4th request in the current minute the estimate is
        // 4 + 5 * 0.7 = 7.5. It drops below 7 once 5 * weight < 3, i.e. weight < 0.6: 24 s into
        // the minute, 6 s from now.
        var limiter = Create(7, TimeSpan.FromMinutes(1));
        for (var i = 0; i < 5; i++)
        {
            limiter.TryAcquire("c");
        }
        _time.Advance(TimeSpan.FromSeconds(60 + 18));
        for (var i = 0; i < 4; i++)
        {
            Assert.True(limiter.TryAcquire("c").Allowed);
        }

        var rejected = limiter.TryAcquire("c");

        Assert.False(rejected.Allowed);
        Assert.InRange(rejected.RetryAfter, TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(6) + TimeSpan.FromTicks(2));

        _time.Advance(TimeSpan.FromSeconds(6) - TimeSpan.FromMilliseconds(1));
        Assert.False(limiter.TryAcquire("c").Allowed);
        _time.Advance(TimeSpan.FromMilliseconds(2));
        Assert.True(limiter.TryAcquire("c").Allowed);
    }

    [Fact]
    public void ForgetsEverythingAfterTwoQuietWindows()
    {
        var limiter = Create(5, TimeSpan.FromSeconds(1));
        for (var i = 0; i < 5; i++)
        {
            limiter.TryAcquire("c");
        }

        _time.Advance(TimeSpan.FromSeconds(2));
        var allowed = Enumerable.Range(0, 10).Count(_ => limiter.TryAcquire("c").Allowed);
        Assert.Equal(5, allowed);
    }
}
