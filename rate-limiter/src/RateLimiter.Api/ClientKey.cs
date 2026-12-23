namespace RateLimiter.Api;

internal static class ClientKey
{
    /// <summary>
    /// Devuelve el valor de <paramref name="clientIdHeader"/> si la request lo envía; si no, la IP remota.
    /// </summary>
    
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
