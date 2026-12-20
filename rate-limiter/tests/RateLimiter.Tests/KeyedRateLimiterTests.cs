using Microsoft.Extensions.Time.Testing;
using RateLimiter.Core;

namespace RateLimiter.Tests;

/// <summary>Behaviour every algorithm must share.</summary>
public sealed class KeyedRateLimiterTests
{
    public static TheoryData<RateLimitAlgorithm> Algorithms => [RateLimitAlgorithm.TokenBucket, RateLimitAlgorithm.SlidingWindowCounter];

    private static readonly TimeSpan Window = TimeSpan.FromSeconds(1);
    private readonly FakeTimeProvider _time = new();

    private KeyedRateLimiter Create(RateLimitAlgorithm algorithm, int limit) => new(algorithm, limit, Window, _time);

    [Theory]
    [InlineData(0, 10_000_000)]
    [InlineData(-1, 10_000_000)]
    [InlineData(1, 0)]
    [InlineData(1, -10_000_000)]
    [InlineData(11, 10)] // more than one request per tick
    public void RejectsInvalidSettings(int limit, long windowTicks)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new KeyedRateLimiter(RateLimitAlgorithm.TokenBucket, limit, TimeSpan.FromTicks(windowTicks)));
    }

    [Fact]
    public void RejectsUnknownAlgorithm()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new KeyedRateLimiter((RateLimitAlgorithm)42, 1, Window));
    }

    [Fact]
    public void RejectsNullKey()
    {
        var limiter = Create(RateLimitAlgorithm.TokenBucket, 1);
        Assert.Throws<ArgumentNullException>(() => limiter.TryAcquire(null!));
    }

    [Theory]
    [MemberData(nameof(Algorithms))]
    public void LimitsEachKeyIndependently(RateLimitAlgorithm algorithm)
    {
        var limiter = Create(algorithm, 2);

        Assert.True(limiter.TryAcquire("a").Allowed);
        Assert.True(limiter.TryAcquire("a").Allowed);
        Assert.False(limiter.TryAcquire("a").Allowed);

        Assert.True(limiter.TryAcquire("b").Allowed);
        Assert.True(limiter.TryAcquire("b").Allowed);
        Assert.False(limiter.TryAcquire("b").Allowed);
    }

    [Theory]
    [MemberData(nameof(Algorithms))]
    public void ConcurrentRequestsNeverExceedTheLimit(RateLimitAlgorithm algorithm)
    {
        // Time is frozen, so exactly `limit` requests per key may succeed however the threads interleave.
        const int limit = 100;
        const int keys = 8;
        var limiter = Create(algorithm, limit);
        var allowedPerKey = new int[keys];

        Parallel.For(0, keys * limit * 5, new ParallelOptions { MaxDegreeOfParallelism = 16 }, i =>
        {
            var key = i % keys;
            if (limiter.TryAcquire($"key-{key}").Allowed)
            {
                Interlocked.Increment(ref allowedPerKey[key]);
            }
        });

        Assert.All(allowedPerKey, allowed => Assert.Equal(limit, allowed));
    }

    [Theory]
    [MemberData(nameof(Algorithms))]
    public void RetryAfterIsTheExactWaitUntilTheNextAllowedRequest(RateLimitAlgorithm algorithm)
    {
        // Property check over a pseudo-random but reproducible traffic pattern. Rejected requests
        // have no side effects, so we can probe one tick before RetryAfter and then at RetryAfter.
        var limiter = Create(algorithm, 7);
        var random = new Random(12345);
        var rejections = 0;

        for (var i = 0; i < 2_000; i++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(random.Next(0, 120)));
            var decision = limiter.TryAcquire("c");
            if (decision.Allowed)
            {
                continue;
            }

            rejections++;
            Assert.True(decision.RetryAfter > TimeSpan.Zero);

            _time.Advance(decision.RetryAfter - TimeSpan.FromTicks(1));
            Assert.False(limiter.TryAcquire("c").Allowed, $"request {i}: allowed before RetryAfter");

            _time.Advance(TimeSpan.FromTicks(1));
            Assert.True(limiter.TryAcquire("c").Allowed, $"request {i}: still rejected at RetryAfter");
        }

        Assert.True(rejections > 100, "the traffic pattern should exercise rejections");
    }

    [Theory]
    [MemberData(nameof(Algorithms))]
    public void EvictsKeysThatHaveBeenQuietForTwoWindows(RateLimitAlgorithm algorithm)
    {
        var limiter = Create(algorithm, 3);
        limiter.TryAcquire("gone");

        _time.Advance(2 * Window);
        limiter.TryAcquire("new"); // eviction runs inline, at most once per window

        Assert.Equal(1, limiter.TrackedKeys);
    }

    [Theory]
    [MemberData(nameof(Algorithms))]
    public void KeepsKeysThatStillAffectDecisions(RateLimitAlgorithm algorithm)
    {
        var limiter = Create(algorithm, 3);

        _time.Advance(0.9 * Window);
        limiter.TryAcquire("recent");
        _time.Advance(0.1 * Window);
        limiter.TryAcquire("other"); // triggers eviction: "recent" has not refilled / slid out yet

        Assert.Equal(2, limiter.TrackedKeys);
    }
}
