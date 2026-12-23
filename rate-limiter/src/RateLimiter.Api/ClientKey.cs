namespace RateLimiter.Api;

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
