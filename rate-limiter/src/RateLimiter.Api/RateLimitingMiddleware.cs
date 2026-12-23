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
