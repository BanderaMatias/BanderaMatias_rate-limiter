namespace RateLimiter.Api;

public sealed class RateLimitOptions
{
    public const string Section = "RateLimit";

    public int Limit { get; set; } = 10;

    public TimeSpan Window { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Header que identifica al cliente. Si no está configurado, o si la
    /// request no lo envía, el cliente se identifica por su dirección IP.
    /// </summary>
    public string? ClientIdHeader { get; set; }
}
