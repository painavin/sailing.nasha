# Rate limiting

> Feature: [Public passages and location privacy](../../features.md#public-passages-and-location-privacy), [Monitoring and diagnostics](../../features.md#monitoring-and-diagnostics).
> Last updated: 2026-12-16. Owns the limiter, its windows, its table bound and how the caller's address is read. The per-route limits stay where their settings live (linked in the table).

One `IRateLimiter` serves every route that needs a best-effort brake.
It replaces four private copies: the basemap token's counter, `PerAddressRateLimiter` (stats), the public passages counter and the client-log counter.

## Where it lives

- `Libs/NashaApi/Common/Http/RateLimiter.cs`: `IRateLimiter.TryAcquire(policy, clientKey, limit, now)` and the `RateLimiter` singleton.
- `Libs/NashaApi/Common/Http/RateLimitPolicy.cs`: `RateLimitPolicy` (name, window, optional total cap), the five named policies in `RateLimitPolicies`, and `RateLimiterOptions` with its validator.
- `Libs/NashaApi/Common/Http/ClientAddress.cs`: the one way to read the caller's address.
- Registered once in `NashaApiServices.AddNashaApi`, so NashaFn and NashaWeb share the code.
- The APIs pass the time they already read from `TimeProvider`, so tests drive the clock directly.

## Why not `System.Threading.RateLimiting`

The standard limiter (and the ASP.NET rate-limiting middleware built on it) was considered first and does not fit:

- `Libs/NashaApi` may not reference ASP.NET host types or the Functions SDK, so the middleware cannot run in the Functions host and NashaWeb the same way.
- The standard fixed-window limiter takes no clock: its windows reset on its own timers, so the clock-jump and window-edge cases cannot be tested.
- The limits change at run time (the owner edits them in settings); the standard limiter fixes its permit count when a partition is created.

## How it counts

- A fixed window per policy and per instance; every client's count resets together when the window passes.
- A call is allowed while the client's count in the window is below its limit; refused calls are not counted.
- A clock that moves backwards starts a fresh window.
- A missing or empty key counts under one shared `unknown` key.
- The table holds at most `RateLimiterOptions.MaxTrackedClients` keys per policy (`Nasha:RateLimiter:MaxTrackedClients`, default 10,000, 1 to 1,000,000, checked at startup).
  When it is full the oldest key is dropped, so a flood of made-up addresses can neither grow memory nor refuse the next real visitor.
- Keys are held for one window and never logged or stored; the limiter logs nothing.
- Several instances count separately, so this is a brake on a runaway client, not a guarantee.

## The routes

All five windows are **one minute** (`RateLimitPolicies`).
A refused call returns `Error.RateLimited`, which both hosts answer as 429 with a problem body; no route sends `Retry-After`.

| Policy | Route | Key | Limit (owner of the value) | Message |
|---|---|---|---|---|
| `public-files-<container>` (one per allowlisted container) | `GET /api/public-files/token` | caller address | `Nasha:PublicFiles:Containers:<container>:RateLimitPerMinute`, see [public files](../site/public-files.md#3-the-route) | Too many public file token requests; try again in a minute. |
| `public-stats` | `GET /api/stats/lifetime` | caller address | `Nasha:Site:PublicRateLimitPerMinute`, see [settings](../settings/settings.md) | Too many requests; try again in a minute. |
| `public-passages` | `GET /api/public/passages` | caller address | `Nasha:Site:PublicRateLimitPerMinute`, see [settings](../settings/settings.md) | Too many requests; try again in a minute. |
| `logbook-search` | `GET /api/vessels/{vesselId}/logbook/search` | signed-in user (after the role check) | `LogbookApi.SearchesPerMinute`, see [logbook search](../logbook/logbook.md#7-search) | Too many searches; try again in a minute. |
| `client-log` | `POST /api/client-log` | signed-in user | 30 a window each (`ClientLogApi.PerCallerLimit`) and 120 for everyone (`ClientLogApi.TotalLimit`, the policy's `TotalLimit`) | none: the host answers a bare 429 |

The 30 and 120 are owned here; [observability section 8](observability.md#8-operations-diagnosing-a-failure-and-reading-timing) links to this table.

## The caller's address

`ClientAddress.From` is the only reader, used by every host and route:

- the **last public** `X-Forwarded-For` entry: the one Static Web Apps appended, because the first is whatever the caller sends. The Functions host's own proxy adds one more internal entry after it (a loopback or private address, seen on 2026-12-17 as every visit event having no location), so internal entries (loopback, private, link-local, shared `100.64/10`, unique-local) are skipped from the right;
- it accepts `addr` or `addr:port` (IPv6 as `[addr]:port`); an entry that is not an address stops the scan and gives the connection's address, and with no public entry the last valid one is used (Local, tests);
- with no usable header it uses the connection's address;
- it assumes one trusted proxy (Static Web Apps) in front of the host's own hop; **check live** that visitors get their own keys, for example that the visit events carry a city.

Before 2026-12-11 the basemap and stats routes read the **first** entry, which a caller can set to anything, so they could be bypassed; they now match public passages.

## Tests

`Tests/NashaLib.Tests/Common/Http/RateLimiterFacts.cs` covers the limiter and each route's window and limit; the per-route behaviour (the refusal message and 429) is in `PublicFilesFacts`, `StatsApiFacts`, `PublicPassagesApiFacts` and `ClientLogFacts`.
