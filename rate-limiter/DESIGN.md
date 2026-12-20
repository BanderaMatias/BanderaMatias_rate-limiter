# Rate Limiter — Design

Implementation of chapter 4 of *System Design Interview* (Vol. 1), "Design a Rate Limiter":
a server-side limiter that throttles each client to N requests per time window and answers
the excess with `429 Too Many Requests`.

## Scope

**In scope** (what the book asks for in a single node):

- Two algorithms from the chapter, selectable by configuration: **token bucket** and **sliding window counter**.
- Per-client limits, where the client is an API key header or, failing that, the IP address.
- The book's response contract: `429`, `X-Ratelimit-Limit`, `X-Ratelimit-Remaining`,
  `X-Ratelimit-Retry-After` (plus the standard `Retry-After`).
- Thread safety, bounded memory, logs, metrics, health check, container image.

**Out of scope, on purpose:** a distributed store (Redis), per-endpoint rule files, and a
standalone proxy. Each is discussed below as an extension, but building them here would add
infrastructure and code without changing what the prototype demonstrates.

## Architecture

```
HTTP request
    │
    ▼
RateLimitingMiddleware  (RateLimiter.Api)       ── resolves client key, writes headers, 429s
    │  TryAcquire(key)
    ▼
KeyedRateLimiter        (RateLimiter.Core)      ── one lock, Dictionary<key, state>, eviction
    │
    ├── TokenBucketState
    └── SlidingWindowCounterState
```

- **`RateLimiter.Core`** has no dependencies beyond the BCL. Its whole public surface is one
  class with one method: `new KeyedRateLimiter(algorithm, limit, window).TryAcquire(key)`,
  returning a `RateLimitDecision`. Locking, per-key state, time and memory management are
  hidden inside it (a "deep module" in APOSD terms).
- **`RateLimiter.Api`** is an ASP.NET Core app: configuration, the middleware, two demo
  endpoints standing in for the protected API, `/healthz`.
- The book places the limiter as middleware in front of the API servers. Here it is
  middleware inside the API process. Turning it into a separate gateway means putting a
  reverse proxy (e.g. YARP) behind the same middleware; the core does not change.

## Algorithms

Both algorithms implement a small internal `IKeyState` interface:
`TryAcquire(now)` and `IsIdle(now)`. `now` is monotonic time since the limiter was created
(`TimeProvider.GetElapsedTime`), so wall-clock changes (NTP, DST) cannot affect decisions.

### Token bucket

Capacity `limit`; one token is added every `window / limit`; a new client starts full.
It allows bursts up to `limit` and enforces `limit / window` on average. This is the default
because it is the simplest to reason about and gives exact `Remaining` and `Retry-After`.

Implementation detail worth knowing: tokens are stored as **credit in ticks** (100 ns units of
refill time) instead of a `double`. Refill is "add the elapsed ticks", a request costs
`window / limit` ticks, and `RetryAfter` is "cost minus credit". Everything is exact integer
arithmetic, so there are no rounding edge cases in tests or in production. The only
approximation is the integer division `window.Ticks / limit`, which makes the rate at most
one tick per token faster than requested.

### Sliding window counter

Keeps two counters per client: requests in the current fixed window and in the previous one.
The count over the last `window` is estimated as
`current + previous × (portion of the previous window still inside the sliding window)`.
A request is allowed while the estimate is below `limit` (the book's 3 + 5 × 0.7 = 6.5 < 7
example is a unit test).

It removes the fixed-window flaw (2× the limit across a boundary, also tested) with O(1)
memory per client, at the cost of assuming the previous window's requests were evenly spread.
`Retry-After` is obtained by solving the estimate inequality for time; this is the only
floating-point code in the core.

### Not implemented

- **Fixed window counter**: strictly worse than the sliding window counter for the same cost.
- **Sliding window log**: exact, but stores a timestamp per request (O(limit) memory per client).
- **Leaking bucket**: needs a queue and a worker to process requests at a constant rate,
  which changes the request flow from "reject" to "delay" — a different product.

## Concurrency

One `Lock` protects the dictionary and all per-key state. A check is a dictionary lookup plus
a few arithmetic operations, so the lock is held for a fraction of a microsecond. That is far
from being the bottleneck of an HTTP server. Lock striping or `ConcurrentDictionary` with
per-key locks would add code and subtle races (eviction vs. use) for no measurable gain;
this follows "don't optimize prematurely". The concurrency test hammers 8 keys from 16 threads
with the clock frozen and asserts that exactly `limit` requests per key were allowed.

The check is synchronous: there is no I/O, so `async` would only add overhead.

## Memory: idle-key eviction

Without eviction the dictionary grows with every IP ever seen. A key is dropped when its state
is **indistinguishable from a brand-new one** (full bucket, or both counters zero). That
makes eviction invisible to clients: it never changes a decision.

The sweep runs inline at most once per window, while the lock is already held, instead of on a
background timer: no extra thread, nothing to dispose, deterministic in tests. The cost is an
O(active keys) pass once per window on one request. With very large windows (hours) or millions
of keys it would be worth moving to a timer or a time-ordered structure.

## Error handling

- Invalid settings (`limit ≤ 0`, `window ≤ 0`, more than one request per tick, unknown
  algorithm) throw `ArgumentOutOfRangeException` from the constructor. The API resolves the
  limiter during startup, so a bad configuration stops the process with a clear message
  instead of failing on the first request (tested).
- An unparseable enum or `TimeSpan` in configuration fails at startup via the configuration binder.
- `null` keys throw; requests without a client id fall back to the IP, and without an IP to
  `ip:unknown` (all such requests share one bucket — failing closed rather than unlimited).
- The `Retry-After` header is rounded **up** to whole seconds and is at least 1, so a client
  that honours it is never rejected again for the same reason.

## Operational concerns

- **Logging**: startup logs the effective policy; each rejection is logged at `Debug`
  (enabled in Development) to avoid log floods during an attack.
- **Metrics**: a `ratelimiter.decisions` counter tagged `outcome=allowed|rejected`, via
  `System.Diagnostics.Metrics` (`dotnet-counters monitor -n RateLimiter.Api --counters RateLimiter.Api`,
  or any OpenTelemetry exporter).
- **Health**: `/healthz` is excluded from limiting so load balancers are never throttled.
- **Deployment**: `Dockerfile` runs the tests during the build and ships a non-root
  runtime image. All settings can be overridden with environment variables
  (`RateLimit__Limit=100`, `RateLimit__Window=00:01:00`, ...).
- **Timeouts / connection limits**: Kestrel's defaults (30 s request-header timeout,
  130 s keep-alive) are already defensive for this service, which makes no outbound calls;
  connection pools and circuit breakers only become relevant with a remote store (below).

## Trade-offs and how this would scale

| Decision | Benefit | Cost |
|---|---|---|
| In-memory, per process | No network hop, no extra infrastructure, trivially correct | With N instances behind a load balancer each enforces its own limit (≈ N× overall) unless traffic is sticky |
| Single lock | Simple, obviously correct | Throughput ceiling far above what one HTTP node serves |
| Inline eviction | No background thread | One request per window pays an O(keys) sweep |
| One global policy | Small config surface | No per-endpoint / per-tier limits |

To make it distributed, as the book describes, the per-key state moves to Redis and each
algorithm becomes an atomic Lua script (check-and-decrement in one round trip, which also
avoids the race condition the book mentions). That is where defensive design starts to
matter: a small, bounded connection pool, a tight timeout (a few ms) on each Redis call,
a circuit breaker, and an explicit **fail-open** policy so a Redis outage degrades to "no
limiting" instead of "no service". `KeyedRateLimiter` would become an interface at that point —
with only one implementation today, introducing it now would be speculative.

**Why not `System.Threading.RateLimiting`?** .NET ships token bucket and sliding window limiters
and ASP.NET Core has rate-limiting middleware. In production I would start there; the
point of this exercise is to implement the algorithms, so they are written from scratch.

## Testing

`dotnet test` runs 42 tests in under a second. Time is controlled with `FakeTimeProvider`, so
no test sleeps and every test is deterministic.

- **Algorithm tests**: bursts, refill, partial refill, rejected requests not consuming tokens,
  idle cap, sustained rate; the book's sliding-window example, the fixed-window boundary
  burst, both `Retry-After` branches, full reset.
- **Shared behaviour (both algorithms)**: validation, key isolation, concurrency, eviction
  only of idle keys, and a property test: over 2,000 pseudo-random requests (seeded), every
  rejection's `RetryAfter` is exact — rejected one tick before it, allowed at it.
- **Integration**: the real ASP.NET Core pipeline via `WebApplicationFactory`: headers, 429
  body, `Retry-After` rounding, recovery after waiting, header-based client ids, health check
  exemption, algorithm selection, startup failure on bad config.

## How AI was used

<!-- TODO(author): rewrite this section in your own words before submitting. -->

The prototype was built with Claude Code (Claude Opus). Roughly:

- I chose the problem, the language (C#) and the scope; the AI proposed the two-project
  layout and the single-class public API, which I reviewed.
- The AI wrote the first version of the algorithms, middleware and tests. I checked the
  algorithms against the book and walked through the math of the sliding-window
  `Retry-After` and the integer token-bucket representation (both are explained in comments).
- Generated code that was more complex than needed was simplified (e.g. a separate limiter
  interface and floating-point tokens were dropped).
- There is no code in the repository that I cannot explain.
