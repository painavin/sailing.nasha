# Lifetime stats ("Nasha by the numbers")

> Status: **DRAFT** (2026-12-12). Requirements: L9, S1, S2, S3, S8. Detection ladder these numbers will come from: [gps-tracking](../plan/gps-tracking.md). Site side: [boat data](../architecture/boat-data.md).
> **The rules, settings and constants of the stats are owned by [GPS fix processing §7](../architecture/gps-fix-processing.md#7-step-2-the-lifetime-stats); this page keeps the definitions for detectors still to be built, the record's fields and how to run it.**

## 1. What it is

Public counters on Home and the Stats page: in this order: miles sailed, passages, days sailed, nights underway, nights at anchor, nights on a mooring, nights in a marina and countries visited. Each tile shows its value with the unit ("40 days", "7 nights") and a short label under it: Miles sailed, Passages, Sailed, Underway, At anchor, On moorings, In marinas, Countries visited (eight tiles: two columns on a phone, four from the `sm` breakpoint up; `Webs/NashaSite/src/components/StatsBar.astro`, `src/lib/stat-items.ts`).
The server computes them from the stored segments alone, **stores the result as one derived record**, and serves it from a public endpoint.
The browser fetches it; no count is ever built into a static page (`dist-tests/lifetime-stats.test.ts`).

## 2. Definitions

- A **stay** is a stretch where the boat stays in one place (anchored, on a mooring or in a marina).
- A **night** is a local midnight, in the boat's time zone (Q3), inside a stay's closed span (a stay of three midnights is three nights; one that ends or starts exactly at 00:00 counts that midnight).
  It is counted by the stay's kind (Anchor, Mooring, Marina or LaidUp; Marina until the Owner or the detector sets it): at anchor, on a mooring, in a marina. A **Laid up** stay (a boat left for a long time, decision #136) counts in none of the three and has no counter of its own. Every other stored stay counts from `Since`, the open one, a hidden one and one inside a privacy zone included (`stored-stays-2`).
- A **night on passage** is a local midnight inside a Leg, counted for every stored Leg from `Since` (the open one and a hidden one too), in the zone stored on the Leg where it starts (`stored-legs-3`, decision #114). Through several zones it is approximate by at most one night per zone change, and the ship's clocks are not modelled.
- **Days sailed** (`daysSailed`, `stored-legs-4`, decision #119) is the number of distinct local calendar dates on which any Leg was underway: for every stored Leg from `Since` (the open one and a hidden one too), every date from the date of its start to the date of its end inclusive, in the zone stored on the Leg (the same fallback as nights on passage), and the dates are counted once across all Legs (two Legs on one day count once; dates from different zones are compared as plain calendar dates). A one-night passage touches 2 dates and a 45-day passage 46. A record stored before the counter existed reads 0 until the next recount. The site shows it as the third counter, "Days sailed".
- A **passage** is one Leg: a journey with no night in it, because a Stay needs a local midnight ([decision 91](../decisions/README.md#decision-91)), so a lunch stop does not split it (decision 99, [GPS fix processing §7.1](../architecture/gps-fix-processing.md#71-what-is-counted)).
  A whole voyage made of several Legs and Stays is several passages.
- **Countries visited** (`countriesVisited`, `stored-countries-1`, decision #131) is the number of distinct countries stored on the **Stays** from `Since` (decision #133; a Stay's country is that of its centre, an open or hidden Stay counts too). A Leg has no country, so a country the boat only sailed through adds nothing, because a counted country must be where a Stay is. A territory is its own country (Puerto Rico, the British Virgin Islands and Turks and Caicos each count once). A Stay with no stored country counts for nothing until a Rebuild fills it (the counter reads 0 until the production Rebuild has run); the country of a segment is that of the nearest GeoNames place (decision #131), as described in [GPS fix processing §5.3 item 6](../architecture/gps-fix-processing.md#53-the-splitter-legstaysplitter); the counter itself is unchanged and reads only the stored codes.

## 3. Options

One setting matters here: `Nasha:Stats:Since` (where "lifetime" starts: the first real Nasha data, no backfill).
What each does and which step reads it is in [GPS fix processing §9](../architecture/gps-fix-processing.md#9-settings); the default and range of each is in the [settings reference](settings-reference.md).
Code: `Libs/NashaLib/Tracking/PublicTrackingOptions.cs`, `LifetimeStatsOptions.cs`.
The miles are live, with no delay: [GPS fix processing §7.2](../architecture/gps-fix-processing.md#72-live-no-delay).

## 4. The record

One document in the existing `logbook` Cosmos container (no new container): `type: "lifetime-stats"`, `id: "lifetime-stats:<vessel>"`, partition key `/vesselId` like every logbook document.
Dates are UTC epoch milliseconds and readers refuse ISO text (decisions #82 and #83).
Interface `ILifetimeStatsStore` (`Tracking/Storage`): `InMemoryLifetimeStatsStore` (Local default), and `CosmosLifetimeStatsStore` over `ILogbookDocuments`, which serves both Cosmos and the Sqlite file (the same pattern as the people store).
`logbook verify` knows the type.

| Field | Meaning |
|---|---|
| `MilesSailedNm`, `Passages`, `NightsAtAnchor`, `NightsOnMooring`, `NightsInMarina`, `NightsOnPassage`, `CountriesVisited` | The counters |
| `Since` | The start of the numbers: **whole UTC days only** (F1) |
| `ComputedAt` | When the processor ran |
| `DetectorVersion` | The miles source, `stored-legs-2` (the nights' source is `stored-stays-2`, in `Sources`) |
| `Sources` | Per counter: the detector version that produced it, or `pending` (only while no record is stored) |

**`pending` means no record is stored yet, so the 0 is "not counted yet", not "none".** The site shows the number as served and a quiet note while any counter is pending.
When a detector lands it only has to fill its number and change its `Sources` entry.

## 5. Miles sailed, passages and nights (the measured counters)

**The miles are the sum of the stored closed Legs in the stats window** (`stored-legs-2`), read from the segments only; the public passages play no part ([GPS fix processing §7.1](../architecture/gps-fix-processing.md#71-what-is-counted)).
Distance sailed inside a privacy zone or on a Leg the hold-back withholds **is** counted: the number is the true total and says nothing about where.

**Accuracy we accept:** a straight line between GPS fixes cuts corners, so with sparse GPS fixes the miles read low, never high; haversine is within about 0.5% of the ellipsoid.
Expect a few percent low on a winding coastal track.
Good enough for a public headline.

**Passages are counted over the same Legs** (`stored-legs-2`): one per Leg segment that starts at or after `Since`, the open one included, Stays never, with no delay, zones or hold-back.

**Nights are counted over the stored Stays** (`stored-stays-2`, decision #108): see §2. Changing a stay's kind asks for a processing run, whose second step recounts them.

**Order.**
The processing run builds the segments, then the stats ([GPS fix processing §3.2](../architecture/gps-fix-processing.md#32-the-run-service)). The stats step needs only the segments. The public passages are not a step: they are computed when asked.
Run alone, `tracking stats` reads the segments as last stored; if new GPS fixes have not been processed yet, the miles do not include them.
It also prints `Segments last built through <time>` and a warning when the newest GPS fix is later, so a run on old segments is visible.
After the deploy that introduced this rule the old stored stats still hold the old figure and the old source string until the next stats step runs.

## 6. Running it

`NashaApp tracking stats [--vessel nasha] [--apply] --env local|prod`.

- A dry run unless `--apply`; prod needs the usual typed confirmation and owner sign-in.
- It reads the stored Leg segments and the newest GPS fixes (for the freshness line), prints the aggregates, the number of legs read, the segments' freshness and the record id, and ends with `Took ...`.
- `--apply` upserts the record and writes one audit entry (`stats.lifetime.compute`, counter names only, with `source:cli` first).
- The miles are live: no delay and no cutoff ([GPS fix processing §7.2](../architecture/gps-fix-processing.md#72-live-no-delay)).
- Running it twice with the same GPS fixes changes only `ComputedAt`.
- `--apply` records the real actor in the audit entry: `owner:<Entra object id>` on prod (the id the owner sign-in check verified; no verified sign-in, nothing is written) and `local:<user name>` locally.
- `--apply` runs the stats step only, under the run lock (source Cli); a live run gives a Busy refusal and nothing is written. A dry run takes no lock.
- The processing run (queued after new positions, or the Process button) runs it as step 2, so it normally needs no hand run ([passage log §9](passage-log.md#9-processing-new-positions-d8)).

## 7. The endpoint

`GET /api/stats/lifetime`, anonymous, in `NashaApi` (`StatsApi`), mapped in NashaWeb and NashaFn.
Returns `milesSailed` (nm), the five counts, `since` and `sources`; ISO dates; success-only public cache (the Static Web Apps config carries the same rule ahead of its `/api/*` no-store).
**No computed-at time is served** (nothing on the site reads one; F1).
No record yet gives zeros, all `pending`.
It reads only the stored record: no GPS fixes, positions, GPS fix times or current stay.
The protections (query string never read, the shared rate limit) and the cache value are in [GPS fix processing §7.3](../architecture/gps-fix-processing.md#73-the-record-and-the-endpoint) and [§10](../architecture/gps-fix-processing.md#10-constants-in-code) (F6, F8).
A reviewer should check that nothing is added to `LifetimeStatsResponse` that could narrow a position or a recent stay, and that the delay is a deliberate Owner setting (S3; 0 switches the rules off and asks for a confirmation).

## 7a. Rule for future detectors (stays in progress)

The stats are live (decision #98): no count is cut by the delay or by the current stay, so a count that includes a stay in progress (the night counters, the passages) shows that stay as it stands.
The country counter follows the same rule: by Navin's answer of 2026-12-12 it counts the open Leg and the current Stay too, so the count rises as soon as the boat's current segment is in a new country (a coarse live fact, shown as a number only; the country itself is never served). (The night counters count every stored Stay, the open one included, as decision #108 says: a night counts when its midnight has passed, which no delay hides.)

## 8. Later

- Every counter is built (nights decision #108, countries decision #131): [GPS fix processing §7.1](../architecture/gps-fix-processing.md#71-what-is-counted).
- Manual overrides and editing of stays: not built; corrections will come as an edit on the stays that the detectors then count from.
- The queued run after new GPS fixes and the admin page for the delay are built ([passage log §9](passage-log.md#9-processing-new-positions-d8), [admin settings](admin-settings.md)).

## 9. Open items

- **L1, the boat's clock (no received-at stamp):** GPS fixes carry the boat's own clock, so a boat with a wrong clock can bypass the delay.
  A server received-at stamp on each GPS fix, and a delay measured from it, is still to be built ([GPS fix processing §11](../architecture/gps-fix-processing.md#11-known-limits-and-what-this-protects)).

The hold-back distance and the privacy zones live beside the delay in `Nasha:Public`, owned by [GPS fix processing §9](../architecture/gps-fix-processing.md#9-settings).
