namespace RateLimiter.Core;

internal sealed record RateLimitPolicy(int Limit, TimeSpan Window)
{
    /// <summary>Refill time of one token. Integer division: at most 1 tick per token faster than exact.</summary>
    public long TicksPerToken => Window.Ticks / Limit;
}
