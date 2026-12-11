# Lifetime stats ("Nasha by the numbers")

> Status: **DRAFT** (2026-12-11). Requirements: L9, S1, S2, S3, S8. Detection ladder these numbers will come from: [gps-tracking](../plan/gps-tracking.md). Site side: [boat data](../architecture/boat-data.md).

## 1. What it is

Six public counters on Home and the Stats page: miles sailed, passages, nights at anchor, nights on moorings, nights in marinas and countries visited.
The server computes them from the stored segments and the published passages, **stores the result as one derived record**, and serves it from a public endpoint.
The browser fetches it; no count is ever built into a static page (`dist-tests/lifetime-stats.test.ts`).

## 2. Definitions (for the detectors still to be built)

- A **stay** is a stretch where the boat stays in one place (anchored, on a mooring or in a marina).
- A **night** is a local midnight, in the boat's time zone (Q3), spent in a stay.
  It is counted by kind: at anchor, on a mooring, in a marina.
- A **passage** is a journey between two places with no night in between.
  A lunch stop at anchor is a stay, but it does not split a passage.
- **Countries visited** is the number of distinct countries (by place) the boat has been in since `Since`.

## 3. Options (this doc owns these values)

| Setting | Default | Meaning |
|---|---|---|
| `Nasha:Public:DelayMinutes` | 1440 | The public delay (S3): only fixes at least this old are counted. Range and meaning: [public passages](public-passages.md#settings-validated-at-startup). With the delay above 0 the cutoff is the start of the UTC day containing now minus the delay; with 0 (rules off) there is no cutoff. |
| `Nasha:Stats:Since` | 2025-01-01T00:00:00Z | Where "lifetime" starts: the first real Nasha data. UTC only (validated). No backfill before it. |

Code: `Libs/NashaLib/Tracking/PublicTrackingOptions.cs`, `LifetimeStatsOptions.cs`.
Other docs link here and do not repeat the values.
A fix counts when `Since <= time <= now - delay`, both ends inclusive (the cutoff is rounded down to a whole UTC day; at delay 0 it is now).

## 4. The record

One document in the existing `logbook` Cosmos container (no new container): `type: "lifetime-stats"`, `id: "lifetime-stats:<vessel>"`, partition key `/vesselId` like every logbook document.
Dates are UTC epoch milliseconds and readers refuse ISO text (decisions #82 and #83).
Interface `ILifetimeStatsStore` (`Tracking/Storage`): `InMemoryLifetimeStatsStore` (Local default), and `CosmosLifetimeStatsStore` over `ILogbookDocuments`, which serves both Cosmos and the Sqlite file (the same pattern as the people store).
`logbook verify` knows the type.

| Field | Meaning |
|---|---|
| `MilesSailedNm`, `Passages`, `NightsAtAnchor`, `NightsOnMooring`, `NightsInMarina`, `CountriesVisited` | The counters |
| `Since`, `ComputedThrough` | The start and the cutoff the numbers cover: **whole UTC days only** (F1, decision #89) |
| `ComputedAt` | When the processor ran |
| `DetectorVersion` | The miles source, now `published-passages-1` |
| `Sources` | Per counter: the detector version that produced it, or `pending` |

**`pending` means no detector exists yet, so its 0 is "not counted yet", not "none".** The site shows the number as served and a quiet note while any counter is pending.
When a detector lands it only has to fill its number and change its `Sources` entry.

## 5. Miles sailed (the one measured counter)

**The miles are the miles of the published passages**: the sum of `DistanceM` of the stored [public passages](public-passages.md) record that started at or after `Since` and ended at or before the cutoff, plus the length of the oldest passages the record's cap left out (`DroppedOldestDistanceM`), rounded to 0.1 nm (`LifetimeStatsCalculator.Calculate`).
So the stats follow what the public can see: distance sailed inside a privacy zone, on the latest leg or on a leg the hold-back withheld is **not** counted, and the miles never reveal how long a hidden stretch was.
A passage's distance is the length of the piece as published, so a leg cut by a zone counts only its published pieces.

- The stats read the stored record only if its stamp matches the current delay, hold-back, zones, splitter version, segment set and rule version, exactly as the public endpoint does; a stale record counts as nothing published.
- The delay cutoff rules are unchanged: the cutoff is whole UTC days at or before now minus the delay, and a passage counts only if it ended by it.
- The splitter has already decided what a Leg is and never counts a straight line across a silent gap as distance.
- There is no second splitter and no noise rule here.

**Accuracy we accept:** a straight line between fixes cuts corners, so with sparse fixes the miles read low, never high; haversine is within about 0.5% of the ellipsoid.
Simplifying a passage to at most 100 points shortens its length slightly again.
Expect a few percent low on a winding coastal track.
Good enough for a public headline.

**Order.**
The processing run builds the segments, then the public passages, then the stats ([passage log §9](passage-log.md#9-processing-new-positions-d8)), so the stats always see the record just stored.
Run alone, `tracking stats` reads whatever record is stored; when the public step has not run since a setting or the segments changed, the miles read as nothing published until it does.
It also prints `Segments last built through <time>` and a warning when the newest fix is later, so a run on old segments is visible.
Segments of another splitter version stored beside the current ones are refused with a message to rebuild.
**After the deploy that introduced this rule the old stored stats still hold the old (larger) miles until the next stats step runs**; the processing run does it right after the public step.

## 6. Running it

`NashaApp tracking stats [--vessel nasha] [--apply] --env local|prod`.

- A dry run unless `--apply`; prod needs the usual typed confirmation and owner sign-in.
- It reads the stored Leg segments (for the stamp), the stored public passages record and the newest fixes (for the freshness line), prints the aggregates, the cutoff, the number of legs read, the segments' freshness and the record id, and ends with `Took ...`.
- `--apply` upserts the record and writes one audit entry (`stats.lifetime.compute`, counter names only).
- The cutoff is `now - delay` rounded **down to the UTC day** (`LifetimeStatsCalculator.PublicCutoff`), so the stored record never holds a finer time and the numbers lag by up to a day more than the delay.
- Running it twice with the same fixes changes only `ComputedAt` (and `ComputedThrough` once a day).
- `--apply` records the real actor in the audit entry: `owner:<Entra object id>` on prod (the id the owner sign-in check verified; no verified sign-in, nothing is written) and `local:<user name>` locally.
- The processing run (queued after new positions, or the Process button) runs it as step 3, so it normally needs no hand run; timers live only in NashaFn ([passage log §9](passage-log.md#9-processing-new-positions-d8)).

## 7. The endpoint

`GET /api/stats/lifetime`, anonymous, in `NashaApi` (`StatsApi`), mapped in NashaWeb and NashaFn.
Returns `milesSailed` (nm), the five counts, `since` and `sources`; ISO dates; `Cache-Control: public, max-age=3600` on success only (the Static Web Apps config carries the same rule ahead of its `/api/*` no-store).
**No cutoff or computed-at time is served** (nothing on the site reads one; F1).

No record yet gives zeros, all `pending`.
It reads only the stored record: no fixes, positions, fix times or current stay.
A reviewer should check that nothing is added to `LifetimeStatsResponse` that could narrow a position or a recent stay, and that a short delay cannot be set without thought (S3).

Protections (F6, F8):

- **The query string is never read**, so it cannot change the answer or what a cache keys on.
- **Rate limit:** `StatsApi.RateLimitPerMinute` (60) calls per client address per minute per instance, best effort, using the shared limiter (policy `public-stats`, see [rate limiting](../architecture/rate-limiting.md)).
  Over the limit gives 429, never cached.
- **Never newer than the delay:** a stored record whose `ComputedThrough` is later than now minus the *current* delay (for example after the delay was raised) is not served.
  The answer is the zero (pending) form and the API logs one fixed warning with no data.
  A record exactly at the cutoff is served.

## 7a. Rule for future detectors (stays in progress)

Decision #89 corrects #87: the delay cuts fixes by age, which does not hide a stay in progress.
**Any count that includes a stay in progress must cut at the last point outside the current stay**, not at now minus the delay.
The stay, night, passage and country detectors must apply this before they replace a `pending` source.

## 8. Later

- The stay, night, passage and country detectors (gps-tracking D1 and up) fill the pending numbers.
- Manual overrides and editing of stays: not built; corrections will come as an edit on the stays that the detectors then count from.
- The queued run after new fixes and the admin page for the delay are built ([passage log §9](passage-log.md#9-processing-new-positions-d8), [settings guide](admin-settings.md)).

## 9. Open items

- **F3, received-at stamp:** fixes carry the boat's own clock, so a boat with a wrong clock can bypass the delay.
  A server received-at stamp on each fix, and a delay measured from it, is still to be built.

The hold-back distance and the privacy zones live beside the delay in `Nasha:Public`, owned by [public passages](public-passages.md).
