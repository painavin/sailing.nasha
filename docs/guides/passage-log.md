# Passage log: Legs and Stays

> Status: **DRAFT** (2026-12-11). Plan: [GPS tracking §3.3 (D0, D1)](../plan/gps-tracking.md). Data: [position data](../architecture/position-data.md). Segments are **private**: exact positions, never anonymous, never public (S6).
> **The rules, settings and constants of the passage log are owned by [GPS fix processing](../architecture/gps-fix-processing.md); this page keeps how to use the commands, the API shape and the tests.**

## 1. What it is

The **position log** is a vessel's stored GPS fixes in time order.
The **passage log** is the pipeline that turns it into Segments (and, later, Passages).
A **Segment** is a **Leg** (underway) or a **Stay** (stopped); the glossary is in [GPS fix processing §1](../architecture/gps-fix-processing.md#1-purpose-and-glossary).
This guide covers D0 (the structure) and D1 (the motion and stay logic).
The one detection built is `StayKindDetector` (a Stay of `LaidUpNights` or more is Laid up). Later stages are named in the plan but **not built**: `IStayClassifier` (anchor, mooring and marina detection, D2), `IPassageBuilder` (D3), `IConditionsSource` (D4), countries.

The public passages and the lifetime miles read the stored Leg segments; there is no second splitter ([GPS fix processing §6](../architecture/gps-fix-processing.md#6-the-public-passages-computed-at-request-time)).

## 2. The settings

Every segment threshold is a catalog setting (area "Map and tracking", section "Legs and stays") validated at startup; what each does and where it is read is in [GPS fix processing §5.1](../architecture/gps-fix-processing.md#51-the-settings-it-reads) and [§9](../architecture/gps-fix-processing.md#9-settings), and the default and range of each is in the [settings reference](settings-reference.md).
A stored setting overrides appsettings through `IOptionsMonitor<SegmentOptions>` ([admin settings](admin-settings.md)).
The catalog default equals the options default (`SettingsCatalogFacts.CatalogDefaultsMatchTheOptionsDefaults`) and every wired key has a registered consumer (`EveryWiredSettingHasAConsumer...`).

The constants still in code (read window, write attempts, the segments API limits) are in [GPS fix processing §10](../architecture/gps-fix-processing.md#10-constants-in-code).
The old placeholders `Nasha:Tracking:LegGapHours` and `Nasha:Tracking:StayHours` were removed from the catalog.

## 3. The leg and stay splitter

`Libs/NashaLib/Tracking/Domain/LegStaySplitter.cs`, pure and clock-free: `ILegStaySplitter.Split(vesselId, GPS fixes, options)` returns a `LegStaySplit` (the Segments and the counts).
**A Stay exists only if the boat spends a local midnight there**; a stop with no midnight is a pause inside the Leg.
The steps (clean, gaps, motion hysteresis, stay points, the midnight, metrics) are in [GPS fix processing §5.2 and §5.3](../architecture/gps-fix-processing.md#52-cleaning-positionlogcleaner).

Why a diameter, with made-up numbers: a boat on 150 m of chain swings through about 300 m, so a limit measured from the first GPS fix would split a real night at anchor whenever the boat swung to the far side; the limit is the largest distance between any two GPS fixes.
GPS fixes 180 m east and 180 m west of the anchor are 360 m apart and one Stay; GPS fixes 210 m either side (420 m) are too spread to be one candidate with the shipped diameter.

Tests: `LegStaySplitterFacts` covers a daylight saving change both ways (`ALocalMidnightIsFoundAcrossDaylightSavingChanges`).
The zone of a Leg or Stay comes from its position (GeoTimeZone) and is stored on it; the setting is only the fallback when the lookup cannot answer, so changing it re-judges nothing ([decision #112](../decisions/README.md#decision-112)).
Nobody picks it: the system sets "Boat time zone" from the last valid GPS fix each finished run handled (one lookup per run, written only when it changes); the site shows crew times in it, and the splitter uses it only as that fallback ([admin settings, the boat time zone](admin-settings.md#the-boat-time-zone-follows-the-boat), decision #139). A value saved earlier under `Nasha:Tracking:Segments:BoatTimeZone` is no longer read.

## 4. The record (`Segment`)

A Segment holds:
- Id `segment:{vessel}:{leg|stay}:{startMs}` (deterministic).
- Kind, start and end (UTC, epoch ms in storage), start and end position.
- `GPS fixes` (how many), distance along the path and straight-line distance (metres), moving and stopped seconds.
- Average and maximum speed over ground (m/s in storage, knots in the API) and the average course (Legs only).
- Gap count and seconds, and the open flag.
- A Stay also has its centre and radius.

Nothing about photos, people or places.
A rule change is applied by a Rebuild; there is no rules version ([GPS fix processing §4](../architecture/gps-fix-processing.md#4-stored-records)).

## 5. Storage (`ISegmentStore`)

Documents of `type: "segment"` in the `logbook` container, partition `/vesselId` (`CosmosSegmentStore`, reused over Sqlite; `InMemorySegmentStore` for Local without Sqlite and tests).
`UpsertAsync` writes by id and leaves an identical document alone, so a rerun changes nothing.
`ListAsync` returns the Segments overlapping a range, oldest first (`LogbookQueryKind.Segments`; ordered by `start`, which the default Cosmos index covers).
A corrupt document (text date, missing field, wrong id or vessel) throws `InvalidDataException` naming the document and field; it is never skipped.
`NashaApp logbook verify` knows the type.

## 6. `NashaApp tracking process [--apply] [--rebuild] [--vessel] [--env]`

`PassageLogProcessor` processes the GPS fixes newer than the newest stored segment (or, with `--rebuild`, the whole position log): it splits them, compares with what is stored and, with `--apply`, upserts and then removes stale Segments, then writes one audit entry `tracking.segments.compute` (field names `created`, `updated`, `removed`; counts only). A run by hand writes that one entry only, with you as the actor and the field `source:cli` (and `rebuild`) first.
How it works and the rebuild rule: [GPS fix processing §5.4](../architecture/gps-fix-processing.md#54-running-it-and-the-segment-store).

- A dry run is the default.
- A threshold or zone change shows in the stored segments after a Rebuild ([decision #137](../decisions/README.md#decision-137)): an ordinary run never refuses stored segments for how they were built. There are two ways to run: Process positions (the queue, the button and this verb without `--rebuild`) handles only what is unprocessed, restarting at the start of the newest segment ([decision #118](../decisions/README.md#decision-118); a live run may be a few minutes off near a stop or start until a Rebuild), and **never reprocesses GPS fixes that arrive older than the newest segment** (the Process card and the import say how many and tell you to rebuild); `--rebuild` removes every stored segment first and is the only run that reads all history and derives a stored zone again. After a deploy no rebuild is needed. **A rebuild keeps the Owner's hidden Legs hidden by Leg id** (S5); it prints how many hidden passages have no matching Leg afterwards, in the dry run and the apply. A new Leg over the same time is hidden in its place (the overlap rule, [§6.9](../architecture/gps-fix-processing.md#69-hiding-a-passage-s5)); check them afterwards. The dry run `--rebuild` prints that count as a WARNING and `--apply --rebuild` accepts it ([GPS fix processing §6.9](../architecture/gps-fix-processing.md#69-hiding-a-passage-s5)).
- The production guard (`--env prod`, typed `prod`, owner sign-in) applies to `--apply`.
- Output is counts, the longest and shortest duration and a `Took` line, never a position.

## 7. API

`GET /api/tracking/segments?from=&until=&cursor=` (optional `vessel`): who may call it and the role check are in [GPS fix processing §8](../architecture/gps-fix-processing.md#8-who-sees-what); each Leg also carries `publicVisible` (the Owner's flag stored on the Leg) for the Owner only ([§6.9](../architecture/gps-fix-processing.md#69-hiding-a-passage-s5)); the answer is built as in [§5.6](../architecture/gps-fix-processing.md#56-the-segments-api).
The crew Where we are page reads this route (no page calls any other track route), `no-store`, never anonymous.

Shape of the answer: the Segments overlapping the range (no range asked: the whole log, newest first, a page at a time by `cursor`, with `nextCursor`, `capped`, `olderStay` and `legsOlder`: [§5.6](../architecture/gps-fix-processing.md#56-the-segments-api)), with distances in nautical miles and speeds in knots.
Each Leg carries its line in a `track` field as a GeoJSON Feature of a LineString with one time per coordinate; Stays carry centre and radius instead.
The widest range and the segment limit are the two `Api*` segment settings.
Code: `Libs/NashaApi/Tracking/SegmentsApi.cs`, NashaWeb `TrackingEndpoints.cs`, NashaFn `GetSegments.cs`.
Tests: `Tests/NashaLib.Tests/Hosts/SegmentsApiFacts.cs`.

## 8. Tests

- `LegStaySplitterFacts` (a synthetic trip of 13 legs and 13 stays with and without speed over ground, a stay at exactly the minimum time and just inside and outside the radius, a missing GPS fix, a spike and a dip, a jump over the speed gate, gaps inside a stay, between places and exactly the gap hours, unordered and duplicate GPS fixes, one GPS fix, an open last segment, determinism, the antimeridian, and a seeded random check that Segments cover every accepted GPS fix once and never overlap).
- `SegmentStoreContract` (memory, Cosmos over the fake, Sqlite).
- `PassageLogProcessorFacts` (dry run, apply, rerun, rebuild, audit, options).
- `SegmentsApiFacts`.

## 9. Processing new positions (D8)

The mechanism is described in [GPS fix processing §3](../architecture/gps-fix-processing.md#3-the-pipeline-end-to-end): there is no timer; new GPS fixes set a flag and queue one delayed message; `ProcessRunner` takes a lock with a lease and a time budget, writes the audit entry first, and runs the two steps in order (the passage log, the lifetime stats).
This section keeps what is specific to using it.

**By hand:** `NashaApp tracking process --apply` runs step 1 only, under the same run lock and lease as the button (source Cli). It keeps going by itself: when a loop stops at the time margin it takes the lock again and continues from what is unprocessed, printing one line of counts per loop ("Loop 3: 4 chunks, 2,310 GPS fixes processed, 6 segments written, more left, 41 s so far") and ending with "Done in 5 loops, nothing left to process". A rebuild is one pass (no lease heartbeat); a live run gives a Busy refusal and nothing is written. A dry run takes no lock ([GPS fix processing](../architecture/gps-fix-processing.md#32-the-run-service)).

**The Process positions button** (Settings, Map and tracking, Processing; Owner only): `POST /api/tracking/process` with `{ rebuild, confirm, confirmHidden }` queues the work and answers 202 at once; the queue handler runs it as the signed-in owner (their object id is stored on the run record with the press), so the audit entries `tracking.process.run` (and `tracking.process.rebuild`, `source:queue`) carry the owner (decision [#125](../decisions/README.md#decision-125)).
The role is checked first on both hosts and before the body is read; `rebuild` without `confirm` is a 400 on the `confirm` field, and a rebuild that would lose Owner choices is a 400 on `confirmHidden` with the count; nothing is queued on a refusal. A press while a run is live queues anyway (no 409).
`GET /api/tracking/process/last` returns the last summary, whether a run is going (a live lease, `running`), queued (`requested`) a Rebuild is queued or running (`rebuildRequested`), an aborted Rebuild's failure (`rebuildFailure`, shown once, then cleared by `POST /api/tracking/process/failure/acknowledge`, decision [#125](../decisions/README.md#decision-125)), and the delay in words.
Both answers are no-store, and the Static Web Apps route `/api/tracking/process*` allows only `owner`.

The result is composed in `Libs/NashaApi/Tracking/ProcessApi.cs` from counts and fixed phrases only (for example "Done: 13 legs and 13 stays; stats updated.", "Stopped after step 1 of 2 because the time ran out."); the runner's own step messages, positions, times in the log and zone names never reach the page.
The page is `Webs/NashaSite/src/components/admin/settings/ProcessPositionsCtl.tsx`: a Process button, a Rebuild button that asks "Rebuild all stored segments with the current settings?" first (and, when hidden passages would lose their Leg id, asks a second time with the count: "N hidden passages have no matching leg after this rebuild ...", button "Rebuild anyway"), a "Triggered" notice after a press (nothing holds the page), a status line that follows the run (queued, going, then the result), and the last run and the delay. After a press the card reads the last run about every 5 seconds until nothing is queued or running and the finished time has changed, or for about 3 minutes (then "Still running. The card will show the result when you come back."); the limits are `POLL_MS` and `MAX_POLLS` in `process-model.ts`.
It replaces the old "Recalculate stats" placeholder, because the stats are step 2 of the same run.
Tests: `Tests/NashaLib.Tests/Hosts/ProcessHostFacts.cs`.

**The settings** (the delay, the lease and the budget): what each does is in [GPS fix processing §3.2 and §9](../architecture/gps-fix-processing.md#9-settings); values are in the [settings reference](settings-reference.md).

**Locally**, NashaWeb runs the worker in process and NashaApp requests nothing: `tracking import-garmin --apply` prints "Run tracking process" ([GPS fix processing §3.3](../architecture/gps-fix-processing.md#33-where-each-part-runs)).

Code:
- `Libs/NashaLib/Tracking/Process/` (options, run record models, `ProcessRunner`, `ProcessRequests`, `ProcessRequestHandler`).
- `Libs/NashaLib/Tracking/Storage/` (`IProcessRunStore` and its Cosmos, in-memory and queue implementations).
- `Webs/NashaFn/Apis/Queue/ProcessRequestsFunction.cs`.
- `Libs/NashaApi/Common/LocalProcessWorker.cs`.
- `Infra/modules/storage.bicep`, `Infra/modules/processPoisonAlert.bicep`.

Tests: `Tests/NashaLib.Tests/Tracking/ProcessRunFacts.cs`.
Runbook: [processing stuck](../runbooks/processing-stuck.md).
