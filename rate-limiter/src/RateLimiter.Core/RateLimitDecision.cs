namespace RateLimiter.Core;

/// <summary>The outcome of one rate-limit check.</summary>
/// <param name="Allowed">Whether the request may proceed.</param>
/// <param name="Limit">The configured number of requests per window.</param>
/// <param name="Remaining">
/// How many more requests the client could make right now. Exact for the token bucket,
/// an estimate for the sliding window counter (which is itself an approximation).
/// </param>
/// <param name="RetryAfter">How long until a request would be allowed. Zero when <paramref name="Allowed"/>.</param>
public readonly record struct RateLimitDecision(bool Allowed, int Limit, int Remaining, TimeSpan RetryAfter);

public enum RateLimitAlgorithm
{
    TokenBucket,
    SlidingWindowCounter,
}
