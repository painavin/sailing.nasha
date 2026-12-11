# Passage log: Legs and Stays

> Status: **DRAFT** (2026-12-10). Plan: [GPS tracking §3.3 (D0, D1)](../plan/gps-tracking.md). Data: [position data](../architecture/position-data.md). Segments are **private**: exact positions, never anonymous, never public (S6).

## 1. What it is

The **position log** is a vessel's stored fixes in time order. The **passage log** is the pipeline that turns the position log into Segments (and, later, Passages). A **Passage** is a whole journey and is made of **Segments** (D3, not built). A **Segment** is a **Leg** (underway) or a **Stay** (stopped). This guide covers D0 (the structure) and D1 (the real motion and stay logic, in the leg and stay splitter). Later stages are named in the plan but **not built**: `IStayClassifier` (stay kinds and place names, D2), `IPassageBuilder` (D3), `IConditionsSource` (D4), countries, incremental processing (D8). The public passages and the lifetime stats still use `GapLegDetector`; a later task switches them to Segments.

## 2. The settings (this doc owns the values)

All are settings in the catalog (area "Map and tracking", section "Legs and stays") and `Nasha:Tracking:Segments:*` options, validated at startup. A stored setting overrides appsettings through `IOptionsMonitor<SegmentOptions>` ([settings guide](settings.md)). The catalog default equals the options default (`SettingsCatalogFacts.CatalogDefaultsMatchTheOptionsDefaults`).

| Key (after `Nasha:Tracking:Segments:`) | Default | Range | Meaning |
|---|---|---|---|
| `StayRadiusM` | 200 m | 20 to 2000 | a Stay stays within this of its first fix |
| `StayMinMinutes` | 30 | 5 to 720 | the least time within that radius for a Stay (inclusive) |
| `MovingSpeedKn` | 0.5 kn | 0.1 to 5 | faster than this over ground is underway |
| `MovingMinutes` | 10 | 1 to 60 | a change between moving and stopped must last this long |
| `GapHours` | 1 h | 0.25 to 72 (fractions allowed) | silence strictly longer than this is a gap |
| `MaxPlausibleSpeedKn` | 20 kn | 5 to 100 | the speed gate for GPS jumps |

The old unwired placeholders `Nasha:Tracking:LegGapHours` and `Nasha:Tracking:StayHours` were removed from the catalog; the public builder still uses its own gap through `GapLegDetector`.

## 3. The leg and stay splitter (`Libs/NashaLib/Tracking/Domain/LegStaySplitter.cs`)

Pure and clock-free: `ILegStaySplitter.Split(vesselId, fixes, options)` returns a `LegStaySplit` (the Segments and the counts). Steps, per vessel, in time order:

1. **Clean** (`PositionLogCleaner`). Sorted by time then id; invalid fixes, repeated ids and repeated times are dropped; a fix implying more than `MaxPlausibleSpeedKn` from the **last accepted** fix is an outlier, dropped and counted, never stored. This is **only a gate, not a filter**: it compares with one earlier fix, so a bad first fix would make later good ones look wrong, and a jump that is slow enough gets through. Nothing is compared across a gap.
2. **Gaps.** A gap is strictly longer than `GapHours` (exactly equal is not a gap). If the fix before and the fix after are within `StayRadiusM` the boat did not move: the run goes on across the gap and the fixes either side are **stopped**, so the gap is inside a Stay even when no stopped fix exists (the device was off at anchor). Otherwise the run ends at the last fix before the gap and the next starts at the next fix. No position is invented. Gaps and their time are counted in each Segment.
3. **Motion.** Speed is the fix's speed over ground when present, else distance over time. Hysteresis: a change of state counts only after the new state has lasted `MovingMinutes`, and then counts from where it began. A brief spike or dip splits nothing.
4. **Stay points** (Li et al. 2008, our own code): in each stopped stretch, from an anchor fix, a Stay is the run of fixes that stay within `StayRadiusM` of the anchor for at least `StayMinMinutes`. Everything else is a Leg, including a stop too short to be a Stay. A Leg of fewer than 2 fixes is dropped and counted.
5. **Metrics.** Every accepted fix is in exactly one Segment, except the fixes of dropped one-fix Legs (counted). The last Segment is marked **Open** (its end moves as fixes arrive).

Known limits: a boat moving faster than `MovingSpeedKn` for `MovingMinutes` is a Leg even if it circles in a small area; noise in a stopped stretch beyond `StayRadiusM` becomes a Leg; each boundary step between two Segments (about one fix interval) belongs to neither, so a Leg's distance is a little under the path.

Distances are haversine on a sphere of 6,371,008.8 m (the same constant as `TrackSimplifier`), within about 0.5% of the ellipsoid.

## 4. The record (`Segment`)

Id `segment:{vessel}:{leg|stay}:{startMs}` (deterministic), kind, start and end (UTC, epoch ms in storage), start and end position, `Fixes` (how many), distance along the path and straight-line distance (metres), moving and stopped seconds, average and maximum speed over ground (m/s in storage, knots in the API), average course (Legs only), gap count and seconds, open flag, `SplitterVersion`; a Stay also has its centre (mean of unit vectors, so it works over the antimeridian) and radius. Nothing about photos, people or places.

**Splitter version** is `{RulesVersion};stay=...;move=...;gap=...;gate=...` (`SegmentOptions.SplitterVersion`): the rules number (`LegStaySplitter.RulesVersion`, bumped when the rules change) plus every threshold value, so a changed setting is a different version. (The stored field was named `detectorVersion` while this was built; nothing was deployed, so it is `splitterVersion` throughout.)

## 5. Storage (`ISegmentStore`)

Documents of `type: "segment"` in the `logbook` container, partition `/vesselId` (`CosmosSegmentStore`, reused over Sqlite; `InMemorySegmentStore` for Local without Sqlite and tests). `UpsertAsync` writes by id and leaves an identical document alone, so a rerun changes nothing. `ListAsync` returns the Segments overlapping a range, oldest first (`LogbookQueryKind.Segments`; ordered by `start`, which the default Cosmos index covers). A corrupt document (text date, missing field, wrong id or vessel) throws `InvalidDataException` naming the document and field; it is never skipped. `NashaApp logbook verify` knows the type.

## 6. `NashaApp tracking process [--apply] [--rebuild] [--vessel] [--env]`

`PassageLogProcessor` reads the whole position log of the vessel (found from the day counts, in 31 day windows), splits it, compares with what is stored and, with `--apply`, upserts and then removes stale Segments (write first, so a crash never leaves a hole), then writes one audit entry `tracking.segments.compute` (field names `created`, `updated`, `removed`; counts only). A dry run is the default. Segments of the **same** version that the fixes no longer produce are removed on apply. Segments of **another** version are removed only with `--rebuild`; without it an apply with such segments fails with a conflict that says so (a dry run lists them). The production guard (`--env prod`, typed `prod`, owner sign-in) applies to `--apply`. Output is counts, the longest and shortest duration and a `Took` line, never a position.

## 7. API

`GET /api/tracking/segments?from=&until=` (optional `vessel`), **Crew, Editor, Owner** only (same guards as `tracking/tracks`: Lookout and Guest are refused, the simulated vessel needs Editor), `no-store`, never anonymous. The Static Web Apps route allows `crew`, `editor` and `owner`; the server checks again on every call. Segments overlapping the range (default last 30 days, at most 366 days, at most 2,000 Segments); distances in nautical miles, speeds in knots; each Leg carries its line in a `track` field as a GeoJSON Feature of a LineString with one time per coordinate, simplified with `TrackSimplifier` (one tolerance for all Legs, doubled until at most 5,000 points, as `tracking/tracks`), cleaned with the current options. Stays carry centre and radius instead. Code: `Libs/NashaApi/Tracking/SegmentsApi.cs`, NashaWeb `TrackingEndpoints.cs`, NashaFn `GetSegments.cs`. Tests: `Tests/NashaLib.Tests/Hosts/SegmentsApiFacts.cs`.

## 8. Tests

`LegStaySplitterFacts` (a synthetic trip of 13 legs and 13 stays with and without speed over ground, a stay at exactly the minimum time and just inside and outside the radius, a missing fix, a spike and a dip, a 20 kn jump, gaps inside a stay, between places and exactly the gap hours, unordered and duplicate fixes, one fix, an open last segment, determinism, the antimeridian, and a seeded random check that Segments cover every accepted fix once and never overlap), `SegmentStoreContract` (memory, Cosmos over the fake, Sqlite), `PassageLogProcessorFacts` (dry run, apply, rerun, rebuild, audit, options), `SegmentsApiFacts`.
