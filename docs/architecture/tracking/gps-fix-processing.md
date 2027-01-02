# GPS fix processing: how GPS fixes become Segments and counters

> Feature: [Passage log](../../features.md#passage-log), [Stats page](../../features.md#stats-page).
> Last updated: 2027-01-01 (the end-of-Leg mark and the Stay kind queue their run with `RequestPressAsync`, its own message that runs at once even when a delayed message is waiting; `RequestAsync` lost `immediate`). Earlier: 2027-01-01 (the end-of-Leg mark and the Stay kind write their audit entry after the store accepts the change, so a refused call leaves none). Earlier: 2026-12-31 (a queued run always does both steps; one `Owed` flag and one `RequestAsync` replace `PositionsPending`, `StatsPending` and the two `Request...NowAsync` calls). Earlier: 2026-12-31 (ingest leaves out a GPS fix more than 15 minutes ahead). Earlier: 2026-12-31 (the Owner may end the newest Leg by hand: the end-of-Leg mark; earlier: a Stay's kind is guessed from its place: Marina or Anchor; earlier: the CLI prints the pinned end; the cost of the late count written down; earlier: 2026-12-30 (docs review: the site's address `www.svnasha.com`, closed item numbers removed, links and statuses corrected). Earlier: 2026-12-25 (the settings import verb is `NashaApp import settings`; earlier: 2026-12-21 (the float plan overdue alarm is dropped; earlier: 2026-12-20 (a run-read setting is refused when the service has no run lock; the architecture test lists keys exactly and finds routes in every folder; the site shows the server's Busy words on a 409; a Reprocess deletes a stored document with no readable start and end, and judges one with a single readable time by that time; the run lock is a 60 second lease renewed after every successful operation, with no timer and no lease setting; the hide, Stay-kind and run-read setting saves take the same lock; a lost lease stops the run; renewal telemetry; a Reprocess deletes nothing outside the range it covered, with that one exception; a Reprocess is the ordinary chunked Process started at the oldest GPS fix, refreshing what a run derives and never overwriting what the Owner set; the authoritative upsert, the memory snapshot of the Owner's choices and the separate Reprocess write path are removed; a failed late count no longer fails a complete Reprocess; earlier: a run goes to the end: the time budget, the stop margin and the Stopped paths are removed; the end of a run is pinned to the newest GPS fix time; data changes refused while a run holds the lock; a Reprocess writes first and removes the stale segments after; earlier: the run record explained in section 3.2; earlier: the processing-stuck runbook folded into section 12; reorganised: the privacy rules moved to [GPS fix privacy](gps-fix-privacy.md) and the serving of the answers to [GPS fix serving](gps-fix-serving.md), and the passage log, public passages and lifetime stats guides were folded into the three; before that restart at the newest segment, no restart margin, version guard or lease heartbeat; two ways to run, derived "unprocessed", chunks and the queue budget, the late GPS fix signal, zones from the position).
> The reference for how GPS fixes arrive, are cleaned and split into Legs and Stays, and become the lifetime counters: the sources, the run service and its queue, the stored records, and every rule and constant on that path.
> Siblings: [GPS fix privacy](gps-fix-privacy.md) (what may leave) and [GPS fix serving](gps-fix-serving.md) (how the answers are served). Other documents link to the right one of the three instead of restating a rule or a value.
> Built from the code on `main` (the code is the truth); what is only proposed is in [section 14](#14-changes-in-flight-not-built).

**Where the numbers live.**
Every tunable setting (a key in the settings catalog) has its default, range and unit in the generated [settings reference](../../guides/settings-reference.md), and only there.
This page says what each setting does and which step reads it, and links to its entry.
Constants that are in code and are **not** catalog settings are listed with their values in [section 10](#10-constants-in-code) (processing), [GPS fix privacy §15](gps-fix-privacy.md#15-constants-of-privacy) and [GPS fix serving §11](gps-fix-serving.md#11-constants-of-serving).

**Where the moved sections went.**
Sections 5.5, 5.6, 6 (6.1 to 6.10) and 8 are now headings that say where they moved, so old links still land; section 7.3 keeps the record and moved the endpoint; sections 9 to 11 and 13 to 15 keep only the processing side and point to the other two documents for the rest.

## 1. Purpose and glossary

| Term | Meaning |
|---|---|
| Position log | A vessel's stored GPS fixes, in time order, from every source. |
| GPS fix | One position from one source: time, latitude, longitude, optional speed over ground (SOG), course, and a `Valid` flag ([position data §1](position-data.md#1-the-gps-fix)). Stored in the Cosmos `telemetry` container (Sqlite locally). |
| Cleaned line | The GPS fixes left after the cleaner has dropped invalid, repeated and impossible ones ([section 5.2](#52-cleaning-positionlogcleaner)). |
| Segment | A stored piece of the log: a **Leg** or a **Stay**. |
| Leg | The boat underway. A stop that spans no local midnight is a pause **inside** a Leg. |
| Stay | A stop that lasts long enough, stays within a diameter and spans a local midnight in the zone where it is. |
| Stay kind | What kind of place a Stay is: Anchor, Mooring, Marina or LaidUp (`Segment.StayKind`). Marina until the Owner or the detector says otherwise; LaidUp is a long stay. It is public (a Laid up Stay is hidden until the Owner shows it), and the night counters count by it (a Laid up Stay counts in none) ([section 5.3](#53-the-splitter-legstaysplitter), [section 7.1](#71-what-is-counted)). |
| Kind source | Where a Stay's kind came from (`Segment.StayKindSource`, the shared enum `ValueSource`: `Default`, `Detected`, `Owner`): `Default` is the detector's fallback (Marina, when nothing better is known), `Detected` is a guess from the nights (LaidUp when they reach `LaidUpNights`) or from the place (Marina for a marina or harbour, Anchor for an anchorage; `StayKindDetector.Guess`, `WithPlace`), `Owner` is set with the kind route. An Owner's kind is never replaced by a later run or a reprocess. |
| Stay place | The GeoNames place name at a Stay's centre (`Segment.Place`) with its source (`Segment.PlaceSource`, the same `ValueSource`: `Detected` from the lookup, `Owner` for a name set by hand later). Stays only; public exactly when the Stay is; never on a Leg ([5.3 item 6](#53-the-splitter-legstaysplitter)). |
| Night | A local midnight in a Stay's own zone (stored on it) inside its closed span; the unit of the three night counters ([section 7.1](#71-what-is-counted)). |
| Open segment | The newest segment, whose end moves as GPS fixes arrive (`Segment.Open`). |
| Gap | Silence between two consecutive GPS fixes longer than the gap setting. A gap never ends a segment. |
| Pause | A stop inside a Leg that is not a Stay. |
| Reprocess | The Process run started at the oldest GPS fix: it reads every GPS fix again, refreshes what a run derives and keeps what the Owner set ([section 5.4](#54-running-it-and-the-segment-store)). It was called Rebuild until 2026-12-19; it no longer purges or rebuilds from nothing. |
| Public flag | `Segment.PublicVisible` on a Leg or a Stay, default true: the Owner's choice to hide that one passage or Stay from the public. Stored here, applied by the privacy rules ([GPS fix privacy §9](gps-fix-privacy.md#9-hiding-a-passage)). |
| Privacy terms | Public delay, hold-back, privacy zone, public Stay, live source, private side and public side: [GPS fix privacy §2](gps-fix-privacy.md#2-terms). |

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
        toggle["Eye and kind APIs: Owner only"]
        crew["Crew, Lookout, Editor, Owner"]
    end
    subgraph PUB["Public side: only what the builder lets out"]
        src["PublicPassageSource: the rules at request time"]
        s3["Step 2: LifetimeStatsProcessor"]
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
    run -. "runs" .-> s3
    store --> s1
    s1 --> seg
    seg --> src
    store --> src
    seg --> s3
    s3 --> stats
    seg --> segapi
    toggle -->|"sets a Leg's or a Stay's public flag, or a Stay's kind"| seg
    toggle -. "clears the cached answer" .-> pubapi
    toggle -. "kind change: requests a run at once" .-> run
    store --> segapi
    segapi --> crew
    crew -. "Owner clicks the eye or picks a kind" .-> toggle
    src --> pubapi
    stats --> pubapi
    pubapi --> pub
    classDef notbuilt stroke-dasharray: 5 5
```

In words:

- **Key.** Solid arrows carry data: a part reads or writes a stored record. Dotted arrows are control: one part starts, calls or asks another to run. A dashed box is not built.
- Only `NashaApp tracking import-garmin` is built as a source. The live poller, Signal K and GPX doors are planned (dashed in the diagram).
- Every source hands its GPS fixes to `GpsFixIngest`, which validates, removes duplicates, writes them to the GPS fix store (the position log), keeps the raw payload and audits ([section 3.1](#31-how-gps-fixes-arrive)).
- When new GPS fixes were written, the ingest sets a `requested` flag and queues one delayed message for the run service, `ProcessRunner` ([section 3.2](#32-the-run-service)).
- The run service runs two steps in order. Step 1 is `PassageLogProcessor` and step 2 is `LifetimeStatsProcessor`. There is no step for the public passages: they are computed when asked ([GPS fix privacy §4](gps-fix-privacy.md#4-the-public-source-one-door-and-its-inputs)).
- **Private side.** Step 1 reads the position log and writes the Segment documents (Legs and Stays; a Stay carries its kind and the Owner's choices are never overwritten by a run or a reprocess, [section 5.4](#54-running-it-and-the-segment-store)). The segments and latest APIs that read them, and who may call them, are in [GPS fix serving](gps-fix-serving.md#3-the-crew-segments-api).
- **Public side.** `PublicPassageSource` reads the Segments, each Leg's cleaned line, the newest GPS fixes and the settings on every uncached request, and hands the pure builder's output to the anonymous endpoint: the rules are in [GPS fix privacy](gps-fix-privacy.md), the endpoint in [GPS fix serving §5](gps-fix-serving.md#5-the-anonymous-passages-endpoint).
  - Step 2 reads only the stored Segments (Legs for the miles and passages, Stays by kind for the nights) and writes the one `lifetime-stats:<vessel>` record, served by [GPS fix serving §6](gps-fix-serving.md#6-the-lifetime-stats-endpoint).
- **A kind change** (Owner only) writes the kind on the stored Stay, clears the public answer on that host and asks for a run at once; step 2 then recounts the nights ([section 3.2](#32-the-run-service)).

## 3. The pipeline end to end

### 3.1 How GPS fixes arrive

1. Every source builds `GpsFix` records and calls `IGpsFixIngest.IngestAsync` ([`GpsFixIngest`](../../../Libs/NashaLib/Tracking/Ingest/GpsFixIngest.cs)); doors never touch the store or the audit log for GPS fixes.
   Only `NashaApp tracking import-garmin` is built; the check-in endpoint, the inReach poller and the simulator are planned ([position data §9](position-data.md#9-the-ingest-core)).
2. The core validates (one bad GPS fix refuses the whole request), leaves out GPS fixes before the cutoff, more than `GpsFix.MaxFutureSkew` ahead of the clock or repeated in the request (counted, not errors), reads what is already stored for the span, writes only new GPS fixes in chunks of `GpsFixIngest.ChunkSize`, keeps the raw payload first, and writes one audit entry with counts only.
3. Ids are deterministic (`{source}:{sourceGpsFixId}`), the time is the GPS fix's own, so late, out-of-order and repeated delivery is harmless.
   Storage detail (partition `/vesselId` + `/day`, index, batching, raw payloads): [position data](position-data.md).
4. **Requesting a run.** When at least one new GPS fix was written (never for duplicates, never for a dry run), `GpsFixIngest` calls `IProcessRequests.RequestAsync(vessel)` ([`ProcessRequests`](../../../Libs/NashaLib/Tracking/Process/ProcessRequests.cs)):
   1. Read the run record `tracking-run:<vessel>`; if `Requested` is already true, do nothing.
   2. Otherwise set `Requested` with an ETag-checked write, then send ONE queue message `{ "vessel": "nasha" }` with the process delay setting as its visibility delay ([`Nasha:Tracking:Process:DelayMinutes`](../../guides/settings-reference.md#nasha-tracking-process-delayminutes)).
      A write that lost the race does nothing (the winner sends the message).
   3. If the send fails: the flag is un-set, `tracking.process.request.failed` is audited, an error is logged and the exception goes back to the writer. Nothing is swallowed.
   4. In `NashaApp` nothing is requested (`ManualProcessRequests`): the importer tells the person to run the steps.

### 3.2 The run service

[`ProcessRunner`](../../../Libs/NashaLib/Tracking/Process/ProcessRunner.cs) is one plain service. **The queue handler is its only caller**, apart from the command line, which runs its own steps in process through `RunHandStepAsync`: the Process and Reprocess buttons never call it, they queue a request.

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
    participant A as ProcessApi
    Door->>Ing: new GPS fixes
    Ing->>Ing: validate, dedupe, write, audit
    Ing->>Req: RequestAsync (new GPS fixes were written, earliest time)
    Req->>Req: mark positions pending and add the late count to the run record
    alt Requested flag already set
        Req-->>Ing: no new message
    else flag not set
        Req->>Req: set the Requested flag (ETag write)
        Req->>Q: ONE message, visible after the process delay
    end
    Q->>Fn: message arrives after the delay
    Fn->>H: HandleAsync
    Owner->>A: Process or Reprocess button (Owner only)
    A->>A: checks: role, confirm, hidden-loss warning
    A->>Req: RequestPressAsync (flags on the run record)
    Req->>Q: the press's OWN message, visible at once (one per waiting press, even if the delayed one waits)
    A-->>Owner: 202 queued, nothing has run
    Owner->>A: GET last, about every 5 s, until finished
    H->>R: RunAsync (source Queue, takes a Reprocess request from the run record)
    alt a live lease holds the lock (a run or an edit)
        R-->>H: Conflict, already running
        H->>Q: put the message back, after the delay
    else lock free or lease expired
        R->>R: take the lock (a queue run clears Requested)
        R->>R: audit tracking.process.run
        R->>R: steps 1 and 2 in order (2 reads only the Segments), to the end
        R->>R: re-read the run record, write Idle with the summary
        R-->>H: summary (a failed step throws and the queue retries)
    end
```

In words:

- A source door hands new GPS fixes to `GpsFixIngest`, which writes them and then calls `ProcessRequests.RequestAsync`.
- The ingest counts the written GPS fixes that are at or before the end of the newest stored segment (the late ones) and passes the count to `RequestAsync`, which sets `Owed` and adds the count to `LateGpsFixes` on the run record.
  - If the `Requested` flag is already set, no new message is sent. Otherwise the flag is set and ONE message goes on the `process-requests` queue, visible only after the process delay.
- When the message arrives, the queue consumer (`ProcessRequestsFunction` in Azure, `LocalProcessWorker` locally) calls `ProcessRequestHandler`, which calls `ProcessRunner` with source Queue.
- **The Process and Reprocess buttons queue and answer at once**: `POST /api/tracking/process` checks the role, the `confirm` and the hidden-loss warning exactly as before (a refusal queues nothing), then `ProcessRequests.RequestPressAsync` writes the request on the run record with the ETag-checked write and sends **the press's own message, visible at once**, even when the delayed batching message is already waiting.
  - The `PressRequested` flag keeps it to one press message (two presses merge their flags and send one); new GPS fixes still share the one delayed message (`Requested`). It answers 202 `queued`.
  - The press message and the delayed one never do the work twice: the lock and the flags decide, the second run finds nothing owed and runs only the stats recount.
  - A press while a run holds the lock queues anyway; the handler puts the message back (never Busy). The message carries only the vessel.
- **The request rides on the run record**, not the message: `Owed` (a run is owed), `RequestedBy` (the Owner's id), and for a Reprocess `ReprocessRequested` and `ReprocessConfirmHidden` (the Owner's answer to the hidden-passage warning).
  - The lock-taking write of a queue run reads them (`ProcessRunRequest.TakeReprocessFromRecord`): with `ReprocessRequested` it runs a Reprocess as that Owner (audit `tracking.process.reprocess`, `source:queue`), otherwise the incremental run as `system`. A later plain press never clears an earlier Reprocess request.
- **A failed Reprocess is aborted, never retried**. When a queue Reprocess does not finish its passage log step (failed or out of time), the release write clears `ReprocessRequested`, `ReprocessConfirmHidden` and `RequestedBy` and records `ReprocessFailure` on the run record: a short plain message ("The reprocess failed at step 1 (Passage log)." and never a position, a time or a stack trace), who asked and when.
  - The handler logs the `ProcessRequestPoisoned` line at once (the same alert as a poisoned message) and **returns normally, so the message is deleted and the queue never retries it**; a stale request therefore can never reprocess on a later GPS fix.
  - If the runner throws (an audit or record error) it logs the same line, the release has already cleared the request, and the queue's retries run an ordinary incremental run, not a second Reprocess.
  - A Reprocess whose passage log step finished and whose stats step failed is not aborted: the stats are owed and the retry recounts them.
- **The Owner sees the failure once.** `GET /api/tracking/process/last` carries `reprocessFailure` `{message, at}`; its words end "It was not retried.
  - The passages may be incomplete: check them and run Reprocess again." (a failed Reprocess may have written part of the new set, so nothing can be promised about which). GET never writes.
  - The card, after it has rendered the failure, calls `POST /api/tracking/process/failure/acknowledge` `{at}` (Owner only, role first), which clears the failure only if `at` matches the one on the record, so a newer failure is never cleared unseen and a second browser shows nothing after the first has acknowledged.
- If a live lease holds the lock, the runner answers Conflict and the handler puts a fresh message back on the queue after the delay.
- Otherwise the runner takes the lock, audits, runs steps 1 and 2 in order to the end, writes `Idle` with the summary and releases.
- A failed step throws, so the queue retries and then poisons the message ([section 3.3](#33-where-each-part-runs)).

**A Stay kind change** is a second way into the same queue ([`StayKindApi`](../../../Libs/NashaApi/Tracking/StayKindApi.cs)). It uses `IProcessRequests.RequestPressAsync` (a plain press, no Reprocess): the press's own `PressRequested` flag and message, visible at once, and the same handler. It has its own message so a delayed message already waiting for new GPS fixes never holds it back, and a press never swallows a later delayed request; the Owner just made one deliberate change and is waiting for the counters.

```mermaid
sequenceDiagram
    actor Owner as Owner
    participant K as StayKindApi
    participant S as Segment store
    participant A as Audit log
    participant C as Public answer cache
    participant Req as ProcessRequests
    participant Q as process-requests queue
    participant H as ProcessRequestHandler
    participant R as ProcessRunner
    participant ST as lifetime-stats record
    actor V as Visitor
    Owner->>K: PUT /api/tracking/stays/{id}/kind (Owner only, checked first)
    K->>A: tracking.stay.kind (field name only)
    K->>S: set the kind, source Owner (compare with the STORED value)
    alt nothing changed
        K-->>Owner: 200, no run, no cache clear
    else changed
        K->>C: clear (this host)
        K->>Req: RequestPressAsync
        Req->>Q: ONE message, visible at once (nothing if the press flag is already set)
        K-->>Owner: 200
        Q->>H: the consumer polls (Azure: up to about a minute on an idle queue)
        H->>R: RunAsync (source Queue)
        R->>S: step 1 keeps the Owner's kind
        R->>ST: step 2 recounts the nights by kind
    end
    V->>ST: GET /api/stats/lifetime (cached up to one minute)
```

A failed run is not silent: the Process card's last summary says which step failed, the queue retries and then poisons the message, and the poison alert fires ([section 3.3](#33-where-each-part-runs)). A Stay kind change runs both steps; the passage log step finds nothing new and reads no GPS fix ([section 3.5](#35-the-two-ways-to-run-and-the-late-signal)).

Visitor-visible delay after a kind change: the queue's pickup (an idle Azure queue is polled about once a minute), the run (seconds), then the stats cache (`StatsApi.CacheControl`, [GPS fix serving §11](gps-fix-serving.md#11-constants-of-serving)): about two minutes at the worst.

While a run from new GPS fixes is waiting out its process delay the request is merged into the same message (the stats are recounted by that run), so the recount can take as long as that delay.

1. **Lock.** Take the run record with an ETag-checked write: `State = Running`, a new `HolderId`, `HolderKind = Run`, and a lease of 60 seconds (`ProcessOptions.Lease`, a constant, not a setting). The run renews it after every successful operation (below).
   - A live lease makes a second request fail with a Conflict ("already running"); a lapsed one is taken over and audited (`tracking.process.takeover`). A run from the queue clears `Requested` in the same write, so GPS fixes arriving mid-run set it again and queue a new message (a hand run leaves the flag alone).
   - Three attempts at the ETag write (`LockAttempts`), then "busy".
2. **Audit first** (queue runs): `tracking.process.run` (and `tracking.process.reprocess` for a reprocess) with actor, source and field names. If it cannot be written nothing is processed and the lock is released. A hand run writes no entry of the runner's own: the processor's entry carries the person and `source:cli` (see the CLI row of [section 3.3](#33-where-each-part-runs)).
3. **The two steps, in order**, with the passage log working in chunks: each chunk is written before the next starts. Nothing stops a run but the host: there is no time budget, no stop margin and no stop between chunks ([section 3.5](#35-the-two-ways-to-run-and-the-late-signal)).
4. **Release.** Re-read the record (a flag set meanwhile is kept), write `Idle` with the summary. A holder releases only its own lock (the `HolderId` must match); if the lock was taken over meanwhile the record is left alone.
   An exception releases the lock with a failed summary and is rethrown.

| Step | Runs | Skipped or ends when |
|---|---|---|
| 1 Passage log | `PassageLogProcessor` with `Apply`, processing what is unprocessed in chunks; `Reprocess` only from the button or the CLI | A failure stops the chain. Every queued run does it; with nothing newer than the newest segment and no Owner mark it reads no GPS fix ([section 3.5](#35-the-two-ways-to-run-and-the-late-signal)). |
| 2 Lifetime stats | `LifetimeStatsProcessor` with `Apply`; reads only the Segments | A failure ends the run as failed. |

- If there is not one stored GPS fix, the run is `Skipped` ("no stored positions") and step 2 is `NotRun`.
- A failed step 1 stops the chain. Steps already applied stay applied and are reported ("Failed at step N").
- A run is not stopped by a clock: it goes to the end, or fails and the queue retries it ([section 3.5](#35-the-two-ways-to-run-and-the-late-signal)).
- The summary holds counts and plain words only: never a position or a zone name. The one time from the log it holds is the pinned end (`ProcessedUpTo`, the newest GPS fix time the run read up to); the Process routes are Owner only and the answer is no-store.

#### The run record

Everything in this section hangs on one small document per vessel, the **run record** (`tracking-run:<vessel>`, type `tracking-run`, in the `logbook` container; the stored fields are in [section 4](#4-stored-records)). It is the C# record `TrackingRun` ([ProcessRunModels.cs](../../../Libs/NashaLib/Tracking/Process/ProcessRunModels.cs)), read and written through `IProcessRunStore`. **Process and Reprocess do not have separate records**: a Reprocess is a run that took the lock while `ReprocessRequested` was set. The record does three jobs.

1. **A lock.** `State` is `Idle` or `Running`; `LeaseUntil` says until when a `Running` state holds, `HolderId` says who holds it and `HolderKind` whether it is a run or an edit. Two runs for one vessel never overlap, and an edit never overlaps a run.
2. **A to-do list.** What is owed, so a request is never lost and never doubled.
3. **The Owner's request and the last result.** What the Owner asked for with a button, and what happened.

| Field | Meaning |
|---|---|
| `State`, `StartedAt`, `FinishedAt`, `LeaseUntil`, `HolderId`, `HolderKind` | The lock: `Idle` or `Running`, when the run began and ended, until when a running lock holds (60 seconds after the last renewal), who holds it and whether that is a `Run` or an `Edit`. |
| `Actor`, `Source` | Who holds or last held it, and from where: `Queue`, `Button` or `Cli`. |
| `Requested`, `RequestedAt` | A queued run is already waiting (after new GPS fixes), so a second GPS fix sends no second message. |
| `PressRequested` | A button press is waiting; it has its own queued message, so two presses send one. |
| `Owed` | A run is owed: new GPS fixes, an Owner's change a run applies (a Stay kind, the end-of-Leg mark), a press, or a run that did not finish. What exactly is unprocessed is derived from the data, never kept here. A stored record that still has the two old flags reads as owed when either is set. |
| `LateGpsFixes` | GPS fixes written that are older than the newest stored segment; only a Reprocess reprocesses them. |
| `ReprocessRequested`, `ReprocessConfirmHidden`, `RequestedBy` | The Owner's Reprocess press and their answer to the hidden-loss warning, kept here because the queue message carries only the vessel. |
| `ReprocessFailure` | A Reprocess that failed and was aborted: a short plain message, who asked and when, shown to the Owner once. |
| `LastSummary` | The result of the last run (counts and plain words), which the Process card shows. It also keeps `Renewals` and `LongestRenewalGapMs` (the most time between two lease renewals, in milliseconds) so the 60 seconds can be tuned; they are not in the API answer or on the card. |

**It does not hold the segments, the hide flags or the Stay kinds.** Those live on the segment documents, so a Reprocess is a Process from the oldest GPS fix that refreshes the derived fields of what is stored and keeps the Owner's fields where they are, and removes the stale ones once, at the end ([section 5.4](#54-running-it-and-the-segment-store)).

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Running: a run takes the lock (ETag write)
    Running --> Idle: release (the run ended, done or failed)
    Running --> Running: the holder renews LeaseUntil after each successful operation
    Running --> Running: another run or edit takes over after LeaseUntil has passed
    Running --> Running: another run or edit asks before LeaseUntil (refused: Conflict, or Busy for an edit)
    note right of Running
        State, StartedAt, LeaseUntil, HolderId, HolderKind, Actor, Source.
        A Reprocess request on the record is read
        at this point and cleared at release.
    end note
```

**Taking the lock (`AcquireAsync`).** The runner reads the record with its ETag, then:
- If it is `Running` and `LeaseUntil` is still in the future, it refuses: "Processing is already running for this vessel."
- If it is `Running` and the lease has lapsed, an earlier holder died or hung. This run **takes over**, does both steps (the dead run's step 1 did not finish) and appends the audit entry `tracking.process.takeover`.
- If `ReprocessRequested` is set and the caller is the queue handler, the run becomes a Reprocess, as the person in `RequestedBy` and with their `ReprocessConfirmHidden` answer.
- It writes `Running`, `StartedAt`, `LeaseUntil`, `HolderId`, `HolderKind`, `Actor` and `Source` with the ETag. If another writer got there first the write is refused and the runner reads and tries again, up to three times, then answers "Processing is busy."

**Renewing the lock (`LockLease`).** No timer and no background thread: the run renews after each successful operation of its own control flow, with the same ETag compare-and-swap (it re-reads the record, checks that `HolderId` is still its own, writes `LeaseUntil` 60 seconds ahead and keeps every other field, so a flag set by the GPS ingest is not lost). A hung or dead run simply stops renewing, and its lease lapses on its own: nobody else can take the lock for up to 60 seconds after the last renewal. Renewal is built in, not remembered: a run reaches every store through a wrapper that renews after each successful call (`LeasedGpsFixStore`, `LeasedSegmentStore`, `LeasedStatsStore`, `LeasedAuditLog`, `LeasedSettingsReader`; `PassageLogProcessor.WithLease`), a batch write or delete goes in slices of `LeasedCalls.SliceSize` segments with a renewal after each, the split is followed by a renewal and the place and country lookups renew between Stays, and `RunRenewalArchitectureFacts` fails if a processor takes a store with no wrapper or a caller starts a run without handing it the lease. GPS fixes are read in windows of `GpsFixReads.Window` (3 days) so no single query runs long. **Measured bound:** the split of one chunk is the longest step that has no store call in it; 14,400 GPS fixes (31 days) split in about 70 ms, so a chunk at one GPS fix a minute (45,000) takes a fraction of a second, far below the 40 seconds that would make a renewal inside it necessary.

**A lost lease stops the run at once.** If a renewal finds the record owned by another holder (a takeover after a lapse) or cannot renew it, the run throws `LeaseLostException`: it writes nothing more, ends `Failed` with the message "The run for <vessel> lost its lock and stopped without writing anything more", logs `ProcessLeaseLost`, and appends the audit entry `tracking.process.lease-lost`. A failed Reprocess stays aborted and is not retried. This is the lock failing, not a cancel by the Owner: runs stay uninterruptible.

**Releasing the lock (`ReleaseAsync`).** The runner re-reads the record. If `State` is no longer `Running` with the same `HolderId`, the lock is no longer ours (a takeover happened) and it leaves the record alone. Otherwise it writes `Idle`, `FinishedAt` and `LastSummary`, and:
- sets `Owed` again if either step was planned and did not finish (a failed passage log keeps the stats recount owed too); a hand step leaves `Owed` as it was, and only a run of both steps clears it when it takes the lock;
- after a Reprocess whose step 1 finished, lowers `LateGpsFixes` by the count it saw at its start and keeps the GPS fixes that arrived while it ran (section 3.5);
- ends a Reprocess request: `ReprocessRequested`, `ReprocessConfirmHidden` and `RequestedBy` are cleared whether it finished or failed. A queue Reprocess that failed in step 1 is **aborted, never retried**, and `ReprocessFailure` is written.

If the release cannot be written, the lease simply lapses (within 60 seconds) and the next run takes over.

**Who else writes it.** `ProcessRequests` sets `Requested` or `PressRequested` (and `ReprocessRequested`) when new GPS fixes or a button press arrive, and clears them again if the queue message cannot be sent (best effort, so a stuck flag never blocks later requests); `ProcessApi` clears `ReprocessFailure` when the Owner acknowledges the one they saw. All writes use the ETag, so none overwrites a newer record.

#### While a run is going (design rule, Navin 2026-12-18)

**Built (Navin, 2026-12-18, 2026-12-19).** Keep it simple: while a Process or a Reprocess holds the run lock, every operation that changes segments, or a setting a run reads, is refused by design, and both kinds of run are uninterruptible. Since 2026-12-19 (Navin) the edits take the same lock themselves instead of checking it.
- **Refused while a run or another edit holds the lock** (a live lease; a lapsed lease is a dead holder and does not block): hiding a passage and setting a Stay kind, and saving or resetting a setting that a run reads, answer Busy (409) "Processing is running, try again in a few minutes." (the words stay; for an edit holder they still read right, as edits last a moment). Each of them **takes the lock** for 60 seconds with `HolderKind = Edit`, does its store write and its audit write, and releases it (also when the store refuses the change, so a refused call never leaves the lock held or blocks the next call; the back-to-back pair set-leg-end then set-stay-kind is not Busy, see `McpWriteToolFacts`), also when the write throws: `RunLock.EditAsync` (`Libs/NashaLib/Tracking/Process/RunLock.cs`), called by `PassageVisibilityApi`, `StayKindApi` and `SettingsService` (so the Settings routes, `NashaApp settings` and `NashaApp import settings` are all covered; a settings save takes the lock of every vessel). A save of a setting a run reads with no run lock in the service is refused ("The run lock is not available here, so this setting is not changed."), as the alert recipients check is: it fails closed. This replaces the check-then-act `RunLockGuard`. The role is checked first, so a role outside the list gets Forbidden, not Busy. The site shows the server's own words for a 409 on the hide button, the Stay kind menu and a settings save (`failureText`, `stayKindFailureText`, `use-settings.ts`), keeps the old state, and a retry works. An edit that finds a lapsed run takes the lock over, audits it, and leaves `Owed` set so the dead run's work is redone. The `running` flag of the Process card is true only for a run, not an edit.
- **A run or Reprocess requested while an edit holds the lock is not lost:** the request sets its to-do flag on the run record (an ETag write that the edit's release preserves) and queues its message; the handler finds the lock held, answers Conflict and puts the message back after the delay, exactly as for a busy run, and the run starts once the edit has released.
- **Settings a run reads** (`SettingsCatalog.RunReadKeys`): the splitter rules (`StayDiameterM`, `StayMinMinutes`, `MovingSpeedKn`, `MovingMinutes`, `GapHours`, `MaxPlausibleSpeedKn`, `LaidUpNights`, `MinLegGpsFixes`), the boat time zone (the fallback zone of the segments; read-only for people, the run itself sets it), the chosen GeoNames file (the Stay place and country lookups) and the stats start (`Nasha:Stats:Since`). The check is made for a run of any vessel, because the settings are shared.
- **Not refused, on the allow-list of the architecture test** (`RunLockArchitectureFacts`, which fails for a write route of either host or a settings key that is neither guarded nor listed with a reason; keys are listed one by one, never by prefix, the guard must be a real `runLock.Edit...` call (comments and strings are stripped before the check, no Roslyn package is referenced), and every options class that the tracking and mapping code takes is checked): the Process and Reprocess buttons (the lock already answers them), acknowledging a Reprocess failure, the read limits of the segments API, the queue delay, the site map choices, and the public delay, hold-back and privacy zones. **The privacy zones, the delay and the hold-back are not guarded (Navin, 2026-12-19):** a run does not read them (only the public answer does, at request time), and refusing a privacy change while a run is going would delay a protection. The "stored zones" of a segment are time zones (from the position), not privacy zones.
- **Allowed:** every read (it returns whatever is stored, and shows what is there), and GPS ingest. The GPS fixes are in the `telemetry` container, not the `logbook` container that holds the segments and the run record, so a run never blocks the boat's data.
- **Uninterruptible:** a Process and a Reprocess run to the end: there is no time budget, no stop margin and no stop between chunks, and no step is cancelled by a timer. Only the host stops one (a Functions timeout or a recycle cancels the invocation's token, or kills the host): the run is then released as failed, or its lease lapses (60 seconds after its last renewal) and the next run takes over. A Reprocess writes each chunk before the next and removes the stale segments once, at the end, so a death leaves the old set or some extra segments, never a hole, and no Owner field has been overwritten.
- **Time:** the total run time is limited only by the Functions timeout (`functionTimeout` in `Webs/NashaFn/host.json`, 10 minutes, unchanged); a command-line run has no limit. The lease is short (60 seconds) and renewed, so it does not have to outlast the run. Both are expected to finish well inside the timeout for the foreseeable future (Navin, 2026-12-18); the vessel has about 26 segments.

### 3.3 Where each part runs

| Part | Azure | Local |
|---|---|---|
| Queue | Storage queue `process-requests`, poison queue `process-requests-poison` (`AzureProcessQueue`) | `InProcessProcessQueue` (memory; messages do not survive a restart) |
| Consumer | `ProcessRequestsFunction` in NashaFn (thin; calls `ProcessRequestHandler` as actor `system`, source Queue) | `LocalProcessWorker` in NashaWeb runs the same handler after the same delay |
| Failure | A failed step throws, the queue retries (`maxDequeueCount` in `Webs/NashaFn/host.json`, the same number as `ProcessRequestHandler.MaxAttempts`), then the message goes to the poison queue; on the last try the log line `ProcessRequestPoisoned` raises `svnasha-process-poison-alert` | The worker logs the error and says to run `tracking process` by hand |
| Held lock | The handler queues a fresh message after the delay and stops | Same |
| Process button | `POST /api/tracking/process` (Owner) in both hosts: checks, `RequestPressAsync`, answers 202; the consumer above does the run (in NashaWeb the `LocalProcessWorker` takes the message at once) | Same |
| CLI | `NashaApp tracking process` and `tracking stats` **with `--apply`** call `ProcessRunner.RunHandStepAsync`: the same lock and lease as a queue run, held for that one step, source Cli, **one audit entry**, the processor's own, naming the person (the actor) with the field `source:cli` (and `reprocess` for a reprocess) before its counts (`tracking.segments.compute` or `stats.lifetime.compute`; the runner writes none, so a failed append throws out of the step and the lock is released), the other steps not run, and the last summary left as it was. `tracking process` (without `--reprocess`) loops: when the run stops at its margin it takes the lock again and carries on from what is unprocessed until nothing is left, printing one line of counts per loop; a reprocess is one pass (no lease heartbeat). A live lease gives `ErrorKind.Busy` with the button's words and nothing is written; the lock is released after every loop, and on failure and cancellation. A dry run takes no lock and writes nothing | Same |

- A caller can never ask the runner for a Reprocess with source Queue (it refuses); the queue gets one only from the run record, written by an Owner's confirmed press.
- A step that keeps failing for a reason a person must fix (for example a stored segment that cannot be read, which needs `--reprocess`) ends in the poison queue by design.
- Timers and Durable workflows run only in NashaFn; there is no timer here at all.
- Safety alarms never depend on this pipeline.

### 3.4 Failure and staleness behaviour

| Situation | What happens |
|---|---|
| The run service fails or is stuck | The public passages are unaffected: they are computed from the stored Legs at request time, so they carry on with the Legs that exist ([GPS fix privacy §10](gps-fix-privacy.md#10-what-changes-the-answer-and-when)). The stats keep serving the last stored record, which only gets older. What to do: [when processing is stuck](#when-processing-is-stuck). |
| The owner's settings never loaded | Step 2 (the stats) throws (`InvalidOperationException`) instead of computing on catalog defaults. The run fails loudly and is retried. The public source behaves the same way ([GPS fix privacy §11](gps-fix-privacy.md#11-fail-closed)). |
| A stored document is corrupt | The reader throws `InvalidDataException` naming the document and field; nothing is skipped. On the public path this is a fixed 500 with a trace id ([GPS fix privacy §11](gps-fix-privacy.md#11-fail-closed)). |
| A Stay's kind changed but the run fails | The kind is stored and the counters stay as they were; the Process card shows the failed step, the queue retries and then poisons the message. Fix the cause (usually the reprocess after a deploy) and press Process. |
| The audit entry cannot be written | The step fails; there is no quiet success. |

### 3.5 The two ways to run and the late signal


**GPS fixes already analysed are not analysed again.** There are exactly two ways to run the passage log:

| Way | Who asks | Reads |
|---|---|---|
| **Process positions** (incremental) | The queue after new GPS fixes or an Owner's Process press, and `NashaApp tracking process` (its own steps, the same code) | The GPS fixes from the start of the newest stored segment (with the segment before it as context); the first run, with no segment stored, reads everything once |
| **Reprocess** | The Owner: the Process card's Reprocess (queued, run by the handler), `NashaApp tracking process --reprocess` | **The same chunked run as Process positions, started at the oldest GPS fix** (`TimeBoundsAsync().Oldest`, no checkpoint reuse), so every GPS fix is read; the only full-history path. It writes with `RefreshDerived` (section 5.4: the derived fields refreshed, the Owner's fields kept), removes the stale ids once at the end, and keeps the loss confirmation |

**Every queued run does both steps** (the command line's hand steps are the only way to run one alone). A run with nothing newer than the newest stored segment and no Owner mark plans no chunk and **reads no GPS fix** (`PassageLogProcessor.PlanChunkAsync` compares the pinned newest GPS fix time with the newest segment's end before any read), so a Stay kind change or any other owed run with no new GPS fix costs two segment lookups and the stats recount.

- **Unprocessed is derived from the data**: any GPS fix newer than the end of the newest stored segment. Nothing keeps a time of its own. If nothing is newer, the run says "Nothing to process" and writes nothing.
- **The end of a run is pinned** (Navin, 2026-12-18; both a Process and a Reprocess): at its start the run reads the oldest and the newest GPS fix time once (`IGpsFixStore.TimeBoundsAsync`: two single-row queries on the time index, not a recount of the days) and keeps the newest as its **pinned end** for the whole run. Every read stops at it, inclusive (a read is `[from, newest + 1 ms)`); no later GPS fix is read, however it arrives, and `ChunkSpan` only bounds memory. A chunk is the last one when it reaches the pinned end (`PassageLogProcessor.PlanChunkAsync`), not when a day count taken at the start matches. The newest segment at the pinned end is written `Open` as before and the next Process replays it (an open Stay from its start, an open Leg from its checkpoint). A GPS fix that arrives during the run is therefore handled by the next run: the ingest sets `Requested` again and queues one after the lock is free. The pinned end goes on the run summary (`ProcessRunSummary.ProcessedUpTo`, a time and never a position) and on the Process card ("Processed up to ...", Owner only).
- **The restart** (`PassageLogProcessor.FindRestartAsync`, one small method): a run starts at the **start of the newest stored segment**, with the segment before it as context (read only for the cleaner and the speed of the first GPS fix).
  - Everything from there on is read, reprocessed and rewritten; what is behind it is not read. With no segment stored, the run reads from the first GPS fix.
  - **A live run may be a few minutes off near a stop or start until a Reprocess:** the hysteresis confirms a move or a stop only `MovingSpan` after its first GPS fix and then moves the label back to it, so a live run whose data ends within `MovingSpan` of a flip can leave a Stay end and a Leg start a few minutes late (with another Leg id, which keeps the Owner's choices as any rewrite does: a Leg over a hidden Leg's time is hidden, a Stay keeps its flag and kind by id, then by overlap).
  - A Reprocess gives the correct result and is the repair. This is accepted in active development (there is no restart margin and no step-back).
  - **When the newest segment is a Leg with a checkpoint** ([section 3.6](#36-the-checkpoint-in-an-open-leg)) the run carries on from the checkpoint instead of the Leg's start, so a long passage is not read again.
  - A current Stay has no checkpoint: it restarts at its own start (a month at anchor is about 4,300 GPS fixes per run at a 10 minute interval).
- **Tests:** `IncrementalPassageLogFacts` is a small set, not an equality proof: a departure cut 7 to 10 minutes in shows the known limit above (and that a Reprocess of the same data corrects it), Owner choices survive a rewrite, the incremental run reads and writes only its range, and the checkpoint resumes an open Leg and is not used for a Stay or after a rules change.
  - After a rule change the stored segments and the next run differ by design: a run judges only what it builds, and only a Reprocess re-judges history.
- **Late GPS fixes are loud, never silent.** `GpsFixIngest` counts the written GPS fixes at or before the end of the newest stored segment.
  - The count goes into the ingest's audit entry (`late:N`, counts only), onto the run record (`LateGpsFixes`), onto the Process card ("N GPS fixes arrived that are older than the newest segment: run Reprocess.") and into the Garmin import's output.
  - Process positions does not reprocess them; a Reprocess does, and clears the count it saw at its start.
  - **While a Reprocess runs** the ingest compares with the stored set, which is the old one until the Reprocess has written, so a GPS fix with a time up to the pinned end that arrives after the Reprocess's read could be missed by it and not counted, and the next Process may start after it. The Reprocess closes that gap at its end: it counts the GPS fixes up to its pinned end again (`IGpsFixStore.CountUpToAsync`, one aggregate query) and keeps the surplus over what it read as `LateGpsFixes` (`SegmentsRun.LateDuringRun`; the larger of this and the ingest's own count of the same arrivals stands). A GPS fix newer than the pinned end needs no count: the next Process reads it.
    - **What the count costs (not yet measured).** `CountUpToAsync` is `SELECT COUNT(1) AS n FROM c WHERE c.time <= @end` on the `telemetry` container (`CosmosGpsFixContainer.BuildCountUpToQuery`), scoped to the vessel's partition-key prefix, so it never leaves the vessel but it does fan out over every day under it. The container indexes only `/time/?` and `/source/?` ([`cosmos.bicep`](../../../Infra/modules/cosmos.bicep)), so the count is answered from the `time` index range without loading a document; its cost in request units grows with the number of GPS fixes counted (the whole position log when the end is the newest GPS fix), and the answer arrives as one partial count per page, which the store adds up. It runs once at the end of a Reprocess, never in an ordinary Process. To measure, in production and by Navin, later: the request charge (RU) of this query on the real position log with the pinned end at the newest GPS fix, and how long it takes. Nothing in the code is an obvious problem (no scan of other vessels, no missing index path); if the charge turns out large, the options are a count by day or letting the next Process catch the late arrivals instead.
- **Chunks.** The loop reads and splits a chunk (`ChunkSpan`, 31 days by default, only to bound memory) at a time and writes it before the next; the next chunk restarts by the same rule (the start of the newest segment, which the earlier chunk left not open). Nothing stops the loop between chunks.
  - **A Reprocess cannot be cancelled once it starts writing**: its upserts, stale deletes and audit run with no cancellation, so a cancel never leaves it between the two. The read and split before can still be cancelled, and nothing is changed then. A failure or a host death at any point leaves the old set, or the new set with some stale segments, never an empty store, and no Owner field overwritten: the store keeps them (`RefreshDerived`).
  - **The queue** runs it once; a failed run throws, so the queue retries and in the end poisons the message (loud). A GPS fix that arrives during a run sets `Requested` again, so a later run handles it.
  - **The button** is a queued run too; a Reprocess that fails is aborted instead, with the alert at once and the failure shown once on the card ([section 3.2](#32-the-run-service)). The card follows a press until nothing is queued or running.
  - **The CLI** is one run per call: it takes the lock, runs to the end and prints one block of counts and plain words.
    - A Reprocess is chunked like a Process, so a host that stops it leaves the old set with some of the new one written and the next Reprocess finishes it. The lease is renewed as the run goes, so it does not have to be longer than the timeout.
- **The run record** keeps `Requested`, `PressRequested`, `ReprocessFailure`, `ReprocessRequested`, `ReprocessConfirmHidden`, `RequestedBy`, `Owed` (a run is owed) and `LateGpsFixes`. A queue run always does both steps; a failed step sets `Owed` again.
- **A rule change is applied by a Reprocess**: no segment, checkpoint or API answer carries a rules version, nothing refuses or marks stale a stored segment because of the rules that built it, and after a change to a threshold, stay-kind guess, zone or splitter rule a Reprocess is always run.
- **What a stats recount costs today** (the stats step stays a full recount of the stored segments by design): one list query of every stored segment of the vessel (26 documents in production when this was written, 13 Legs and 13 Stays), one read of the stored stats record, one upsert and one audit entry; no GPS fix.
  - A run from the command line also reads the newest day of GPS fixes for its freshness line; the queue's run does not.

### 3.6 The checkpoint in an open Leg

the checkpoint is an optimisation, not an exactness guarantee. A passage of 30 to 45 days is 6,500 to 32,000 GPS fixes; re-reading all of them at every run is not acceptable. So the Leg that is still being built (or the last Leg of a chunk) keeps an **internal checkpoint** on its stored segment: the running totals up to a **settled** GPS fix, so the next run reads only what is after it.

```mermaid
flowchart TD
    run["Process positions"] --> newest["The newest stored segment"]
    newest --> kind{"A Leg with a checkpoint built under the same rules?"}
    kind -- no --> start["Start at the Leg's start (or the segment's start): read it all, as a Reprocess does"]
    kind -- yes --> resume["Read from the checkpoint's own GPS fix on"]
    resume --> match{"Is the checkpoint's GPS fix the first one read?"}
    match -- no --> start
    match -- yes --> carry["Carry on: totals, speed, cleaner and the moving state from the checkpoint"]
    start --> split["Split"]
    carry --> split
    split --> write["Write the segment with the new checkpoint at its latest settled GPS fix"]
    write --> closed{"Did the Leg close (a Stay or the end of the Leg)?"}
    closed -- yes --> none["The closed segment has no checkpoint"]
    closed -- no --> keep["The open Leg keeps one"]
```

- **What it holds** (`SegmentCheckpoint`): the time and position of the settled GPS fix, and the additive totals through it: GPS fix count, distance, moving and stopped seconds, gap count and seconds, the maximum speed and the east and north sums behind the average course.
  - The moving state does not need storing: a settled GPS fix is by definition one where the boat is moving with no stop pending.
- **Settled** (`LegStaySplitter.SettledIndex`): the latest GPS fix of the Leg that is labelled moving and is older than the last by at least `MovingSpan`. A stop that was still pending behind it can later move it, which is the same few-minutes limit as the restart ([section 3.5](#35-the-two-ways-to-run-and-the-late-signal)); a Reprocess corrects it.
- **Carrying on:** the totals start from the stored ones and add in the same order a Reprocess does, the checkpoint's GPS fix serves as the cleaner's last accepted GPS fix and as the previous GPS fix for the first speed and the first gap test, and the moving state starts moving with nothing pending.
  - If the next GPS fixes start a Stay, the Leg ends at the checkpoint and is built from it alone.
- **When it is not used:** no checkpoint (a segment stored before this, a Stay; a Reprocess ignores stored ones and writes fresh ones for the Leg that ends the data); one whose GPS fix is not the first GPS fix read (the run starts again from the segment start, with nothing written).
  - A malformed stored checkpoint is not handled (nothing writes one).
- **A Stay is not checkpointed**: every new GPS fix of a Stay candidate is tested against every earlier one (the diameter), so carrying on needs the whole set, not a few sums. A long open Stay restarts at its own start.
- **Safe to kill**: the checkpoint is a field of the segment's own document, so the segment and its checkpoint are written together; a run killed after its write leaves a state the next run carries on from or repairs (tested).
- **Internal.** The checkpoint is in no API response, no public type, no log line, no audit entry and no run summary (tests pin the property lists). It is stored with the segment in the `logbook` container, which only the server reads.
- **Cost** (45 day Leg at 10 minute intervals, 6,481 GPS fixes, three new): 6,481 GPS fixes read per run without the checkpoint, about 11 with it.
- **Tests:** `IncrementalPassageLogFacts` shows that a 45-day Leg reads about 40 GPS fixes after three new ones with a checkpoint and the whole Leg after a rules change.

### 3.7 The Process positions card and its routes

The Process positions row (Settings, Map and tracking, Processing; Owner only), `Webs/NashaSite/src/components/admin/settings/ProcessPositionsCtl.tsx`, replaces the old "Recalculate stats" placeholder, because the stats are step 2 of the same run.

- `POST /api/tracking/process` with `{ reprocess, confirm, confirmHidden }` queues the work and answers 202 at once ([section 3.2](#32-the-run-service)); the queue handler runs it as the signed-in owner (their object id is stored on the run record with the press), so the audit entries `tracking.process.run` (and `tracking.process.reprocess`, `source:queue`) carry the owner.
- The role is checked first on both hosts and before the body is read. `reprocess` without `confirm` is a 400 on the `confirm` field, and a reprocess that would lose Owner choices is a 400 on `confirmHidden` with the count; nothing is queued on a refusal. A press while a run is live queues anyway (no 409).
- `GET /api/tracking/process/last` returns the last summary (with `processedUpTo`, the newest GPS fix time that run read up to; the card shows it as "Processed up to ..."), whether a run is going (a live lease held by a run, `running`), queued (`requested`), a Reprocess queued or running (`reprocessRequested`), an aborted Reprocess's failure (`reprocessFailure`, shown once, then cleared by `POST /api/tracking/process/failure/acknowledge`), and the delay in words. Both answers are no-store, and the Static Web Apps route `/api/tracking/process*` allows only `owner`.
- The result is composed in `Libs/NashaApi/Tracking/ProcessApi.cs` from counts and fixed phrases only (for example "Done: 13 legs and 13 stays; stats updated."); the runner's own step messages, positions, times in the log and zone names never reach the page.
- The card has a Process button and a Reprocess button that asks "Reprocess all stored segments with the current settings?" first (and, when hidden passages would lose their Leg id, asks a second time with the count, button "Reprocess anyway"), a "Triggered" notice after a press (nothing holds the page), a status line that follows the run (queued, going, then the result), and the last run and the delay.
  - After a press the card reads the last run about every 5 seconds until nothing is queued or running and the finished time has changed, or for about 3 minutes (then "Still running. The card will show the result when you come back."); the limits are `POLL_MS` and `MAX_POLLS` in `process-model.ts`.
- **Locally**, NashaWeb runs the worker in process and NashaApp requests nothing: `tracking import-garmin --apply` prints "Run tracking process" ([section 3.3](#33-where-each-part-runs)).
- Code: `Libs/NashaLib/Tracking/Process/` (options, run record models, `ProcessRunner`, `ProcessRequests`, `ProcessRequestHandler`), `Libs/NashaLib/Tracking/Storage/` (`IProcessRunStore` and its Cosmos, in-memory and queue implementations), `Webs/NashaFn/Apis/Queue/ProcessRequestsFunction.cs`, `Libs/NashaApi/Common/LocalProcessWorker.cs`, `Infra/modules/storage.bicep`, `Infra/modules/processPoisonAlert.bicep`. Tests: `ProcessRunFacts`, `Hosts/ProcessHostFacts`. Stuck or poisoned: [section 12](#when-processing-is-stuck).

## 4. Stored records

All derived documents are in the `logbook` container, partition `/vesselId`, dates as UTC epoch milliseconds; readers refuse ISO text.
Locally the same documents are in Sqlite (`CosmosXxxStore` over `SqliteLogbookDocuments`) or in memory.
`NashaApp logbook verify` knows the types.

| Record | Where and id | Holds | Written by | Read by | Side |
|---|---|---|---|---|---|
| GPS fix | `telemetry` container, partition `/vesselId` + `/day`; id `{source}:{sourceGpsFixId}`; `type: gpsFix` | The GPS fix and `rawRef` | `GpsFixIngest` through `IGpsFixStore` | Step 1, the public source, step 2 (newest only), `latest`, `SegmentsApi` (tracks) | Private |
| Raw payload | blob `raw/{source}/{yyyy}/{MM}/{hash}.{ext}.gz` | What a door received, gzip, never changed | `GpsFixIngest` | The archive job later | Private |
| Segment | `logbook`; id `segment:{vessel}:{leg or stay}:{startMs}`; `type: segment` | Kind, start, end, positions, counts, distances, speeds and course (Leg only; null on a Stay), gap count and seconds, `Open`, **`startTimeZone` and `endTimeZone` (IANA ids, internal, absent on older documents), `country` (a Stay only, ISO 3166-1 alpha-2, internal, set by the processor, absent until a Reprocess fills it), `place` and `placeSource` (a Stay only; the place is public with the Stay, the source never; [5.3 item 6](#53-the-splitter-legstaysplitter)), and an internal `checkpoint` on an open Leg ([section 3.6](#36-the-checkpoint-in-an-open-leg))**, centre and radius (Stay), **`PublicVisible` (default true, on a Leg and on a Stay)**, **`stayKind` and `stayKindSource` (Stay only; Leg none)**, **`ownerEndAt` (Leg only: the Owner's end-of-Leg mark, [5.3](#the-owners-end-of-leg-mark); kept by every run and Reprocess like the flag)** | Step 1 (`CosmosSegmentStore`: upsert by id, an identical document is left alone, 3 write attempts; **an upsert never changes a stored flag, an Owner-set kind or an Owner-set place, in either mode**); only the toggle and the kind route write the flag and the kind | Step 2, `SegmentsApi`, `PublicPassageSource`, `SegmentSetFingerprint` | Private (the public sees only the builder's output) |
| Lifetime stats | `logbook`; id `lifetime-stats:{vessel}`; `type: lifetime-stats` | Eight counters (miles, passages, the three nights by kind, the nights on passage, the days sailed and the countries visited), `Since`, `ComputedAt` | Step 2 (`CosmosLifetimeStatsStore`) | `StatsApi` | Public |
| Run record | `logbook`; id `tracking-run:{vessel}`; `type: tracking-run` | State, start and finish, lease end, holder id and kind, actor, source, `Requested`, `RequestedAt`, `Owed`, `LateGpsFixes` (a count), last summary | `ProcessRequests`, `ProcessRunner` (ETag writes) | `ProcessApi` (Owner; the late count only) | Private |
| Audit entry | audit log | Action, actor, target, field names only | Every step and the ingest | Owner tooling | Private |

Stamps:

- There is no stamp and no stored public record any more ([GPS fix privacy §4](gps-fix-privacy.md#4-the-public-source-one-door-and-its-inputs)). A `public-passages` document written earlier may still sit in the logbook container; nothing reads or writes it, and `logbook verify` still knows its type.
- Audit actions:
  - `tracking.segments.compute` (actor `segments`; the person on a hand run)
  - `stats.lifetime.compute` (actor `owner:<oid>` on prod, `local:<user>` locally, or the run's actor)
  - `tracking.process.run`
  - `.reprocess` (queue and button runs only; a hand run's one entry is the processor's, with `source:cli`; its actor is the person for both steps)
  - `.takeover`
  - `.request.failed`
  - `tracking.passage.visibility` (field name `hidden` or `shown`, no id or time, for a Leg or a Stay)
  - `tracking.stay.kind` (field name `kind`, no id, time or value)
  - `tracking.leg.end` (field name `ended` or `reopened`, no id or time)
  - `telemetry.import`
  - `telemetry.ingest`.
  - All carry field names or counts only.

## 5. Step 1, the passage log (private)

[`PassageLogProcessor`](../../../Libs/NashaLib/Tracking/Stats/PassageLogProcessor.cs) turns the position log into Segments.
A **Reprocess** reads **every GPS fix of the vessel from every source**: the same chunks as Process positions, from the oldest GPS fix to the pinned end (`ChunkSpan`); Process positions reads from the restart ([section 3.5](#35-the-two-ways-to-run-and-the-late-signal)). It splits, compares with what is stored, and with `Apply` upserts each chunk before the next and removes the stale Segments once at the end (write first, so a crash never leaves a hole).

### 5.1 The settings it reads

All are [`SegmentOptions`](../../../Libs/NashaLib/Tracking/SegmentOptions.cs) read through `IOptionsMonitor<SegmentOptions>`, so a stored owner setting replaces appsettings ([settings guide](../settings/settings.md)).

| Setting | What it does | Step |
|---|---|---|
| [`Nasha:Tracking:Segments:MaxPlausibleSpeedKn`](../../guides/settings-reference.md#nasha-tracking-segments-maxplausiblespeedkn) | The speed gate of the cleaner: a GPS fix implying a faster move than this from the last accepted GPS fix is an outlier. Also the cleaner of the public source and the segments API. | 1, 2, API |
| [`Nasha:Tracking:Segments:GapHours`](../../guides/settings-reference.md#nasha-tracking-segments-gaphours) | Silence strictly longer than this is a gap (equal is not). | 1, 2 (through the cleaner) |
| [`Nasha:Tracking:Segments:MovingSpeedKn`](../../guides/settings-reference.md#nasha-tracking-segments-movingspeedkn) | Faster than this over ground is underway; also the speed a gap must stay under to count as a stop. | 1 |
| [`Nasha:Tracking:Segments:MovingMinutes`](../../guides/settings-reference.md#nasha-tracking-segments-movingminutes) | A change between moving and stopped counts only after the new state has lasted this long. | 1 |
| [`Nasha:Tracking:Segments:StayMinMinutes`](../../guides/settings-reference.md#nasha-tracking-segments-stayminminutes) | The least time a stop must last to be a Stay candidate. | 1 |
| [`Nasha:Tracking:Segments:StayDiameterM`](../../guides/settings-reference.md#nasha-tracking-segments-staydiameterm) | The largest distance allowed between any two GPS fixes of a Stay candidate, within one stretch of unbroken tracking. | 1 |
| [`Nasha:Tracking:Segments:MinLegGpsFixes`](../../guides/settings-reference.md#nasha-tracking-segments-minleggpsfixes) | A Leg of fewer GPS fixes is dropped and counted, not stored. | 1 |
| [`Nasha:Tracking:Segments:LaidUpNights`](../../guides/settings-reference.md#nasha-tracking-segments-laidupnights) | A Stay of this many nights or more is Laid up (`StayKindDetector.Guess`, called from `Measure`) and created hidden. | 1 |
| [`Nasha:Logbook:BoatTimeZone`](../../guides/settings-reference.md#nasha-logbook-boattimezone) | The fallback zone, used by the splitter only when no zone can be found from a position; the site shows crew times in the same zone. It is system-written from the last valid GPS fix a process run handled (one lookup per run, written only when it changes). No counter reads it. | 1 |
| `Nasha:Tracking:Segments:ApiMaxRangeDays`, `ApiMaxSegments` | Serving limits of the segments API: [GPS fix serving §10](gps-fix-serving.md#10-settings-of-serving). | API |

### 5.2 Cleaning (`PositionLogCleaner`)

1. Sort by time, then id (the store's order), so a caller's order never changes the answer.
2. Drop a GPS fix with `Valid = false` (counted `Invalid`).
3. Drop a repeated id or a time equal to the last accepted GPS fix's (counted `Duplicates`).
4. **Speed gate:** a GPS fix whose distance from the **last accepted** GPS fix, divided by the time between them, is above the gate is an outlier (counted, never stored).
   - The check is made only when the two are within the gap setting of each other: nothing is compared across a gap. It is a gate, not a filter: it compares with one earlier GPS fix, so a bad first GPS fix can make later good ones look wrong, and a jump slow enough gets through.

### 5.3 The splitter (`LegStaySplitter`)

Pure and clock-free ([`LegStaySplitter.cs`](../../../Libs/NashaLib/Tracking/Domain/LegStaySplitter.cs), no rules version: a rule change is applied by a Reprocess).
**The tracker is often off**, so a Stay is about nights, not about how long the GPS fixes say the boat sat: **a Stay exists only if the boat spends a local midnight there** (the one exception is the Stay the Owner makes by ending a Leg by hand, [below](#the-owners-end-of-leg-mark)).

1. **Clean** ([section 5.2](#52-cleaning-positionlogcleaner)).
2. **Speed per GPS fix:** the GPS fix's SOG when present, else the distance to the previous GPS fix over the time (the first GPS fix uses the next one).
3. **Motion labels** (`LabelMotion`) with hysteresis: a change of state counts only after the new state has lasted the moving-minutes setting, and then counts from where it began. A brief spike or dip splits nothing.
4. **Gaps** (inside `LabelMotion`): when two consecutive accepted GPS fixes are further apart than the gap setting, the implied speed across the gap decides **the GPS fix before the gap and the state going into the one after it**.
   - The GPS fix after the gap is not forced and not skipped, it is tested like any other on its own speed (its SOG when present, else derived as in step 2, which across a gap is the same average, so data without SOG behaves as before).
   - The hysteresis candidate is reset at the gap.
   - At or below the moving speed: the boat sat still with the tracker off.
     - The GPS fix before the gap is stopped and the state going in is stopped, so a stopped GPS fix after it joins the same stop candidate (no diameter check is made across the gap); a **fast** one (its own SOG above the moving speed) starts the moving candidate at that GPS fix, so the Leg starts there (backdated once it lasts the moving-minutes setting).
     - That GPS fix is not a member of the Stay, but the Stay's **time** runs to it (step 5).
   - Faster: the boat was underway untracked. The GPS fix before the gap is moving and the state going in is moving, so a fast GPS fix after it carries on the Leg, and a **stopped** one (its own SOG) starts a stopped candidate at that GPS fix: the Stay starts there once it lasts the moving-minutes setting.
   - Either way a gap **never ends a segment**, no position is invented, the straight line across it is not counted as distance or course, and the gap goes into `gapCount` and `gapSeconds`.
5. **Stay points** (`MarkStays`, Li et al. 2008 with a diameter, in each stopped stretch): from an anchor GPS fix the candidate grows while no two of its GPS fixes (within one unbroken stretch) are further apart than the diameter setting.
   - A candidate is a **Stay** if it lasts at least the stay-minutes setting **and** spans a local midnight (`SpansLocalMidnight`). **Leaving time:** when a candidate's last member is the last GPS fix of its stopped stretch and a sat-still gap follows (step 4), the candidate lasts until the first GPS fix after the gap (`LeaveTime`).
   - That time is used for the stay-minutes test, the midnight test and the Stay's `End`; the GPS fix itself is not a member (it starts the Leg), so the member count, centre, radius and `EndPosition` are unchanged.
   - A candidate cut short by the diameter, a stretch ended by ordinary movement, an under-way gap and the end of the data are unchanged. Everything else, including every stop without a midnight, stays part of a Leg.
6. **Midnight and the zone:** the zone is where the candidate is, not one setting for the whole log.
   - A Stay candidate takes the zone at its **centre** (`CentreOf`) from `IPositionZones` (GeoTimeZone 7.0.0, an offline lookup of the IANA zone, [tech stack](../tech-stack.md)); the midnight is a local 00:00 in that zone that lies in the closed span from the candidate's first GPS fix to its last, gap included.
   - A stop whose last GPS fix is exactly 00:00 spent it. Daylight saving follows the zone's rules; a zone that skips its midnight starts its day at the first valid time.
   - The zone is **stored once on the segment** when the splitter builds it: `Segment.StartTimeZone` and `EndTimeZone` (IANA ids, additive, nullable; a Leg takes the zones at its first and last position, a Stay the zone of its centre for both).
   - The setting `Nasha:Logbook:BoatTimeZone` is used **only when the lookup cannot answer**. A zone id is coarse location, so it is internal: in no API response and never in the public answer.
   - Beside the zones a **Stay** (never a Leg) has `Country` (ISO 3166-1 alpha-2, for example `US`), `Place` and `PlaceSource`, stored as `country`, `place` and `placeSource` (a Leg's two ends can lie inside a privacy zone, so a Leg carries no country and no name).
   - **`PassageLogProcessor` sets them after the split** (the splitter stays pure and does no lookup, and the lookup is async), from the Stay's **centre**, by `IPositionCountries` (`GeoNamesCountries`, `Libs/NashaLib/Mapping/GeoNames/`).
   - The country is that of the **nearest GeoNames place that has a country**, within the near radius; if there is none, within the far radius (12 nautical miles); otherwise null (open ocean).
   - The two radii are `GeoNamesCountries.NearMetres` and `FarMetres` ([settings reference](../../guides/settings-reference.md)). The place is the name found by `PlaceNameAtAsync` (kind priority marina, anchorage, harbour, bay, island, town, each with its radius; [place index](../mapping/basemap-and-places.md)), stored trimmed and at most 120 characters with `PlaceSource` `Detected`; no name leaves both null.
   - The data is the zoom 11 GeoNames PMTiles file ([place index](../mapping/basemap-and-places.md)), read by byte range (`PmTilesReader`: the header and directories once per process, a few tiles per lookup): the `geonames-<yyyymmdd>.pmtiles` the Owner chose in `Nasha:Places:GeoNamesFile` (in the private `basemap` container in Azure, no fallback), `Nasha:Places:File` on a local host.
   - If it cannot be read the answers are null, one warning is logged and the run goes on (the values stay empty until a Reprocess with the file in place).
   - They follow the zones' rules where they apply: additive and absent on old documents, a country that is not exactly two upper-case letters reads as null, an ordinary run keeps a stored value (`SegmentChecks.KeepOwnerChoices`) and only a Reprocess derives it again (`SegmentChecks.RefreshDerived`).
   - **The place follows the Stay kind:** an `Owner` place and source are never overwritten by an ordinary run, an upsert or a Reprocess (the store keeps them in both modes).
     - a stored Owner place stays on a Stay of the same id (the store), and a new Stay overlapping one takes it, with the same warning and confirmation as the kind (`StayChoices`, `OwnerChoiceLoss.Places`); a `Detected` one is replaced by a newer lookup (on a Reprocess) and a null lookup clears it, never an Owner's.
   - Editing the place by hand is not built yet. The country is in no API response and no public type; the place and its source are in the crew segments answer only, and the public Stay record carries the place (never its source); the public region text is computed from the last public GPS fix, not stored ([public site values](../site/public-site-values.md))
7. **Min Leg GPS fixes:** a Leg of fewer than the `MinLegGpsFixes` setting is dropped and counted (`DroppedLegs`, `DroppedLegGpsFixes`). The minimum is judged on the Leg's **own** GPS fixes, not counting the shared ones of step 7a.
   - **7a. Shared boundary GPS fix:** a Leg that follows a Stay starts **at the Stay's last GPS fix**, and a Leg that is followed by a Stay ends **at that Stay's first GPS fix**, so that one GPS fix is in two adjacent segments and the step between them is in the Leg (distance, time and map line).
     - It is shared only when the two GPS fixes either side of the boundary are **not more than the gap setting apart**; across a longer gap nothing is shared (the boat may have sat still with the tracker off), and the Leg starts at its own first GPS fix.
     - The first Leg of a window, a Leg after a dropped Leg and a Stay next to a dropped Leg share nothing. The Stay is never changed by it: its GPS fix count, centre, radius, first and last are exactly what `MarkStays` decided.
     - The Leg's `GpsFixes` counts every GPS fix in its range, shared ones included; nothing sums it across segments.
8. **Metrics** (`Measure`):
   - start
   - end
   - first and last position
   - GPS fix count
   - distance along the path (gaps excluded; for a Leg it includes the departure step from the Stay's last GPS fix and the arrival step to the next Stay's first, and both count as moving time)
   - straight-line distance
   - moving and stopped seconds
   - average and maximum speed and average course (**Legs only: all three are null on a Stay**, where they were noise; `AvgSogMps` and `MaxSogMps` are nullable, a stored Stay that still holds numbers reads them until a reprocess)
   - gap count and seconds.
   - A Stay also has a centre (mean of unit vectors, so it works across the antimeridian) and the largest distance from it as its radius, and a **kind** (Anchor, Mooring, Marina or Laid up) with its source: the splitter writes `StayKindDetector.Guess` from the nights (Laid up, or Marina with source Default), and `PassageLogProcessor` refines a Default one from the place (step 8a). Mooring is never guessed.
   - The detector is the only place the guess is made; a better guess shows in the stored segments after a Reprocess. An Owner's choice (source Owner) is never overwritten by a run or a reprocess ([GPS fix privacy §9](gps-fix-privacy.md#9-hiding-a-passage)).
   - **8a. Kind** (`Measure`, Stays only): `StayKindDetector.Guess` gives LaidUp (source Detected, and the Stay is created with `PublicVisible = false`) when the Stay's local midnights in its own zone reach `LaidUpNights`, an open Stay judged on its span so far; any other Stay is Marina (Default) until the place lookup of item 6 has run: `PassageLogProcessor` then calls `StayKindDetector.WithPlace` with the kind of the place it found (`PlaceMatch.Kind`, from `IPositionCountries.PlaceAtAsync`): a marina or harbour makes it Marina and an anchorage Anchor, both with source Detected; no place, or a bay, island, point or town, leaves Marina (Default). The place only refines a Default guess: a Laid up by nights and an Owner's kind are kept, a guess never changes `PublicVisible`, and a Reprocess derives a Detected or Default kind again, never an Owner's.
     - The Owner's show of a hidden Laid up Stay is kept without a new field: the detector always hides one, so a stored visible LaidUp (Detected) Stay can only be the Owner's show; a run and a Reprocess keep the stored flag (`SegmentChecks.RefreshDerived`), a Stay that turns Laid up in a run is hidden, and the hidden-by-overlap rule still wins.
9. **Open:** the last segment is marked `Open` when it ends at the last accepted GPS fix.

#### Why a diameter

**Why a diameter, with made-up numbers:** a boat on 150 m of chain swings through about 300 m, so a limit measured from the first GPS fix would split a real night at anchor whenever the boat swung to the far side; the limit is the largest distance between any two GPS fixes.

GPS fixes 180 m east and 180 m west of the anchor are 360 m apart and one Stay; GPS fixes 210 m either side (420 m) are too spread to be one candidate with the shipped diameter.

#### The whole split as a flowchart

The whole of `LegStaySplitter.Split`, from GPS fixes to Segments (the numbers are the steps above; the next diagram zooms in on the Stay decision):

```mermaid
flowchart TD
    input["GPS fixes of the run, with an optional checkpoint to resume an open Leg or a restart time"] --> clean["1. Clean: drop invalid, duplicate and outlier GPS fixes"]
    clean --> speed["2. Speed per GPS fix: its SOG when it has one, else distance over time"]
    speed --> resume{"Resuming an open Leg from its checkpoint?"}
    resume -- yes --> trusted{"Is the checkpoint GPS fix the first accepted one, "}
    trusted -- no --> refused["Refused: the caller splits that Leg again from its start"]
    trusted -- yes --> label
    resume -- no --> restart["Skip the GPS fixes before the restart time"] --> label

    subgraph motion ["3 and 4. LabelMotion: every GPS fix is moving or stopped"]
        label["Take the GPS fixes in time order"] --> gap{"More than the gap setting since the previous GPS fix?"}
        gap -- yes --> gapspeed{"Implied speed across the gap above the moving speed?"}
        gapspeed -- yes --> gapmoving["GPS fix before the gap and the state going in are moving: underway untracked"]
        gapspeed -- no --> gapstopped["GPS fix before the gap and the state going in are stopped: sat still with the tracker off"]
        gap -- no --> hysteresis["Hysteresis: a change of state counts only after the new state lasted the moving-minutes setting, then counts from where it began"]
    end

    gapmoving --> hysteresis
    gapstopped --> hysteresis
    hysteresis --> stretches
    stretches["Each stopped stretch"] --> markstays["5 and 6. MarkStays: grow a candidate from an anchor GPS fix while all its GPS fixes are within the diameter setting"]
    markstays --> staytest{"At least the stay-minutes setting long, and spans a local midnight in the zone at its centre?"}
    staytest -- no --> slide["Not a Stay: move the anchor one GPS fix on and try again"]
    slide --> markstays
    staytest -- yes --> staymark["These GPS fixes are Stay n; the next candidate starts after it"]
    staymark --> markstays

    markstays --> groups["Cut the run into groups: each Stay, and everything else is a Leg"]
    groups --> kind{"Stay or Leg?"}
    kind -- Stay --> measureStay["8. Measure the Stay: centre and radius, no speeds, the kind guess, zone at the centre"]
    kind -- Leg --> size{"7. At least the min Leg GPS fixes of its own, or the resumed Leg?"}
    size -- no --> dropped["Dropped and counted"]
    size -- yes --> measureLeg["7a and 8. Reach back to the previous Stay's last GPS fix and on to the next Stay's first (no gap between), then measure the Leg: distance, speeds and course, zones at its first and last position, a checkpoint when it runs to the end"]
    measureStay --> done
    measureLeg --> done
    done["9. Segments in order; the last is Open when it ends at the last accepted GPS fix"]
```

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

#### Trace hooks

**Trace hooks (developer tool).** `SplitRequest.Trace` is an optional `ISplitTrace` ([`SplitTrace.cs`](../../../Libs/NashaLib/Tracking/Domain/SplitTrace.cs)), null in production.

The cleaner, `LabelMotion`, `MarkStays` and the segment building then emit events (the cleaner's verdict per input GPS fix, a label step per accepted GPS fix with the hysteresis candidate and the backdate that relabels it, each Stay candidate with its diameter, duration and midnight test, the segments built, the Legs dropped and the checkpoint).

The observer only watches: every emission is guarded by a null check, so with none set nothing extra is allocated, and `SplitTraceFacts` proves that `Split` returns the same segments with and without one over a sweep of tracks. It feeds the local-only [splitter analyzer](../../guides/splitter-analyzer.md) and nothing else.

#### The Unknown state

**Unknown (a live state, never stored).** While a run is going, the state it is in is Unknown at the start of a window and right after a segment closes, until the data decides: movement that lasts the moving-minutes setting makes it a Leg, and a stop inside the Stay diameter that spans a local midnight (and lasts the stay-minutes setting) makes it a Stay.

The GPS fixes collected while Unknown are given their label backdated when it resolves, which is exactly the hysteresis candidate and the backdate of step 3: the results do not change. A stop in the middle of a Leg does not make it Unknown.

If it ends unresolved (the end of the data, or a gap) the existing rules apply: a Leg if it has enough GPS fixes, else dropped. Unknown is never a segment kind: stored and public kinds stay Leg and Stay. Say "Unknown", not "pending", for this state; the analyzer shows it in its own colour.

#### Motion labels with hysteresis

**Motion labels with hysteresis (`LabelMotion`, steps 2 and 3).** Each GPS fix is fast (its speed is above the moving speed) or slow. A change of state needs a candidate that lasts the moving-minutes setting, and the new state then counts from the candidate's first GPS fix:

```mermaid
flowchart TD
    unknown["Unknown: the start of a window, or right after a segment closes (a live state, never stored)"] --> first["The first GPS fix"]
    first --> state{"State going in"}
    state -- Stopped --> fast{"Is this GPS fix fast?"}
    state -- Moving --> slow{"Is this GPS fix slow?"}
    fast -- no --> clearA["No candidate: stay stopped"]
    fast -- yes --> candA["Candidate = the first fast GPS fix of this run"]
    candA --> longA{"Candidate lasted the moving-minutes setting?"}
    longA -- no --> next["Next GPS fix"]
    longA -- yes --> backA["Moving: every GPS fix from the candidate's first one is relabelled moving"]
    slow -- no --> clearB["No candidate: stay moving"]
    slow -- yes --> candB["Candidate = the first slow GPS fix of this run"]
    candB --> longB{"Candidate lasted the moving-minutes setting?"}
    longB -- no --> next
    longB -- yes --> backB["Stopped: every GPS fix from the candidate's first one is relabelled stopped"]
    clearA --> next
    clearB --> next
    backA --> next
    backB --> next
```

Unknown ends when the labels first settle: movement that lasts the moving-minutes setting makes a Leg, and a stop that passes the Stay test of step 5 makes a Stay.

#### The gap rule

**The gap rule (step 4).** A gap is two consecutive accepted GPS fixes further apart than the gap setting. It decides the GPS fix before it and the state going in, never the GPS fix after it, and never ends a segment:

```mermaid
flowchart TD
    pair["Two consecutive accepted GPS fixes"] --> far{"Further apart than the gap setting?"}
    far -- no --> normal["No gap: the normal test below"]
    far -- yes --> avg{"Average speed across the gap above the moving speed?"}
    avg -- no --> still["Sat still, tracker off: the GPS fix before the gap is stopped and the state going in is stopped"]
    avg -- yes --> under["Under way untracked: the GPS fix before the gap is moving and the state going in is moving"]
    still --> reset["The hysteresis candidate is reset"]
    under --> reset
    reset --> own["The GPS fix after the gap is judged on its own speed, its SOG when present, in the normal test"]
    still --> leave["If a fast GPS fix after the gap starts the Leg: the Stay's time runs to that GPS fix, which starts the Leg and is not a member"]
    own --> normal
    normal --> keep["The segment carries on: gapCount and gapSeconds grow, no distance or course across the gap"]
```

#### The shared boundary rule

**The shared boundary rule (step 7a).** A Leg reaches back to the Stay's last GPS fix and on to the next Stay's first, so the step between them is in the Leg. The test is made for each boundary:

```mermaid
flowchart TD
    leg["A Leg of at least the minimum number of its own GPS fixes, next to a Stay"] --> side{"Which side?"}
    side -- "Stay before it" --> a["The Stay's last GPS fix and the Leg's first own GPS fix"]
    side -- "Stay after it" --> b["The Leg's last own GPS fix and the Stay's first GPS fix"]
    a --> within{"Not more than the gap setting apart?"}
    b --> within
    within -- yes --> shared["Shared: the Leg starts or ends at the Stay's GPS fix, which is then in both segments"]
    within -- no --> apart["Not shared: the Leg starts or ends at its own GPS fix"]
```

The Stay's members never change. An example, with GPS fix indexes (the gap setting is 1 hour in these cases):

| Case | Stay | Leg's own GPS fixes | Time from the Stay's last to the Leg's first own | Leg starts at | Why |
|---|---|---|---|---|---|
| Departure | idx 0 to 5 | idx 6 on | 5 minutes | idx 5 | Within the gap setting: shared |
| Departure after a long gap, boat still | idx 0 to 5 | idx 6 on | 2 hours | idx 6 | A gap: not shared; the Stay's end time is idx 6's time (step 5) but idx 6 is not a member |
| Under-way gap | idx 0 to 4 | idx 5 on (idx 5 is the GPS fix before the gap, relabelled moving) | 5 minutes | idx 4 | Within the gap setting: shared, so the Leg starts at the Stay's last GPS fix |
| Arrival | idx 12 on | idx 6 to 11 | 5 minutes | ends at idx 12 | Within the gap setting: the Stay's first GPS fix is shared |

A Leg of fewer own GPS fixes than the minimum is dropped (step 7) and its neighbouring Stays share nothing. The first Leg of a window has no Stay before it to share with.

#### The Owner's end-of-Leg mark

The last Leg stays Open until a later GPS fix arrives (the splitter is clock-free and a gap never ends a segment), so a boat laid up for months still shows an Open Leg and no Stay. **The Owner may end that Leg by hand** (Owner only, no automatic rule; one button on the newest Leg's card, no confirmation step).

- **The mark** is one field on the stored Leg, `Segment.OwnerEndAt`: the time of the Leg's last GPS fix when the Owner pressed the button (a Leg only; a Stay never has it). It ties the mark to the Leg (its id is its start) and to the cut GPS fix. There is no separate store.
- **It is an input to the splitter, which stays pure and clock-free.** `SplitRequest.OwnerCuts` lists the cut times; the processor collects them from the stored Legs that carry the mark (a Reprocess from its start-of-run list, an ordinary run from the stored segments it reads from its restart, the context Leg included). In `SplitRun`, the GPS fix at a cut time is labelled stopped and anchors a Stay candidate **that is a Stay without the stay-minutes and local-midnight tests** (the one exception to "a Stay needs a local midnight", [5.3](#53-the-splitter-legstaysplitter)); the candidate grows by the usual diameter rule over the stopped GPS fixes after it. The GPS fixes before it stay in the Leg, which shares the cut GPS fix with the Stay as it does at any boundary, so it closes there. With no later GPS fix the Stay is the one open segment, with one GPS fix.
- **The Stay it makes** is an ordinary Stay: kind Laid up, source `Owner` (so a Reprocess keeps it, [`SegmentChecks`](../../../Libs/NashaLib/Tracking/Storage/ISegmentStore.cs)), created with `PublicVisible = false` (hidden, fail closed). The Owner shows it with the eye and may change its kind with the Stay kind button (the kind route accepts an open Stay; an Owner kind survives every run and Reprocess). A Laid up Stay counts in no night counter; one the Owner sets to Marina counts.
- **Carry-over.** `KeepOwnerChoices` and `RefreshDerived` keep the stored `OwnerEndAt` as an Owner field, like the flag. A Reprocess is a Process from the oldest GPS fix and re-cuts the same Leg at the same time, so it neither undoes the mark nor the Stay.
- **Applying it.** The route stores the mark and asks for a run at once (`IProcessRequests.RequestPressAsync`, the same call the Stay kind makes). A repeat of the call queues again, so a mark a run missed is healed by pressing the end button again after a reopen, or by Process positions. An open Leg that carries a mark is never resumed from its checkpoint, and counts as work for the run even when no GPS fix is newer (the plan's floor is the Leg's start), so the Leg closes and the Stay appears when that run finishes. A later GPS fix after the cut ends the Stay and starts a new Leg as after any Stay; the marked Leg is then no longer the newest and the button is gone.
- **The route** is `PUT /api/tracking/passages/{segmentId}/owner-end`, body `{ "ended": bool }` (a body without it is refused), one route for both directions: Owner only and checked before the body is read on both hosts (a signed-in role below Owner is told 404, as on the logbook routes; not signed in is 401), `no-store`, body at most `OwnerEndRoutes.MaxRequestBytes`. It takes the run lock (Busy 409 while a run holds it), sets the mark, and only when the store accepted it writes one audit entry (`tracking.leg.end`, field name `ended` or `reopened`, no id or time; a repeat is audited too, a refusal is not), clears the public answer kept on this host and asks for a run. An id that is not a stored Leg is 404; a Leg that is not the newest, or one that already closed by itself, is refused with plain words (400). A repeat changes nothing. `OwnerLegEnd` does the work.
- **Undo** is direct, under the run lock: the route clears the mark, deletes the Stay that starts at the cut time and reopens the Leg (`Open` true, no checkpoint; the next run re-reads it from its start). It is refused unless the Stay is still the newest segment and open.
- **Edge cases** (tested in `OwnerEndFacts`): a Leg with fewer own GPS fixes than `MinLegGpsFixes` is dropped as usual, while the Stay from the cut is kept; a mark on a segment that is not the newest Leg is refused; a repeat of the same call changes nothing.

#### What changes the result

**What changes the result** (the values and ranges are only in the [settings reference](../../guides/settings-reference.md)):

| Tunable | What it does in the splitter | Settings reference |
|---|---|---|
| `MovingSpeedKn` | The speed above which a GPS fix is fast, and the line for a gap's average speed | [row](../../guides/settings-reference.md#nasha-tracking-segments-movingspeedkn) |
| `MovingMinutes` | How long a candidate must last before the state changes | [row](../../guides/settings-reference.md#nasha-tracking-segments-movingminutes) |
| `StayDiameterM` | The largest distance between any two GPS fixes of a Stay candidate | [row](../../guides/settings-reference.md#nasha-tracking-segments-staydiameterm) |
| `StayMinMinutes` | The least time a stop must last to be a Stay candidate | [row](../../guides/settings-reference.md#nasha-tracking-segments-stayminminutes) |
| `GapHours` | What a gap is, which also bounds the shared boundary GPS fix | [row](../../guides/settings-reference.md#nasha-tracking-segments-gaphours) |
| `MaxPlausibleSpeedKn` | The cleaner's speed gate (an outlier is dropped before the splitter sees it) | [row](../../guides/settings-reference.md#nasha-tracking-segments-maxplausiblespeedkn) |
| `MinLegGpsFixes` | The fewest own GPS fixes a Leg needs, or it is dropped | [row](../../guides/settings-reference.md#nasha-tracking-segments-minleggpsfixes) |

The fixed rules are not settings: a Stay must span a local midnight in the zone at its centre (its time runs to the first GPS fix after a sat-still gap, step 5), a GPS fix's speed is its SOG when present and derived from the distance otherwise, and the shared boundary uses the gap setting.

The Process timing settings (`Nasha:Tracking:Process:*`, the chunk span) change when and how a run is done, never what it produces.

Every accepted GPS fix is in at least one Segment, except the GPS fixes of dropped short Legs; a boundary GPS fix between a Stay and a Leg is in both (step 7a replaced the earlier "exactly one Segment" rule). No GPS fix is in one Segment twice.

Distances are haversine on a sphere ([section 10](#10-constants-in-code)), within about 0.5% of the ellipsoid. Limits:

- A boat moving faster than the moving speed for the moving time is a Leg even if it circles in a small area.
- A night whose GPS fixes spread over more than the diameter splits into candidates that may each miss the midnight and so become pauses.
- The step between a Leg and a Stay is in the Leg, but a step across a gap longer than the gap setting is in neither.
- A Leg with gaps reads short.

### 5.4 Running it and the segment store

- `PassageLogProcessor.RunAsync`: read, split, list stored Segments, plan created, updated and unchanged, then with `Apply`: upsert, remove stale, audit (`tracking.segments.compute`, field names `created`, `updated`, `removed`). It is the incremental run of [section 3.5](#35-the-two-ways-to-run-and-the-late-signal), or with `Reprocess` the same chunked run from the oldest GPS fix (`PassageLogProcessor.ReprocessAsync`).
- Segments that the GPS fixes no longer produce are removed on apply (a Process removes only within its own range; a Reprocess removes by id, at the end, what a late GPS fix or a rule change made stale).
- **A Reprocess is a Process that starts at the oldest GPS fix** (Navin, 2026-12-19; replaces the separate Reprocess path of 2026-12-18 and removes review finding C-001): the same chunk loop (`ProcessAsync`, `PlanChunkAsync`), each chunk written before the next, with these differences.
  - **It writes with `SegmentUpsertOptions.RefreshDerived`:** the incoming derived fields replace the stored ones and the Owner's fields are the stored ones. No run can overwrite a hide, a kind or a place the Owner set, whatever the timing, because the store never lets an incoming value replace one of them. The two lists are in the table below.
  - **It goes on from what it wrote itself** (`ReprocessRun`): the store still holds old segments past the chunk, so the next chunk's restart is the last segment the previous chunk wrote (its checkpoint carries on as in a Process), not the newest stored one. A segment it wrote that a later chunk no longer makes (a provisional start moved back) is removed with the stale ones.
  - **It takes one tolerant listing at its start** (`ISegmentStore.ListVisibilityAsync`: an old-shape document still lists, and a flag that is not a boolean reads as hidden) and uses it for the whole run: the spans of the hidden Legs and Stays and of the Owner's kinds and places (so a new segment over a hidden Leg is hidden in every chunk, though the stale hidden Leg is still stored), the loss count, and the ids to delete. Nothing is deleted before the end, so an old hidden Leg's span is known to every later chunk. At the end the listed ids **inside the range the run covered** (the span lies from the oldest GPS fix to the pinned end) that the run did not write, with the ones it wrote and gave up, are deleted by id in one call (`ISegmentStore.DeleteAsync`); a failed delete fails the run.
  - **A Reprocess never deletes a stored segment outside that range** (Navin, 2026-12-19): the database may hold only part of the history (the planned TTL and archive, [position data](position-data.md)), and everything the Owner set on an older segment must stay. A segment that **straddles the oldest GPS fix** (it starts before it) is kept: fail safe. A segment after the pinned end is kept too. **One exception** (Navin, 2026-12-20: "we should not be keeping any old segments after a Reprocess"): a listed document with **no readable start and no readable end** (an unreadable old shape) has no place in time, so it counts as inside the range whenever a range exists: it is counted in the loss warning if it carries an Owner choice, and it is deleted by id at the end unless a new segment has its id (then it is replaced by `RefreshDerived`). It is the one case where a document outside the range can go. **A document with only one readable time** (Navin, 2026-12-20, option A) is judged by what can be read, and kept when in doubt: with only a start it is inside only if the start is from the oldest GPS fix up to the pinned end, with only an end only if the end is (`PassageLogProcessor.IsInside`); one whose readable time is before the oldest GPS fix or after the pinned end is kept. A hidden one is **not** replaced hidden by the overlap rule (no span, nothing to overlap), so the loss text says so. `PassageLogProcessor.InRange` is the one rule; with no GPS fix at all nothing is deleted. There is no memory copy of the Owner's choices to write back, and no `DeleteAllAsync`. The fault matrix and what the old purge-first order showed are in [Reprocess failure matrix](reprocess-failure-matrix.md).
  - **The loss confirmation stays.** Before writing anything, an applied Reprocess that is not confirmed and finds an Owner choice in the listing runs the dry pass (the whole range in one chunk), counts the Owner choices **inside the covered range** that no new segment of the same id carries (hidden Legs and Stays, Owner Stay kinds, Owner places, and unreadable kinds or places, on a document of any id shape, one with no readable start and end included; a choice outside the range is not lost; after the write pass, an Owner choice the dry pass counted as kept that was not written is logged as an error before the delete), and refuses with the validation message if the count is more than 0. A confirmed Reprocess, or one with no Owner choice, reads once. The dry run of a Reprocess reports the same counts, and `Removed` counts only what an apply would delete, and `PreviewHiddenLossAsync` and the card's warning use it.
  - **The late check at the end** (`CountUpToAsync`, section 3.5) runs after the writes. If it fails the Reprocess is **not** failed (review finding C-011): the run says so (`SegmentsRun.LateCheckFailed`) and counts one late GPS fix, the conservative answer, which makes the card ask for another Reprocess. The GPS fixes the Reprocess read are counted once each across the chunks.
- **Owner fields and derived fields** (`Segment`, `SegmentChecks.KeepOwnerChoices`, `SegmentChecks.RefreshDerived`):

| | Fields | Who writes it | Ordinary run (default mode) | Reprocess (`RefreshDerived`) |
|---|---|---|---|---|
| **Owner** | `PublicVisible` (hide), on a Leg and on a Stay | the hide route; the overlap rule hides, never shows; a Stay newly Laid up is hidden | the stored value | the stored value |
| **Owner** | `StayKind` and `StayKindSource` when the source is `Owner` | the kind route | the stored value | the stored value |
| **Owner** | `Place` and `PlaceSource` when the source is `Owner` | the Owner | the stored value | the stored value |
| Derived | start, end, positions, counts, distance, speeds, course, gaps, `Open`, `Checkpoint`, centre, radius | the splitter | incoming | incoming |
| Derived | `StartTimeZone`, `EndTimeZone`, `Country` | the splitter and the lookups | the stored value (judged once) | incoming |
| Derived | a detected `StayKind` (source `Default` or `Detected`), a detected `Place` | the detector and the lookup | the stored value | incoming |

  - A stored document that cannot be read and has the same id as a new segment is replaced in `RefreshDerived` by the incoming derived values with fail-closed Owner values: a flag that cannot be read reads as hidden, a readable Owner kind or place is kept, an unreadable one is dropped (it was counted in the loss warning). An ordinary run throws on such a document (it needs a Reprocess).
  - Hiding by overlap stays: a new Leg over a hidden Leg is hidden (hidden wins), a new Stay over a hidden Stay is hidden, and one over an Owner kind or place takes it (the largest overlap). A stored visible segment that must now be hidden is hidden **in the same write** as the upsert (`SegmentUpsertOptions.HideIds`), so it is never public for a moment.
  - A Stay with another zone after a reprocess keeps its hidden flag and Owner kind by id; if the zone changes whether a Stay exists or where it starts, the overlap rule and the loss confirmation of any reprocess apply (`ReprocessWithAnotherZoneFacts`).
- `ISegmentStore`: `UpsertAsync` writes by id, leaves an identical document alone and, in both modes, **keeps the stored public flag, an Owner-set Stay kind and an Owner-set place**; the default mode also keeps the stored zones, country and detected place, and `SegmentUpsertOptions.RefreshDerived` (a Reprocess only) takes the incoming ones.
  - `SetPublicVisibleAsync` and `SetStayKindAsync` are the only calls that change them (a Stay with no kind reads as Marina, Default; a stored kind or source that is none of the allowed values, or one of the two without the other, fails the read with `InvalidDataException`).
  - `ListAsync` returns Segments overlapping a range, oldest first; `DeleteAsync` removes by id: an id already gone is skipped, and any other answer from the store fails the run (the Cosmos container already threw for throttling and server errors; only "already gone" was skipped silently before, so review R-017 was mostly a no-op there, and the explicit check is a guard).
- A corrupt document throws `InvalidDataException` naming the document and field.
- **How a Reprocess runs** (`PassageLogProcessor.ReprocessAsync`):

```mermaid
flowchart TD
    start["tracking process --reprocess --apply, or the Reprocess button"] --> list["List every stored segment's id, flag, Stay kind, place and span, tolerantly (once)"]
    list --> stake{"Any Owner choice, and not confirmed?"}
    stake -- yes --> dry["Dry pass: split everything, count the Owner choices inside the covered range that no new segment of the same id carries"]
    dry --> ask{"Any lost?"}
    ask -- yes --> refuse["Refuse before writing; the dry run lists the counts"]
    ask -- no --> chunk
    stake -- no --> chunk["Chunk: read the next stretch of GPS fixes, from the oldest GPS fix"]
    chunk --> split["Split; a new Leg over a hidden span is hidden, a new Stay over an Owner span takes it"]
    split --> write["Upsert the chunk with RefreshDerived: derived fields written, the Owner's fields kept, hidden ids hidden in the same write"]
    write --> more{"More GPS fixes before the pinned end?"}
    more -- yes --> carry["The next chunk restarts at the last segment this run wrote"]
    carry --> chunk
    more -- no --> stale["Once: delete by id the listed ids inside the covered range (and any with no readable start and end) that this run did not write; never one with a readable time outside it"]
    stale --> late["Count the late GPS fixes; a failed count is reported, never fails the run"]
```

- Output (CLI) is counts, the longest and shortest duration and a `Took` line, never a position.

### 5.5 Who may read Segments

Moved to [GPS fix serving §3.1](gps-fix-serving.md#31-the-request-and-the-roles).

### 5.6 The segments API

Moved to [GPS fix serving §3](gps-fix-serving.md#3-the-crew-segments-api): the paging cursor, `olderStay`, `legsOlder`, the cap, explicit ranges, the track of each Leg and its limits.

### 5.7 Tests of the passage log

- `OwnerEndFacts`: the Owner's end-of-Leg mark: the splitter's cut (no midnight, a Leg with fewer GPS fixes than the minimum, a later GPS fix), a run and a Reprocess after the mark, undo, a repeat, a Leg that is not the newest or already closed, a long checkpointed Leg ending at the last GPS fix (run, Reprocess, later GPS fixes, undo), both stores, and the route (404 below Owner, audit, no audit and no held lock on a refusal, Busy, a failed audit that is loud but follows the change); `ProcessModesFacts` checks that the route's queued run makes the Stay with no new GPS fix.
- `LegStaySplitterFacts`:
  - a synthetic trip of 13 Legs and 13 Stays with and without speed over ground
  - a Stay at exactly the minimum time and just inside and outside the radius
  - a missing GPS fix
  - a spike and a dip
  - a jump over the speed gate
  - gaps inside a Stay
  - between places and exactly the gap hours
  - unordered and duplicate GPS fixes
  - one GPS fix
  - an open last segment
  - determinism
  - the antimeridian
  - a daylight saving change both ways (`ALocalMidnightIsFoundAcrossDaylightSavingChanges`)
  - and a seeded random check that Segments cover every accepted GPS fix and never overlap.
- `SegmentStoreContract` (memory, Cosmos over the fake, Sqlite), `SegmentDocumentFacts`.
- `PassageLogProcessorFacts` (dry run, apply, rerun, reprocess, audit, options), `IncrementalPassageLogFacts`, `PassageVisibilityOverlapFacts`, `ReprocessWithAnotherZoneFacts`, `SplitTraceFacts`.
- The catalog default equals the options default (`SettingsCatalogFacts.CatalogDefaultsMatchTheOptionsDefaults`) and every wired key has a registered consumer.

### 5.8 Libraries considered

Checked on 2026-12-10, before the splitter was written; the choices are what the code does today.

| Need | Chosen | Not chosen, and why |
|---|---|---|
| Time zone of a position (nights by the boat's local midnight) | **GeoTimeZone** (MIT, offline data), used by `SegmentZones` | None; it is the one geo package the processing references. |
| Stay-point detection | Our own `MarkStays` in `Domain` (Li et al. 2008, with a diameter) | No maintained .NET library exists; the known tools are Python (MovingPandas, scikit-mobility). |
| Track simplification and length | Our own Douglas-Peucker and great-circle length in `TrackSimplifier` and `ArcDistance` | NetTopologySuite simplifies bare geometry and would drop each GPS fix's time, and its lengths are planar, so not nautical miles. The NuGet `GeographicLib` is the C++ build, not a .NET API. |
| Smoothing and outliers | A speed gate in `PositionLogCleaner` | A filter (Math.NET Numerics) only if the gate proves too weak. |
| Place names and countries | GeoNames in a PMTiles file ([basemap and places](../mapping/basemap-and-places.md)) | A hosted geocoder (Nominatim forbids bulk use, and a third party would see every position) and a hand-made places registry. |
| Wind and waves (later) | Open-Meteo Marine and Archive (ERA5) behind a conditions seam, not built | NOAA WaveWatch III and GFS (GRIB2, no good .NET reader) and Copernicus ERA5 (account, queued downloads). Not tried: the sandbox blocks the Open-Meteo hosts, so Navin must allow them for a check. |

## 6. The public passages, computed at request time

Moved: the source and its inputs to [GPS fix privacy §4](gps-fix-privacy.md#4-the-public-source-one-door-and-its-inputs), the rules to [GPS fix privacy §5](gps-fix-privacy.md#5-the-rules-in-the-order-the-builder-applies-them), the endpoint to [GPS fix serving §5](gps-fix-serving.md#5-the-anonymous-passages-endpoint).

### 6.1 Inputs

Moved to [GPS fix privacy §4.2](gps-fix-privacy.md#42-inputs).

### 6.2 The rules, in the order the builder applies them

Moved to [GPS fix privacy §5](gps-fix-privacy.md#5-the-rules-in-the-order-the-builder-applies-them).

### 6.3 Zone trimming (`ZoneTrimmer`)

Moved to [GPS fix privacy §6](gps-fix-privacy.md#6-zone-trimming-zonetrimmer).

### 6.4 The answer (nothing is stored)

Moved to [GPS fix serving §5.1](gps-fix-serving.md#51-the-answer).

### 6.5 What changes the answer, and when

Moved to [GPS fix privacy §10](gps-fix-privacy.md#10-what-changes-the-answer-and-when).

### 6.6 The anonymous endpoint

Moved to [GPS fix serving §5](gps-fix-serving.md#5-the-anonymous-passages-endpoint) (the request path, the rate limit, the caches, the cache header, errors); the clear rules that keep a hide immediate are in [GPS fix privacy §10](gps-fix-privacy.md#10-what-changes-the-answer-and-when).

### 6.7 No command

Moved to [GPS fix serving §5.7](gps-fix-serving.md#57-no-command).

### 6.8 The rules-off mode (delay 0)

Moved to [GPS fix privacy §8](gps-fix-privacy.md#8-the-rules-off-mode-delay-0).

### 6.9 Hiding a passage

Moved to [GPS fix privacy §9](gps-fix-privacy.md#9-hiding-a-passage).

### 6.10 Stays in the public answer

Moved to [GPS fix privacy §7](gps-fix-privacy.md#7-stays-in-the-public-answer).

## 7. Step 2, the lifetime stats

[`LifetimeStatsProcessor`](../../../Libs/NashaLib/Tracking/Stats/LifetimeStatsProcessor.cs) and [`LifetimeStatsCalculator`](../../../Libs/NashaLib/Tracking/Domain/LifetimeStatsCalculator.cs).

### 7.1 What is counted

- Eight counters: miles sailed, passages, nights at anchor, nights on moorings, nights in marinas, **nights on passage**, **days sailed**, countries visited.
  - **Nights on passage** (`nightsOnPassage`) are the local midnights between the start and the end of every stored Leg that starts at or after `Since` (the open Leg and a hidden one too, live like the miles), in the Leg's stored `StartTimeZone`, by the same rule as a Stay's nights (`LegStaySplitter.LocalMidnightsBetween`).
  - For a passage through several zones this is approximate by at most one night per zone change, and the ship's clocks are not modelled.
- **Days sailed** (`daysSailed`): the distinct local calendar dates (yyyy-MM-dd) from the start date to the end date, inclusive, of every stored Leg that starts at or after `Since` (open and hidden Legs included), each in the Leg's stored `StartTimeZone` with the nights' fallback, counted once across all Legs (`LifetimeStatsCalculator`). Public stats response field `daysSailed`, no site UI yet.
- **Every counter is measured from the stored segments.** **Countries visited** (`countriesVisited`) is the number of distinct non-null stored countries over every stored Stay that starts at or after `Since` (its country, from its centre); a Leg has no country and counts nothing, so a country the boat only sailed through adds nothing.
  - An open and a hidden Stay count, and a Stay with no stored country counts for nothing until a Reprocess fills it (the counter reads 0 until the production Reprocess has run).
  - The endpoint answers zeros while no record is stored.
- **The miles come from the stored Segments only**: the sum of `DistanceM` of **every Leg segment, the open one included, that starts at or after `Since`**, rounded to 0.1 nm. Stays add no miles. The open Leg's distance runs to the newest processed GPS fix, so the miles tick up while the boat sails.
- **A passage is one Leg**: the count of the same Leg segments, with the same rule. A Stay needs a local midnight, so a Leg is a journey with no night in it; the where-we-are page already shows each Leg as a passage.
- **The nights come from the stored Stays only**: a night is a local midnight in **the Stay's own stored zone** inside the Stay's closed span from its start to its end.
  - The zone is `StartTimeZone`; an older document without one is derived from its centre with the same lookup, and one the lookup cannot answer counts in UTC.
  - The midnights come from `LegStaySplitter.LocalMidnightsBetween`, which uses the splitter's own midnight rule, so daylight saving and a skipped midnight behave alike.
  - The counters never read the boat time zone setting, so a changed setting changes no counter.
  - A Stay spanning three midnights is three nights, and one that ends or starts exactly at 00:00 counts that midnight. **Every stored Stay that starts at or after `Since` counts**, the open one, a hidden one and one inside a privacy zone included, summed by kind into nights at anchor, on a mooring and in a marina.
  - A Stay with no kind is a Marina. A change of kind is recounted by the run that `PUT /api/tracking/stays/{segmentId}/kind` asks for through the process-request queue ([section 3.5](#35-the-two-ways-to-run-and-the-late-signal)).
- The stats apply no zones and no hold-back: distance sailed inside a privacy zone or on a Leg the public page holds back **counts** (true miles). There is no delay: the miles are live.
- The processor and the calculator take nothing from the public passages (a test fails if a public-passages type appears in them).
- A straight line between GPS fixes cuts corners: expect a few percent low on a winding track, never high.

### 7.2 Live, no delay

- The stats have **no cutoff**: the public delay, the rules-off switch, the zones and the hold-back play no part, and no time is rounded. The record is as fresh as the last step 2 (it runs after every processing run).
- The processor lists the stored Segments (the stats step is always a full recount of them: small data, so it cannot drift; it reads every stored segment, [section 3.5](#35-the-two-ways-to-run-and-the-late-signal)). It reads the newest GPS fixes only to print the freshness line for a person at the command line; the queue's recount reads none.
- No public setting is read: the delay, the zones, the hold-back and the public passages do not matter to it.
- With `Apply`: upsert, then one audit entry with the changed counter names (`stats.lifetime.compute`). The actor is required.

### 7.3 The record and the endpoint

- **The record:** `lifetime-stats:<vessel>` in the `logbook` container (`type: lifetime-stats`, partition `/vesselId`, dates as UTC epoch milliseconds; readers refuse ISO text). Interface `ILifetimeStatsStore`: `InMemoryLifetimeStatsStore` (Local default) and `CosmosLifetimeStatsStore` over `ILogbookDocuments`, which serves both Cosmos and the Sqlite file. `NashaApp logbook verify` knows the type.
- Fields: `MilesSailedNm`, `Passages`, `NightsAtAnchor`, `NightsOnMooring`, `NightsInMarina`, `NightsOnPassage`, `DaysSailed`, `CountriesVisited` (the eight counters, named in `LifetimeCounters`), `Since` (**whole UTC days only**) and `ComputedAt`.
  - **The record has no stamp and does not depend on the public record, so it can be newer or older than the public page** (it moves only when step 2 runs).
  - A record stored before a counter existed reads 0 for it until the next recount. No record is stored until the first recount; the endpoint then answers zeros.
  - `SameResultAs` ignores `ComputedAt`, so running it twice with the same GPS fixes changes only `ComputedAt`.
- `Nasha:Stats:Since` is the start of "lifetime"; UTC only, validated at startup ([reference](../../guides/settings-reference.md#nasha-stats-since)), read through `LifetimeStatsOptions`.
- **The endpoint** (`GET /api/stats/lifetime`: shape, rate limit, cache) moved to [GPS fix serving §6](gps-fix-serving.md#6-the-lifetime-stats-endpoint).

### 7.4 Running it by hand

`NashaApp tracking stats [--vessel nasha] [--apply] --env local|prod`.

- A dry run unless `--apply`; prod needs the usual typed confirmation and owner sign-in.
  - It reads the stored Leg segments and the newest GPS fixes (for the freshness line), prints the aggregates, the number of Legs read, the segments' freshness (`Segments last built through <time>`, with a warning when the newest GPS fix is later, so a run on old segments is visible) and the record id, and ends with `Took ...`.
- `--apply` runs the stats step only, under the run lock (source Cli; a live run gives a Busy refusal and nothing is written; a dry run takes no lock), upserts the record and writes one audit entry (`stats.lifetime.compute`, counter names only, with `source:cli` first).
  - The actor is the real one: `owner:<Entra object id>` on prod (the id the owner sign-in check verified; no verified sign-in, nothing is written) and `local:<user name>` locally.
- The processing run (queued after new positions, or the Process button) runs it as step 2, so it normally needs no hand run. Run alone it reads the Segments as last stored: if new GPS fixes have not been processed yet, the miles do not include them.

### 7.5 Definitions, accuracy and what is not built

- A **Stay** is a stretch where the boat stays in one place (anchored, on a mooring or in a marina); a **night** is counted by its kind. A **Laid up** Stay (a boat left for a long time) counts in none of the three night counters and has no counter of its own.
- **Days sailed:** a one-night passage touches 2 dates and a 45-day passage 46; dates from different zones are compared as plain calendar dates, and two Legs on one day count once.
- **Countries visited:** a territory is its own country (Puerto Rico, the British Virgin Islands and Turks and Caicos each count once); the country of a Stay is that of the nearest GeoNames place ([5.3 item 6](#53-the-splitter-legstaysplitter)); the counter reads only the stored codes.
  - By Navin's answer of 2026-12-12 it counts the open Stay too, so the count rises as soon as the boat's current Stay is in a new country (a coarse live fact shown as a number only; the country itself is never served).
- **Live, no cutoff**: no count is cut by the delay or by the current Stay, so a count that includes a Stay in progress shows that Stay as it stands. A night counts when its midnight has passed, which no delay hides.
- **Accuracy we accept:** a straight line between GPS fixes cuts corners, so with sparse GPS fixes the miles read low, never high (a few percent on a winding coastal track); haversine is within about 0.5% of the ellipsoid. Good enough for a public headline.
- **Not built:** manual overrides and editing of Stays; corrections will come as an edit on the Stays that the counters then count from. limit 1 (the boat's clock) is in [GPS fix privacy §13](gps-fix-privacy.md#13-known-limits).
- Tests: `LifetimeStatsCalculatorFacts`, `LifetimeStatsProcessorFacts`, `LifetimeStatsStoreContract`, `StayNightFacts`, `StatsApiFacts`; site `lib/lifetime-stats.test.ts`, `lib/stat-items.test.ts`, `dist-tests/lifetime-stats.test.ts`.

## 8. Who sees what

Moved to [GPS fix serving §2](gps-fix-serving.md#2-who-may-call-what) (the table of who may call what, and where the role check is).

## 9. Settings

Defaults, ranges and units are in the [settings reference](../../guides/settings-reference.md); this table says what each does and where it is read.
The label is the text the settings page shows.

| Setting key | Label on the page | What it does | Step | Read in code |
|---|---|---|---|---|

| [`Nasha:Tracking:Segments:MaxPlausibleSpeedKn`](../../guides/settings-reference.md#nasha-tracking-segments-maxplausiblespeedkn) | Speed gate | The cleaner's speed gate ([section 5.2](#52-cleaning-positionlogcleaner)) | 1, 2, API | `PositionLogCleaner` via `SegmentOptions` |
| [`Nasha:Tracking:Segments:GapHours`](../../guides/settings-reference.md#nasha-tracking-segments-gaphours) | Gap between GPS fixes | What a gap is ([section 5.3](#53-the-splitter-legstaysplitter)); a gap never ends a segment. | 1, 2 | `LegStaySplitter`, `PositionLogCleaner` |
| [`Nasha:Tracking:Segments:MovingSpeedKn`](../../guides/settings-reference.md#nasha-tracking-segments-movingspeedkn) | Moving speed | Underway versus stopped | 1 | `LegStaySplitter.LabelMotion` |
| [`Nasha:Tracking:Segments:MovingMinutes`](../../guides/settings-reference.md#nasha-tracking-segments-movingminutes) | Time to change state | Hysteresis | 1 | `LegStaySplitter.LabelMotion` |
| [`Nasha:Tracking:Segments:StayMinMinutes`](../../guides/settings-reference.md#nasha-tracking-segments-stayminminutes) | Shortest stay | The least a stop must last to be a candidate | 1 | `LegStaySplitter.MarkStays` |
| [`Nasha:Tracking:Segments:StayDiameterM`](../../guides/settings-reference.md#nasha-tracking-segments-staydiameterm) | Stay diameter | Largest distance between any two GPS fixes of a candidate | 1 | `LegStaySplitter.FitsDiameter` |
| [`Nasha:Tracking:Segments:MinLegGpsFixes`](../../guides/settings-reference.md#nasha-tracking-segments-minleggpsfixes) | Fewest GPS fixes in a leg | Shorter Legs are dropped | 1 | `LegStaySplitter.SplitRun` |
| [`Nasha:Tracking:Process:DelayMinutes`](../../guides/settings-reference.md#nasha-tracking-process-delayminutes) | Wait after new positions | The queue message's visibility delay (and of a message put back). A Stay kind change does not wait for it ([section 3.2](#32-the-run-service)). | run | `ProcessRequests`, `ProcessRequestHandler` |
| [`Nasha:Stats:Since`](../../guides/settings-reference.md#nasha-stats-since) | Count lifetime stats from | Start of "lifetime"; also the public builder's earliest GPS fix | 2, public | `LifetimeStatsOptions` |
| [`Nasha:Logbook:BoatTimeZone`](../../guides/settings-reference.md#nasha-logbook-boattimezone) | Boat time zone | The zone the site shows crew times in; set by the system from the last valid GPS fix a run handled, not by a person. For the splitter it is only the fallback when no zone can be found from a position; the splitter and the counters no longer depend on it, so changing it re-judges nothing. | display, 1 (fallback) | `LogbookOptions`, `LegStaySplitter.Split` |

The segments API limits (`ApiMaxRangeDays`, `ApiMaxSegments`) and the rate limit are in [GPS fix serving §10](gps-fix-serving.md#10-settings-of-serving); the public delay, the hold-back and the privacy zones are in [GPS fix privacy §14](gps-fix-privacy.md#14-settings-of-privacy).

**In the catalog but not used by GPS fix processing today:** `Nasha:Tracking:PollMinutes`, `Nasha:Tracking:FastStoreDays`, `Nasha:Public:PassageVisibility`, `AisReminder`. See each entry's wired state in the reference.
The basemap settings (`Nasha:Basemap:*`) affect how the map loads, not how GPS fixes are processed.
A stored value replaces the appsettings one; the public source and `tracking stats` reload settings (the settings reader's cache) on every run or request ([settings guide](../settings/settings.md)).

## 10. Constants in code

These are **not** catalog settings; their values live here and nowhere else.
Changing one needs a code change.
The constants of the public rules are in [GPS fix privacy §15](gps-fix-privacy.md#15-constants-of-privacy), those of the API (page size, point and GPS fix limits, cache lifetimes) in [GPS fix serving §11](gps-fix-serving.md#11-constants-of-serving).

| Constant | Value | Where | Why |
|---|---|---|---|

| Earth radius | 6,371,008.8 m | `TrackSimplifier`, `ArcDistance` | One constant for every distance (haversine) |
| `PositionLogCleaner.MetresPerSecondPerKnot` | 1852/3600 | `PositionLogCleaner.cs` | Unit |
| `LifetimeStatsCalculator.MetresPerNauticalMile` | 1852 | `LifetimeStatsCalculator.cs` | Unit |
| `GpsFix.MaxFutureSkew` | see [position data](position-data.md) | `GpsFix.cs` | Ingest leaves out a GPS fix this far ahead |
| `GpsFixIngest.ChunkSize` | 2,000 | `GpsFixIngest.cs` | GPS fixes per store call |
| `GpsFixIngest.MaxRawPayloadBytes` | 64 MiB | same | Largest raw payload |
| Cosmos GPS fix store limits (batch operations 100, 1.5 MB, 6 throttle retries, 8 partitions) | see [position data §6](position-data.md#6-the-stores) | `CosmosGpsFixStore` | Throughput |
| `PassageLogProcessor.ReadWindow` | 31 days | `PassageLogProcessor.cs` | The span of one chunk; bounds memory; no effect on results |
| `GpsFixReads.Window` | 3 days | `GpsFixReads.cs` | The span of one GPS fix query, so no query runs long between two lease renewals; no effect on results |
| `ProcessOptions.LeaseSeconds` | 60 seconds | `ProcessOptions.cs` | The run lock's lease; renewed after every successful operation; not a setting |
| `LeasedCalls.SliceSize` | 100 segments | `LeasedStores.cs` | Segments written or deleted in one call before a renewal |
| `ProcessRunner.LockAttempts`, `Cosmos*Store.MaxWriteAttempts` | 3 | `ProcessRunner.cs`, the Cosmos stores | ETag retry counts |
| `ProcessRequestHandler.MaxAttempts` and `maxDequeueCount` | 3 | `ProcessRequestHandler.cs`, `Webs/NashaFn/host.json` | Must match |
| Functions timeout | 10 minutes | `Webs/NashaFn/host.json` (`functionTimeout`) | App-wide (no per-function timeout in the isolated worker); nothing stops a run before it; the lease (60 seconds, renewed) is independent of it. |
| Course guard | 1e-6 m | `LegStaySplitter.Measure` | A course is not reported below it |
| Process queue names | `process-requests`, `process-requests-poison` | `AzureProcessQueue` | Infrastructure names |

## 11. Known limits and what this protects

The privacy limits (limits 1 to 7, the cache windows, a Leg vanishing when the boat returns, the kind being public and unverified) moved to [GPS fix privacy §13](gps-fix-privacy.md#13-known-limits); the limits of the API to [GPS fix serving §12](gps-fix-serving.md#12-known-limits-of-serving).
What is left is the processing side, in plain words:

- **The lifetime stats record has no stamp** ([section 7.3](#73-the-record-and-the-endpoint)): a change to the delay, zones or hold-back never changes the miles.
- The live Cosmos containers were not exercised by the tests (fakes and Sqlite); nothing here has been proven against production data.
- A hand run has no time budget either; it renews its lease like any run, so it keeps its lock however long it takes. A hand run that hangs for 60 seconds loses it, and then stops at its next renewal.
- A Leg's start and end zones are stored, and a crossing into another zone shows as different `StartTimeZone` and `EndTimeZone`; the Stay's zone is the one at its centre. In open water the lookup answers with a fixed-offset `Etc/GMT` zone, so a midnight there is where the offset puts it, not where the ship's clocks were.
- **A live run can be a few minutes off near a stop or start** until a Reprocess ([3.5](#35-the-two-ways-to-run-and-the-late-signal)).
- **Late GPS fixes are not reprocessed** by Process positions; a Reprocess takes them in ([3.5](#35-the-two-ways-to-run-and-the-late-signal)).
- **A Stay needs a local midnight:** a night whose GPS fixes spread over more than the diameter splits into candidates that may each miss the midnight and so become pauses; a boat that circles in a small area at speed is a Leg ([5.3](#53-the-splitter-legstaysplitter)).

## 12. Operations

| I want to | Run | Notes |
|---|---|---|
| Check the Legs and Stays | `NashaApp tracking process --env local` | Dry run; prints counts. Compare with what you remember. |
| Store them | `NashaApp tracking process --apply [--env prod]` | Processes what is unprocessed in one run that goes to the end. `--reprocess` works every segment out again, writes them and then removes the stale ones (keeps hidden Legs hidden by id; with hidden Legs that no longer match the dry run prints a WARNING and `--apply` accepts it, [GPS fix privacy §9](gps-fix-privacy.md#9-hiding-a-passage)); it is the only way to take in late GPS fixes and the only run that derives a stored zone again. A rule or zone change applies forward only, so a reprocess is optional. Prod: `--env prod`, owner sign-in, typed `prod`. |
| Refresh the lifetime miles | `NashaApp tracking stats --apply --env prod` | After step 1. |
| Do both in order, with the lock | the **Process positions** button on the settings page (Owner) | `Reprocess` asks first, and asks a second time with the count when hidden passages would lose their Leg id ([GPS fix privacy §9](gps-fix-privacy.md#9-hiding-a-passage)). The same service as the queue. |
| Wait for it | nothing | New positions queue one run after the process delay. |

- Order when running by hand: step 1, step 2.
- After a deploy that changes a rule: the public passages change at once; the miles are stale until the processing run (or step 2 by hand) runs.
- **Deploying a splitter rule change needs one Reprocess**: the zones, countries and shared boundary GPS fixes are filled in only by a Reprocess. The Countries visited counter reads 0 until a Reprocess fills the countries.
- A Stay kind that does not move the counters: look at the Process card's last summary first (a failed step names itself), then [when processing is stuck](#when-processing-is-stuck).
- Stuck, poisoned or a lost flag: [when processing is stuck](#when-processing-is-stuck).
- Where each command runs and how the queue differs locally: [section 3.3](#33-where-each-part-runs).
- Using the commands in detail: the CLI help of each verb and the notes below.

**`NashaApp tracking process [--apply] [--reprocess] [--vessel] [--env]`.** `PassageLogProcessor` processes the GPS fixes newer than the newest stored segment (or, with `--reprocess`, the whole position log): it splits them, compares with what is stored and, with `--apply`, upserts and then removes stale Segments, then writes one audit entry `tracking.segments.compute` (field names `created`, `updated`, `removed`; counts only).

A run by hand writes that one entry only, with you as the actor and the field `source:cli` (and `reprocess`) first. How it works and the reprocess rule: [section 5.4](#54-running-it-and-the-segment-store).

- A dry run is the default; the production guard (`--env prod`, typed `prod`, owner sign-in) applies to `--apply`. Output is counts, the longest and shortest duration, the run's pinned end (`Processed up to: 2026-12-30T14:05:09Z`, UTC, the same on a dry run and an apply; left out when there is no GPS fix) and a `Took` line, never a position.
- A threshold or zone change shows in the stored segments after a Reprocess: an ordinary run never refuses stored segments for how they were built. After a deploy no reprocess is needed.
- Process positions (the queue, the button and this verb without `--reprocess`) handles only what is unprocessed and **never reprocesses GPS fixes that arrive older than the newest segment** (the Process card and the import say how many and tell you to reprocess); `--reprocess` removes every stored segment first and is the only run that reads all history and derives a stored zone again.
- **A reprocess keeps the Owner's hidden Legs hidden by Leg id**; the dry run prints how many hidden passages have no matching Leg as a WARNING and `--apply --reprocess` accepts it ([GPS fix privacy §9](gps-fix-privacy.md#9-hiding-a-passage)).
- By hand it keeps going by itself: when a loop stops at the time margin it takes the lock again and continues from what is unprocessed, printing one line of counts per loop ("Loop 3: 4 chunks, 2,310 GPS fixes processed, 6 segments written, more left, 41 s so far") and ending with "Done in 5 loops, nothing left to process" ([section 3.3](#33-where-each-part-runs)).
- `NashaApp tracking stats`: [section 7.4](#74-running-it-by-hand).

### When processing is stuck

Run the commands with `--env prod` only after the production guard (Owner sign-in, typed `prod`).

| Sign | Likely cause | What to do |
|---|---|---|
| New positions are stored, the Legs are old, nothing runs | The `requested` flag is set but its queue message is gone, or the function app is not running | Steps 3 and 4 below |
| A hand run, or the queue, answers "Processing is already running for this vessel" for longer than a minute | A run crashed holding the lock | Wait for the lease (60 seconds after its last renewal, `ProcessOptions.LeaseSeconds`): the next run takes over and writes the audit entry `tracking.process.takeover`. The Process button never answers this: it queues anyway ([section 3.7](#37-the-process-positions-card-and-its-routes)) |
| The alert `svnasha-process-poison-alert` fired | A queued request failed all its attempts (`MaxAttempts`, matching `maxDequeueCount` in `host.json`) and sits in `process-requests-poison`; or a Reprocess failed and was aborted (it is **not** retried and leaves no poison message, only the log line and the card's failure) | Steps 1 and 2 |
| The public page is empty | Not a processing fault: the answer is computed per request | [GPS fix privacy section 10](gps-fix-privacy.md#10-what-changes-the-answer-and-when) (no zone with the rules on, a reprocessed log, the delay) and [GPS fix serving section 5](gps-fix-serving.md#5-the-anonymous-passages-endpoint) (the caches) |

1. **Read the failure.** Application Insights, `traces | where message has "ProcessRequestPoisoned"` (vessel and step, counts only), and the last summary: the Process card, or the run record `tracking-run:nasha` in the `logbook` container.
2. **Resolve the cause, then re-run.**
   - If the data looks wrong near a stop or start, or a run keeps failing: `NashaApp tracking process --apply --reprocess --env prod` (a person, never the queue).
     - Run the dry run first (`--reprocess` without `--apply`): when hidden passages would have no matching Leg it prints a WARNING with the count, and `--apply` accepts it (a Leg over the same time is hidden in its place, but not when the stored passage's time could not be read; check the passages afterwards, [GPS fix privacy section 9](gps-fix-privacy.md#9-hiding-a-passage)).
   - Or press the Process button, or run the steps by hand (step 5).
   - A Reprocess that failed shows once on the card (`reprocessFailure`); acknowledge it there, then resolve the cause and press Reprocess again.
3. **Clear the poison messages** once the cause is fixed: Azure portal, `svnashastorage`, Queues, `process-requests-poison`; or `az storage message clear --queue-name process-requests-poison --account-name svnashastorage --auth-mode login`.
4. **The flag is set but nothing is queued.** The `requested` flag blocks new requests, so a lost message stops processing.
   - Check the queue first: `az storage queue list --account-name svnashastorage --auth-mode login`. A queue run clears `requested` when it takes the lock; a hand run does not, so after step 5 the next new GPS fix would find the flag set and do nothing.
   - Press the Process button once (it has its own `PressRequested` flag, so it queues even while `requested` is set, and the queue run clears both), or set `requested` to false in the run record.
5. **Run the steps by hand, in this order:**
   ```bash
   NashaApp tracking process --apply --env prod   # step 1, the passage log (add --reprocess after a rule or setting change)
   NashaApp tracking stats --apply --env prod     # step 2, the lifetime stats
   ```
   Each prints counts and a `Took` line, never a position.
6. **After a deploy**, `what-if` does not show app settings, so check the queue settings: `az functionapp config appsettings list -n svnasha-fn -g svnasha-rg --subscription sub-free --query "[?starts_with(name,'NashaQueue') || name=='Nasha__Storage__QueueEndpoint'].name" -o tsv`. Deploy the Bicep before publishing the API, as in the [deploy runbook](../../guides/deploy.md).

## 13. Code map

All paths under `Libs/NashaLib/Tracking/` unless noted; tests under `Tests/NashaLib.Tests/Tracking/` unless noted.

| Class | File | Responsibility | Tests |
|---|---|---|---|
| `GpsFixIngest`, `IGpsFixIngest` | `Ingest/GpsFixIngest.cs` | The one ingest door | `GpsFixIngestFacts`, `PushSourceIngestFacts` |
| `GpsFix` | `Domain/GpsFix.cs` | The GPS fix and its checks | `GpsFixFacts` |
| `IGpsFixStore` and its Cosmos, Sqlite, memory stores | `Storage/` | Store and read GPS fixes | `GpsFixStoreContract`, `CosmosGpsFixStoreFacts` |
| `ProcessRequests`, `ProcessRequestHandler` | `Process/` | The flag, the message (`RequestAsync` after the delay, `RequestPressAsync` at once), the handler | `ProcessRunFacts` |
| `ProcessRunner` | `Process/ProcessRunner.cs` | Lock, lease and its renewal, audit, the two steps | `ProcessRunFacts`, `Hosts/ProcessHostFacts` |
| `PositionLogCleaner` | `Domain/PositionLogCleaner.cs` | Cleaning and the speed gate | `LegStaySplitterFacts` |
| `LegStaySplitter` | `Domain/LegStaySplitter.cs` | Legs, Stays, metrics | `LegStaySplitterFacts` |
| `PassageLogProcessor` | `Stats/PassageLogProcessor.cs` | Step 1 | `PassageLogProcessorFacts` |
| `ISegmentStore` and stores | `Storage/` | Segment documents, including the public flag (`SetPublicVisibleAsync`, `ListVisibilityAsync`) and the Stay kind (`SetStayKindAsync`) | `SegmentStoreContract`, `SegmentDocumentFacts`, `StayKindFacts` |
| `StayKindDetector` | `Domain/StayKindDetector.cs` | The kind guess | `StayKindFacts` |
| `StayChoices` | `Stats/StayChoices.cs` | The spans of the Owner's hides, kinds and places a new segment inherits by overlap, and the loss counts | `StayKindFacts`, `PassageLogProcessorFacts` |
| `GpsFixReads` | `Stats/GpsFixReads.cs` | Window and newest-GPS-fix reads | `GpsFixReadsFacts` |
| `LifetimeStatsProcessor`, `LifetimeStatsCalculator` | `Stats/`, `Domain/` | Step 2 | `LifetimeStatsProcessorFacts`, `LifetimeStatsCalculatorFacts` |
| `ProcessApi` (`Libs/NashaApi/Tracking/`) | `ProcessApi.cs` | The Process button's routes | `Hosts/ProcessHostFacts` |
| `ProcessRequestsFunction` (`Webs/NashaFn/Apis/Queue/`), `LocalProcessWorker` (`Libs/NashaApi/Common/`) | | The queue consumers | `ProcessRunFacts`, `Hosts/ProcessHostFacts` |
| `TrackingCommands`, `ProcessCommand`, `StatsCommand`, `ImportGarminCommand` | `Commands/` | The CLI verbs | `PassageLogProcessorFacts`, `ImportGarminFacts` |

The code of the serving side (`SegmentsApi`, `PublicPassagesApi`, `StatsApi`, `RoleGuard`) is in [GPS fix serving §14](gps-fix-serving.md#14-tests-and-code-map); the public rules (`PublicPassagesBuilder`, `ZoneTrimmer`, `PublicPassageSource`, the hide and kind routes) in [GPS fix privacy §18](gps-fix-privacy.md#18-code-map).

## 14. Changes in flight (not built)

Nothing here is current behaviour.
The delay in minutes with 0 meaning rules off is **built** and described in [GPS fix privacy §8](gps-fix-privacy.md#8-the-rules-off-mode-delay-0), [GPS fix privacy §10](gps-fix-privacy.md#10-what-changes-the-answer-and-when), [section 7.2](#72-live-no-delay) and [section 9](#9-settings).

**Built (2026-12-12, not deployed):** Stay kinds, the Owner's kind route, public Stays and the night counters by kind, and one Where we are view for crew and public. Open: a detector for Mooring (Laid up, Marina and Anchor are guessed); Stays in the season timelapse.

**Planned, not built** (feature entries: [Passage log](../../features.md#passage-log), [Stats page](../../features.md#stats-page)):

- **Stay kind from the boat:** the boat's own `navigation.state` (anchored, moored) overrides the detector's guess once Signal K data arrives.
- **Conditions per Leg:** wind and waves sampled along a Leg's track and stored with their source, so a measured value and a reanalysis value can sit side by side; the boat's own sensors are preferred over a reanalysis. Speed, wind and engine hours per Leg come with it.
- **People and photos on a Leg:** the people aboard (from the crew records) and photos matched to a Leg by capture time and position, as an optional map layer for the private roles ([season timelapse](../../features.md#season-timelapse)).
- **Trip summary on arrival** to whoever subscribed, and a **GPX export** of tracks ([export and backups](../../features.md#export-and-backups)).
- **A lifetime map** of every track on the stats page.
- **Simulator scenarios** for Legs and Stays on the `sim` vessel ([vessels and sale](../../features.md#vessels-and-sale)).
- **Real-history check:** Navin comparing the 13 Legs and 13 Stays against the 2025 trip.

**Built (2026-12-11):** the lifetime stats count the stored Leg segments, the open one included, with no delay at all, and no longer depend on the public passages, so they count distance inside a privacy zone ([section 7](#7-step-2-the-lifetime-stats)). **Also built:** the public passages are computed at request time, so there is no stored public record, stamp or public processing step.

### Where the features disagree with the code

Moved to [GPS fix privacy §16](gps-fix-privacy.md#16-where-the-features-disagree-with-the-code).

## 15. Simplification candidates

**These are observations for Navin to discuss, not decisions.**
The candidates about the caches and the duplicated limits are in [GPS fix serving §15](gps-fix-serving.md#15-simplification-candidates), those about the builder in [GPS fix privacy §17](gps-fix-privacy.md#17-simplification-candidates).

| Candidate | Where | Cost today | What would go | What must stay |
|---|---|---|---|---|
| Steps 1 and 2 are separate steps | `PassageLogProcessor`, `LifetimeStatsProcessor` | Step 2 reads only the Segments | Nothing needed now | Two steps with a clear order |
| `GapHours` in two roles | cleaner (gate not compared across a gap) and splitter (gap speed rule) | One number, two meanings, and the catalog text says a gap "ends a segment" | Fix the label; no code change needed to simplify | The gap handling itself (the tracker is often off) |
| Two time zone settings (merged) | Was `Nasha:Tracking:Segments:BoatTimeZone` plus `Nasha:Logbook:BoatTimeZone`; now only the latter, which is the display zone and the splitter's fallback | Easy to set one and forget the other | Done: one zone setting, now written by the system from the last GPS fix a run handled | The splitter needing a zone |
| Unused or placeholder settings | the catalog rows listed in [section 9](#9-settings) | A setting that changes nothing looks live | Mark them "Coming soon" or remove them | n/a |

Things that must stay whatever is simplified:

- audit first and fail loudly on every step;
- the splitter's rule that a Stay needs a midnight (Navin's rule, 2026-12-10).
