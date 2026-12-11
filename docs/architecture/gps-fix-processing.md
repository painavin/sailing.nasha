# GPS fix processing: the one reference

> Status: **DRAFT** (2026-12-11). The single reference for how GPS fixes become Legs, Stays, public passages and lifetime miles, and for every rule and constant on that path.
> Every other document links here instead of restating a rule or a value.
> Built from the code on `main` (the code is the truth), including the delay in minutes and the rules-off mode ([6.8](#68-the-rules-off-mode-delay-0)); what is only proposed is in [section 14](#14-changes-in-flight-not-built).
> Requirements: T4, T5, S2 to S6, S8, S11, L9, D-series of [gps-tracking](../plan/gps-tracking.md).

**Where the numbers live.**
Every tunable setting (a key in the settings catalog) has its default, range and unit in the generated [settings reference](../guides/settings-reference.md), and only there.
This page says what each setting does and which step reads it, and links to its entry.
Constants that are in code and are **not** catalog settings are listed with their values in [section 10](#10-constants-in-code).

## 1. Purpose and glossary

| Term | Meaning |
|---|---|
| Position log | A vessel's stored GPS fixes, in time order, from every source. |
| GPS fix | One position from one source: time, latitude, longitude, optional speed over ground (SOG), course, and a `Valid` flag ([position data §1](position-data.md#1-the-gps-fix)). Stored in the Cosmos `telemetry` container (Sqlite locally). |
| Cleaned line | The GPS fixes left after the cleaner has dropped invalid, repeated and impossible ones ([section 5.2](#52-cleaning-positionlogcleaner)). |
| Segment | A stored piece of the log: a **Leg** or a **Stay**. |
| Public flag (S5) | `Segment.PublicVisible` on a Leg, default true: the Owner's choice to hide that one passage from the public. Decision [#100](../decisions/README.md#decision-100). |
| Leg | The boat underway. A stop that spans no local midnight is a pause **inside** a Leg. |
| Stay | A stop that lasts long enough, stays within a diameter and spans a local midnight in the boat's zone. |
| Open segment | The newest segment, whose end moves as GPS fixes arrive (`Segment.Open`). |
| Passage (public) | One published piece of a Leg, simplified, with times. Not the same as the future journey-sized "Passage" of plan step D3. |
| Gap | Silence between two consecutive GPS fixes longer than the gap setting. A gap never ends a segment. |
| Pause | A stop inside a Leg that is not a Stay. |
| Public delay | The age a Leg must reach before it can be published (`Nasha:Public:DelayMinutes`, any whole minute). **Delay 0 switches the public privacy rules off** (the rules-off mode, [6.8](#68-the-rules-off-mode-delay-0)). |
| Hold-back | The distance a published Leg must keep from where the boat is or may be (`Nasha:Public:HoldBackNm`). |
| Privacy zone | A circle (centre, radius) trimmed out of every public line. |
| Stamp | The six values stored with the public record that decide whether the anonymous endpoint may serve it ([section 6.5](#65-the-stamp-and-what-empties-the-record)). |
| Private side | GPS fixes, Segments, the latest GPS fix, the run record, the audit log. Exact, never anonymous. |
| Public side | The one stored `public-passages` record and the one stored `lifetime-stats` record, and the two anonymous endpoints that read only them. |

## 2. Overview

```mermaid
flowchart TD
    subgraph SRC["Sources"]
        garmin["NashaApp tracking import-garmin (built)"]
        todo["Live poller, Signal K, GPX (not built)"]:::notbuilt
    end
    ingest["GpsFixIngest"]
    store[("GPS fix store: the position log")]
    run["Run service: ProcessRunner"]
    subgraph PRIV["Private side: exact positions"]
        s1["Step 1: PassageLogProcessor"]
        seg[("Segment documents")]
        segapi["Segments and latest APIs"]
        toggle["Toggle API: Owner only"]
        crew["Crew, Lookout, Editor, Owner"]
    end
    subgraph PUB["Public side: derived, stored, no exact positions"]
        s2["Step 2: PublicPassagesProcessor"]
        rec[("public-passages record")]
        s3["Step 3: LifetimeStatsProcessor"]
        stats[("lifetime-stats record")]
        pubapi["Anonymous passages and stats APIs"]
        pub["The public"]
    end
    subgraph KEY["Key"]
        k1["a part or a store"] -->|"data: a read or a write"| k2["a part or a store"]
        k3["a part"] -.->|"control: starts, calls or asks"| k4["another part"]
        k5["not built"]:::notbuilt
    end
    garmin --> ingest
    todo --> ingest
    ingest --> store
    ingest -. "requests a run (queue)" .-> run
    run -. "runs" .-> s1
    run -. "runs" .-> s2
    run -. "runs" .-> s3
    store --> s1
    s1 --> seg
    seg --> s2
    store --> s2
    s2 --> rec
    seg --> s3
    s3 --> stats
    seg --> segapi
    toggle -->|"sets the Leg's public flag"| seg
    toggle -. "requests a run" .-> run
    store --> segapi
    segapi --> crew
    crew -. "Owner clicks the eye" .-> toggle
    rec --> pubapi
    stats --> pubapi
    pubapi --> pub
    classDef notbuilt stroke-dasharray: 5 5
```

In words:

- **Key.** Solid arrows carry data: a part reads or writes a stored record. Dotted arrows are control: one part starts, calls or asks another to run. A dashed box is not built.
- Only `NashaApp tracking import-garmin` is built as a source. The live poller, Signal K and GPX doors are planned (dashed in the diagram).
- Every source hands its GPS fixes to `GpsFixIngest`, which validates, removes duplicates, writes them to the GPS fix store (the position log), keeps the raw payload and audits ([3.1](#31-how-gps-fixes-arrive)).
- When new GPS fixes were written, the ingest sets a `requested` flag and queues one delayed message for the run service, `ProcessRunner` ([3.2](#32-the-run-service)).
- The run service runs three steps in order. Step 1 is `PassageLogProcessor`, step 2 is `PublicPassagesProcessor` and step 3 is `LifetimeStatsProcessor`.
- **Private side.** Step 1 reads the position log and writes the Segment documents. The segments and latest APIs read the Segments and the GPS fixes, and only Crew, Lookout, Editor and Owner may call them ([section 8](#8-who-sees-what)).
- **Public side.** Step 2 reads the Leg Segments, each Leg's cleaned line and the newest GPS fixes, and writes the one `public-passages:<vessel>` record with its stamp. Step 3 reads only the Leg Segments (not the public record) and writes the one `lifetime-stats:<vessel>` record.
- The two anonymous endpoints read only those two stored records: `GET /api/public/passages` (stamp check, cache, rate limit) and `GET /api/stats/lifetime` (rate limit).

The two anonymous endpoints are given only their own store.
`PublicPassagesApi` has no `IGpsFixStore` (a test asserts the constructor), so it cannot reach a withheld GPS fix.

## 3. The pipeline end to end

### 3.1 How GPS fixes arrive

1. Every source builds `GpsFix` records and calls `IGpsFixIngest.IngestAsync` ([`GpsFixIngest`](../../Libs/NashaLib/Tracking/Ingest/GpsFixIngest.cs)); doors never touch the store or the audit log for GPS fixes (decision #84).
   Only `NashaApp tracking import-garmin` is built; the check-in endpoint, the inReach poller and the simulator are planned ([position data §9](position-data.md#9-the-ingest-core)).
2. The core validates (one bad GPS fix refuses the whole request), leaves out GPS fixes before the cutoff, more than `GpsFix.MaxFutureSkew` ahead of the clock or repeated in the request (counted, not errors), reads what is already stored for the span, writes only new GPS fixes in chunks of `GpsFixIngest.ChunkSize`, keeps the raw payload first, and writes one audit entry with counts only (X4).
3. Ids are deterministic (`{source}:{sourceGpsFixId}`), the time is the GPS fix's own, so late, out-of-order and repeated delivery is harmless (T5).
   Storage detail (partition `/vesselId` + `/day`, index, batching, raw payloads): [position data](position-data.md).
4. **Requesting a run.** When at least one new GPS fix was written (never for duplicates, never for a dry run), `GpsFixIngest` calls `IProcessRequests.RequestAsync(vessel)` ([`ProcessRequests`](../../Libs/NashaLib/Tracking/Process/ProcessRequests.cs)):
   1. Read the run record `tracking-run:<vessel>`; if `Requested` is already true, do nothing.
   2. Otherwise set `Requested` with an ETag-checked write, then send ONE queue message `{ "vessel": "nasha" }` with the process delay setting as its visibility delay ([`Nasha:Tracking:Process:DelayMinutes`](../guides/settings-reference.md#nasha-tracking-process-delayminutes)).
      A write that lost the race does nothing (the winner sends the message).
   3. If the send fails: the flag is un-set, `tracking.process.request.failed` is audited, an error is logged and the exception goes back to the writer. Nothing is swallowed.
   4. In `NashaApp` nothing is requested (`ManualProcessRequests`): the importer tells the person to run the steps.

### 3.2 The run service

[`ProcessRunner`](../../Libs/NashaLib/Tracking/Process/ProcessRunner.cs) is one plain service used by the queue and the Process button.

```mermaid
sequenceDiagram
    participant Door as Source door
    participant Ing as GpsFixIngest
    participant Req as ProcessRequests
    participant Q as process-requests queue
    participant Fn as Queue consumer
    participant H as ProcessRequestHandler
    participant R as ProcessRunner
    actor Owner as Owner
    Door->>Ing: new GPS fixes
    Ing->>Ing: validate, dedupe, write, audit
    Ing->>Req: RequestAsync (new GPS fixes were written)
    alt Requested flag already set
        Req-->>Ing: nothing to do
    else flag not set
        Req->>Req: set the Requested flag (ETag write)
        Req->>Q: ONE message, visible after the process delay
    end
    Q->>Fn: message arrives after the delay
    Fn->>H: HandleAsync
    H->>R: RunAsync (source Queue)
    Owner->>R: Process button, same RunAsync (source Button, Owner only)
    alt a live lease holds the lock
        R-->>H: Conflict, already running
        H->>Q: put the message back, after the delay
    else lock free or lease expired
        R->>R: take the lock (a queue run clears Requested)
        R->>R: audit tracking.process.run
        R->>R: steps 1, 2 and 3 in order (3 reads only the Segments), under the time budget
        R->>R: re-read the run record, write Idle with the summary
        R-->>H: summary (a failed step throws and the queue retries)
    end
```

In words:

- A source door hands new GPS fixes to `GpsFixIngest`, which writes them and then calls `ProcessRequests.RequestAsync`.
- If the `Requested` flag is already set, nothing more happens. Otherwise the flag is set and ONE message goes on the `process-requests` queue, visible only after the process delay.
- When the message arrives, the queue consumer (`ProcessRequestsFunction` in Azure, `LocalProcessWorker` locally) calls `ProcessRequestHandler`, which calls `ProcessRunner` with source Queue.
- The Process button joins here: the Owner's `POST /api/tracking/process` calls the same `ProcessRunner` with source Button. A button run does not clear the flag.
- If a live lease holds the lock, the runner answers Conflict and the handler puts a fresh message back on the queue after the delay.
- Otherwise the runner takes the lock, audits, runs steps 1, 2 and 3 in order under the time budget, writes `Idle` with the summary and releases. Step 3 reads only the Segments, so a skipped or failed step 2 does not stop it.
- A failed step throws, so the queue retries and then poisons the message ([3.3](#33-where-each-part-runs)).

1. **Lock.** Take the run record with an ETag-checked write: `State = Running`, a lease of [`RunLeaseMinutes`](../guides/settings-reference.md#nasha-tracking-process-runleaseminutes).
   A live lease makes a second request fail with a Conflict ("already running"); an expired one is taken over and audited (`tracking.process.takeover`).
   A run from the queue clears `Requested` in the same write, so GPS fixes arriving mid-run set it again and queue a new message; a button run leaves the flag alone.
   Three attempts at the ETag write (`LockAttempts`), then "busy".
2. **Audit first.** `tracking.process.run` (and `tracking.process.rebuild` for a rebuild) with actor, source and field names. If it cannot be written nothing is processed and the lock is released.
3. **The three steps, in order**, each under the time budget ([`RunBudgetSeconds`](../guides/settings-reference.md#nasha-tracking-process-runbudgetseconds)): no step starts after the deadline and a running step is cancelled through its token when it passes.
4. **Release.** Re-read the record (a flag set meanwhile is kept), write `Idle` with the summary. If the lease was taken over meanwhile the record is left alone.
   An exception releases the lock with a failed summary and is rethrown.

| Step | Runs | Skipped or ends when |
|---|---|---|
| 1 Passage log | `PassageLogProcessor` with `Apply`; `Rebuild` only from the button | A failure stops the chain. |
| 2 Public passages | `PublicPassagesProcessor` with `Apply`, `AllowNoZones = false` | **Skipped in plain words when no privacy zone is saved (not when the rules are off, delay 0, which needs no zone)** (no override in the run). A skip or a failure does **not** stop step 3; a failure still makes the run failed at step 2. |
| 3 Lifetime stats | `LifetimeStatsProcessor` with `Apply`; reads only the Segments | A failure ends the run as failed. |

- If step 1 read no GPS fixes at all, the run is `Skipped` ("no stored positions") and steps 2 and 3 are `NotRun`.
- A failed step 1 stops the chain. A failed step 2 does not stop step 3 (the stats do not depend on it) but the run is reported as failed at step 2. Steps already applied stay applied and are reported ("Failed at step N").
- If the budget runs out the run stops between steps ("Stopped after step N; run the rest with NashaApp tracking process, tracking public and tracking stats."); it is **not** re-queued.
- The summary holds counts and plain words only: never a position, a time inside the log or a zone name.

### 3.3 Where each part runs

| Part | Azure | Local |
|---|---|---|
| Queue | Storage queue `process-requests`, poison queue `process-requests-poison` (`AzureProcessQueue`) | `InProcessProcessQueue` (memory; messages do not survive a restart) |
| Consumer | `ProcessRequestsFunction` in NashaFn (thin; calls `ProcessRequestHandler` as actor `system`, source Queue) | `LocalProcessWorker` in NashaWeb runs the same handler after the same delay |
| Failure | A failed step throws, the queue retries (`maxDequeueCount` in `Webs/NashaFn/host.json`, the same number as `ProcessRequestHandler.MaxAttempts`), then the message goes to the poison queue; on the last try the log line `ProcessRequestPoisoned` raises `svnasha-process-poison-alert` | The worker logs the error and says to run `tracking process` by hand |
| Held lock | The handler queues a fresh message after the delay and stops | Same |
| Process button | `POST /api/tracking/process` (Owner) in both hosts | Same |
| CLI | `NashaApp tracking process`, `tracking public` and `tracking stats` **with `--apply`** call `ProcessRunner.RunHandStepAsync`: the same lock and lease as a full run, held for that one step, source Cli, an audit entry first (`tracking.process.run`, fields `source:cli` and the step), the other steps not run, no budget, and the last summary left as it was. A live lease gives `ErrorKind.Busy` with the button's words and nothing is written; the lock is released on success, failure and cancellation. A dry run takes no lock and writes nothing | Same |

- A rebuild is never requested by the queue: the runner refuses `Rebuild` from source Queue.
- A step that keeps failing for a reason a person must fix (for example segments of another splitter version, which need `--rebuild`) ends in the poison queue by design.
- Timers and Durable workflows run only in NashaFn; there is no timer here at all.
- Safety alarms never depend on this pipeline.

### 3.4 Failure and staleness behaviour

| Situation | What happens |
|---|---|
| The run service fails or is stuck | The public page and the stats keep serving the last stored records, which only get older (older Legs, never newer). Runbook: [processing stuck](../runbooks/processing-stuck.md). |
| Step 2 fails or is skipped after the segments changed | A new closed Leg changes the segment hash, so the stored public record no longer matches its stamp and the **anonymous endpoint serves an empty list** until step 2 succeeds ([6.5](#65-the-stamp-and-what-empties-the-record)). Step 3 still runs, on the segments alone. |
| The owner's settings never loaded | Steps 2 and 3 throw (`InvalidOperationException`) instead of computing on catalog defaults, which would drop every zone. The run fails loudly and is retried. |
| The settings store cannot be read | The anonymous endpoint never reads it: it compares the stored stamp with the last loaded settings (the catalog defaults if none ever loaded). A record that does not match is not served and the answer is an empty list; a record built with real zones never matches the defaults. |
| A stored document is corrupt | The reader throws `InvalidDataException` naming the document and field; nothing is skipped. The public endpoint answers its fixed 500 with a trace id. |
| Segments of another splitter version are stored | Steps 2 and 3 and an apply of step 1 refuse with a Conflict that says to rebuild. |
| The audit entry cannot be written | The step fails; there is no quiet success (X4). |

## 4. Stored records

All derived documents are in the `logbook` container, partition `/vesselId`, dates as UTC epoch milliseconds; readers refuse ISO text (decisions #82, #83).
Locally the same documents are in Sqlite (`CosmosXxxStore` over `SqliteLogbookDocuments`) or in memory.
`NashaApp logbook verify` knows the types.

| Record | Where and id | Holds | Written by | Read by | Side |
|---|---|---|---|---|---|
| GPS fix | `telemetry` container, partition `/vesselId` + `/day`; id `{source}:{sourceGpsFixId}`; `type: gpsFix` | The GPS fix and `rawRef` | `GpsFixIngest` through `IGpsFixStore` | Step 1, step 2, step 3 (newest only), `latest`, `SegmentsApi` (tracks) | Private |
| Raw payload | blob `raw/{source}/{yyyy}/{MM}/{hash}.{ext}.gz` | What a door received, gzip, never changed | `GpsFixIngest` | The archive job later | Private |
| Segment | `logbook`; id `segment:{vessel}:{leg or stay}:{startMs}`; `type: segment` | Kind, start, end, positions, counts, distances, speeds, course (Leg), gap count and seconds, `Open`, `SplitterVersion`, centre and radius (Stay), **`PublicVisible` (S5, default true)** | Step 1 (`CosmosSegmentStore`: upsert by id, an identical document is left alone, 3 write attempts; **an upsert never changes a stored flag**); the toggle and a rebuild's carry-over write the flag | Step 2, step 3, `SegmentsApi`, `SegmentSetFingerprint` | Private |
| Public passages | `logbook`; id `public-passages:{vessel}`; `type: public-passages` | The passages (time and position per point, length), `Since`, `ComputedThrough`, `ComputedAt`, the stamp | Step 2 (`CosmosPublicPassagesStore`) | `PublicPassagesApi` | Public (a security boundary) |
| Lifetime stats | `logbook`; id `lifetime-stats:{vessel}`; `type: lifetime-stats` | Six counters, `Since`, `ComputedAt`, `DetectorVersion`, `Sources` | Step 3 (`CosmosLifetimeStatsStore`) | `StatsApi` | Public |
| Run record | `logbook`; id `tracking-run:{vessel}`; `type: tracking-run` | State, start and finish, lease end, actor, source, `Requested`, `RequestedAt`, last summary | `ProcessRequests`, `ProcessRunner` (ETag writes) | `ProcessApi` (Owner) | Private |
| Audit entry | audit log | Action, actor, target, field names only | Every step and the ingest | Owner tooling | Private |

Versions and stamps:

- **Splitter version** on every Segment: `{LegStaySplitter.RulesVersion};stay=...;move=...;gap=...;gate=...;minleg=...;tz=...` (`SplitRules.SplitterVersion`; the zone is `Nasha:Logbook:BoatTimeZone`): the rules number plus every segment threshold, so a changed setting is a different version.
- **Public stamp** on the public record: [6.5](#65-the-stamp-and-what-empties-the-record).
- **Stats source** `stored-legs-2` (`LifetimeSources.StoredLegs2`) is the source of the two measured counters (miles and passages); the other four are `pending`.
- Audit actions: `tracking.segments.compute` (actor `segments`), `public.passages.compute` (actor `public-passages`), `stats.lifetime.compute` (actor `owner:<oid>` on prod, `local:<user>` locally, or the run's actor), `tracking.process.run`, `.rebuild`, `.takeover`, `.request.failed`, `tracking.passage.visibility` (field name `hidden` or `shown`, no id or time), `telemetry.import`, `telemetry.ingest`. All carry field names or counts only.

## 5. Step 1, the passage log (private)

[`PassageLogProcessor`](../../Libs/NashaLib/Tracking/Stats/PassageLogProcessor.cs) turns the position log into Segments.
It reads **every GPS fix of the vessel from every source** (found from the day counts, in windows of `PassageLogProcessor.ReadWindow`), splits, compares with what is stored, and with `Apply` upserts and then removes stale Segments (write first, so a crash never leaves a hole).

### 5.1 The settings it reads

All are [`SegmentOptions`](../../Libs/NashaLib/Tracking/SegmentOptions.cs) read through `IOptionsMonitor<SegmentOptions>`, so a stored owner setting replaces appsettings ([settings guide](../guides/admin-settings.md)).

| Setting | What it does | Step |
|---|---|---|
| [`Nasha:Tracking:Segments:MaxPlausibleSpeedKn`](../guides/settings-reference.md#nasha-tracking-segments-maxplausiblespeedkn) | The speed gate of the cleaner: a GPS fix implying a faster move than this from the last accepted GPS fix is an outlier. Also the cleaner of the public step and the segments API. | 1, 2, API |
| [`Nasha:Tracking:Segments:GapHours`](../guides/settings-reference.md#nasha-tracking-segments-gaphours) | Silence strictly longer than this is a gap (equal is not). | 1, 2 (through the cleaner) |
| [`Nasha:Tracking:Segments:MovingSpeedKn`](../guides/settings-reference.md#nasha-tracking-segments-movingspeedkn) | Faster than this over ground is underway; also the speed a gap must stay under to count as a stop. | 1 |
| [`Nasha:Tracking:Segments:MovingMinutes`](../guides/settings-reference.md#nasha-tracking-segments-movingminutes) | A change between moving and stopped counts only after the new state has lasted this long. | 1 |
| [`Nasha:Tracking:Segments:StayMinMinutes`](../guides/settings-reference.md#nasha-tracking-segments-stayminminutes) | The least time a stop must last to be a Stay candidate. | 1 |
| [`Nasha:Tracking:Segments:StayDiameterM`](../guides/settings-reference.md#nasha-tracking-segments-staydiameterm) | The largest distance allowed between any two GPS fixes of a Stay candidate, within one stretch of unbroken tracking. | 1 |
| [`Nasha:Tracking:Segments:MinLegGpsFixes`](../guides/settings-reference.md#nasha-tracking-segments-minleggpsfixes) | A Leg of fewer GPS fixes is dropped and counted, not stored. | 1 |
| [`Nasha:Logbook:BoatTimeZone`](../guides/settings-reference.md#nasha-logbook-boattimezone) | The zone whose local 00:00 makes a night; the site shows times in the same zone. One zone for the whole log. | 1 |
| `Nasha:Tracking:Segments:ApiRangeDays`, `ApiMaxRangeDays`, `ApiMaxSegments` | The segments API's default range, widest range and most segments in one answer ([5.6](#56-the-segments-api)). | API |

### 5.2 Cleaning (`PositionLogCleaner`)

1. Sort by time, then id (the store's order), so a caller's order never changes the answer.
2. Drop a GPS fix with `Valid = false` (counted `Invalid`).
3. Drop a repeated id or a time equal to the last accepted GPS fix's (counted `Duplicates`).
4. **Speed gate:** a GPS fix whose distance from the **last accepted** GPS fix, divided by the time between them, is above the gate is an outlier (counted, never stored). The check is made only when the two are within the gap setting of each other: nothing is compared across a gap.
   It is a gate, not a filter: it compares with one earlier GPS fix, so a bad first GPS fix can make later good ones look wrong, and a jump slow enough gets through.

### 5.3 The splitter (`LegStaySplitter`)

Pure and clock-free ([`LegStaySplitter.cs`](../../Libs/NashaLib/Tracking/Domain/LegStaySplitter.cs), rules version `LegStaySplitter.RulesVersion`).
**The tracker is often off**, so a Stay is about nights, not about how long the GPS fixes say the boat sat: **a Stay exists only if the boat spends a local midnight there.**

1. **Clean** ([5.2](#52-cleaning-positionlogcleaner)).
2. **Speed per GPS fix:** the GPS fix's SOG when present, else the distance to the previous GPS fix over the time (the first GPS fix uses the next one).
3. **Motion labels** (`LabelMotion`) with hysteresis: a change of state counts only after the new state has lasted the moving-minutes setting, and then counts from where it began. A brief spike or dip splits nothing.
4. **Gaps** (inside `LabelMotion`): when two consecutive accepted GPS fixes are further apart than the gap setting, the implied speed across the gap decides.
   - At or below the moving speed: the boat sat still with the tracker off. Both GPS fixes are labelled stopped, the gap is part of one stop candidate, and no diameter check is made across it.
   - Faster: the boat was underway untracked. Both GPS fixes are moving and the Leg stays whole.
   - Either way a gap **never ends a segment**, no position is invented, the straight line across it is not counted as distance or course, and the gap goes into `gapCount` and `gapSeconds`.
5. **Stay points** (`MarkStays`, Li et al. 2008 with a diameter, in each stopped stretch): from an anchor GPS fix the candidate grows while no two of its GPS fixes (within one unbroken stretch) are further apart than the diameter setting.
   A candidate is a **Stay** if it lasts at least the stay-minutes setting **and** spans a local midnight (`SpansLocalMidnight`).
   Everything else, including every stop without a midnight, stays part of a Leg.
6. **Midnight:** a local 00:00 in the boat time zone that lies in the closed span from the candidate's first GPS fix to its last, gap included. A stop whose last GPS fix is exactly 00:00 spent it. Daylight saving follows the zone's rules; a zone that skips its midnight starts its day at the first valid time. The zone is one setting for the whole log (the offline position-to-zone package was not added); a changed zone is a different splitter version and needs a rebuild.
7. **Min Leg GPS fixes:** a Leg of fewer than the `MinLegGpsFixes` setting is dropped and counted (`DroppedLegs`, `DroppedLegGpsFixes`).
8. **Metrics** (`Measure`): start, end, first and last position, GPS fix count, distance along the path (gaps excluded), straight-line distance, moving and stopped seconds, average and maximum speed, average course (Legs only), gap count and seconds. A Stay also has a centre (mean of unit vectors, so it works across the antimeridian) and the largest distance from it as its radius.
9. **Open:** the last segment is marked `Open` when it ends at the last accepted GPS fix.

How the splitter treats a stop (steps 3 to 6):

```mermaid
flowchart TD
    stop["A stopped stretch of GPS fixes"] --> grow["Grow a candidate while no two GPS fixes are further apart than the diameter setting"]
    grow --> long{"Lasts at least the stay-minutes setting?"}
    long -- no --> pause["Pause: stays inside the Leg"]
    long -- yes --> night{"Spans a local midnight in the boat time zone?"}
    night -- no --> pause
    night -- yes --> stay["Stay: its own Segment"]
```

In words:

- A stopped stretch becomes a candidate that grows while its GPS fixes stay within the diameter setting.
- A candidate that is too short is a pause, and stays part of the Leg.
- A candidate that is long enough but spans no local midnight in the boat's zone is also a pause.
- Only a candidate that is long enough **and** spans a local midnight becomes a Stay.

Every accepted GPS fix is in exactly one Segment, except the GPS fixes of dropped short Legs.
Distances are haversine on a sphere ([10](#10-constants-in-code)), within about 0.5% of the ellipsoid.
Limits: a boat moving faster than the moving speed for the moving time is a Leg even if it circles in a small area; a night whose GPS fixes spread over more than the diameter splits into candidates that may each miss the midnight and so become pauses; the step between two Segments belongs to neither; a Leg with gaps reads short.

### 5.4 Running it and the segment store

- `PassageLogProcessor.RunAsync`: read, split, list stored Segments, plan created, updated and unchanged, then with `Apply`: upsert, remove stale, audit (`tracking.segments.compute`, field names `created`, `updated`, `removed`).
- Segments of the **same** version that the GPS fixes no longer produce are removed on apply.
- Segments of **another** version are removed only with `Rebuild`; an apply with such segments fails with a Conflict that says so (a dry run lists them). **An applied `Rebuild` first removes every stored segment of the vessel without reading it** (`ISegmentStore.DeleteAllAsync`), so a document in an old stored shape, which cannot be read, goes too; the run then writes the new ones, and a crash in between leaves a gap that the next run fills. **Before that purge, the rebuild reads each stored segment's id and public flag tolerantly** (`ISegmentStore.ListVisibilityAsync`: an old-shape document still lists, and a flag that is not a boolean reads as hidden) and carries the hidden ids over to the new Legs with the same id ([6.9](#69-hiding-a-passage-s5)).
- `ISegmentStore`: `UpsertAsync` writes by id, leaves an identical document alone and **keeps the stored public flag**; `SetPublicVisibleAsync` is the only call that changes it; `ListAsync` returns Segments overlapping a range, oldest first; `DeleteAsync` removes by id.
- A corrupt document throws `InvalidDataException` naming the document and field.
- Output (CLI) is counts, the longest and shortest duration and a `Took` line, never a position.

### 5.5 Who may read Segments

`GET /api/tracking/segments?from=&until=` (optional `vessel`): Crew, Lookout, Editor, Owner ([section 8](#8-who-sees-what)). No page calls any other track route.

### 5.6 The segments API

[`SegmentsApi`](../../Libs/NashaApi/Tracking/SegmentsApi.cs), mapped in NashaWeb `TrackingEndpoints.cs` and NashaFn `GetSegments.cs`; `no-store`, never anonymous.

- Returns the Segments overlapping the range. The default range, the widest range and the most segments in one answer are the three `Api*` segment settings; a range with more segments is refused ("narrow it").
- Distances in nautical miles, speeds in knots.
- Each Leg carries its line as a GeoJSON Feature of a LineString with one time per coordinate: the GPS fixes in `[start, end]` from one range read, **cleaned with the current options**, simplified by `TrackSimplifier` with one tolerance for all Legs, doubled until the whole answer fits `TrackingApi.MaxPoints`. A range holding more than `TrackingApi.MaxGpsFixes` GPS fixes is refused.
- Stays carry centre and radius instead of a line.
- Each Leg carries `publicVisible` for the **Owner only** (null for every other role and for a Stay): the Owner's own flag, [6.9](#69-hiding-a-passage-s5).
- Exact positions, including inside privacy zones (S6). Logging is counts only.
- Tests: `Tests/NashaLib.Tests/Hosts/SegmentsApiFacts.cs`, `Hosts/LocationAccessFacts.cs`.

## 6. Step 2, the public passages

[`PublicPassagesProcessor`](../../Libs/NashaLib/Tracking/Stats/PublicPassagesProcessor.cs) gathers inputs; the pure [`PublicPassagesBuilder.Build`](../../Libs/NashaLib/Tracking/Domain/PublicPassagesBuilder.cs) applies the rules.
It never rebuilds the segments; it prints `Segments last built through <time>` (the end of the newest stored segment, which is enough: decided) and a warning when the newest GPS fix is later.

### 6.1 Inputs

1. Reload the owner's settings; if they never loaded, throw (no publishing on catalog defaults).
2. `since` = [`Nasha:Stats:Since`](../guides/settings-reference.md#nasha-stats-since); `cutoff` = now (to the millisecond) minus [`Nasha:Public:DelayMinutes`](../guides/settings-reference.md#nasha-public-delayminutes) (with the delay at 0 the cutoff is now and the rules-off mode applies, [6.8](#68-the-rules-off-mode-delay-0)).
3. **An apply with no privacy zone is refused** (the home berth would be published) unless `--allow-no-zones` (or the rules are off, which publishes everything on purpose); a dry run prints a warning. The queued run never passes it: it skips the step ([3.2](#32-the-run-service)).
4. List the stored **Leg** segments (never a Stay). Legs of another splitter version: Conflict "run tracking process with --rebuild".
5. For each Leg that ends at or after `since`, read **the cleaned GPS fixes from its start to its end** (one range read across all Legs, cleaned like the splitter, then sliced per Leg).
6. If there are any Legs, one more read of the GPS fixes: from the newest UTC day strictly before today (or the cutoff, if earlier) up to the newest day the store holds (`GpsFixReads.ReadNewestAsync`). These are the **reference GPS fixes**: the newest GPS fix, every GPS fix newer than the cutoff, and any GPS fix dated ahead of the clock.
7. The end position of the newest stored segment of any kind (from the list in step 4, before the Leg filter), as one more reference point ([6.2](#62-the-rules-in-the-order-the-builder-applies-them)).

### 6.2 The rules, in the order the builder applies them

```mermaid
flowchart TD
    leg["A stored Leg and its cleaned line"] --> few{"Fewer than two valid GPS fixes since Since?"}
    few -- yes --> dropped["Dropped and counted"]
    few -- no --> off{"Rules off (delay 0)?"}
    off -- yes --> jump
    off -- no --> latest{"Latest Leg or open Leg?"}
    latest -- yes --> withheld["Withheld: not published"]
    latest -- no --> cut{"Ends after the delay cutoff?"}
    cut -- yes --> withheld
    cut -- no --> hold{"Any point or run within the hold-back distance of a reference?"}
    hold -- yes --> withheld
    hold -- no --> jump["Jump cut: split at impossible jumps and the antimeridian"]
    jump --> trim["Zone trim: drop GPS fixes inside zone plus margin, split, end at the last real GPS fix outside"]
    trim --> simp["Simplify, then zone trim again"]
    simp --> round["Round positions and times, keep the newest passages (cap)"]
    round --> write["Write the record with its stamp"]
```

In words:

- A Leg with fewer than two valid GPS fixes since `Since` is dropped and counted.
- With the delay at 0 (rules off), the Leg skips the three withholding rules and goes straight to the jump cut. There are no zones, so the zone trims do nothing.
- Otherwise the Leg is withheld if it is the latest Leg or an open Leg, then if it ends after the delay cutoff, then if any point or straight run of it is within the hold-back distance of a reference (the latest Leg's line, an open or untrusted Leg's line, every GPS fix newer than the cutoff, the newest trusted GPS fix, and where the newest stored segment of any kind ends).
- A Leg that passes is cut at impossible jumps, then trimmed against every privacy zone (GPS fixes inside the zone plus margin are dropped, the line is split, and each piece ends at the last real GPS fix outside the zone).
- Each piece is simplified and trimmed again, rounded, and capped to the newest passages. The record is written with its stamp.

| # | Rule |
|---|---|
| 1 | GPS fixes that are not `Valid` are ignored; a Leg's line is its GPS fixes at or after `Since`, in time order. |
| 2 | A Leg with fewer than two points is dropped and counted. |
| 3 | A Leg's end is the later of its segment's end and its last GPS fix. |
| 4 | (Delay above 0 only.) **The latest Leg is never public:** the Leg (with a trusted time) that ends last. **An open Leg is never public.** Their whole lines become hold-back references. |
| 5 | A GPS fix or Leg dated more than `FutureTolerance` ahead of the clock has an **untrusted time**: it is never the newest GPS fix, never the latest Leg, never moves the cutoff, and is counted. Its **position** still holds Legs back. A Leg with an untrusted end is a reference line. |
| 6 | (Delay above 0 only.) **Delay:** a Leg is public only if its end is at or before the cutoff. A Leg ending exactly on the cutoff is public. Otherwise it is withheld as too recent. |
| 7 | (Delay above 0 only.) **Hold-back:** a Leg is withheld if **any point, or any straight run between two consecutive points, of it** is within the hold-back distance (inclusive) of any reference: the latest Leg's line, an open or untrusted Leg's line, every GPS fix newer than the cutoff, the newest trusted GPS fix, and the end of the newest stored segment (any kind, open or closed). Pauses are part of the line and are tested like any other point. |
| 8 | **Jump cut:** a Leg is cut where two consecutive GPS fixes imply more than `MaxPlausibleSpeedKnots`, or sit either side of the antimeridian; a step under `MinStepMetres` at the same time is not a jump. Pieces under two points are dropped. This guards the geometry only. |
| 9 | (Delay above 0 only.) **Zone trim** ([6.3](#63-zone-trimming-zonetrimmer)) on each piece. |
| 10 | **Simplification:** each piece goes through `TrackSimplifier` (tolerance from `StartToleranceM`, doubled until every part has at most `MaxPointsPerPassage` points); the zone trim runs **again** on the simplified line, because a chord between two kept points can pass through a zone. The second pass's result is published, still made only of real GPS fixes. |
| 11 | **Rounding:** positions to `OutputDecimals` places, times to whole seconds, done in the builder so the stored record never holds finer values. A passage's `DistanceM` is the length of the piece as published. |
| 12 | **Caps:** at most `MaxPassages` are kept, the newest. The older ones are dropped; the lifetime miles do not use this record, so they are unaffected ([7.1](#71-what-is-counted)). |
| 13 | **Allow-list:** a public passage holds a start, an end, a length and its points (time, latitude, longitude). No GPS fix id, source, altitude, withheld counts or reasons. Nothing is ever jittered (S2). |
| 14 | No Legs, nothing after `Since` or a cutoff before everything gives an empty list. |
| 15 | **The Owner's flag (S5), applied last** ([6.9](#69-hiding-a-passage-s5)): a Leg that passed every rule above is removed if its `PublicVisible` is false. It applies **also with the rules off**. The Leg's line was already used as a reference by rules 4 and 7, so hiding a Leg never makes a nearby Leg public. |

The builder output also carries counts for the command (too recent, latest, near the newest GPS fix, dropped short, dropped oldest, zone GPS fixes removed, zone pieces dropped, zone splits, ignored future GPS fixes, jump cuts, Legs removed because the Owner hid them); none is stored or served.

Notes:

- Hold-back, rule 7, uses the stored GPS fixes, **not the clock and not the segments**: the feed or the segments may be stale. The newest GPS fix is read apart so a Leg that ended near where the boat is now is withheld even when no segment says the boat came back.
- A lone glitch as the newest GPS fix cannot move the reference away from the real latest Leg, because the newest **trusted** GPS fix is also a reference, and so is where the newest stored segment (a Stay included, open or closed) ends: the passage log built it from cleaned GPS fixes, so a glitch in the raw reference read cannot fake it. It is a point only (`PublicPassagesRequest.NewestSegmentEnd`), never stored, served or logged; with no segment stored nothing is added.
- A GPS fix dated ahead of the clock can be the newest day in the store, so the read starts at the newest day strictly before today: a glitch dated later the same UTC day cannot hide the real newest GPS fix either (`GpsFixReadsFacts`, `PublicPassagesProcessorFacts`). The raw reference reads are not cleaned, so a glitch with a plausible present time can still become the newest trusted GPS fix and push the real one out of the set; the newest segment's end is the backstop (see L7).
- The speed cut (rule 8) filters nothing else; the antimeridian cut means a real date-line crossing is two passages.

### 6.3 Zone trimming (`ZoneTrimmer`)

`Nasha:Public:PrivacyZones` is a list of `{ Name, Lat, Lon, RadiusNm }` ([`Nasha:Public:PrivacyZones`](../guides/settings-reference.md#nasha-public-privacyzones); Owner only; its limits and validation are in the reference). The rule uses real GPS fixes only; it never jitters, blurs, interpolates or invents a point.

1. Drop every GPS fix inside any zone's radius **plus `ZoneSegmentMarginNm`**. A GPS fix exactly on that distance counts as inside.
2. Where GPS fixes were dropped, the piece **ends at the last real GPS fix outside** and the next piece **starts at the first real GPS fix outside**. Nothing is put between them.
3. Also split where the straight run between two consecutive **kept** GPS fixes passes through any zone's radius plus the margin (a great-circle point-to-arc distance test, `ArcDistance`).
4. A piece of fewer than two points is dropped; a Leg wholly inside a zone vanishes; overlapping zones both apply.
5. The same trim runs once more after simplification (rule 10).

- The margin is a **constant** ([section 10](#10-constants-in-code)), not a setting. It also covers rounding to 4 decimals (a point moves by under 11 m) and the gap between a great-circle run and the line the map draws over short runs, so there is no separate check after rounding.
- The output has no field that reveals a zone: no flag, name or gap marker.
- The Add zone map asks the browser where it is once, only to centre the map, and never stores or sends it (decision #97; the security header allows the site's own pages to ask).
- Zones come from the settings page or configuration, never from a file in the repository. No real coordinate belongs in the repo, a test, a doc or `appsettings`.
- Distances are great-circle on a sphere, within about 0.5% of the ellipsoid; choose a radius with that slack.
- **Where to put a zone:** a piece still ends at the last GPS fix before the zone, so a person who knows the radius can see roughly where it was. Put the centre a little off the real place and use a radius a bit larger than the place needs. That is the owner's configuration choice.

### 6.4 The stored record

`public-passages:<vessel>` ([`PublicPassagesRecord`](../../Libs/NashaLib/Tracking/Domain/PublicPassages.cs)): the passages, `Since`, `ComputedThrough` (the cutoff), `ComputedAt` and the stamp. A stored record from before the `DroppedOldestDistanceM` property was removed still reads: the reader ignores unknown properties.
With `Apply` it is upserted and one audit entry (`public.passages.compute`, field name `passages` only when the result changed) is written; a failed append throws.
`SameResultAs` ignores the times of the run, so a rerun with no change writes the same result.
The stored document stays under 1 MB (tested; Cosmos allows 2 MB).

### 6.5 The stamp and what empties the record

The stamp ([`PublicPassagesStamp`](../../Libs/NashaLib/Tracking/PublicPassagesStamp.cs)) holds six values:

1. the delay setting (in minutes; a change to or from 0 is a change like any other);
2. the hold-back setting;
3. a SHA-256 hash of the zone list (latitude, longitude and radius in a fixed order, names and order not counted);
4. the splitter version ([section 4](#4-stored-records));
5. a SHA-256 hash of the closed Leg segments (`SegmentSetFingerprint`: each id, end time and **public flag**; the open segment is left out because its end moves with every GPS fix and it is never published);
6. the builder's rule version (`PublicPassagesBuilder.RuleVersion`, changed whenever a rule changes what is published; the rules-off mode and the Owner's flag were such changes, now `public-rules-5`).

It is never in an API response, and the hashes are of values, not the values.

**The anonymous endpoint compares the stored stamp with the current options (via `IOptionsMonitor`), the current splitter version and a hash of the stored segments.**
When they differ **in any way** it returns an **empty list** and logs a fixed warning (no data) until step 2 runs again.
So a rebuilt log, a changed segment threshold, a new closed Leg, or a changed zone, delay or hold-back all retract what was published.
"Any difference empties it" was chosen over "only a less-safe difference" because proving that a changed delay or hold-back is still safe would need the builder's inputs, which the API does not have.

What empties the public record, in one list:

- a changed delay, hold-back or zone;
- a changed segment threshold, boat time zone or splitter rules version (new splitter version);
- a new, removed or changed closed Leg segment, **including hiding or showing one** (its flag is in the segment hash): a hidden passage is never served from a record built before it was hidden, and a shown one is published only after the rebuild;
- a new builder rule version (after a deploy that changed a rule);
- a record with no stamp, or with an older stamp shape, or a stamp with a missing or wrong field (every field is required when read: the store reads such a stamp as no stamp, so a missing delay can never read as 0, rules off; the record is served only after step 2 rewrites it);
- no record at all (an empty list and a different warning);
- a stamp that is stored but cannot be read is its own case: the empty list and its own fixed warning ("unreadable stamp"), so it can be told apart in the logs from "different settings or segments" (a stamp that reads but differs) and from no record;
- segments that cannot be read (the request fails; it is never served unchecked).

The stamp does **not** hold the stats start date or the newest GPS fixes, so the boat coming back near a published Leg is not retracted until step 2 runs again ([section 11](#11-known-limits-and-what-this-protects)).

### 6.6 The anonymous endpoint

`GET /api/public/passages`, [`PublicPassagesApi`](../../Libs/NashaApi/Tracking/PublicPassagesApi.cs), anonymous, no parameters (a query string is ignored and never part of a key), vessel fixed to `nasha`.

```mermaid
flowchart TD
    visit["GET /api/public/passages"] --> http{"HTTP cache already holds the answer?"}
    http -- yes --> served["Served from the HTTP cache"]
    http -- no --> rate{"Over the rate limit?"}
    rate -- yes --> r429["429, no read"]
    rate -- no --> apicache{"PublicPassagesApi cache fresh?"}
    apicache -- yes --> serve
    apicache -- no --> read["Read the stored record and the segment hash"]
    read --> rec{"A stored record?"}
    rec -- no --> empty["Empty list and a warning"]
    rec -- yes --> stamp{"Stored stamp equals the current stamp?"}
    stamp -- no --> empty
    stamp -- yes --> serve["Serve the stored passages"]
```

In words:

- A shared or browser HTTP cache may answer first (`public, max-age`, set by the hosts and the Static Web Apps rule).
- Otherwise the request meets the rate limit, and over it the answer is 429 with no read.
- Then `PublicPassagesApi` uses its own cache of the checked answer if it is fresh. The current options it compares against come through the settings reader's own refresh, so three cache windows sit in a row.
- If its cache is stale it reads the stored record and the hash of the closed Leg segments, and compares the record's stamp with the current delay, hold-back, zones, splitter version, segment hash and builder rule version.
- The answer has no field about hidden passages: no flag, count, id or time (`PublicPassagesApiFacts.TheAnswerNeverMentionsAHiddenPassage...` checks the serialised text).
- No record, or any difference in the stamp, gives an empty list. Only a matching stamp serves the stored passages.
- A failed read is an error, never cached by the HTTP cache, and remembered only briefly by the API.

- Answer: a GeoJSON-like `FeatureCollection` of `LineString`s, oldest first. Each feature has `type`, `id` (`passage-<n>`), `geometry` (`coordinates` as `[lon, lat]` to `CoordinateDecimals`), and `properties` (`startedAt`, `endedAt`, `times` one per coordinate, `distanceNm` to 0.1). Times are UTC to the whole second. Nothing says where the boat is, or how many Legs were held back or why. The collection also carries `privacyRulesOff`, true only while the stored record was built with the delay at 0 (read from the stamp); the public page uses it to stop saying the passages are delayed.
- It reads only the stored record, given `IPublicPassagesStore` and never `IGpsFixStore`.
- Rate limit (decision #95: one shared limiter, the caller address is the last forwarded entry): policy `public-passages`, limit [`Nasha:Site:PublicRateLimitPerMinute`](../guides/settings-reference.md#nasha-site-publicratelimitperminute) per caller address; over it the answer is 429, which costs no read ([rate limiting](rate-limiting.md)).
- **Caches** (three windows in a row, so allow about seven minutes from a setting change to a visitor in the worst case):
  1. the settings reader's refresh, `SettingsReader.CacheLifetime`;
  2. the API's own cache of the checked answer, `PublicPassagesApi.CacheLifetime` (the stored record is read at most once per window per host instance);
  3. the HTTP cache, `public, max-age=300`, set by the hosts and by the `/api/public/passages` rule in `staticwebapp.config.json` (before its `/api/*` no-store rule), on success only.
- A failed or corrupt read is remembered for `FailureCacheLifetime`; a clock that moved back counts as stale. The cached answer is one immutable object behind a volatile reference.
- **Errors are never cached:** both hosts set `Cache-Control: no-store` on every failure. Whether Static Web Apps itself would cache an error on the route is unverified (check after a deploy).
- No record is an empty list and a warning ("Has tracking public been run?"). A corrupt record throws and the host answers its fixed 500 with a trace id.
- Tests: `PublicPassagesApiFacts`, `StatsApiFacts`, `TrackingHostFacts`.

### 6.7 The command

`NashaApp tracking public [--vessel nasha] [--apply] [--allow-no-zones] [--env ...]` (dry run by default; `--env prod` needs the production guard).
It prints counts only (GPS fixes read, stored Legs found, passages, Legs withheld and why, dropped, zone effects, ignored GPS fixes) and never a position, a GPS fix time or a zone name.

### 6.8 The rules-off mode (delay 0)

The privacy boundary is best effort (decision #94: AIS already shows the position), so the Owner may switch the public privacy rules off by **setting the delay to 00:00** on the settings page. There is no other switch (`PublicTrackingOptions.RulesOff`, one early branch in `PublicPassagesBuilder.Build`).

With the delay at 0:
- every stored Leg is public, **the newest and the open one included** (the open one up to its last stored GPS fix);
- there is no delay cutoff, no hold-back and no zone cut (the builder is given no zones);
- a GPS fix dated more than `FutureTolerance` ahead of the clock is left out of the line, so a bad clock cannot draw a wild line;
- kept as before: only a time and a position per point, the data-hygiene cuts (rule 8), simplification, rounding and the caps (rules 10 to 13), Stays never published, and the stamp;
- an apply is not refused for having no privacy zone;
- the lifetime miles are never affected by the mode ([7.2](#72-live-no-delay)); they never read the public record.

Switching to or from 0 changes the stamp (the delay is its first value, and the rule version, [section 10](#10-constants-in-code)), so the answer is empty until step 2 has run.
While the stored record was built with the delay at 0 the response carries `privacyRulesOff: true`.
On the settings page the delay is a slider and an hh:mm field; saving 0 asks for a confirmation in plain words and the page shows a notice while the value is 0 (`DelayCtl.tsx`, `delay-clock.ts`).
"Live" with the rules off is only as fresh as the last processing run plus the cache windows ([6.6](#66-the-anonymous-endpoint)).
Tests: `PublicPassagesBuilderFacts`, `PublicPassagesApiFacts` and the settings page tests (`DelayCtl.test.tsx`).

### 6.9 Hiding a passage (S5)

The Owner can hide any one passage (a Leg, decision #99) from the public and show it again, with one click on the eye in the corner of its card ([where we are](../guides/where-we-are.md)).
Decision [#100](../decisions/README.md#decision-100). **Default is visible**: nothing changes for a passage until the Owner hides it.

- **The flag is a field on the Leg.** `Segment.PublicVisible` (default true) is stored in the Leg's own `segment` document ([section 4](#4-stored-records)); there is no other store, no time span and no id list.
- **Same id, same flag.** `ISegmentStore.UpsertAsync` never changes the stored flag, so a normal run keeps it when a Leg grows or is rewritten under the same id. Only `SetPublicVisibleAsync` (the toggle) changes it.
- **A rebuild carries the flag over by Leg id.** Before the purge it reads each stored segment's id and flag tolerantly (`ListVisibilityAsync`), keeps the set of hidden ids and writes `PublicVisible = false` on every new Leg with one of those ids. A hidden Leg whose id is **not** among the new ones (the splitter now starts the Leg at another time) is gone: the passage that replaces it is **visible by default**.
  - **The dry run and the apply both warn** with that count (`NashaApp tracking process --rebuild`: "N hidden passage(s) have no matching leg ... they would be visible to the public again and would need hiding again").
  - **An apply with a count above zero is refused unless confirmed**, before anything is purged: `--confirm` on the CLI, `ProcessRunRequest.ConfirmHiddenLoss` in the runner (the first step fails with the same words), and on the button a **second confirmation** that quotes the count (`confirmHidden` in the request; `ProcessApi` runs a dry-run preview first, so nothing is changed before it is confirmed). The hand-run and runner paths call the same `PassageLogProcessor` rule.
  - After a confirmed rebuild the Process answer says how many passages are visible again and need hiding again.
- **A flag that is not a boolean fails closed.** A segment document whose `publicVisible` is a string, null or a number is refused by the segment read (`InvalidDataException`, which the public path turns into a failure, never an answer), and reads as hidden when only ids and flags are listed for a rebuild.
- **Applies with the rules off** (delay 0): hiding is the Owner's explicit choice. It is applied last, so a hidden Leg still counts as a reference for the hold-back and the newest-GPS-fix rules (`PassageVisibilityBuilderFacts` pins it, for the latest Leg and for an open one).
- **The open Leg** can be hidden. It keeps its id while it grows, so the flag stays with it; it is never public while it is open.
- **The toggle:** `PUT /api/tracking/passages/{segmentId}/visibility`, body `{ "visible": bool }` (a body without `visible` is refused, never read as hide), Owner only and checked before the body is read on both hosts, `no-store`, body at most `PassageVisibilityRoutes.MaxRequestBytes`. Idempotent. An id that is not a stored Leg (a Stay included) is NotFound. It writes one audit entry first (`tracking.passage.visibility`, field name `hidden` or `shown`, no id or time), sets the flag on the stored Leg document (ETag-checked, `CosmosSegmentStore.MaxWriteAttempts` tries), then asks for a processing run through `IProcessRequests` (on every call, a repeat included: an earlier call may have saved the change and then failed to queue the run).
- **The segments answer** carries `publicVisible` on each Leg for the **Owner only**. It means "not hidden by the Owner", **not** "the public can see it": the delay, the hold-back and the zones still apply. The eye's words say so.
- **Never served stale.** The flag is in the segment hash of the stamp ([6.5](#65-the-stamp-and-what-empties-the-record)), so after a toggle the stored record no longer matches and the public answer is an empty list until step 2 has run (the queued run starts about [`Nasha:Tracking:Process:DelayMinutes`](../guides/settings-reference.md#nasha-tracking-process-delayminutes) after the toggle). **While that lasts the whole public list is empty, not only the toggled passage** (open item #48).
- **Cache windows, honestly:** the public answer is cached for up to `PublicPassagesApi.CacheLifetime` in each host instance and by browsers and the edge for `max-age=300`. A passage hidden a moment ago can stay visible for a visitor whose browser or the edge already holds the older answer for up to about six minutes; nothing can recall a response already delivered.
- **The lifetime stats are not affected** (decision #98: they read only the Segments' distances).
- Tests: `PassageVisibilityFacts` (builder, fingerprint, processor and rebuild, runner, button API, toggle API, segments flag), `SegmentStoreContract` and `SegmentDocumentFacts` (the flag in every store, tolerant reads, malformed flags), `PublicPassagesProcessorFacts`, `PublicPassagesApiFacts`, `ProcessHostFacts` (both hosts); site: `where.test.tsx`, `ProcessPositionsCtl.test.tsx`, `e2e/where-we-are.spec.ts`, `e2e/admin-settings.spec.ts`.

## 7. Step 3, the lifetime stats

[`LifetimeStatsProcessor`](../../Libs/NashaLib/Tracking/Stats/LifetimeStatsProcessor.cs) and [`LifetimeStatsCalculator`](../../Libs/NashaLib/Tracking/Domain/LifetimeStatsCalculator.cs).

### 7.1 What is counted

- Six counters: miles sailed, passages, nights at anchor, nights on moorings, nights in marinas, countries visited.
- **Miles sailed and passages are measured.** The other four are `0` with `Sources` entry `pending`; **`pending` means no detector exists, so the 0 is "not counted yet", not "none".**
- **The miles come from the stored Segments only** (`stored-legs-2`): the sum of `DistanceM` of **every Leg segment, the open one included, that starts at or after `Since`**, rounded to 0.1 nm. Stays never count. The open Leg's distance runs to the newest processed GPS fix, so the miles tick up while the boat sails.
- **A passage is one Leg** (decision #99): the count of the same Leg segments, with the same rule and source (`stored-legs-2`). A Stay needs a local midnight (decision #91), so a Leg is a journey with no night in it; the where-we-are page already shows each Leg as a passage.
- The stats apply no zones and no hold-back: distance sailed inside a privacy zone or on a Leg the public page holds back **counts** (true miles). There is no delay: the miles are live (decision #98).
- The processor and the calculator take nothing from the public passages record or its stamp (a test fails if a public-record type appears in them).
- A straight line between GPS fixes cuts corners: expect a few percent low on a winding track, never high.

### 7.2 Live, no delay

- The stats have **no cutoff**: the public delay, the rules-off switch, the zones and the hold-back play no part, and no time is rounded. The record is as fresh as the last step 3 (it runs after every processing run).
- The processor lists the stored Segments. Segments of another splitter version stop the run with a message to rebuild. It also reads the newest GPS fixes only to print the freshness line.
- No public setting is read: the delay, the zones, the hold-back and the public record do not matter to it.
- With `Apply`: upsert, then one audit entry with the changed counter names (`stats.lifetime.compute`). The actor is required.

### 7.3 The record and the endpoint

- Fields: the six counters, `Since`, `ComputedAt`, `DetectorVersion`, `Sources` (an older stored record may still carry a `ComputedThrough`, which is ignored). **The record has no stamp and does not depend on the public record, so it can be newer or older than the public page** (it moves only when step 3 runs).
- `GET /api/stats/lifetime` ([`StatsApi`](../../Libs/NashaApi/Tracking/StatsApi.cs)), anonymous: no record gives zeros and all `pending`; a stored record is served as it is, whatever the delay.
- It returns `milesSailed` (nm), the five counts, `since` and `sources`; **no computed-at time**. It reads only the stored record.
- The query string is never read. Rate limit: the shared limiter, policy `public-stats`, the same site setting as the public passages. `Cache-Control: public, max-age=3600` on success only (the Static Web Apps config has the same rule before its `/api/*` no-store).
- **Consequence:** a change to the zones, hold-back or delay empties the public passages at once and never changes the stats; a change to `Since` shows at the next step 3. After the deploy that introduced `stored-legs-2`, the stored record keeps the old figure and source until the next stats run.
- `Nasha:Stats:Since` is the start of "lifetime"; UTC only, validated at startup ([reference](../guides/settings-reference.md#nasha-stats-since)).
- Rule for future detectors (decision #89): any count that includes a stay in progress must cut at the last point outside the current stay, not at now minus the delay.
- Run by hand: `NashaApp tracking stats [--vessel nasha] [--apply] --env local|prod`.

## 8. Who sees what

| Data | Anonymous | Guest | Lookout | Crew | Editor | Owner | Route or setting | Role check in code |
|---|---|---|---|---|---|---|---|---|
| Current position | no | no | exact | exact | exact | exact | `GET /api/tracking/latest` (the simulated vessel needs Editor) | `TrackingApi.GetLatestAsync` (`TrackingApi.cs:57`, `:63`), `RoleGuard.RequireLocationAccess` (`RoleGuard.cs:37`) |
| Past passages | yes (delayed, trimmed) | yes | yes | yes | yes | yes | `GET /api/public/passages` | none: anonymous by design; reads only the stored record |
| Stays | never | never | exact | exact | exact | exact | in `GET /api/tracking/segments` only | `SegmentsApi.GetSegmentsAsync` (`SegmentsApi.cs:57`, `:63`) |
| Segments and Leg lines | no | no | exact | exact | exact | exact | `GET /api/tracking/segments` | same; SWA route `/api/tracking/segments` allows `crew`, `lookout`, `editor`, `owner` |
| Raw GPS fixes | no | no | no | no | no | no | no route returns them; the CLI reads them for Navin with his sign-in | `ProductionGuard` on `NashaApp` (prod: `--env prod`, owner sign-in, confirmation) |
| Lifetime stats | yes | yes | yes | yes | yes | yes | `GET /api/stats/lifetime` | none: anonymous by design |
| Privacy zones | no | no | no | no | no | read and write | settings `Nasha:Public:PrivacyZones` (`/api/settings*`) | settings API read and edit roles (Owner), checked on every call; the page route `/admin*` is Owner |
| The tracking and public settings | no | no | no | no | no | read and write | the settings catalog rows of [section 9](#9-settings) | same (Editor sees only the rows whose read role allows it; these are Owner only) |
| Hide or show one passage (S5) | no | no | no | no | no | yes | `PUT /api/tracking/passages/{segmentId}/visibility`; SWA route `/api/tracking/passages/*` allows `owner` | `PassageVisibilityApi.CheckAccess` first, before a body is read, on both hosts (`NashaFn` test: `ProcessHostFacts`) |
| Which Legs the Owner hid (`publicVisible`) | no | no | no | no | no | yes | on the Leg in `GET /api/tracking/segments` | `SegmentsApi` sends it to the Owner only |
| Process positions button, last run (decision #96) | no | no | no | no | no | yes | `POST /api/tracking/process`, `GET /api/tracking/process/last` | `ProcessApi.CheckAccess` (`ProcessApi.cs:72`) first, before a body is read; SWA route `/api/tracking/process*` allows `owner` |

- **Exact** means the true position, **including inside a privacy zone**: zones apply to the public only (S6).
- A Lookout sees exact positions and nothing else of the logbook (A8). Editor and Owner include Crew and Lookout (`RoleRules.Satisfies`).
- The crew cards on Where we are are fetched after sign-in and never built into a page; the roles list for showing them is `LOCATION_ROLES` in `Webs/NashaSite/src/lib/site-tabs.ts`. Hiding is cosmetic; the API checks on every call (A5).
- `GET /api/tracking/latest` has no Static Web Apps role rule of its own (it falls under the `/api/*` no-store rule); the server check is the control.
- A person on the CLI is not a role: `NashaApp` on production needs `--env prod`, Navin's own Azure sign-in and a confirmation.

## 9. Settings

Defaults, ranges and units are in the [settings reference](../guides/settings-reference.md); this table says what each does and where it is read.
The label is the text the settings page shows.

| Setting key | Label on the page | What it does | Step | Read in code |
|---|---|---|---|---|
| [`Nasha:Tracking:Segments:MaxPlausibleSpeedKn`](../guides/settings-reference.md#nasha-tracking-segments-maxplausiblespeedkn) | Speed gate | The cleaner's speed gate ([5.2](#52-cleaning-positionlogcleaner)) | 1, 2, API | `PositionLogCleaner` via `SegmentOptions` |
| [`Nasha:Tracking:Segments:GapHours`](../guides/settings-reference.md#nasha-tracking-segments-gaphours) | Gap between GPS fixes | What a gap is ([5.3](#53-the-splitter-legstaysplitter)); a gap never ends a segment. | 1, 2 | `LegStaySplitter`, `PositionLogCleaner` |
| [`Nasha:Tracking:Segments:MovingSpeedKn`](../guides/settings-reference.md#nasha-tracking-segments-movingspeedkn) | Moving speed | Underway versus stopped | 1 | `LegStaySplitter.LabelMotion` |
| [`Nasha:Tracking:Segments:MovingMinutes`](../guides/settings-reference.md#nasha-tracking-segments-movingminutes) | Time to change state | Hysteresis | 1 | `LegStaySplitter.LabelMotion` |
| [`Nasha:Tracking:Segments:StayMinMinutes`](../guides/settings-reference.md#nasha-tracking-segments-stayminminutes) | Shortest stay | The least a stop must last to be a candidate | 1 | `LegStaySplitter.MarkStays` |
| [`Nasha:Tracking:Segments:StayDiameterM`](../guides/settings-reference.md#nasha-tracking-segments-staydiameterm) | Stay diameter | Largest distance between any two GPS fixes of a candidate | 1 | `LegStaySplitter.FitsDiameter` |
| [`Nasha:Tracking:Segments:MinLegGpsFixes`](../guides/settings-reference.md#nasha-tracking-segments-minleggpsfixes) | Fewest GPS fixes in a leg | Shorter Legs are dropped | 1 | `LegStaySplitter.SplitRun` |
| [`Nasha:Tracking:Segments:ApiRangeDays`](../guides/settings-reference.md#nasha-tracking-segments-apirangedays) | Segments shown by default | Default range of the segments API | API | `SegmentsApi.ParseQuery` |
| [`Nasha:Tracking:Segments:ApiMaxRangeDays`](../guides/settings-reference.md#nasha-tracking-segments-apimaxrangedays) | Widest segments range | Widest range one request may ask for | API | `SegmentsApi.ParseQuery` |
| [`Nasha:Tracking:Segments:ApiMaxSegments`](../guides/settings-reference.md#nasha-tracking-segments-apimaxsegments) | Most segments in one answer | More than this is refused | API | `SegmentsApi.GetSegmentsAsync` |
| [`Nasha:Tracking:Process:DelayMinutes`](../guides/settings-reference.md#nasha-tracking-process-delayminutes) | Wait after new positions | The queue message's visibility delay (and of a message put back) | run | `ProcessRequests`, `ProcessRequestHandler` |
| [`Nasha:Tracking:Process:RunLeaseMinutes`](../guides/settings-reference.md#nasha-tracking-process-runleaseminutes) | How long a run may hold the lock | The lease before another run may take over | run | `ProcessRunner.AcquireAsync` |
| [`Nasha:Tracking:Process:RunBudgetSeconds`](../guides/settings-reference.md#nasha-tracking-process-runbudgetseconds) | Time one run may use | The time budget between and inside steps | run | `ProcessRunner.RunStepsAsync` |
| [`Nasha:Public:DelayMinutes`](../guides/settings-reference.md#nasha-public-delayminutes) | Public delay after departure | Rule 6 of [6.2](#62-the-rules-in-the-order-the-builder-applies-them); the stamp. **0 switches the public privacy rules off** ([6.8](#68-the-rules-off-mode-delay-0)); saving 0 asks for a confirmation and the page shows a notice while it is 0. The page has a slider and an hh:mm field. | 2, 3, API | `PublicPassagesProcessor`, `DelayCtl.tsx` |
| [`Nasha:Public:HoldBackNm`](../guides/settings-reference.md#nasha-public-holdbacknm) | Keep clear of the boat's current position | Rule 7; not an anti-inference control (a Leg's end time and a cruising speed already bound where the boat can be); it stops a hop that ends where the boat is now | 2 | `PublicPassagesBuilder.NearAny` |
| [`Nasha:Public:PrivacyZones`](../guides/settings-reference.md#nasha-public-privacyzones) | Privacy zones | The circles trimmed out ([6.3](#63-zone-trimming-zonetrimmer)); an apply refuses with none | 2 | `PublicTrackingOptions.ZoneAreas`, `ZoneTrimmer` |
| [`Nasha:Stats:Since`](../guides/settings-reference.md#nasha-stats-since) | Count lifetime stats from | Start of "lifetime"; also the public builder's earliest GPS fix | 2, 3 | `LifetimeStatsOptions` |
| [`Nasha:Site:PublicRateLimitPerMinute`](../guides/settings-reference.md#nasha-site-publicratelimitperminute) | Rate limit on public pages | Per-address limit of the two anonymous endpoints (and other public routes) | API | `PublicPassagesApi`, `StatsApi` |
| [`Nasha:Logbook:BoatTimeZone`](../guides/settings-reference.md#nasha-logbook-boattimezone) | Boat time zone | The zone the site shows times in, and the zone whose midnight makes a night. The one zone setting; the splitter reads it through `SplitRulesSource`. | 1, display | `LogbookOptions`, `LegStaySplitter.Split` |

**In the catalog but not used by GPS fix processing today:** `Nasha:Tracking:Simplification`, `Nasha:Tracking:PollMinutes`, `Nasha:Tracking:FastStoreDays`, `Nasha:Public:OverrideEnabled`, `OverrideText`, `RegionSize`, `PassageVisibility`, `AisReminder`. See each entry's wired state in the reference.
The basemap settings (`Nasha:Basemap:*`) affect how the map loads, not how GPS fixes are processed.
A stored value replaces the appsettings one; `tracking public` and `tracking stats` reload settings at the start of every run ([settings guide](../guides/admin-settings.md)).

## 10. Constants in code

These are **not** catalog settings; their values live here and nowhere else.
Changing one needs a code change (and for a public rule, a new `RuleVersion`).

| Constant | Value | Where | Why |
|---|---|---|---|
| `PublicPassagesBuilder.ZoneSegmentMarginNm` | 0.2 nm | `PublicPassagesBuilder.cs` | The zone's only extra safety margin; covers rounding and map-line straightness |
| `PublicPassagesBuilder.MaxPlausibleSpeedKnots` | 40 kn | same | Jump cut: no line through a glitch (geometry only) |
| `PublicPassagesBuilder.MinStepMetres` (private) | 25 m | same | GPS fixes this close at the same time are not an impossible speed |
| `PublicPassagesBuilder.MaxPointsPerPassage` | 100 | same | Size of a published piece |
| `PublicPassagesBuilder.MaxPassages` | 100 | same | Keeps the stored record well under 1 MB |
| `PublicPassagesBuilder.StartToleranceM` | 20 m (doubled until it fits; stops past 1,000,000 m) | same | Simplification start |
| `PublicPassagesBuilder.FutureTolerance` | 15 minutes | same | A GPS fix dated further ahead has no trusted time |
| `PublicPassagesBuilder.OutputDecimals` (private) | 4 decimals (about 11 m) | same | Rounding of published positions |
| `PublicPassagesBuilder.RuleVersion` | `public-rules-5` | same | Part of the stamp (5: the Owner's flag) |
| `LegStaySplitter.RulesVersion` | `2` | `LegStaySplitter.cs` | Part of the splitter version |
| Earth radius | 6,371,008.8 m | `TrackSimplifier`, `ArcDistance` | One constant for every distance (haversine) |
| `PositionLogCleaner.MetresPerSecondPerKnot` | 1852/3600 | `PositionLogCleaner.cs` | Unit |
| `LifetimeStatsCalculator.MetresPerNauticalMile` | 1852 | `LifetimeStatsCalculator.cs` | Unit |
| `PublicPassagesApi.CacheLifetime` | 60 s | `PublicPassagesApi.cs` | One Cosmos read a minute per host instance |
| `PublicPassagesApi.FailureCacheLifetime` | 5 s | same | A failing store is not read per request |
| `PublicPassagesApi.CacheControl` | `public, max-age=300` | same and `staticwebapp.config.json` | Browser and shared cache window |
| `PublicPassagesApi.CoordinateDecimals` | 4 | same | Served rounding |
| `StatsApi.CacheControl` | `public, max-age=3600` | `StatsApi.cs` and `staticwebapp.config.json` | The figures change only when step 3 runs |
| `SettingsReader.CacheLifetime` | 30 s | `SettingsReader.cs` | First of the three windows |
| `TrackingApi.MaxGpsFixes` | 100,000 | `TrackingApi.cs` | GPS fixes in one segments answer |
| `TrackingApi.MaxPoints` | 5,000 | same | Points across all Legs in one segments answer |
| `TrackingApi.StartToleranceM` | 20 m (doubled until it fits) | same | Segments-API simplification start |
| `TrackingApi.LatestDaysToTry` | 7 | same | Days tried when the newest hold only invalid GPS fixes |
| `GpsFix.MaxFutureSkew` | 1 day | `GpsFix.cs` | Ingest leaves out a GPS fix this far ahead |
| `GpsFixIngest.ChunkSize` | 2,000 | `GpsFixIngest.cs` | GPS fixes per store call |
| `GpsFixIngest.MaxRawPayloadBytes` | 64 MiB | same | Largest raw payload |
| Cosmos GPS fix store limits (batch operations 100, 1.5 MB, 6 throttle retries, 8 partitions) | see [position data §6](position-data.md#6-the-stores) | `CosmosGpsFixStore` | Throughput |
| `PassageLogProcessor.ReadWindow`, `GpsFixReads.Window` | 31 days | `PassageLogProcessor.cs`, `GpsFixReads.cs` | One query never holds years of GPS fixes; no effect on results |
| `ProcessRunner.LockAttempts`, `Cosmos*Store.MaxWriteAttempts` | 3 | `ProcessRunner.cs`, the Cosmos stores | ETag retry counts |
| `ProcessRequestHandler.MaxAttempts` and `maxDequeueCount` | 3 | `ProcessRequestHandler.cs`, `Webs/NashaFn/host.json` | Must match |
| Functions timeout | 60 s | `Webs/NashaFn/host.json` (`functionTimeout`) | The budget setting's range stays under it |
| Course guard | 1e-6 m | `LegStaySplitter.Measure` | A course is not reported below it |
| Delay slider step on the settings page | 5 minutes (`DELAY_STEP_MINUTES` in `delay-clock.ts`; any whole minute is valid in the field and the API) | `Webs/NashaSite/src/components/admin/settings/delay-clock.ts` | Convenience only; not a rule |
| Process queue names | `process-requests`, `process-requests-poison` | `AzureProcessQueue` | Infrastructure names |

## 11. Known limits and what this protects

**The standard is best effort** (decision #94, which supersedes the zone-cut wording of #93).
The boat's AIS transmits her position publicly all the time, so this pipeline does not try to stop a determined person who watches AIS or who combines responses over time.
What it does: the public sees only past passages, at least the delay old, never the newest Leg, never the places inside a privacy zone, and never a position that is not a real recorded GPS fix.
The rules stay simple so they are easy to read, test and keep correct.

Limits, in plain words (L1 to L7 are named so other docs can point at them; they are not the labels of any earlier review):

- **L1, the boat's clock (no received-at stamp):** GPS fixes carry the boat's own clock, so a boat with a wrong clock can bypass the delay. A server received-at stamp on each GPS fix, and a delay measured from it, is not built.
- **L2, no real privacy zones yet (the home berth and other places):** **no real privacy zones are configured yet.** The mechanism is built and tested, and an apply is refused until a zone is set (or `--allow-no-zones` is given). S4 places are not hidden until a zone is set.
- **L3, a published Leg can vanish when the boat comes back near it.** The hold-back is re-checked on every run, so a Leg that was shown can disappear from the next answer once the boat is within the hold-back distance again. Someone who compares answers over time could learn the boat is back in that area. Accepted: making a published Leg permanent would break the rule that a Leg near the boat is withheld.
- **L4, the hold-back compares points, not straight lines, of the latest Leg.** A Leg whose end is near a long straight run of the latest Leg (a silent gap) is not held back unless a point of the latest Leg is also near. (The reverse is covered: a Leg's own runs are tested against every reference point.)
- **L5, map lines are straight in the map's projection** (Mercator), not great-circle arcs. Over a very long straight run (hundreds of miles with no GPS fix) the drawn line can pass inside a zone's radius even though the great-circle test passed. No position inside the zone is published, but the line is drawn across it.
- **L6, cache and stamp windows.** The stamp does not hold the stats start date or the newest GPS fixes, so returning near a published Leg is not retracted until step 2 runs again. After a change the old answer can still be served for up to the three windows ([6.6](#66-the-anonymous-endpoint)). A new closed Leg empties the answer from the moment step 1 writes it until step 2 has run; if step 2 fails the page stays empty.
- **L7, the glitch backstop is only as fresh as the segments.** A glitch with a plausible time can still be the raw newest GPS fix. The end of the newest stored segment covers it only while the segments reach the boat's real place; if the boat has moved since step 1 last ran (or the tracker is off after a short last hop that made no segment), the real newest GPS fix may be missing from the references. Best effort ([decision #94](../decisions/README.md)); the raw read is not cleaned and no threshold was added.
- **An end shows the anchorage.** Consecutive passages show where the boat stopped (the end of one) and for how long (the gap to the next start). Inherent in publishing passages with times; the Stays themselves are never published.
- A Leg is public up to its true start and end, so its start can be a place the boat left days ago and has not returned to. The hold-back protects only against the boat's present place.
- The hold-back does not stop inference from timing and speed; the delay does.
- A Leg with a long pause or a silent gap is one passage with its straight line across the gap; the hold-back and the zones apply to that line like any other.
- **S5:** the hide half is built ([6.9](#69-hiding-a-passage-s5)); the **override text** ("Somewhere in the Gulf Islands", `Nasha:Public:OverrideEnabled` and `OverrideText`) is **not built**. A passage hidden a moment ago can stay visible for a few minutes to a visitor whose cache holds the older answer; the whole public list is empty from the toggle until the next run ([open item #48](../plan/open-items.md)).
- **The lifetime stats record has no stamp** ([7.3](#73-the-record-and-the-endpoint)): a change to the delay, zones or hold-back never changes the miles.
- **The caller address rule is unverified live.** The rate limiter takes the last `X-Forwarded-For` entry; if the platform adds its own address there, every visitor shares one limit. It is not a privacy control ([rate limiting](rate-limiting.md)).
- Whether Static Web Apps compresses `/api` answers, and whether it caches an error on the public route, is unverified.
- The live Cosmos containers were not exercised by the tests (fakes and Sqlite); nothing here has been proven against production data.
- A hand run has no time budget: a step that outlives the lease (`RunLeaseMinutes`) lets a queued run take over the lock, and the hand run's release then leaves the record alone.
- The splitter's boat time zone is one zone for the whole log: a crossing into another zone is not followed.

- **With the rules off nothing is held back** (the newest and the open Leg and every zone are public); a short delay above 0 publishes a passage soon after it ends, while the newest Leg, the open one and the hold-back still apply.
- **Stats versus published** (best effort, decision #94): the lifetime miles are the true live miles of the stored Legs (decision #98), so they include distance inside a zone and on Legs the public page holds back. They show the total, never where.

**Reviewer checklist for leaks.**
1. `PublicPassagesApi` and `PublicPassage`/`PublicPoint`: no field other than time and position per point and the length; no `IGpsFixStore` in the public path.
2. `PublicPassagesBuilder.Build`: the latest, open and newer-than-cutoff Legs never reach the output; the hold-back uses the newest GPS fix read apart; `ZoneTrimmer` runs before and after simplification and every published point is a real GPS fix.
3. The processor reads only Leg segments and its audit entry and command output carry counts and field names only.
4. The anonymous route is the only public one; its cache rule is success only; the page calls no tracking, latest or logbook route when signed out (`e2e/where-we-are.spec.ts`).
5. Rounding: 4 decimals, whole seconds, 0.1 nm.
6. Hidden passages: the public answer, its logs and the stats carry no flag, count, id or time of a hidden passage; the stamp holds only a hash; `PublicLeg.PublicVisible` has no default, so a caller cannot forget it; the flag in the segments answer goes to the Owner only; a flag that cannot be read as a boolean fails the read (never reads as visible).

## 12. Operations

| I want to | Run | Notes |
|---|---|---|
| Check the Legs and Stays | `NashaApp tracking process --env local` | Dry run; prints counts. Compare with what you remember. |
| Store them | `NashaApp tracking process --apply [--env prod]` | `--rebuild` removes segments of another splitter version (keeps hidden Legs hidden by id; with hidden Legs that no longer match it needs `--confirm`, [6.9](#69-hiding-a-passage-s5)) (needed after a threshold or time zone change). Prod: `--env prod`, owner sign-in, typed `prod`. |
| Preview what the public sees | `NashaApp tracking public [--env prod]` | Check the counts, then `--apply` after a zone is set. |
| Refresh the public passages | `NashaApp tracking public --apply --env prod` | Needed after every change to the delay, hold-back or a zone, and after the first deploy of a changed rule; until then the public page shows "No public passages yet." (the safe state). |
| Refresh the lifetime miles | `NashaApp tracking stats --apply --env prod` | After step 2. |
| Do all three in order, with the lock | the **Process positions** button on the settings page (Owner) | `Rebuild` asks first, and asks a second time with the count when it would make hidden passages visible again ([6.9](#69-hiding-a-passage-s5)). The same service as the queue. |
| Wait for it | nothing | New positions queue one run after the process delay. |

- Order when running by hand: step 1, step 2, step 3. A run that stops ("Stopped after step N") is finished by hand.
- After a deploy that changes a rule: the public page is empty and the miles are stale until the processing run (or steps 2 and 3 by hand) runs.
- Stuck, poisoned or a lost flag: [processing stuck](../runbooks/processing-stuck.md).
- Where each command runs and how the queue differs locally: [section 3.3](#33-where-each-part-runs).
- Using the commands in detail (flags, output): the CLI help of each verb and [passage log](../guides/passage-log.md), [public passages](../guides/public-passages.md), [lifetime stats](../guides/lifetime-stats.md).

## 13. Code map

All paths under `Libs/NashaLib/Tracking/` unless noted; tests under `Tests/NashaLib.Tests/Tracking/` unless noted.

| Class | File | Responsibility | Tests |
|---|---|---|---|
| `GpsFixIngest`, `IGpsFixIngest` | `Ingest/GpsFixIngest.cs` | The one ingest door | `GpsFixIngestFacts`, `PushSourceIngestFacts` |
| `GpsFix` | `Domain/GpsFix.cs` | The GPS fix and its checks | `GpsFixFacts` |
| `IGpsFixStore` and its Cosmos, Sqlite, memory stores | `Storage/` | Store and read GPS fixes | `GpsFixStoreContract`, `CosmosGpsFixStoreFacts` |
| `ProcessRequests`, `ProcessRequestHandler` | `Process/` | The flag, the message, the handler | `ProcessRunFacts` |
| `ProcessRunner` | `Process/ProcessRunner.cs` | Lock, lease, budget, audit, the three steps | `ProcessRunFacts`, `Hosts/ProcessHostFacts` |
| `PositionLogCleaner` | `Domain/PositionLogCleaner.cs` | Cleaning and the speed gate | `LegStaySplitterFacts` |
| `LegStaySplitter` | `Domain/LegStaySplitter.cs` | Legs, Stays, metrics | `LegStaySplitterFacts` |
| `PassageLogProcessor` | `Stats/PassageLogProcessor.cs` | Step 1 | `PassageLogProcessorFacts` |
| `ISegmentStore` and stores | `Storage/` | Segment documents, including the public flag (`SetPublicVisibleAsync`, `ListVisibilityAsync`) | `SegmentStoreContract`, `SegmentDocumentFacts` |
| `PassageVisibilityApi` (`Libs/NashaApi/Tracking/`) | `PassageVisibilityApi.cs` | The Owner's toggle | `PassageVisibilityFacts`, `Hosts/ProcessHostFacts` |
| `SegmentsApi` (`Libs/NashaApi/Tracking/`) | `SegmentsApi.cs` | The private segments route | `Hosts/SegmentsApiFacts` |
| `PublicPassagesBuilder` | `Domain/PublicPassagesBuilder.cs` | Every public rule (pure) | `PublicPassagesBuilderFacts`, `PublicPassagesReviewFacts`, `PublicPassagesSegmentFacts` |
| `ZoneTrimmer`, `ArcDistance` | `Domain/` | Zone trimming | `PublicPassagesBuilderFacts` |
| `TrackSimplifier` | `Domain/TrackSimplifier.cs` | Douglas-Peucker with time, distances | `TrackingApiFacts` |
| `GpsFixReads` | `Stats/GpsFixReads.cs` | Window and newest-GPS-fix reads | `GpsFixReadsFacts` |
| `PublicPassagesProcessor` | `Stats/PublicPassagesProcessor.cs` | Step 2 | `PublicPassagesProcessorFacts`, `PublicPassagesSettingsFacts` |
| `PublicPassagesStamp`, `SegmentSetFingerprint` | `PublicPassagesStamp.cs`, `SegmentSetFingerprint.cs` | The stamp | `PublicPassagesProcessorFacts`, `Hosts/PublicPassagesApiFacts` |
| `PublicPassagesApi` (`Libs/NashaApi/Tracking/`) | `PublicPassagesApi.cs` | The anonymous route | `Hosts/PublicPassagesApiFacts` |
| `LifetimeStatsProcessor`, `LifetimeStatsCalculator` | `Stats/`, `Domain/` | Step 3 | `LifetimeStatsProcessorFacts`, `LifetimeStatsCalculatorFacts` |
| `StatsApi` (`Libs/NashaApi/Tracking/`) | `StatsApi.cs` | The anonymous stats route | `Hosts/StatsApiFacts` |
| `ProcessApi` (`Libs/NashaApi/Tracking/`) | `ProcessApi.cs` | The Process button's routes | `Hosts/ProcessHostFacts` |
| `ProcessRequestsFunction` (`Webs/NashaFn/Apis/Queue/`), `LocalProcessWorker` (`Libs/NashaApi/Common/`) | | The queue consumers | `ProcessRunFacts`, `Hosts/ProcessHostFacts` |
| `TrackingCommands`, `ProcessCommand`, `PublicCommand`, `StatsCommand`, `ImportGarminCommand` | `Commands/` | The CLI verbs | `PassageLogProcessorFacts`, `ImportGarminFacts` |
| `RoleGuard` (`Libs/NashaApi/Common/Auth/`) | | Location access | `Hosts/LocationAccessFacts` |

## 14. Changes in flight (not built)

Nothing here is current behaviour.
The delay in minutes with 0 meaning rules off is **built** and described in [6.8](#68-the-rules-off-mode-delay-0), [6.5](#65-the-stamp-and-what-empties-the-record), [7.2](#72-live-no-delay) and [9](#9-settings).

**Built (2026-12-11):** the lifetime stats count the stored Leg segments, the open one included, with no delay at all, and no longer depend on the public record, so they count distance inside a privacy zone and need no stamp of their own ([7](#7-step-3-the-lifetime-stats)). Decision #98 records it.

### Requirements that disagree with the code

Navin decides requirements; this lists where they differ from what is built:

- **S2**: the requirement was updated on 2026-12-11 to match the code (past passages as lines of real GPS fixes after the delay; no regions).
- **S3**: the requirement was updated on 2026-12-11 (a delay in minutes, 0 switches the rules off). The code publishes by Leg age and distance from the boat; with the delay at 0 the newest and the open Leg are public.
- **S4**: the requirement was updated on 2026-12-11 (trimmed at radius plus a margin, not applied at delay 0).
- **S2** also: with the rules off the newest passage, which ends where the boat is, is public.
- **S5** (hide or override at any time): the hide half is built ([6.9](#69-hiding-a-passage-s5)); the override text is not built.
- **S6** (Crew and Lookout see exact, live, inside zones): matches; there is no live feed, only the last known GPS fix.
- **S8**: the requirement was updated on 2026-12-11 to say miles and passages are measured and nights by kind and countries are pending.
- **S11**: nothing in GPS fix processing; the reminder setting is not read here.

## 15. Simplification candidates

**These are observations for Navin to discuss, not decisions.**

| Candidate | Where | Cost today | What would go | What must stay |
|---|---|---|---|---|
| The public builder rebuilds each Leg's line from raw GPS fixes (`ReadLinesAsync`, a second cleaning pass, `Slice`) instead of using a stored line | `PublicPassagesProcessor.ReadLinesAsync`, `PositionLogCleaner` called twice (step 1 and 2) and once more in `SegmentsApi.TracksAsync` | Three places clean and slice the same GPS fixes; any drift between them is a privacy bug | One stored, cleaned line per Leg would be read by step 2 and the segments API | The public record is a security boundary: the anonymous endpoint may read only it. The raw-gps-fix read for the hold-back references is separate and must stay |
| The six-field stamp and the segment-set hash | `PublicPassagesStamp`, `SegmentSetFingerprint`, `PublicPassagesApi.ReadAsync` | Each read lists all segments to hash them; a new closed Leg empties the page until step 2 runs | A single version number written by step 2 and bumped by any input change would do the same job; or step 2 could re-run in the same transaction as step 1 | "Any difference empties the record" as a safe default, and the API comparing against **current** options |
| Three caches in a row | `SettingsReader` (30 s), `PublicPassagesApi` (60 s), HTTP (300 s) | A setting change takes about seven minutes to reach a visitor; hard to reason about | Drop the middle one (the HTTP cache already protects Cosmos) | A cache or limiter that protects the anonymous route and its cost |
| One more special case in the builder: `RulesOff` | `PublicPassagesBuilder.Build`, `PublicPassagesProcessor`, `ProcessRunner` (asks `RulesOff` before skipping step 2 for want of a zone), `PublicPassagesApi` (`privacyRulesOff`) | The mode touches four places | Drop the mode if it is not used | The Owner's one switch and its confirmation, if the mode is kept |
| Many small rules in the builder | `PublicPassagesBuilder.Build` (14 rules, 2 trims, untrusted-time handling) | Each rule is tested but the interactions (future-dated GPS fixes, two trims, caps) are the hardest part to review | Drop untrusted-time handling if the trusted-clock assumption is acceptable; one trim if simplification is done first or never | Delay, latest Leg never, open Leg never, hold-back, zones |
| Steps 2 and 3 are separate steps and records | `LifetimeStatsProcessor`, `ILifetimeStatsStore`, `StatsApi` | Step 3 reads only the Segments and has no stamp, so it shows a changed delay only when it runs again | Nothing needed now; the two steps no longer depend on each other | Two anonymous endpoints with separate caches are fine |
| Duplicated limits | `TrackingApi.MaxGpsFixes` and `MaxPoints`, `PublicPassagesBuilder.MaxPointsPerPassage` and `StartToleranceM`, two simplification tolerance loops, two rounding places (builder, API), two `ToSeconds` helpers | Same idea, several numbers | One simplification helper and one rounding helper | The numbers themselves |
| `GapHours` in two roles | cleaner (gate not compared across a gap) and splitter (gap speed rule) | One number, two meanings, and the catalog text says a gap "ends a segment" | Fix the label; no code change needed to simplify | The gap handling itself (the tracker is often off) |
| Two time zone settings (merged) | Was `Nasha:Tracking:Segments:BoatTimeZone` plus `Nasha:Logbook:BoatTimeZone`; now only the latter, read by the splitter through `SplitRulesSource` | Easy to set one and forget the other | Done: one zone setting | The splitter needing a zone |
| Unused or placeholder settings | the catalog rows listed in [section 9](#9-settings) | A setting that changes nothing looks live | Mark them "Coming soon" or remove them | n/a |

Things that must stay whatever is simplified:
- the stored public record as the only thing the anonymous endpoint reads;
- the hold-back and the latest and open Leg exclusions, the delay, and zone trimming with real GPS fixes;
- audit first and fail loudly on every step;
- the splitter's rule that a Stay needs a midnight (Navin's rule, 2026-12-10).
