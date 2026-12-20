using Microsoft.Extensions.Time.Testing;
using RateLimiter.Core;

namespace RateLimiter.Tests;

public sealed class TokenBucketTests
{
    // 4 requests per second: one token every 250 ms.
    private readonly FakeTimeProvider _time = new();
    private readonly KeyedRateLimiter _limiter;

    public TokenBucketTests()
    {
        _limiter = new KeyedRateLimiter(RateLimitAlgorithm.TokenBucket, 4, TimeSpan.FromSeconds(1), _time);
    }

    private RateLimitDecision Acquire() => _limiter.TryAcquire("client");

    private void Drain()
    {
        while (Acquire().Allowed) { }
    }

    [Fact]
    public void AllowsABurstUpToTheLimitThenRejects()
    {
        Assert.Equal(new RateLimitDecision(true, 4, 3, TimeSpan.Zero), Acquire());
        Assert.Equal(new RateLimitDecision(true, 4, 2, TimeSpan.Zero), Acquire());
        Assert.Equal(new RateLimitDecision(true, 4, 1, TimeSpan.Zero), Acquire());
        Assert.Equal(new RateLimitDecision(true, 4, 0, TimeSpan.Zero), Acquire());

        Assert.Equal(new RateLimitDecision(false, 4, 0, TimeSpan.FromMilliseconds(250)), Acquire());
    }

    [Fact]
    public void RefillsOneTokenPerInterval()
    {
        Drain();

        _time.Advance(TimeSpan.FromMilliseconds(249));
        var rejected = Acquire();
        Assert.False(rejected.Allowed);
        Assert.Equal(TimeSpan.FromMilliseconds(1), rejected.RetryAfter);

        _time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(Acquire().Allowed);
        Assert.False(Acquire().Allowed);
    }

    [Fact]
    public void PartialRefillCarriesOver()
    {
        Drain();

        // 600 ms buys 2.4 tokens: two requests, then 0.4 of a token left over.
        _time.Advance(TimeSpan.FromMilliseconds(600));
        Assert.True(Acquire().Allowed);
        Assert.True(Acquire().Allowed);

        var rejected = Acquire();
        Assert.False(rejected.Allowed);
        Assert.Equal(TimeSpan.FromMilliseconds(150), rejected.RetryAfter);
    }

    [Fact]
    public void RejectedRequestsDoNotConsumeTokens()
    {
        Drain();
        for (var i = 0; i < 10; i++)
        {
            Assert.False(Acquire().Allowed);
        }

        _time.Advance(TimeSpan.FromMilliseconds(250));
        Assert.True(Acquire().Allowed);
    }

    [Fact]
    public void LongIdlePeriodRefillsOnlyUpToCapacity()
    {
        Drain();
        _time.Advance(TimeSpan.FromDays(365));

        for (var i = 0; i < 4; i++)
        {
            Assert.True(Acquire().Allowed);
        }
        Assert.False(Acquire().Allowed);
    }

    [Fact]
    public void SustainedRateMatchesTheLimit()
    {
        Drain();

        // Requests every 100 ms for 10 s: only one per 250 ms gets through.
        var allowed = 0;
        for (var i = 0; i < 100; i++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(100));
            if (Acquire().Allowed)
            {
                allowed++;
            }
        }

        Assert.Equal(40, allowed);
    }
}
