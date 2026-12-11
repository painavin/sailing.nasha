# Public passages

> Status: **DRAFT** (2026-12-10). The first public projection of the boat's track: a minimal, conservative version (S3, S4, S9). It is not the full projection of [gps-tracking §3.7](../plan/gps-tracking.md); see "Known limits".

What the public sees on [Where we are](where-we-are.md): past passages, from the real fixes, with the newest ones held back. Built like [lifetime stats](lifetime-stats.md): computed by a command, stored as one document, served from the stored copy.

## Flow

1. `NashaApp tracking public [--vessel nasha] [--apply] [--env ...]` runs [`PublicPassagesProcessor`](../../Libs/NashaLib/Tracking/Stats/PublicPassagesProcessor.cs): it reads every fix from `Nasha:Stats:Since` to the newest the store holds (a device clock may be a day ahead), builds the passages with the pure [`PublicPassagesBuilder`](../../Libs/NashaLib/Tracking/Domain/PublicPassagesBuilder.cs), and with `--apply` stores one `public-passages:<vessel>` document in the `logbook` container (the vessel partition; in-memory and Sqlite locally, Cosmos in Azure, through `IPublicPassagesStore`). A dry run writes nothing. An apply writes one audit entry (X4) of field names only. There is no timer yet.
2. `GET /api/public/passages` ([`PublicPassagesApi`](../../Libs/NashaApi/Tracking/PublicPassagesApi.cs)) reads only that stored document. It is given `IPublicPassagesStore` and never `IFixStore` (a test asserts the constructor), so it cannot reach a fix that was held back.

The command prints counts only: fixes read, legs found, public passages, how many legs were withheld and why, how many legs were dropped, and how many fixes and pieces the privacy zones removed. It prints no position, no fix time and no zone name.

## The rules

All are in the builder, pure and tested ([`PublicPassagesBuilderFacts`](../../Tests/NashaLib.Tests/Tracking/PublicPassagesBuilderFacts.cs)).

| | Rule |
| --- | --- |
| a | A leg is public only if its end time is at or before the cutoff: now minus `Nasha:Public:DelayHours` (S3). A leg ending exactly on the cutoff is public. |
| b | **The latest leg (the real leg that ends last) is never public.** It is the one the boat is on, or has just finished. |
| c | A leg whose end point is within `Nasha:Public:HoldBackNm` of the newest fix (inclusive) is withheld: a hop that ends where the boat is now would give the position away. |
| d | The reference for (b) and (c) is **the newest fix in the store, not the clock**: the feed may be stale (it is about 17 months old as this is written). Legs are split on all the fixes including those after the cutoff, so a leg still going on is seen whole and withheld, never cut at the cutoff. |
| e | Legs of fewer than two points are dropped. A leg is a run of valid fixes with no gap over 6 hours (`LifetimeStatsCalculator.PlaceholderSplit`, the same as the miles and the map). |
| f | Each public leg is simplified with `TrackSimplifier` (tolerance from 20 m, doubled until it fits) to at most `MaxPointsPerPassage` = 100 points, keeping each point's time. At most `MaxPassages` = 100 are kept, the newest. The stored document is then under 1 MB (tested; Cosmos allows 2 MB). |
| g | Nothing about any other fix is in the output: a public passage holds a start, an end, a length and its own points (time, latitude, longitude). No fix id, source, altitude, count of withheld legs or reason. Tests assert the exact fields and that withheld values never appear. |
| h | An empty store, nothing after `Since`, or a cutoff before everything gives an empty list. |

### Privacy zones (S4)

`Nasha:Public:PrivacyZones` is a list of `{ Name, Lat, Lon, RadiusNm }`. The builder trims them out; it never jitters or blurs.

- Every fix within `RadiusNm` of any zone centre (great-circle, a fix exactly on the edge counts as inside) is dropped from the raw fixes **before** simplification, so a simplified vertex can never land inside a zone.
- A leg is split into separate pieces wherever fixes were dropped. Pieces are never joined, because a straight line would draw the boat through the zone. A piece of fewer than two points is dropped.
- A leg that starts or ends in a zone is shown only from where it leaves it, or up to where it enters it. A leg wholly inside a zone vanishes.
- The hold-back (c) is applied again to each piece, because a piece can now end near the newest fix.
- The output has no field that reveals a zone: no flag, name or gap marker. Pieces simply start or end.
- The distance is measured by haversine on a sphere, within about 0.5% of the ellipsoid. Choose a radius with that slack.

**Zones come from configuration (or the future admin setting), never from a file in the repository.** The committed default is an empty list. Set them with `Nasha__Public__PrivacyZones__0__Name`, `__Lat`, `__Lon`, `__RadiusNm` in the environment, in `local.settings.json` (gitignored) or in the Functions app settings. No real coordinate belongs in the repo, a test, a doc or `appsettings`.

## Settings (validated at startup)

These are listed once, here. Each is **to be listed in the admin settings catalog**, area "Public and privacy" (a separate stream builds the settings store and page; there is no UI for them here).

| Setting | Default | Range | Meaning |
| --- | --- | --- | --- |
| `Nasha:Public:DelayHours` | 24 | 0 to 720 | Rule (a). Also used by the lifetime stats. |
| `Nasha:Public:HoldBackNm` | 25 | 0 to 500 | Rule (c). |
| `Nasha:Public:PrivacyZones` | empty | up to 50 zones | S4. Names unique and not empty; `Lat` -90 to 90; `Lon` -180 to 180; `RadiusNm` 0.1 to 500, default 25. A bad value stops startup, and the message names the zone's index, never its name or position. |

## The endpoint

`GET /api/public/passages`, anonymous, no parameters (a query string is ignored), vessel fixed to `nasha`. The answer is a GeoJSON-like `FeatureCollection` of `LineString`s, oldest first. Each feature has exactly: `type`, `id` (`passage-<n>`), `geometry` (`type`, `coordinates` as `[lon, lat]` to 4 decimals, about 11 m) and `properties` (`startedAt`, `endedAt`, `times` (one per coordinate), `distanceNm` to 0.1). Times are UTC to the whole second. Nothing says where the boat is now, how many legs were held back or why. No record yet is an empty list, never an error.

Cache: `public, max-age=300` on success only, set by the hosts and by the `/api/public/passages` rule in `staticwebapp.config.json`, which comes before the `/api/*` no-store rule (`PublicPassagesApiFacts` checks the order, the exact fields, both hosts and that a failure is not cached). Code: `PublicPassagesEndpoints.cs` (NashaWeb), `GetPublicPassages.cs` (NashaFn).

## Known limits

- **No real privacy zones exist yet.** The mechanism is built and tested; until the real zone is configured the only privacy controls are the delay, the hold-back and withholding the latest leg. Home marina and other places in S4 are not hidden until a zone is set.
- **S5 (a per-passage override to hide or release a passage) is not applied.**
- A leg is public up to its true start and end. A passage that starts where the boat now is, more than the hold-back from the newest fix at its end, still shows its start. The hold-back looks only at a leg's end.
- Only the leg's end is checked against the hold-back; a long leg that passes near the newest fix mid-way is shown.
- The leak review of the stats endpoint (findings F1 to F8) applies here too: no per-fix data in the answer, exact field list asserted, no timestamp finer than needed, short success-only cache, query ignored, the store given to the API cannot reach the fixes, and a failed audit append fails the run. Check each against this patch.
- A passage is a gap-split leg (D0 detector). When the real detector and stored passages arrive they replace the legs behind the same record.
- Cosmos and the processor are tested over fakes and Sqlite; the live Cosmos container was not exercised.

## What a reviewer should check for leaks

1. `PublicPassagesApi` and `PublicPassage`/`PublicPoint`: no field other than time and position per point, and the lengths. No `IFixStore` anywhere in `NashaApi`'s public path.
2. `PublicPassagesBuilder.Build`: the latest leg and the newer-than-cutoff legs never reach `passages`; the hold-back uses the newest fix of the whole input; zones are applied to raw fixes before `ToPassage`.
3. The processor passes all fixes (not just those before the cutoff) to the builder, and its audit entry and the command output carry counts and field names only.
4. The anonymous route is the only public one; its cache rule is success only; the page calls no tracking, latest or logbook route when signed out (`e2e/where-we-are.spec.ts`).
5. Rounding: positions 4 decimals, times whole seconds, distance 0.1 nm.
