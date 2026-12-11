# Lifetime stats ("Nasha by the numbers")

> Status: **DRAFT** (2026-12-10). Requirements: L9, S1, S2, S3, S8. Detection ladder these numbers will come from: [gps-tracking](../plan/gps-tracking.md). Site side: [boat data](../architecture/boat-data.md).

## 1. What it is

Six public counters on Home and the Stats page: miles sailed, passages, nights at anchor, nights on moorings, nights in marinas and countries visited. The server computes them from the stored fixes, **stores the result as one derived record**, and serves it from a public endpoint. The browser fetches it; no count is ever built into a static page (`dist-tests/lifetime-stats.test.ts`).

## 2. Definitions (for the detectors still to be built)

- A **stay** is a stretch where the boat stays in one place (anchored, on a mooring or in a marina).
- A **night** is a local midnight, in the boat's time zone (Q3), spent in a stay. It is counted by kind: at anchor, on a mooring, in a marina.
- A **passage** is a journey between two places with no night in between. A lunch stop at anchor is a stay, but it does not split a passage.
- **Countries visited** is the number of distinct countries (by place) the boat has been in since `Since`.

## 3. Options (this doc owns these values)

| Setting | Default | Meaning |
|---|---|---|
| `Nasha:Public:DelayHours` | 24 | The public delay (S3): only fixes at least this old are counted. Whole hours, **24 to 720** (the floor is 24, see [public passages](public-passages.md#settings-validated-at-startup)), validated at startup. The admin page will set it later. |
| `Nasha:Stats:Since` | 2025-01-01T00:00:00Z | Where "lifetime" starts: the first real Nasha data. UTC only (validated). No backfill before it. |

Code: `Libs/NashaLib/Tracking/PublicTrackingOptions.cs`, `LifetimeStatsOptions.cs`. Other docs link here and do not repeat the values. A fix counts when `Since <= time <= now - delay`, both ends inclusive.

## 4. The record

One document in the existing `logbook` Cosmos container (no new container): `type: "lifetime-stats"`, `id: "lifetime-stats:<vessel>"`, partition key `/vesselId` like every logbook document. Dates are UTC epoch milliseconds and readers refuse ISO text (decisions #82 and #83). Interface `ILifetimeStatsStore` (`Tracking/Storage`): `InMemoryLifetimeStatsStore` (Local default), and `CosmosLifetimeStatsStore` over `ILogbookDocuments`, which serves both Cosmos and the Sqlite file (the same pattern as the people store). `logbook verify` knows the type.

| Field | Meaning |
|---|---|
| `MilesSailedNm`, `Passages`, `NightsAtAnchor`, `NightsOnMooring`, `NightsInMarina`, `CountriesVisited` | The counters |
| `Since`, `ComputedThrough` | The start and the delayed cutoff the numbers cover |
| `ComputedAt` | When the processor ran |
| `DetectorVersion` | The miles detector, now `gap-legs-0` |
| `Sources` | Per counter: the detector version that produced it, or `pending` |

**`pending` means no detector exists yet, so its 0 is "not counted yet", not "none".** The site shows the number as served and a quiet note while any counter is pending. When a detector lands it only has to fill its number and change its `Sources` entry.

## 5. Miles sailed (the one measured counter)

Great-circle (haversine) distance along consecutive fixes within each leg from `GapLegDetector` (the D0 placeholder), summed and rounded to 0.1 nm. Legs are never bridged across a gap. The noise rule, all constants in `LifetimeStatsCalculator`:

- A fix less than 25 m from the last counted fix is wander and adds nothing; the last counted fix does not move, so slow drift still adds up.
- A step faster than 30 knots, or at the same time as the last counted fix, is a glitch: the fix is dropped.
- After 3 glitches in a row the next fix becomes the new start, so one bad first fix cannot silence a leg.

**Accuracy we accept:** a straight line between fixes cuts corners, so with sparse fixes the miles read low, never high; haversine is within about 0.5% of the ellipsoid. Expect a few percent low on a winding coastal track. Good enough for a public headline; the real detectors can refine it.

## 6. Running it

`NashaApp tracking stats [--vessel nasha] [--apply] --env local|prod`. A dry run unless `--apply`; prod needs the usual typed confirmation and owner sign-in. It reads fixes in 31-day windows from `Since` to `now - delay`, prints the aggregates, the cutoff and the record id, and ends with `Took ...`. `--apply` upserts the record and writes one audit entry (`stats.lifetime.compute`, counter names only). Running it twice with the same fixes changes only `ComputedAt` (and `ComputedThrough`, which moves with the clock). **No timer yet:** timers live only in NashaFn, and a timer after ingest comes later; until then run the verb by hand.

## 7. The endpoint

`GET /api/stats/lifetime`, anonymous, in `NashaApi` (`StatsApi`), mapped in NashaWeb and NashaFn. Returns `milesSailed` (nm), the five counts, `since`, `computedThrough` and `sources`; ISO dates; `Cache-Control: public, max-age=3600` on success only (the Static Web Apps config carries the same rule ahead of its `/api/*` no-store). No record yet gives zeros, all `pending`, and `computedThrough: null`. It reads only the stored record: no fixes, positions, fix times or current stay. A reviewer should check that nothing is added to `LifetimeStatsResponse` that could narrow a position or a recent stay, and that a short delay cannot be set without thought (S3).

## 8. Later

- The stay, night, passage and country detectors (gps-tracking D1 and up) fill the pending numbers.
- Manual overrides and editing of stays: not built; corrections will come as an edit on the stays that the detectors then count from.
- A timer in NashaFn after ingest, and the admin page for the delay.

The hold-back distance and the privacy zones live beside the delay in `Nasha:Public`, owned by [public passages](public-passages.md).
