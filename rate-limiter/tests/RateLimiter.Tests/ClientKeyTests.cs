using System.Net;
using Microsoft.AspNetCore.Http;
using RateLimiter.Api;

namespace RateLimiter.Tests;

public sealed class ClientKeyTests
{
    private static DefaultHttpContext Request(string? apiKey = null)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.9");
        if (apiKey is not null)
        {
            context.Request.Headers["X-Api-Key"] = apiKey;
        }
        return context;
    }

    [Fact]
    public void UsesTheHeaderWhenPresent() =>
        Assert.Equal("id:abc", ClientKey.Resolve(Request("abc"), "X-Api-Key"));

    [Fact]
    public void FallsBackToTheIpWhenTheHeaderIsMissingOrEmpty()
    {
        Assert.Equal("ip:203.0.113.9", ClientKey.Resolve(Request(), "X-Api-Key"));
        Assert.Equal("ip:203.0.113.9", ClientKey.Resolve(Request(""), "X-Api-Key"));
    }

    [Fact]
    public void IgnoresHeadersWhenNoneIsConfigured() =>
        Assert.Equal("ip:203.0.113.9", ClientKey.Resolve(Request("abc"), null));

    [Fact]
    public void AnIdThatLooksLikeAnIpDoesNotShareItsBucket() =>
        Assert.NotEqual(ClientKey.Resolve(Request("203.0.113.9"), "X-Api-Key"), ClientKey.Resolve(Request(), null));

    [Fact]
    public void UnknownRemoteAddressStillYieldsAKey() =>
        Assert.Equal("ip:unknown", ClientKey.Resolve(new DefaultHttpContext(), null));
}
