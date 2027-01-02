# GPS fix serving: how the processed data is served

> Feature: [Public passages and location privacy](../../features.md#public-passages-and-location-privacy), [Stats page](../../features.md#stats-page).
> Last updated: 2027-01-01 (one `StartToleranceM` and one `ToSeconds`). Earlier: 2026-12-31 (the Owner's end-of-Leg route in the role table). Earlier: 2026-12-21 (the role order Public, Crew, Lookout, Editor, Owner). How the Segments, the newest GPS fix, the public passages and the lifetime counters are served through the API: routes, roles, paging, caches, rate limits and the cache header. Moved out of [GPS fix processing](gps-fix-processing.md) (its old sections 5.5, 5.6, 6.4, 6.6, 6.7, 7.3 and 8) and folded together with the old passage log, public passages and lifetime stats guides. Built from the code on `main` (the code is the truth).
> Siblings: [GPS fix processing](gps-fix-processing.md) (how GPS fixes become Segments and counters) and [GPS fix privacy](gps-fix-privacy.md) (the rules that decide what may leave: the delay, the hold-back, zones, the Owner's hide). This page says **how an answer is carried**; it never restates a privacy rule.

**Where the numbers live.** Every tunable setting has its default, range and unit in the generated [settings reference](../../guides/settings-reference.md), and only there; section 10 says what each does.

Constants that are in code and are not catalog settings (the page size, the point and GPS fix limits, the cache lifetimes and headers) are in [section 11](#11-constants-of-serving), and only there. The public site values (`GET /api/public/site`) have their own owner, [public site values](../site/public-site-values.md), which states their cache numbers.

## 1. What is served, and to whom

| Route | Who | What it carries | Section |
|---|---|---|---|
| `GET /api/tracking/segments` | Lookout, Crew, Editor, Owner | The Legs and Stays, exact, with each Leg's simplified track | [3](#3-the-crew-segments-api) |
| `GET /api/tracking/latest` | the same (the simulated vessel needs Editor) | The newest valid GPS fix | [4](#4-the-latest-gps-fix-api) |
| `GET /api/public/passages` | anonymous | The public passages and public Stays (computed by the privacy rules) | [5](#5-the-anonymous-passages-endpoint) |
| `GET /api/stats/lifetime` | anonymous | The lifetime counters | [6](#6-the-lifetime-stats-endpoint) |
| `GET /api/public/site` | anonymous | The settings the public site shows, and the region text | [7](#7-the-public-site-values) |
| `GET /api/timelapse/years`, `/years/{year}` | everyone; the role picks the source on the server | A season's Legs | [8](#8-the-season-timelapse) |

The Owner-only writes beside them (the eye, the Stay kind, the Process buttons) are in [section 2](#2-who-may-call-what); the rules they carry are in [privacy §9](gps-fix-privacy.md#9-hiding-a-passage) and [processing §3.2](gps-fix-processing.md#32-the-run-service).

**The crew and the public paths read the same position log and never share an answer.**
The crew path returns exact positions to a signed-in role; the public path goes through one door and the pure rule builder, and only its output type can leave.

```mermaid
flowchart TD
    store[("Position log: GPS fixes")]
    seg[("Segment documents")]
    subgraph CREW["Crew path: exact, signed in"]
        c1["SegmentsApi: role check first"]
        c2["Clean the GPS fixes of the Legs, slice per Leg"]
        c3["One simplification for the answer"]
        c4["Crew, Lookout, Editor, Owner: no-store"]
    end
    subgraph PUBLIC["Public path: anonymous"]
        p1["PublicPassagesApi: rate limit, memory cache"]
        p2["PublicPassageSource: the one door"]
        p3["Clean per Leg, then the builder: delay, hold-back, zones, the Owner's hide"]
        p4["Simplify, trim again, round: PublicPassage and PublicStay only"]
        p5["The public: cached for a short time"]
    end
    subgraph KEY["Key"]
        k1["a part or a store"] -->|"data: a read or an answer"| k2["a part or a store"]
        k3["a part"] -.->|"control: a check or a limit"| k4["another part"]
    end
    store --> c1
    seg --> c1
    c1 --> c2 --> c3 --> c4
    p1 -.-> p2
    p2 --> p3 --> p4 --> p1
    store --> p2
    seg --> p2
    p1 --> p5
```

## 2. Who may call what

The role is checked **on the server for every call**, **before the body is read**, in `NashaApi` (`RoleGuard`), so both hosts share the check; the hosts only route (NashaWeb `Apps/NashaWeb/Apis/Tracking/*Endpoints.cs`, NashaFn `Webs/NashaFn/Apis/Http/Tracking/*.cs`).
Static Web Apps route rules (`Webs/NashaSite/public/staticwebapp.config.json`) gate the same routes by role as a second layer; hiding a card in the UI is cosmetic, never access control.

| Data | Anonymous | Guest | Lookout | Crew | Editor | Owner | Route or setting | Role check in code |
|---|---|---|---|---|---|---|---|---|
| Current position | no | no | exact | exact | exact | exact | `GET /api/tracking/latest` (the simulated vessel needs Editor) | `TrackingApi.GetLatestAsync` (`TrackingApi.cs:57`, `:63`), `RoleGuard.RequireLocationAccess` (`RoleGuard.cs:37`) |
| Past passages | yes (delayed, trimmed) | yes | yes | yes | yes | yes | `GET /api/public/passages` | none: anonymous by design; reads only the live source's output |
| Season timelapse (a year's Legs) | yes (the public passages, delayed, trimmed) | yes (same) | exact | exact | exact | exact | `GET /api/timelapse/years`, `/years/{year}` | `TimelapseApi.ReadsExactLegs`, then `SegmentsApi.Authorise` for the exact source; the public source is the seam `ITimelapsePublicLegs` ([timelapse](timelapse.md#2-the-endpoints)) |
| Stays, exact (centre, radius, times) | no | no | exact | exact | exact | exact | in `GET /api/tracking/segments` | `SegmentsApi.GetSegmentsAsync` (`SegmentsApi.cs:57`, `:63`) |
| Stays, public (kind, two times, one rounded position) | yes (delayed, filtered like a passage) | yes | yes | yes | yes | yes | `GET /api/public/passages`, field `stays` | none: anonymous by design; reads only the live source's output ([GPS fix privacy §7](gps-fix-privacy.md#7-stays-in-the-public-answer)) |
| Segments and Leg lines | no | no | exact | exact | exact | exact | `GET /api/tracking/segments` | same; SWA route `/api/tracking/segments` allows `crew`, `lookout`, `editor`, `owner` |
| Raw GPS fixes | no | no | no | no | no | no | no route returns them; the CLI reads them for Navin with his sign-in | `ProductionGuard` on `NashaApp` (prod: `--env prod`, owner sign-in, confirmation) |
| Lifetime stats | yes | yes | yes | yes | yes | yes | `GET /api/stats/lifetime` | none: anonymous by design |
| Privacy zones | no | no | no | no | no | read and write | settings `Nasha:Public:PrivacyZones` (`/api/settings*`) | settings API read and edit roles (Owner), checked on every call; the page route `/admin*` is Owner |
| The tracking and public settings | no | no | no | no | no | read and write | the settings catalog rows of [section 10](#10-settings-of-serving) | same (Editor sees only the rows whose read role allows it; these are Owner only) |
| Hide or show one passage | no | no | no | no | no | yes | `PUT /api/tracking/passages/{segmentId}/visibility`; SWA route `/api/tracking/passages/*` allows `owner` | `PassageVisibilityApi.CheckAccess` first, before a body is read, on both hosts (`NashaFn` test: `ProcessHostFacts`) |
| Which Legs and Stays the Owner hid (`publicVisible`) | no | no | no | no | no | yes | on the Leg or Stay in `GET /api/tracking/segments` | `SegmentsApi` sends it to the Owner only |
| End the newest Leg by hand, or reopen it | no | no | no | no | no | yes | `PUT /api/tracking/passages/{segmentId}/owner-end`; SWA route `/api/tracking/passages/*` allows `owner` | `OwnerEndApi.CheckAccess` first, before a body is read, on both hosts; a signed-in role below Owner is told 404 ([GPS fix processing §5.3](gps-fix-processing.md#the-owners-end-of-leg-mark)) |
| Set the kind of a Stay | no | no | no | no | no | yes | `PUT /api/tracking/stays/{segmentId}/kind`; SWA route `/api/tracking/stays/*` allows `owner` | `StayKindApi.CheckAccess` first, before a body is read, on both hosts (`ProcessHostFacts`) |
| Process positions button, last run | no | no | no | no | no | yes | `POST /api/tracking/process`, `GET /api/tracking/process/last` | `ProcessApi.CheckAccess` (`ProcessApi.cs:72`) first, before a body is read; SWA route `/api/tracking/process*` allows `owner` |
| The public site values (`cruisingRegion`, the general plans, the region text, the map switches) | yes | yes | yes | yes | yes | yes | `GET /api/public/site` | none: anonymous by design; a fixed record ([public site values](../site/public-site-values.md)) |

- **Exact** means the true position, **including inside a privacy zone**: zones apply to the public only.
- Crew, Lookout, Editor and Owner see exact positions: each includes the ones before it (`RoleRules.Satisfies`), so the Lookout has the Crew's position rights, and also the logbook as Crew reads it.
- The crew cards on Where we are are fetched after sign-in and never built into a page; the roles list for showing them is `LOCATION_ROLES` in `Webs/NashaSite/src/lib/site-tabs.ts`. Hiding is cosmetic; the API checks on every call.
- `GET /api/tracking/latest` and `GET /api/tracking/segments` have a Static Web Apps rule allowing `crew`, `lookout`, `editor` and `owner`; the server check is still the control.
- A person on the CLI is not a role: `NashaApp` on production needs `--env prod`, Navin's own Azure sign-in and a confirmation.

## 3. The crew segments API

[`SegmentsApi`](../../../Libs/NashaApi/Tracking/SegmentsApi.cs), mapped in NashaWeb `TrackingEndpoints.cs` and NashaFn `GetSegments.cs`; `no-store`, never anonymous. Exact positions, including inside privacy zones. Logging is counts only. No page calls any other track route.

### 3.1 The request and the roles

`GET /api/tracking/segments?from=&until=&cursor=` (optional `vessel`): Lookout, Crew, Editor and Owner may call it ([section 2](#2-who-may-call-what)); a Guest and the anonymous are refused, and the simulated vessel needs Editor.
`Authorise` checks the vessel role, then `RequireLocationAccess`, before anything is read.
A vessel that does not exist is NotFound; a `cursor` sent with a range is a validation error.

```mermaid
flowchart TD
    req["GET /api/tracking/segments"] --> role{"Vessel role, then Crew or above?"}
    role -- no --> deny["Refused: nothing is read"]
    role -- yes --> mode{"A from or until given?"}
    mode -- no --> page["Whole log: list the Segments, newest first, cut after the cursor, take one page (3.2)"]
    mode -- yes --> range["Explicit range: parse the times, hold an asked from to the widest range, list the Segments overlapping it (3.3)"]
    range --> cap{"More than the most segments allowed?"}
    cap -- yes --> refuse["Refused: narrow it"]
    cap -- no --> legs
    page --> legs["The Legs of this answer"]
    legs --> gpsread["ONE range read of GPS fixes from the first Leg's start to the last Leg's end"]
    gpsread --> many{"More than the GPS fix limit?"}
    many -- yes --> refuse2["Refused: narrow it"]
    many -- no --> clean["Clean with PositionLogCleaner and the current options: the same cleaning the splitter used"]
    clean --> slice["Slice the cleaned GPS fixes per Leg, from its start to its end"]
    slice --> simp["ONE simplification tolerance for all the Legs, doubled until the answer fits the point cap (TrackSimplifier)"]
    simp --> build["Build the response: a track per Leg, centre and radius per Stay, publicVisible for the Owner only"]
    build --> out["200, no-store"]
```

### 3.2 The whole log, a page at a time

- **With no range** (the Where we are page): the whole log, **newest first, `SegmentsApi.PageSize` at a time** (a constant, [section 11](#11-constants-of-serving)), by a cursor.
  `SegmentCursor` is an opaque base64url JSON `{vessel, start ticks, id, loaded}`: the oldest segment sent so far and how many have been sent.
- The next page is the segments strictly before that `(start, id)`, so a Reprocess or a new Stay arriving between pages cannot shift or repeat a row (a position, not an offset).
- A cursor for another vessel, a bad one or one sent with a range is a 400, never an exception.
- The total sent stops at [`ApiMaxSegments`](../../guides/settings-reference.md#nasha-tracking-segments-apimaxsegments) (the cursor carries `loaded`): the last page is cut to fit, carries `capped: true` and no `nextCursor` when older segments remain, and the page says "Older passages are not shown."
  A page can never trip the refusal of a range, because the smallest `ApiMaxSegments` is far above the page size.
- The answer also carries `olderStay` (the Stay just older than the page when the next older segment is one, never counted in the page, so the oldest Leg on the page can be titled "X to Y" before the older page loads) and `legsOlder` (the number of Legs older than the page, so a Leg's number does not change as pages arrive).
  - Both go to every role allowed to read segments, like the Stays themselves.

```mermaid
sequenceDiagram
    participant B as Browser (Where we are)
    participant A as SegmentsApi
    participant S as Segment store
    B->>A: GET segments (no range, no cursor)
    A->>S: list every Segment of the vessel
    A->>A: sort newest first by (start, id)
    A-->>B: page 1, nextCursor (vessel, start, id, loaded), olderStay, legsOlder
    B->>A: GET segments with the cursor
    A->>A: keep the Segments strictly before (start, id)
    alt older Segments remain and loaded plus this page is below ApiMaxSegments
        A-->>B: page 2, a new nextCursor, olderStay, legsOlder
    else older Segments remain but ApiMaxSegments is reached
        A-->>B: the last page cut to fit, capped true, no nextCursor
    else nothing older
        A-->>B: the last page, no nextCursor
    end
```

### 3.3 Explicit ranges

- **With a range** (`from` or `until`; the season timelapse's crew year is one): the Segments overlapping it, all at once.
  - An explicit `from` is held to the widest range ([`ApiMaxRangeDays`](../../guides/settings-reference.md#nasha-tracking-segments-apimaxrangedays)); an answer with more segments than `ApiMaxSegments` is refused ("narrow it"). With only `until`, the range starts at the earliest GPS fix and is not held to the widest range, but the segment and GPS fix limits still apply.
- Times with no offset count as UTC; they are stored and sent in UTC.

### 3.4 The track of each Leg

- Each Leg carries its line as a GeoJSON Feature of a LineString with one time per coordinate: the GPS fixes in `[start, end]` from **one range read** for all the Legs of the answer, **cleaned with the current options** (so the line matches what the splitter saw), sliced per Leg and simplified by `TrackSimplifier` with **one tolerance for all Legs**, doubled until the whole answer fits `TrackingApi.MaxPoints`.
- The cap on GPS fixes and points applies to each answer, so to each page. The tolerance is one per answer, so a Leg is always on the same page and looks the same on every load; it differs from a Leg on another page only when that page's cap made the tolerance double.
- A range or page holding more than `TrackingApi.MaxGpsFixes` GPS fixes is refused. A Leg with fewer than two points after simplification carries no track.

### 3.5 What each segment carries

- Distances in nautical miles, speeds in knots, times in UTC.
- A **Stay** carries centre and radius instead of a line, no speeds (`avgSogKn` and `maxSogKn` are null; both are nullable), `stayKind` and `stayKindSource`, and its `place` and `placeSource` (to every role allowed to read segments; the public sees the place name only, on its public Stay).
- Each Leg and each Stay carries `publicVisible` for the **Owner only** (null for every other role): the Owner's own flag, which means "not hidden by the Owner", not "the public can see it" ([privacy §9](gps-fix-privacy.md#9-hiding-a-passage)).
- **Never in the answer:** the stored zones, the country, the checkpoint and the boat time zone ([privacy §3](gps-fix-privacy.md#3-what-may-leave-and-what-never-does)).
- **Leg titles**: the crew answer carries no title; the browser composes it from the Stay right before and right after in the answer, whatever its visibility (`composeLegTitle`, [where we are](../site/where-we-are.md)). The public title is built on the server from public Stays only ([privacy §5](gps-fix-privacy.md#5-the-rules-in-the-order-the-builder-applies-them)); that is why `olderStay` exists.

### 3.6 Limits and errors

| Case | Answer |
|---|---|
| Not signed in, a Guest, or below Crew | refused, nothing read |
| Unknown vessel | NotFound |
| A bad `from` or `until`, `from` not before `until`, a range wider than the setting | validation error, 400 |
| A bad cursor, another vessel's cursor, a cursor with a range | 400 |
| More segments than `ApiMaxSegments` in a range, or more GPS fixes than `TrackingApi.MaxGpsFixes` | 400, "narrow it" |
| A store failure | the host's fixed error; no position in the message |

Tests: `Tests/NashaLib.Tests/Hosts/SegmentsApiFacts.cs`, `Hosts/LocationAccessFacts.cs`.

## 4. The latest GPS fix API

`GET /api/tracking/latest` (optional `vessel`), `TrackingApi.GetLatestAsync`: the same guards as the segments (vessel role, then `RequireLocationAccess`), `no-store`. The store has no "newest" read, so it finds the newest days from the counts and reads the newest day that holds a valid GPS fix, trying at most `TrackingApi.LatestDaysToTry` days.

The answer is the time, latitude and longitude of that GPS fix; none yet is NotFound ("There is no position yet."). It is exact and live up to the last stored GPS fix: **no anonymous route and no public type carries it** ([privacy §3](gps-fix-privacy.md#3-what-may-leave-and-what-never-does)). Code: `Libs/NashaApi/Tracking/TrackingApi.cs`, NashaFn `GetLatestGpsFix.cs`. Tests: `TrackingApiFacts`, `Hosts/LocationAccessFacts`.

## 5. The anonymous passages endpoint

`GET /api/public/passages`, [`PublicPassagesApi`](../../../Libs/NashaApi/Tracking/PublicPassagesApi.cs), anonymous, no parameters (a query string is ignored and never part of a key), vessel fixed to `nasha`.
Every rule that decides what is in the answer is in [GPS fix privacy](gps-fix-privacy.md); this section is the carrying: the shape, the request path, the limits and the caches.
Nothing is stored for the public passages.

### 5.1 The answer

`PublicPassageSet` from the source becomes a GeoJSON-like `FeatureCollection` of `LineString`s, oldest first:

- each feature has exactly `type`, `id` (`passage-<n>`), `geometry` (`type`, `coordinates` as `[lon, lat]` to `CoordinateDecimals`) and `properties` (`startedAt`, `endedAt`, `times` one per coordinate to whole seconds, `distanceNm` to 0.1 nm, `title` as a string or null);
- the collection has `privacyRulesOff` (true only while the delay is 0) and `stays`, a list of exactly `id` (`stay-<n>`), `kind` (`Anchor`, `Mooring`, `Marina` or `LaidUp`), `startedAt`, `endedAt`, `latitude`, `longitude` (4 decimals) and `place` (a name or null); empty when there are none;
- times are UTC to the whole second; nothing says where the boat is now, how many Legs were held back, hidden or trimmed, or why.

The answer has no field about hidden passages: no flag, count, id or time (`PublicPassagesApiFacts` checks the serialised text).
Code: `PublicPassagesEndpoints.cs` (NashaWeb), `GetPublicPassages.cs` (NashaFn).

### 5.2 The request path

```mermaid
flowchart TD
    visit["GET /api/public/passages"] --> http{"HTTP cache already holds the answer?"}
    http -- yes --> served["Served from the HTTP cache"]
    http -- no --> rate{"Over the rate limit?"}
    rate -- yes --> r429["429, no computation, no-store"]
    rate -- no --> apicache{"PublicPassagesApi memory cache fresh?"}
    apicache -- yes --> serve["Serve the kept answer"]
    apicache -- no --> compute["PublicPassageSource: read Legs, GPS fixes, settings; run the builder"]
    compute --> ok{"Readable and valid?"}
    ok -- no --> fail["An error, no-store, remembered briefly, never an unchecked answer"]
    ok -- yes --> serve
```

- A shared or browser HTTP cache may answer first (`PublicPassagesApi.CacheControl`, set by the hosts; the Static Web Apps route rule sets no header).
- Otherwise the request meets the rate limit, and over it the answer is 429 with no computation.
- Then `PublicPassagesApi` uses its own memory cache of the answer if it is fresh; otherwise one request at a time asks the source and keeps the result.
- A failed or corrupt computation is remembered briefly (`FailureCacheLifetime`), so a failing store is not hit once per request.
- The toggle and any change to a stored setting clear the memory copy on their own host: [privacy §10](gps-fix-privacy.md#10-what-changes-the-answer-and-when).
- **One narrow entry point:** `PublicPassagesApi` takes `IPublicPassageSource`, a clock, the limiter and the site options, and nothing else; it holds no segment store and no `IGpsFixStore`. The season timelapse and the public region text call the same source.
- **Cost:** every computation reads the Legs and the GPS fixes they span; the memory cache and the rate limit bound how often.

### 5.3 The rate limit

one shared limiter, the caller address is the last forwarded entry ([rate limiting](../common/rate-limiting.md)). Policy `public-passages`, limit [`Nasha:Site:PublicRateLimitPerMinute`](../../guides/settings-reference.md#nasha-site-publicratelimitperminute) per caller address; over it the answer is 429 with fixed words and no computation. The stats and the public site values use their own policies with the same setting.

### 5.4 Caches

Three windows in a row, so allow about seven minutes from a setting change to a visitor in the worst case:

1. the settings reader's refresh, `SettingsReader.CacheLifetime`;
2. the API's own cache of the answer, `PublicPassagesApi.CacheLifetime` (the answer is computed at most once per window per host instance);
3. the HTTP cache, `PublicPassagesApi.CacheControl`, set by the hosts on success only; the `/api/public/passages` rule in `staticwebapp.config.json` sets no header and sits before the `/api/*` no-store rule so that the host's header stands.

Values: [section 11](#11-constants-of-serving). While the rules are off (delay 0) the answer is served `no-store` (`PublicPassagesApi.CacheControlRulesOff`), so switching them on is not held back by a browser or edge copy.

### 5.5 The cache header

The hosts set `Cache-Control` on each answer; the static web app rule sets none. **UNVERIFIED until after a deploy:** check with a read-only `curl -sI https://<site>/api/public/passages`: with the rules on expect `PublicPassagesApi.CacheControl`; if ever tested with the rules off, `no-store`. No test pretends to verify it.

### 5.6 Errors are never cached

Both hosts set `Cache-Control: no-store` on every failure response from this endpoint (tests: a 429 on both hosts, the 500 writer). Whether Static Web Apps would cache an error on the route itself is unverified: check the live headers after the first deploy, requesting the route while a segment is corrupt or rate limited.

### 5.7 No command

There is no `NashaApp tracking public` verb any more: nothing is stored to refresh. To see what the public sees, call `GET /api/public/passages` (locally through NashaWeb).

Tests: `PublicPassagesApiFacts` (the cache rule order, the exact fields, both hosts, a failure not cached, the API holding only the source), `PublicPassageSourceFacts`, `StatsApiFacts`, `TrackingHostFacts`.

## 6. The lifetime stats endpoint

`GET /api/stats/lifetime` ([`StatsApi`](../../../Libs/NashaApi/Tracking/StatsApi.cs)), anonymous, mapped in NashaWeb `StatsEndpoints.cs` and NashaFn `GetLifetimeStats.cs`.
It reads only the stored `lifetime-stats` record ([GPS fix processing §4](gps-fix-processing.md#4-stored-records)): no GPS fixes, positions, GPS fix times or current Stay. What is counted: [GPS fix processing §7](gps-fix-processing.md#7-step-2-the-lifetime-stats).

- **Shape:** `milesSailed` (nm), `passages`, `nightsAtAnchor`, `nightsOnMooring`, `nightsInMarina`, `nightsOnPassage`, `daysSailed`, `countriesVisited` and `since` (ISO). **No computed-at time is served** (nothing on the site reads one). No record yet gives zeros.
- A stored record is served as it is, whatever the delay: the counters are live and no privacy rule cuts them.
- The query string is never read, so it cannot change the answer or the cache key.
- **Rate limit:** the shared limiter, policy `public-stats`, the same site setting as the public passages.
- **Cache:** `StatsApi.CacheControl` ([section 11](#11-constants-of-serving)) on success only; the Static Web Apps config has the same rule before its `/api/*` no-store, and a test keeps the two equal. It is short on purpose: a Stay kind change must show within about the queue's own latency.
- **Consequence:** a change to the zones, hold-back or delay changes the public passages on the next uncached request and never changes the counters; a change to [`Nasha:Stats:Since`](../../guides/settings-reference.md#nasha-stats-since) shows at the next step 2 run.
- A reviewer checks that nothing is added to `LifetimeStatsResponse` that could narrow a position or a recent Stay.
- Run the computation by hand: `NashaApp tracking stats` ([GPS fix processing §12](gps-fix-processing.md#12-operations)). Tests: `StatsApiFacts`.

## 7. The public site values

`GET /api/public/site` (`PublicSiteApi`): anonymous, a fixed record of the stored settings the public site shows (the general plans text, the cruising region, four map display switches), one computed field `region` and a `version`.

The `region` is taken from the **public passages** (the last public GPS fix), so it follows the privacy rules and can never name a place the public cannot see ([privacy §3](gps-fix-privacy.md#3-what-may-leave-and-what-never-does)). Its shape, its caches, its rate limit (policy `public-site`) and how to add a value are in [public site values](../site/public-site-values.md), which owns those numbers.

## 8. The season timelapse

`GET /api/timelapse/years` and `/years/{year}` (`TimelapseApi`): open to everyone; the **role picks the source on the server**, the client cannot ask for one. The public gets the public passages through one seam (so every privacy rule applies and nothing else is read); Lookout, Crew, Editor and Owner get the stored Legs through `SegmentsApi`, under its guards. Caching: none over HTTP (one URL answers differently by role).
Everything else is in [timelapse](timelapse.md).

## 9. The browser side

Only in short; the pages own their behaviour.

- The crew Where we are cards are fetched **after sign-in** and never built into a static page; the roles that show them are `LOCATION_ROLES` in `Webs/NashaSite/src/lib/site-tabs.ts`. The segments call is `segments-api.ts` (the cursor, `Load older passages`, `olderStay`); the public call is `public-api.ts` and names no other route ([where we are](../site/where-we-are.md), [map component](../site/where-we-are.md)).
- The client is generated from the OpenAPI document of NashaApi; the public page calls no tracking, latest or logbook route when signed out (`e2e/where-we-are.spec.ts`).
- The counters are fetched in the browser (`lib/lifetime-stats.ts`, `StatsBar.astro`); no count is ever part of a built page (`dist-tests/lifetime-stats.test.ts`). The tiles, in this order: miles sailed, passages, days sailed, nights underway, nights at anchor, nights on a mooring, nights in a marina and countries visited; each shows its value with the unit ("40 days", "7 nights") and a short label under it (Miles sailed, Passages, Sailed, Underway, At anchor, On moorings, In marinas, Countries visited), two columns on a phone and four from the `sm` breakpoint up (`StatsBar.astro`, `src/lib/stat-items.ts`).

## 10. Settings of serving

Defaults, ranges and units are in the [settings reference](../../guides/settings-reference.md); this table says what each does and where it is read.

| Setting key | Label on the page | What it does | Read in code |
|---|---|---|---|

| [`Nasha:Tracking:Segments:ApiMaxRangeDays`](../../guides/settings-reference.md#nasha-tracking-segments-apimaxrangedays) | Widest segments range | Widest range one request may ask for | `SegmentsApi.ParseQuery` |
| [`Nasha:Tracking:Segments:ApiMaxSegments`](../../guides/settings-reference.md#nasha-tracking-segments-apimaxsegments) | Most segments loaded in all | The page stops loading older passages here; a range with more is refused | `SegmentsApi.GetSegmentsAsync` |
| [`Nasha:Site:PublicRateLimitPerMinute`](../../guides/settings-reference.md#nasha-site-publicratelimitperminute) | Rate limit on public pages | Per-address limit of the two anonymous endpoints (and other public routes) | `PublicPassagesApi`, `StatsApi` |

Tracking and cleaning settings that the crew answer also uses ([`MaxPlausibleSpeedKnots`](../../guides/settings-reference.md#nasha-tracking-segments-maxplausiblespeedkn) and [`GapHours`](../../guides/settings-reference.md#nasha-tracking-segments-gaphours), through `PositionLogCleaner`) are owned by [GPS fix processing §5.1](gps-fix-processing.md#51-the-settings-it-reads).
The public delay, the hold-back and the zones are owned by [GPS fix privacy §14](gps-fix-privacy.md#14-settings-of-privacy).

## 11. Constants of serving

These are **not** catalog settings; their values live here and nowhere else. Changing one needs a code change.

| Constant | Value | Where | Why |
|---|---|---|---|
| `PublicPassagesApi.CacheLifetime` | 60 s | `PublicPassagesApi.cs` | One computation a minute per host instance |
| `PublicPassagesApi.FailureCacheLifetime` | 5 s | same | A failing computation is not repeated per request |
| `PublicPassagesApi.CacheControl` | `public, max-age=300` | same | Browser and shared cache window (the host sets it; the static web app rule sets none) |
| `PublicPassagesApi.CacheControlRulesOff` | `no-store` | same | The answer while the delay is 0 holds the live position, so no browser or edge keeps it. `staticwebapp.config.json` sets no header on this route, so the host's choice stands (unverified live) |
| `PublicPassagesApi.CoordinateDecimals` | 4 | same | Served rounding |
| `StatsApi.CacheControl` | `public, max-age=60` | `StatsApi.cs` and `staticwebapp.config.json` | The counters are live; a short window lets a Stay kind change show within a couple of minutes (it was an hour until 2026-12-12) |
| `SettingsReader.CacheLifetime` | 30 s | `SettingsReader.cs` | First of the three windows |
| `SegmentsApi.PageSize` | 40 | `SegmentsApi.cs` | Segments in one whole-log answer (not a setting) |
| `TrackingApi.MaxGpsFixes` | 100,000 | `TrackingApi.cs` | GPS fixes in one segments answer |
| `TrackingApi.MaxPoints` | 5,000 | same | Points across all Legs in one segments answer |
| `PublicPassagesBuilder.StartToleranceM` | 20 m (doubled until it fits) | `PublicPassagesBuilder.cs` | Simplification start of the segments answer too; owned by [GPS fix privacy §15](gps-fix-privacy.md#15-constants-of-privacy) |
| `TrackingApi.LatestDaysToTry` | 7 | same | Days tried when the newest hold only invalid GPS fixes |
| `PublicSiteApi.CacheLifetime`, `PublicSiteApi.CacheControl` | see [public site values §2](../site/public-site-values.md) | `PublicSiteApi.cs` | Owned there |

## 12. Known limits of serving

- **The caller address rule** takes the last public `X-Forwarded-For` entry and skips the Functions host's own internal hop; its live check is the visit events carrying a city. It is not a privacy control ([rate limiting](../common/rate-limiting.md)).
- Whether Static Web Apps compresses `/api` answers, and whether it caches an error on the public route, is unverified ([5.5](#55-the-cache-header), [5.6](#56-errors-are-never-cached)).
- The routes are tested over fakes and Sqlite; the live Cosmos containers were not exercised (see [GPS fix processing §11](gps-fix-processing.md#11-known-limits-and-what-this-protects)).
- The crew answer simplifies one tolerance per page: a Leg that moves to another page by a new run can look slightly different (3.4).
- The privacy limits (cache windows, a Leg vanishing, the boat's clock) are in [GPS fix privacy §13](gps-fix-privacy.md#13-known-limits).

## 13. Checking it by hand

| I want to | Do | Notes |
|---|---|---|
| See what the public sees | call `GET /api/public/passages` (locally through NashaWeb) | No command exists for it. |
| Check the cache header after a deploy | `curl -sI https://<site>/api/public/passages` | Rules on: the value of [section 11](#11-constants-of-serving); rules off: `no-store`. |
| Check the counters | `GET /api/stats/lifetime`; recompute with `NashaApp tracking stats --apply` | [GPS fix processing §12](gps-fix-processing.md#12-operations). |
| See the crew log | the Where we are page signed in, or `GET /api/tracking/segments` with a crew token | Counts only in the logs. |

## 14. Tests and code map

All paths under `Libs/NashaApi/Tracking/` unless noted; tests under `Tests/NashaLib.Tests/` unless noted.

| Class | File | Responsibility | Tests |
|---|---|---|---|
| `SegmentsApi` (`Libs/NashaApi/Tracking/`) | `SegmentsApi.cs` | The private segments route | `Hosts/SegmentsApiFacts` |
| `TrackSimplifier` | `Domain/TrackSimplifier.cs` | Douglas-Peucker with time, distances | `TrackingApiFacts` |
| `PublicPassagesApi`, `IPublicAnswerCache` (`Libs/NashaApi/Tracking/`) | `PublicPassagesApi.cs` | The anonymous route and its memory cache | `Hosts/PublicPassagesApiFacts` |
| `StatsApi` (`Libs/NashaApi/Tracking/`) | `StatsApi.cs` | The anonymous stats route | `Hosts/StatsApiFacts` |
| `RoleGuard` (`Libs/NashaApi/Common/Auth/`) | | Location access | `Hosts/LocationAccessFacts` |
| `WhereView` and friends (`Webs/NashaSite/src/components/where/`) | `WhereView.tsx`, `StayKindButton.tsx`, `public-api.ts` | The one Where we are view for crew and public; the Owner's eye and kind control | `e2e/where-we-are.spec.ts`, `stays.test.tsx` |
| `TrackingApi` | `TrackingApi.cs` | The latest GPS fix, the shared simplification | `Hosts/LocationAccessFacts` |
| `SegmentCursor` | `SegmentCursor.cs` | The opaque paging cursor | `Hosts/SegmentsApiFacts` |
| `PublicSiteApi` (`Libs/NashaApi/Settings/`) | `PublicSiteApi.cs` | The public site values | `Hosts/PublicSiteApiFacts` |
| `TimelapseApi` | `TimelapseApi.cs` | The season timelapse | `Hosts/TimelapseApiFacts` |

## 15. Simplification candidates

**These are observations for Navin to discuss, not decisions.**

| Candidate | Where | Cost today | What would go | What must stay |
|---|---|---|---|---|
| Three caches in a row | `SettingsReader.CacheLifetime`, `PublicPassagesApi.CacheLifetime`, `PublicPassagesApi.CacheControl` ([section 11](#11-constants-of-serving)) | A setting change or a hide takes the sum of the windows to reach a visitor; hard to reason about | Drop the middle one (the computation is now the cost it would save) | A cache or limiter that protects the anonymous route and its cost |
| Duplicated limits | `TrackingApi.MaxGpsFixes` and `MaxPoints`, `PublicPassagesBuilder.MaxPointsPerPassage`, two simplification tolerance loops, two rounding places (builder, API). `StartToleranceM` (one declaration) and `TimeRounding.ToSeconds` (`Libs/NashaLib/Tracking/Domain/TimeRounding.cs`, one helper) are already shared | Same idea, several numbers | One simplification helper and one coordinate rounding helper | The numbers themselves |
