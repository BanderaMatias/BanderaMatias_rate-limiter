namespace RateLimiter.Core;

internal sealed record RateLimitPolicy(int Limit, TimeSpan Window)
{
    /// <summary>Tiempo de recarga de una ficha. Es una división entera: como mucho, 1 tick por ficha más rápido que el valor exacto.</summary>
    public long TicksPerToken => Window.Ticks / Limit;
}
