using Microsoft.Extensions.Time.Testing;
using RateLimiter.Core;

namespace RateLimiter.Tests;

/// <summary>Validación, aislamiento entre claves, concurrencia y desalojo. Las cuentas de la recarga están en <see cref="TokenBucketTests"/>.</summary>
public sealed class KeyedRateLimiterTests
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(1);
    private readonly FakeTimeProvider _time = new();

    private KeyedRateLimiter Create(int limit) => new(limit, Window, _time);

    [Theory]
    [InlineData(0, 10_000_000)]
    [InlineData(-1, 10_000_000)]
    [InlineData(1, 0)]
    [InlineData(1, -10_000_000)]
    [InlineData(11, 10)] // más de una request por tick
    public void RejectsInvalidSettings(int limit, long windowTicks)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new KeyedRateLimiter(limit, TimeSpan.FromTicks(windowTicks)));
    }

    [Fact]
    public void RejectsNullKey()
    {
        var limiter = Create(1);
        Assert.Throws<ArgumentNullException>(() => limiter.TryAcquire(null!));
    }

    [Fact]
    public void LimitsEachKeyIndependently()
    {
        var limiter = Create(2);

        Assert.True(limiter.TryAcquire("a").Allowed);
        Assert.True(limiter.TryAcquire("a").Allowed);
        Assert.False(limiter.TryAcquire("a").Allowed);

        Assert.True(limiter.TryAcquire("b").Allowed);
        Assert.True(limiter.TryAcquire("b").Allowed);
        Assert.False(limiter.TryAcquire("b").Allowed);
    }

    [Fact]
    public void ConcurrentRequestsNeverExceedTheLimit()
    {
        // El tiempo está congelado: deben permitirse exactamente `limit` requests por clave, sin importar cómo se intercalen los hilos.
        const int limit = 100;
        const int keys = 8;
        var limiter = Create(limit);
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

    [Fact]
    public void RetryAfterIsTheExactWaitUntilTheNextAllowedRequest()
    {
        // Test de propiedad sobre un tráfico pseudoaleatorio pero reproducible. Las requests rechazadas
        // no gastan fichas, así que se puede probar un tick antes de RetryAfter y después justo en RetryAfter.
        var limiter = Create(7);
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

    [Fact]
    public void EvictsKeysWhoseBucketIsFullAgain()
    {
        var limiter = Create(3);
        limiter.TryAcquire("gone");

        _time.Advance(Window);
        limiter.TryAcquire("new"); // el desalojo corre en línea, como máximo una vez por ventana

        Assert.Equal(1, limiter.TrackedKeys);
    }

    [Fact]
    public void KeepsKeysThatStillAffectDecisions()
    {
        var limiter = Create(3);

        _time.Advance(0.9 * Window);
        limiter.TryAcquire("recent");
        _time.Advance(0.1 * Window);
        limiter.TryAcquire("other"); // dispara el desalojo: "recent" todavía no se recargó

        Assert.Equal(2, limiter.TrackedKeys);
    }
}
