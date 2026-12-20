using Microsoft.Extensions.Options;
using RateLimiter.Api;
using RateLimiter.Core;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<RateLimitOptions>(builder.Configuration.GetSection(RateLimitOptions.Section));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(services =>
{
    var options = services.GetRequiredService<IOptions<RateLimitOptions>>().Value;
    return new KeyedRateLimiter(options.Algorithm, options.Limit, options.Window, services.GetRequiredService<TimeProvider>());
});
builder.Services.AddSingleton<RateLimitMetrics>();
builder.Services.AddHealthChecks();

var app = builder.Build();

// Build the limiter now so a bad configuration fails at startup instead of on the first request.
app.Services.GetRequiredService<KeyedRateLimiter>();
var settings = app.Services.GetRequiredService<IOptions<RateLimitOptions>>().Value;
app.Logger.LogInformation(
    "Rate limiting with {Algorithm}: {Limit} requests per {Window} per client",
    settings.Algorithm, settings.Limit, settings.Window);

// Health checks come from load balancers and orchestrators; never throttle them.
app.MapHealthChecks("/healthz");
app.UseWhen(
    context => !context.Request.Path.StartsWithSegments("/healthz"),
    branch => branch.UseMiddleware<RateLimitingMiddleware>());

// Stand-ins for the API being protected.
app.MapGet("/", () => "Hello! This request was within the rate limit.\n");
app.MapGet("/api/items/{id:int}", (int id) => new { id, name = $"item-{id}" });

app.Run();

// Lets the integration tests reference the entry point via WebApplicationFactory<Program>.
public partial class Program;
