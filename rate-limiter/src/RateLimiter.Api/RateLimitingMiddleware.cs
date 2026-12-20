using System.Diagnostics.Metrics;
using System.Globalization;
using Microsoft.Extensions.Options;
using RateLimiter.Core;

namespace RateLimiter.Api;

/// <summary>
/// Checks every request against the limiter. Allowed requests continue down the pipeline;
/// the rest get 429 Too Many Requests. Both carry the X-Ratelimit-* headers from the book.
/// </summary>
public sealed class RateLimitingMiddleware(
    RequestDelegate next,
    KeyedRateLimiter limiter,
    IOptions<RateLimitOptions> options,
    RateLimitMetrics metrics,
    ILogger<RateLimitingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var key = ClientKey.Resolve(context, options.Value.ClientIdHeader);
        var decision = limiter.TryAcquire(key);
        metrics.Record(decision.Allowed);

        var headers = context.Response.Headers;
        headers["X-Ratelimit-Limit"] = decision.Limit.ToString(CultureInfo.InvariantCulture);
        headers["X-Ratelimit-Remaining"] = decision.Remaining.ToString(CultureInfo.InvariantCulture);

        if (decision.Allowed)
        {
            await next(context);
            return;
        }

        // Headers carry whole seconds; round up so a client that waits that long is never rejected again.
        var retryAfterSeconds = Math.Max(1, (long)Math.Ceiling(decision.RetryAfter.TotalSeconds))
            .ToString(CultureInfo.InvariantCulture);
        headers["X-Ratelimit-Retry-After"] = retryAfterSeconds;
        headers.RetryAfter = retryAfterSeconds;

        logger.LogDebug("Rate limited {ClientKey}; retry after {RetryAfter}", key, decision.RetryAfter);

        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await context.Response.WriteAsync("Too many requests.\n", context.RequestAborted);
    }
}

internal static class ClientKey
{
    /// <summary>
    /// The value of <paramref name="clientIdHeader"/> if the request sends it, otherwise the remote IP.
    /// The prefixes keep a client id that looks like an IP from sharing a bucket with that IP.
    /// </summary>
    /// <remarks>
    /// Behind a reverse proxy the remote IP is the proxy's: enable forwarded headers for trusted proxies there.
    /// </remarks>
    public static string Resolve(HttpContext context, string? clientIdHeader)
    {
        if (!string.IsNullOrEmpty(clientIdHeader))
        {
            var id = context.Request.Headers[clientIdHeader].ToString();
            if (id.Length > 0)
            {
                return "id:" + id;
            }
        }

        return "ip:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
    }
}

/// <summary>Publishes a "ratelimiter.decisions" counter tagged by outcome (view with dotnet-counters or OpenTelemetry).</summary>
public sealed class RateLimitMetrics
{
    public const string MeterName = "RateLimiter.Api";

    private static readonly KeyValuePair<string, object?> Allowed = new("outcome", "allowed");
    private static readonly KeyValuePair<string, object?> Rejected = new("outcome", "rejected");

    private readonly Counter<long> _decisions;

    public RateLimitMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        _decisions = meter.CreateCounter<long>("ratelimiter.decisions", description: "Rate-limit decisions by outcome.");
    }

    public void Record(bool allowed) => _decisions.Add(1, allowed ? Allowed : Rejected);
}
