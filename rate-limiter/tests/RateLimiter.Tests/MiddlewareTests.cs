using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace RateLimiter.Tests;

/// <summary>Tests de punta a punta sobre el pipeline real de ASP.NET Core, con un reloj falso.</summary>
public sealed class MiddlewareTests : IDisposable
{
    private readonly FakeTimeProvider _time = new();
    private WebApplicationFactory<Program>? _factory;

    public void Dispose() => _factory?.Dispose();

    private HttpClient CreateClient(
        int limit = 2,
        string window = "00:00:10",
        string clientIdHeader = "")
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimit:Limit", limit.ToString());
            builder.UseSetting("RateLimit:Window", window);
            builder.UseSetting("RateLimit:ClientIdHeader", clientIdHeader);
            builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(_time));
        });
        return _factory.CreateClient();
    }

    private static string Header(HttpResponseMessage response, string name) =>
        string.Join(",", response.Headers.GetValues(name));

    [Fact]
    public async Task AllowedRequestReachesTheEndpointWithRateLimitHeaders()
    {
        var client = CreateClient(limit: 2);

        var response = await client.GetAsync("/api/items/7");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("2", Header(response, "X-Ratelimit-Limit"));
        Assert.Equal("1", Header(response, "X-Ratelimit-Remaining"));
        var item = await response.Content.ReadFromJsonAsync<Item>();
        Assert.Equal(new Item(7, "item-7"), item);
    }

    [Fact]
    public async Task RequestOverTheLimitGets429WithRetryAfter()
    {
        // 2 cada 10 s con token bucket: una ficha cada 5 s.
        var client = CreateClient(limit: 2, window: "00:00:10");
        await client.GetAsync("/");
        await client.GetAsync("/");

        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("0", Header(response, "X-Ratelimit-Remaining"));
        Assert.Equal("5", Header(response, "X-Ratelimit-Retry-After"));
        Assert.Equal(TimeSpan.FromSeconds(5), response.Headers.RetryAfter?.Delta);
        Assert.Equal("Too many requests.\n", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ClientThatWaitsRetryAfterIsAllowedAgain()
    {
        var client = CreateClient(limit: 2, window: "00:00:10");
        await client.GetAsync("/");
        await client.GetAsync("/");
        var rejected = await client.GetAsync("/");

        _time.Advance(rejected.Headers.RetryAfter!.Delta!.Value);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);
    }

    [Fact]
    public async Task RetryAfterIsRoundedUpToWholeSeconds()
    {
        // 3 por segundo: faltan 333 ms para la próxima ficha, que deben informarse como 1 s y no como 0.
        var client = CreateClient(limit: 3, window: "00:00:01");
        for (var i = 0; i < 3; i++)
        {
            await client.GetAsync("/");
        }

        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("1", Header(response, "Retry-After"));
    }

    [Fact]
    public async Task HealthCheckIsNeverRateLimited()
    {
        var client = CreateClient(limit: 1);

        for (var i = 0; i < 5; i++)
        {
            var response = await client.GetAsync("/healthz");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(response.Headers.Contains("X-Ratelimit-Limit"));
        }
    }

    [Fact]
    public async Task ClientsAreIdentifiedByTheConfiguredHeader()
    {
        var client = CreateClient(limit: 1, clientIdHeader: "X-Api-Key");

        Assert.Equal(HttpStatusCode.OK, (await Send(client, "alice")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Send(client, "alice")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(client, "bob")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(client, apiKey: null)).StatusCode); // usa la IP

        static Task<HttpResponseMessage> Send(HttpClient client, string? apiKey)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/");
            if (apiKey is not null)
            {
                request.Headers.Add("X-Api-Key", apiKey);
            }
            return client.SendAsync(request);
        }
    }

    [Fact]
    public void InvalidConfigurationFailsAtStartup()
    {
        Assert.ThrowsAny<ArgumentOutOfRangeException>(() => CreateClient(limit: 0));
    }

    private sealed record Item(int Id, string Name);
}
