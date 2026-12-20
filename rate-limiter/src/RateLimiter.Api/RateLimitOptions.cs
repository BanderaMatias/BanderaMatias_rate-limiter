using RateLimiter.Core;

namespace RateLimiter.Api;

/// <summary>Bound from the "RateLimit" configuration section (appsettings.json or RateLimit__* env vars).</summary>
public sealed class RateLimitOptions
{
    public const string Section = "RateLimit";

    public RateLimitAlgorithm Algorithm { get; set; } = RateLimitAlgorithm.TokenBucket;

    public int Limit { get; set; } = 10;

    public TimeSpan Window { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Header that identifies the client (e.g. "X-Api-Key"). When unset, or when a request
    /// does not send it, the client is identified by its IP address.
    /// </summary>
    public string? ClientIdHeader { get; set; }
}
