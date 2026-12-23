using Microsoft.Extensions.Options;
using RateLimiter.Api;
using RateLimiter.Core;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<RateLimitOptions>(builder.Configuration.GetSection(RateLimitOptions.Section));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(services =>
{
    var options = services.GetRequiredService<IOptions<RateLimitOptions>>().Value;
    return new KeyedRateLimiter(options.Limit, options.Window, services.GetRequiredService<TimeProvider>());
});
builder.Services.AddSingleton<RateLimitMetrics>();
builder.Services.AddHealthChecks();

var app = builder.Build();

// Crea el limitador ahora para que una mala configuración falle al arrancar.
app.Services.GetRequiredService<KeyedRateLimiter>();
var settings = app.Services.GetRequiredService<IOptions<RateLimitOptions>>().Value;
app.Logger.LogInformation(
    "Rate limiting with token bucket: {Limit} requests per {Window} per client",
    settings.Limit, settings.Window);

app.MapHealthChecks("/healthz");
app.UseWhen(
    context => !context.Request.Path.StartsWithSegments("/healthz"),
    branch => branch.UseMiddleware<RateLimitingMiddleware>());

// Endpoints de ejemplo que representan la API protegida.
app.MapGet("/", () => "Hello! This request was within the rate limit.\n");
app.MapGet("/api/items/{id:int}", (int id) => new { id, name = $"item-{id}" });

app.Run();

public partial class Program;
