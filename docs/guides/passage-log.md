# Passage log: Legs and Stays

> Status: **DRAFT** (2026-12-11). Plan: [GPS tracking §3.3 (D0, D1)](../plan/gps-tracking.md). Data: [position data](../architecture/position-data.md). Segments are **private**: exact positions, never anonymous, never public (S6).

## 1. What it is

The **position log** is a vessel's stored fixes in time order.
The **passage log** is the pipeline that turns the position log into Segments (and, later, Passages).
A **Passage** is a whole journey and is made of **Segments** (D3, not built).

A **Segment** is a **Leg** (underway) or a **Stay** (stopped).
This guide covers D0 (the structure) and D1 (the real motion and stay logic, in the leg and stay splitter).
Later stages are named in the plan but **not built**: `IStayClassifier` (stay kinds and place names, D2), `IPassageBuilder` (D3), `IConditionsSource` (D4), countries, incremental processing (D8).

The public passages read the stored Leg segments (2026-12-11): there is no second splitter and `GapLegDetector` is gone. The lifetime miles are the miles of the published passages, so they follow the public rules too.

## 2. The settings (this doc owns the values)

All are settings in the catalog (area "Map and tracking", section "Legs and stays") and `Nasha:Tracking:Segments:*` options, validated at startup.
A stored setting overrides appsettings through `IOptionsMonitor<SegmentOptions>` ([settings guide](admin-settings.md)).
The catalog default equals the options default (`SettingsCatalogFacts.CatalogDefaultsMatchTheOptionsDefaults`) and every wired key has a registered consumer (`EveryWiredSettingHasAConsumer...`).

| Key (after `Nasha:Tracking:Segments:`) | Default | Range | What it does now |
|---|---|---|---|
| `StayDiameterM` | 400 m | 50 to 2000 | the largest distance allowed between **any two fixes** of a stay candidate (measured within each stretch of unbroken tracking) |
| `StayMinMinutes` | 30 | 5 to 720 | the least time a stop must last to be a stay **candidate**; a candidate is a Stay only if it also spans a local midnight |
| `MovingSpeedKn` | 0.5 kn | 0.1 to 5 | faster than this over ground is underway; also the speed a silent gap must stay under to count as a stop |
| `MovingMinutes` | 10 | 1 to 60 | a change between moving and stopped must last this long |
| `GapHours` | 1 h | 0.25 to 72 (fractions allowed) | silence strictly longer than this is a gap |
| `MaxPlausibleSpeedKn` | 20 kn | 5 to 100 | the speed gate for GPS jumps |
| `MinLegFixes` | 2 | 2 to 20 | a leg of fewer fixes is dropped and counted |
| `BoatTimeZone` | `America/New_York` | a time zone from the settings menu ([admin settings](admin-settings.md#time-zone-settings-a-menu-not-typing)) | the zone whose local 00:00 makes a night (see section 3) |
| `ApiRangeDays` | 30 | 1 to 3660 | the segments API range when none is asked for |
| `ApiMaxRangeDays` | 366 | 1 to 3660 (at least `ApiRangeDays`) | the widest range one request may ask for |
| `ApiMaxSegments` | 2000 | 100 to 20000 | more than this in one answer is refused (narrow the range) |

The old unwired placeholders `Nasha:Tracking:LegGapHours` and `Nasha:Tracking:StayHours` were removed from the catalog; the public builder has no gap of its own: a Leg is whatever the splitter stored.
Other numbers left in code, with the reason:
- The 31 day read window of `PassageLogProcessor` (no effect on the result).
- 3 write attempts in `CosmosSegmentStore` (a retry count).
- The 1e-6 metre floor under which a course is not reported (numeric guard).
- The shared limits that `SegmentsApi` uses (`TrackingApi.MaxFixes` 100,000, `MaxPoints` 5,000, `StartToleranceM` 20), which [map component](map-component.md) owns.

The public passages read the stored Legs, and the lifetime miles are the miles of those published passages ([public passages](public-passages.md), [lifetime stats](lifetime-stats.md)); zones are trimmed with real fixes only.

## 3. The leg and stay splitter (`Libs/NashaLib/Tracking/Domain/LegStaySplitter.cs`)

Pure and clock-free: `ILegStaySplitter.Split(vesselId, fixes, options)` returns a `LegStaySplit` (the Segments and the counts).
**The tracker is often off or not sending**, so the rule for a Stay is about nights, not about how long the fixes say the boat sat:
**a Stay exists only if the boat spends a local midnight there.**
A stop that does not span a midnight is a **pause inside the Leg** and does not split it.

Steps, in time order:

1. **Clean** (`PositionLogCleaner`).
   - Sorted by time then id.
   - Invalid fixes, repeated ids and repeated times are dropped.
   - A fix implying more than `MaxPlausibleSpeedKn` from the **last accepted** fix is an outlier, dropped and counted, never stored.
   - This is **only a gate, not a filter**: it compares with one earlier fix, so a bad first fix would make later good ones look wrong, and a jump that is slow enough gets through.
   - Nothing is compared across a gap.
2. **Gaps.**
   - A gap is strictly longer than `GapHours` (exactly equal is not a gap).
   - A gap never ends a segment.
   - The implied speed across it (distance over time) decides:
   - **below `MovingSpeedKn`**: the boat sat still with the tracker off.
     - The fixes either side are stopped and the gap is part of one stop candidate; no diameter check is made on the move across it.
     - If the candidate spans a local midnight it is an overnight Stay at an unknown position.
   - **at or above it**: the boat was underway untracked. The fixes either side are moving and the Leg stays whole.
   - Either way no position is invented: the straight line across a gap is **not** counted as distance or course, and the gap and its duration go into `gapCount` and `gapSeconds`.
3. **Motion.**
   - Speed is the fix's speed over ground when present, else distance over time.
   - Hysteresis: a change of state counts only after the new state has lasted `MovingMinutes`, and then counts from where it began.
   - A brief spike or dip splits nothing.
4. **Stay points** (Li et al. 2008, our own code, with a diameter):
   - In each stopped stretch, from an anchor fix, the candidate grows while **no two of its fixes are further apart than `StayDiameterM`** (inside a stretch of unbroken tracking; across a gap the boat is only known to have been slow).
   - A candidate that lasts at least `StayMinMinutes` **and spans a local midnight** is a Stay.
   - Everything else, including every stop without a midnight, is part of a Leg.
   - A Leg of fewer than `MinLegFixes` fixes is dropped and counted.
5. **Metrics.**
   - A Segment's start, end and metrics are its first and last fix.
   - Every accepted fix is in exactly one Segment, except the fixes of dropped short Legs (counted).
   - The last Segment is marked **Open** (its end moves as fixes arrive).

**Why a diameter.**
- A boat on 150 m of chain swings through about 300 m.
- Measured from the first fix with a 200 m limit, a real night at anchor would split whenever the boat swung to the far side.
- The limit is now the largest distance between any two fixes (400 m: twice the anchor scope plus margin for GPS error and the boat).
- Example, made-up numbers: fixes 180 m east of the anchor and 180 m west of it are 360 m apart, so they are one Stay; with fixes 210 m either side (420 m) the stop is too spread to be one candidate.

**The midnight.**
- A midnight is the local 00:00 in `BoatTimeZone` that lies in the closed time span from the candidate's first fix to its last, including any gap it contains: a stop whose last fix is at exactly 00:00 spent that midnight.
- Local time follows the zone's daylight saving rules (a 25 hour day at the autumn change can hold no midnight for a 24 hour stop; a 23 hour day at the spring change still holds one); `LegStaySplitterFacts.ALocalMidnightIsFoundAcrossDaylightSavingChanges` covers both.
- **Time zone fallback:** `GeoTimeZone` (the offline package that would pick the zone from the position) could not be added to the build in this session (the dependency change was refused), so the zone is the validated setting `BoatTimeZone`, one zone for the whole log: a crossing into another zone is not followed.
- Pick the new zone from the "Time zone for nights" menu on the settings page (Map and tracking) when the boat changes zone; the menu is the manual setting until the boat reports its own.
- A changed zone is a different splitter version and needs `--rebuild`.

Known limits:
- A boat moving faster than `MovingSpeedKn` for `MovingMinutes` is a Leg even if it circles in a small area.
- A night whose fixes spread over more than `StayDiameterM` splits into candidates that may each miss the midnight and so become a pause.
- The boundary step between two Segments (about one fix interval) belongs to neither.
- The straight line over a gap is not distance, so a Leg with gaps reads short.

Distances are haversine on a sphere of 6,371,008.8 m (the same constant as `TrackSimplifier`), within about 0.5% of the ellipsoid.

## 4. The record (`Segment`)

A Segment holds:
- Id `segment:{vessel}:{leg|stay}:{startMs}` (deterministic).
- Kind.
- Start and end (UTC, epoch ms in storage).
- Start and end position.
- `Fixes` (how many).
- Distance along the path and straight-line distance (metres).
- Moving and stopped seconds.
- Average and maximum speed over ground (m/s in storage, knots in the API).
- Average course (Legs only).
- Gap count and seconds.
- Open flag.
- `SplitterVersion`.
- A Stay also has its centre (mean of unit vectors, so it works over the antimeridian) and radius.

Nothing about photos, people or places.

**Splitter version** is `{RulesVersion};stay=...;move=...;gap=...;gate=...;minleg=...;tz=...` (`SegmentOptions.SplitterVersion`, which also carries the minimum leg fixes and the time zone):
the rules number (`LegStaySplitter.RulesVersion`, bumped when the rules change) plus every threshold value, so a changed setting is a different version.
(The stored field was named `detectorVersion` while this was built; nothing was deployed, so it is `splitterVersion` throughout.)

## 5. Storage (`ISegmentStore`)

Documents of `type: "segment"` in the `logbook` container, partition `/vesselId` (`CosmosSegmentStore`, reused over Sqlite; `InMemorySegmentStore` for Local without Sqlite and tests).
`UpsertAsync` writes by id and leaves an identical document alone, so a rerun changes nothing.
`ListAsync` returns the Segments overlapping a range, oldest first (`LogbookQueryKind.Segments`; ordered by `start`, which the default Cosmos index covers).

A corrupt document (text date, missing field, wrong id or vessel) throws `InvalidDataException` naming the document and field; it is never skipped.
`NashaApp logbook verify` knows the type.

## 6. `NashaApp tracking process [--apply] [--rebuild] [--vessel] [--env]`

`PassageLogProcessor`:
1. Reads the whole position log of the vessel (found from the day counts, in 31 day windows).
2. Splits it.
3. Compares with what is stored.
4. With `--apply`, upserts and then removes stale Segments (write first, so a crash never leaves a hole).
5. Then writes one audit entry `tracking.segments.compute` (field names `created`, `updated`, `removed`; counts only).

A dry run is the default.
Segments of the **same** version that the fixes no longer produce are removed on apply.

Segments of **another** version are removed only with `--rebuild`; without it an apply with such segments fails with a conflict that says so (a dry run lists them).
The production guard (`--env prod`, typed `prod`, owner sign-in) applies to `--apply`.
Output is counts, the longest and shortest duration and a `Took` line, never a position.

## 7. API

`GET /api/tracking/segments?from=&until=` (optional `vessel`), **Crew, Lookout, Editor, Owner** only (same guards as `tracking/latest`: Guest and anonymous callers are refused, the simulated vessel needs Editor; the Lookout sees the exact position as Crew does, A8).
The crew Where we are page reads this route (no page calls any other track route), `no-store`, never anonymous.
The Static Web Apps route allows `crew`, `editor` and `owner`; the server checks again on every call.

Segments overlapping the range (the defaults and limits are the `Api*` settings of section 2).
Distances are in nautical miles, speeds in knots.
Each Leg carries its line in a `track` field as a GeoJSON Feature of a LineString with one time per coordinate, simplified with `TrackSimplifier` (one tolerance for all Legs, doubled until at most 5,000 points, as the old tracks route did), cleaned with the current options.
Stays carry centre and radius instead.
Code: `Libs/NashaApi/Tracking/SegmentsApi.cs`, NashaWeb `TrackingEndpoints.cs`, NashaFn `GetSegments.cs`.

Tests: `Tests/NashaLib.Tests/Hosts/SegmentsApiFacts.cs`.

## 8. Tests

- `LegStaySplitterFacts` (a synthetic trip of 13 legs and 13 stays with and without speed over ground, a stay at exactly the minimum time and just inside and outside the radius, a missing fix, a spike and a dip, a 20 kn jump, gaps inside a stay, between places and exactly the gap hours, unordered and duplicate fixes, one fix, an open last segment, determinism, the antimeridian, and a seeded random check that Segments cover every accepted fix once and never overlap).
- `SegmentStoreContract` (memory, Cosmos over the fake, Sqlite).
- `PassageLogProcessorFacts` (dry run, apply, rerun, rebuild, audit, options).
- `SegmentsApiFacts`.

## 9. Processing new positions (D8)

There is **no timer**. When `FixIngest` writes at least one new fix (never for duplicates alone, never for a dry run) it calls `IProcessRequests.RequestAsync(vessel)`:

1. Read the run record `tracking-run:<vessel>` (in the `logbook` container). If `requested` is already true, do nothing.
2. Otherwise set `requested` with an ETag-checked write and send ONE queue message `{ "vessel": "nasha" }` to `process-requests` with `Nasha:Tracking:Process:DelayMinutes` as its visibility delay.
   - A write that lost the ETag race means someone else set the flag and sends the message: do nothing.
3. A failure to send is not swallowed: the flag is un-set, an audit entry `tracking.process.request.failed` is written, an error is logged and the exception goes back to the writer.

Fixes written during the wait or during a run find the flag set (wait) or cleared (run): a run clears the flag in the same ETag-checked write that takes the lock, so fixes arriving mid-run set it again and queue a new message.
Nothing is lost and a burst of fixes costs one run.

**The run** (`ProcessRunner`, one plain service for the queue and for the Process button):
1. Take the lock (record `State = Running` with a lease `RunLeaseMinutes` long; a live lease makes a second request fail with "already running"; an expired one is taken over and audited as `tracking.process.takeover`).
2. Write the audit entry first (`tracking.process.run`, plus `tracking.process.rebuild` for a rebuild; actor, source and field names, no values).
3. Then the steps in order.
4. Then release the lock with the summary stored in the record.

The steps:

| Step | What it runs | Notes |
|---|---|---|
| 1 Passage log | `PassageLogProcessor`, apply (`Rebuild` only from the button) | counts: fixes read, legs, stays, gaps, created, updated, removed |
| 2 Public passages | `PublicPassagesProcessor`, apply, `AllowNoZones = false` | **skipped, in plain words, when no privacy zone is set**; there is no override; reads the Legs step 1 just stored |
| 3 Lifetime stats | `LifetimeStatsProcessor`, apply | counts: legs read, changed |

A failed step stops the chain: steps already applied stay applied and are reported ("Failed at step N").
If the **budget** (`RunBudgetSeconds`) runs out the run stops between steps (a running step is cancelled through its token) and says "Stopped after step N; run the rest with NashaApp tracking process, tracking public and tracking stats."
The summary holds counts and plain words only: never a position, a time inside the log or a zone.

**The queue function** (`ProcessRequestsFunction`, thin) calls `ProcessRequestHandler` as the actor `system` with source Queue:
- A held lock puts a fresh message back after the delay setting and stops.
- A failed step throws so the queue retries (`maxDequeueCount` 3 in `Webs/NashaFn/host.json`) and then moves the message to `process-requests-poison`.
- On the last try a log line `ProcessRequestPoisoned` (vessel and step) raises the `svnasha-process-poison-alert` rule.
- A rebuild is never requested by the queue: the runner refuses `Rebuild` from source Queue.
- A step that keeps failing for a reason a person must fix (for example segments of another splitter version stored, which need a rebuild) ends in the poison queue by design.
- If a run stops at its budget it is not re-queued; the message says how to finish by hand.

**The Process positions button** (Settings, Map and tracking, Processing; Owner only): `POST /api/tracking/process` with `{ rebuild, confirm }` calls `ProcessRunner.RunAsync` with source Button and the signed-in owner's object id as the actor (so the audit entry `tracking.process.run`, and `tracking.process.rebuild` for a rebuild, carry the owner). The role is checked first on both hosts and before the body is read; `rebuild` without `confirm` is a 400 on the `confirm` field and nothing runs; a live run is a 409 (`ErrorKind.Busy`); the queue still can never rebuild. `GET /api/tracking/process/last` returns the last summary, whether a run is going (a live lease) or queued (`requested`), and the delay in words. Both answers are no-store, and the Static Web Apps route `/api/tracking/process*` allows only `owner`. The result is composed in `Libs/NashaApi/Tracking/ProcessApi.cs` from counts and fixed phrases only (for example "Done: 13 legs and 13 stays; 10 public passages; stats updated.", "Skipped the public step: no privacy zone is saved.", "Stopped after step 2 of 3 because the time ran out."); the runner's own step messages, positions, times in the log and zone names never reach the page. The page is `Webs/NashaSite/src/components/admin/settings/ProcessPositionsCtl.tsx`: a Process button, a Rebuild button that asks "Rebuild all stored segments with the current settings?" first, a running state, the result, and a status line (last run, queued or going, the delay). It replaces the old "Recalculate stats" placeholder, because the stats are step 3 of the same run. Tests: `Tests/NashaLib.Tests/Hosts/ProcessHostFacts.cs`.

**The settings** (this doc owns the values; all wired, area "Map and tracking"):

| Key (after `Nasha:Tracking:Process:`) | Default | Range | What it does |
|---|---|---|---|
| `DelayMinutes` | 5 | 1 to 60 | the wait after new positions before the log is rebuilt (the message's visibility delay, and the delay of a message put back) |
| `RunLeaseMinutes` | 5 | 1 to 60 | how long a run may hold the lock before another may take it over |
| `RunBudgetSeconds` | 45 | 10 to 55 | the time one run may use (Functions stops at 60 s) |

**Locally.**
- NashaWeb and NashaApp do not run queue triggers.
- In NashaWeb (Local) `IProcessRequests` is the same service, but the queue is in memory (`InProcessProcessQueue`) and `LocalProcessWorker` runs the same handler after the same delay; messages do not survive a restart.
- In NashaApp nothing is requested (`ManualProcessRequests`): `tracking import-garmin --apply` prints "Run tracking process", and `NashaApp tracking process`, `tracking public` and `tracking stats` stay as they are.
- Safety alarms never depend on this: the anchor alarm runs from its own state machine on the fixes.

Code:
- `Libs/NashaLib/Tracking/Process/` (options, run record models, `ProcessRunner`, `ProcessRequests`, `ProcessRequestHandler`).
- `Libs/NashaLib/Tracking/Storage/` (`IProcessRunStore` and its Cosmos, in-memory and queue implementations).
- `Webs/NashaFn/Apis/Queue/ProcessRequestsFunction.cs`.
- `Libs/NashaApi/Common/LocalProcessWorker.cs`.
- `Infra/modules/storage.bicep`.
- `Infra/modules/processPoisonAlert.bicep`.

Tests: `Tests/NashaLib.Tests/Tracking/ProcessRunFacts.cs`.
Runbook: [processing stuck](../runbooks/processing-stuck.md).
