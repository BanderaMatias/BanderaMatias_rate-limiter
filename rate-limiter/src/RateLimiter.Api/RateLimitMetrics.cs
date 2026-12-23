using System.Diagnostics.Metrics;

namespace RateLimiter.Api;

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
