# Lifetime stats ("Nasha by the numbers")

> Status: **DRAFT** (2026-12-11). Requirements: L9, S1, S2, S3, S8. Detection ladder these numbers will come from: [gps-tracking](../plan/gps-tracking.md). Site side: [boat data](../architecture/boat-data.md).
> **The rules, settings, cutoff and constants of the stats are owned by [GPS fix processing §7](../architecture/gps-fix-processing.md#7-step-3-the-lifetime-stats); this page keeps the definitions for detectors still to be built, the record's fields and how to run it.**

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

## 3. Options

Two settings matter here: the public delay and `Nasha:Stats:Since` (where "lifetime" starts: the first real Nasha data, no backfill).
What each does and which step reads it is in [GPS fix processing §9](../architecture/gps-fix-processing.md#9-settings); the default and range of each is in the [settings reference](settings-reference.md).
Code: `Libs/NashaLib/Tracking/PublicTrackingOptions.cs`, `LifetimeStatsOptions.cs`.
The cutoff rule is in [GPS fix processing §7.2](../architecture/gps-fix-processing.md#72-the-cutoff-and-the-stamp-check).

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

**The miles are the miles of the published passages**: the sum of the stored public record's passage lengths in the stats window, plus the length of the oldest passages the record's cap left out.
So the stats follow what the public can see: distance sailed inside a privacy zone, on the latest leg or on a leg the hold-back withheld is **not** counted ([GPS fix processing §7.1](../architecture/gps-fix-processing.md#71-what-is-counted)).
The stats read the stored record only if its stamp matches the current one, exactly as the public endpoint does ([§6.5](../architecture/gps-fix-processing.md#65-the-stamp-and-what-empties-the-record)); a stale record counts as nothing published.

**Accuracy we accept:** a straight line between GPS fixes cuts corners, so with sparse GPS fixes the miles read low, never high; haversine is within about 0.5% of the ellipsoid.
Simplifying a passage shortens its length slightly again.
Expect a few percent low on a winding coastal track.
Good enough for a public headline.

**Order.**
The processing run builds the segments, then the public passages, then the stats ([GPS fix processing §3.2](../architecture/gps-fix-processing.md#32-the-run-service)), so the stats always see the record just stored.
Run alone, `tracking stats` reads whatever record is stored; when the public step has not run since a setting or the segments changed, the miles read as nothing published until it does.
It also prints `Segments last built through <time>` and a warning when the newest GPS fix is later, so a run on old segments is visible.
After the deploy that introduced this rule the old stored stats still hold the old (larger) miles until the next stats step runs.

## 6. Running it

`NashaApp tracking stats [--vessel nasha] [--apply] --env local|prod`.

- A dry run unless `--apply`; prod needs the usual typed confirmation and owner sign-in.
- It reads the stored Leg segments (for the stamp), the stored public passages record and the newest GPS fixes (for the freshness line), prints the aggregates, the cutoff, the number of legs read, the segments' freshness and the record id, and ends with `Took ...`.
- `--apply` upserts the record and writes one audit entry (`stats.lifetime.compute`, counter names only).
- The cutoff is the delay cutoff rounded down to the UTC day, or now with the rules off ([GPS fix processing §7.2](../architecture/gps-fix-processing.md#72-the-cutoff-and-the-stamp-check)).
- Running it twice with the same GPS fixes changes only `ComputedAt` (and `ComputedThrough` once a day).
- `--apply` records the real actor in the audit entry: `owner:<Entra object id>` on prod (the id the owner sign-in check verified; no verified sign-in, nothing is written) and `local:<user name>` locally.
- The processing run (queued after new positions, or the Process button) runs it as step 3, so it normally needs no hand run ([passage log §9](passage-log.md#9-processing-new-positions-d8)).

## 7. The endpoint

`GET /api/stats/lifetime`, anonymous, in `NashaApi` (`StatsApi`), mapped in NashaWeb and NashaFn.
Returns `milesSailed` (nm), the five counts, `since` and `sources`; ISO dates; success-only public cache (the Static Web Apps config carries the same rule ahead of its `/api/*` no-store).
**No cutoff or computed-at time is served** (nothing on the site reads one; F1).
No record yet gives zeros, all `pending`.
It reads only the stored record: no GPS fixes, positions, GPS fix times or current stay.
The protections (query string never read, the shared rate limit, a record never newer than the current delay allows) and the cache value are in [GPS fix processing §7.3](../architecture/gps-fix-processing.md#73-the-record-and-the-endpoint) and [§10](../architecture/gps-fix-processing.md#10-constants-in-code) (F6, F8).
A reviewer should check that nothing is added to `LifetimeStatsResponse` that could narrow a position or a recent stay, and that the delay is a deliberate Owner setting (S3; 0 switches the rules off and asks for a confirmation).

## 7a. Rule for future detectors (stays in progress)

Decision #89 corrects #87: the delay cuts GPS fixes by age, which does not hide a stay in progress.
**Any count that includes a stay in progress must cut at the last point outside the current stay**, not at now minus the delay.
The stay, night, passage and country detectors must apply this before they replace a `pending` source.

## 8. Later

- The stay, night, passage and country detectors (gps-tracking D1 and up) fill the pending numbers.
- Manual overrides and editing of stays: not built; corrections will come as an edit on the stays that the detectors then count from.
- The queued run after new GPS fixes and the admin page for the delay are built ([passage log §9](passage-log.md#9-processing-new-positions-d8), [admin settings](admin-settings.md)).

## 9. Open items

- **L1, the boat's clock (no received-at stamp):** GPS fixes carry the boat's own clock, so a boat with a wrong clock can bypass the delay.
  A server received-at stamp on each GPS fix, and a delay measured from it, is still to be built ([GPS fix processing §11](../architecture/gps-fix-processing.md#11-known-limits-and-what-this-protects)).

The hold-back distance and the privacy zones live beside the delay in `Nasha:Public`, owned by [GPS fix processing §9](../architecture/gps-fix-processing.md#9-settings).
