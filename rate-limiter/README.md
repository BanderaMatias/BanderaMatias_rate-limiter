# Rate Limiter

A per-client HTTP rate limiter in C# / .NET 10, implementing the token bucket and sliding window
counter algorithms from *System Design Interview* (Vol. 1), chapter 4.
See [DESIGN.md](DESIGN.md) for the architecture and trade-offs.

## Run

Requires the .NET 10 SDK.

```sh
dotnet test                                   # 42 tests
dotnet run --project src/RateLimiter.Api      # http://localhost:5226
```

Or with Docker (the build runs the tests):

```sh
docker build -t rate-limiter .
docker run -p 8080:8080 -e RateLimit__Limit=3 -e RateLimit__Window=00:00:10 rate-limiter
```

## Try it

```sh
# Docker: port 8080; dotnet run: port 5226
for i in 1 2 3 4; do curl -si localhost:8080/ | grep -iE "^HTTP|ratelimit|retry"; done
```

```
HTTP/1.1 200 OK            X-Ratelimit-Limit: 3   X-Ratelimit-Remaining: 2
HTTP/1.1 200 OK            X-Ratelimit-Limit: 3   X-Ratelimit-Remaining: 1
HTTP/1.1 200 OK            X-Ratelimit-Limit: 3   X-Ratelimit-Remaining: 0
HTTP/1.1 429 Too Many Requests   Retry-After: 4   X-Ratelimit-Retry-After: 4 ...
```

Requests with an `X-Api-Key` header are limited per key; the rest per IP. `/healthz` is never limited.

## Configuration

`appsettings.json`, section `RateLimit`, or environment variables `RateLimit__<Name>`:

| Setting | Default | Meaning |
|---|---|---|
| `Algorithm` | `TokenBucket` | `TokenBucket` or `SlidingWindowCounter` |
| `Limit` | `10` | Requests allowed per window |
| `Window` | `00:00:01` | Window length (`hh:mm:ss`) |
| `ClientIdHeader` | `X-Api-Key` | Header identifying the client; empty = always use the IP |

## Layout

```
src/RateLimiter.Core     algorithms + KeyedRateLimiter (no dependencies)
src/RateLimiter.Api      ASP.NET Core app: middleware, config, metrics, health check
tests/RateLimiter.Tests  unit, property and integration tests (xUnit)
```
