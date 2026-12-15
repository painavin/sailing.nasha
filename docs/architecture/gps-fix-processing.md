# GPS fix processing: the one reference

> Status: **DRAFT** (2026-12-12; restart at the newest segment, no restart margin, version guard or lease heartbeat, decision #118; two ways to run, derived "unprocessed", chunks and the queue budget, the late GPS fix signal, zones from the position, open items #85 to #87, decisions #137 and #118; before that Stay kinds, public Stays and the night counters, open item #75). The single reference for how GPS fixes become Legs, Stays, public passages and lifetime miles, and for every rule and constant on that path.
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
| Public flag (S5) | `Segment.PublicVisible` on a Leg or a Stay, default true: the Owner's choice to hide that one passage or Stay from the public, each with its own eye. Decisions [#100](../decisions/README.md#decision-100) and [#107](../decisions/README.md#decision-107). |
| Leg | The boat underway. A stop that spans no local midnight is a pause **inside** a Leg. |
| Stay | A stop that lasts long enough, stays within a diameter and spans a local midnight in the zone where it is. |
| Stay kind | What kind of place a Stay is: Anchor, Mooring, Marina or LaidUp (`Segment.StayKind`). Marina until the Owner or the detector says otherwise; LaidUp is a long stay (decision [#136](../decisions/README.md#decision-136)). It is public (a Laid up Stay is hidden until the Owner shows it), and the night counters count by it (a Laid up Stay counts in none) ([5.3](#53-the-splitter-legstaysplitter), [7.1](#71-what-is-counted)). Decisions [#107](../decisions/README.md#decision-107) and [#108](../decisions/README.md#decision-108). |
| Kind source | Where a Stay's kind came from (`Segment.StayKindSource`, the shared enum `ValueSource`: `Default`, `Detected`, `Owner`): `Default` is the detector's guess (`StayKindDetector.Guess`: Marina, or LaidUp with source `Detected` when the Stay's nights reach `LaidUpNights`), `Owner` is set with the kind route. An Owner's kind is never replaced by a later run or a rebuild. |
| Stay place | The GeoNames place name at a Stay's centre (`Segment.Place`) with its source (`Segment.PlaceSource`, the same `ValueSource`: `Detected` from the lookup, `Owner` for a name set by hand later). Stays only; public exactly when the Stay is; never on a Leg ([5.3 item 6](#53-the-splitter-legstaysplitter), decision [#133](../decisions/README.md#decision-133)). |
| Public Stay | A Stay that passed the same rules as a Leg ([6.10](#610-stays-in-the-public-answer)): a start, an end, one rounded position, the kind and its place name. Nothing else leaves. |
| Night | A local midnight in a Stay's own zone (stored on it) inside its closed span; the unit of the three night counters ([7.1](#71-what-is-counted)). |
| Open segment | The newest segment, whose end moves as GPS fixes arrive (`Segment.Open`). |
| Passage (public) | One published piece of a Leg, simplified, with times. Not the same as the future journey-sized "Passage" of plan step D3. |
| Gap | Silence between two consecutive GPS fixes longer than the gap setting. A gap never ends a segment. |
| Pause | A stop inside a Leg that is not a Stay. |
| Public delay | The age a Leg must reach before it can be published (`Nasha:Public:DelayMinutes`, any whole minute). **Delay 0 switches the public privacy rules off** (the rules-off mode, [6.8](#68-the-rules-off-mode-delay-0)). |
| Hold-back | The distance a published Leg must keep from where the boat is or may be (`Nasha:Public:HoldBackNm`). |
| Privacy zone | A circle (centre, radius) trimmed out of every public line. |
| Live source | `IPublicPassageSource` (`PublicPassageSource`): the one door the anonymous passages endpoint uses. At request time it reads the stored Leg segments, their cleaned lines, the newest GPS fixes and the settings, runs the pure builder and returns only its output type ([section 6](#6-the-public-passages-computed-at-request-time)). Decision [#103](../decisions/README.md#decision-103). |
| Private side | GPS fixes, Segments, the latest GPS fix, the run record, the audit log. Exact, never anonymous. |
| Public side | The live source (nothing stored for passages), the one stored `lifetime-stats` record, and the two anonymous endpoints. |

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
- Every source hands its GPS fixes to `GpsFixIngest`, which validates, removes duplicates, writes them to the GPS fix store (the position log), keeps the raw payload and audits ([3.1](#31-how-gps-fixes-arrive)).
- When new GPS fixes were written, the ingest sets a `requested` flag and queues one delayed message for the run service, `ProcessRunner` ([3.2](#32-the-run-service)).
- The run service runs two steps in order. Step 1 is `PassageLogProcessor` and step 2 is `LifetimeStatsProcessor`. There is no step for the public passages: they are computed when asked ([section 6](#6-the-public-passages-computed-at-request-time)).
- **Private side.** Step 1 reads the position log and writes the Segment documents (Legs and Stays; a Stay carries its kind and the Owner's choices survive every run and rebuild, [5.4](#54-running-it-and-the-segment-store)). The segments and latest APIs read the Segments and the GPS fixes, and only Crew, Lookout, Editor and Owner may call them ([section 8](#8-who-sees-what)).
- **Public side.** `PublicPassageSource` reads the Leg and Stay Segments (with the Owner's public flags and the kind), each Leg's cleaned line, the newest GPS fixes and the settings on every uncached request and hands the pure builder's output (the allow-listed `PublicPassage` and `PublicStay` records) to `PublicPassagesApi`. Step 2 reads only the stored Segments (Legs for the miles and passages, Stays by kind for the nights) and writes the one `lifetime-stats:<vessel>` record.
- **A kind change** (Owner only) writes the kind on the stored Stay, clears the public answer on that host and asks for a run at once; step 2 then recounts the nights ([3.2](#32-the-run-service), [6.5](#65-what-changes-the-answer-and-when)).
- The two anonymous endpoints: `GET /api/public/passages` (the live source, a memory cache, rate limit) and `GET /api/stats/lifetime` (the stored stats record, rate limit).

The anonymous passages endpoint is given only `IPublicPassageSource`, and the stats endpoint only its own store.
`PublicPassagesApi` has no segment store and no `IGpsFixStore` (tests assert the constructor and the source's output type), so no segment or GPS fix can reach it.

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

[`ProcessRunner`](../../Libs/NashaLib/Tracking/Process/ProcessRunner.cs) is one plain service. **The queue handler is its only caller** (decision [#125](../decisions/README.md#decision-125)), apart from the command line, which runs its own steps in process through `RunHandStepAsync`: the Process and Rebuild buttons never call it, they queue a request.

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
    Owner->>A: Process or Rebuild button (Owner only)
    A->>A: checks: role, confirm, hidden-loss warning
    A->>Req: RequestPressAsync (flags on the run record)
    Req->>Q: the press's OWN message, visible at once (one per waiting press, even if the delayed one waits)
    A-->>Owner: 202 queued, nothing has run
    Owner->>A: GET last, about every 5 s, until finished
    H->>R: RunAsync (source Queue, takes a Rebuild request from the run record)
    alt a live lease holds the lock
        R-->>H: Conflict, already running
        H->>Q: put the message back, after the delay
    else lock free or lease expired
        R->>R: take the lock (a queue run clears Requested)
        R->>R: audit tracking.process.run
        R->>R: steps 1 and 2 in order (2 reads only the Segments), under the time budget
        R->>R: re-read the run record, write Idle with the summary
        R-->>H: summary (a failed step throws and the queue retries)
    end
```

In words:

- A source door hands new GPS fixes to `GpsFixIngest`, which writes them and then calls `ProcessRequests.RequestAsync`.
- The ingest counts the written GPS fixes that are at or before the end of the newest stored segment (the late ones) and passes the count to `RequestAsync`, which sets `PositionsPending` and adds the count to `LateGpsFixes` on the run record. If the `Requested` flag is already set, no new message is sent. Otherwise the flag is set and ONE message goes on the `process-requests` queue, visible only after the process delay.
- When the message arrives, the queue consumer (`ProcessRequestsFunction` in Azure, `LocalProcessWorker` locally) calls `ProcessRequestHandler`, which calls `ProcessRunner` with source Queue.
- **The Process and Rebuild buttons queue and answer at once** (decision [#125](../decisions/README.md#decision-125)): `POST /api/tracking/process` checks the role, the `confirm` and the hidden-loss warning exactly as before (a refusal queues nothing), then `ProcessRequests.RequestPressAsync` writes the request on the run record with the ETag-checked write and sends **the press's own message, visible at once**, even when the delayed batching message is already waiting. The `PressRequested` flag keeps it to one press message (two presses merge their flags and send one); new GPS fixes still share the one delayed message (`Requested`). It answers 202 `queued`. The press message and the delayed one never do the work twice: the lock and the flags decide, the second run finds nothing owed and runs only the stats recount. A press while a run holds the lock queues anyway; the handler puts the message back (never Busy). The message carries only the vessel.
- **The request rides on the run record**, not the message: `PositionsPending` and `StatsPending` (both steps are owed), `RequestedBy` (the Owner's id), and for a Rebuild `RebuildRequested` and `RebuildConfirmHidden` (the Owner's answer to the S5 warning). The lock-taking write of a queue run reads them (`ProcessRunRequest.TakeRebuildFromRecord`): with `RebuildRequested` it runs a Rebuild as that Owner (audit `tracking.process.rebuild`, `source:queue`), otherwise the incremental run as `system`. A later plain press never clears an earlier Rebuild request.
- **A failed Rebuild is aborted, never retried** (decision [#125](../decisions/README.md#decision-125)). When a queue Rebuild does not finish its passage log step (failed or out of time), the release write clears `RebuildRequested`, `RebuildConfirmHidden` and `RequestedBy` and records `RebuildFailure` on the run record: a short plain message ("The rebuild failed at step 1 (Passage log)." and never a position, a time or a stack trace), who asked and when. The handler logs the `ProcessRequestPoisoned` line at once (the same alert as a poisoned message) and **returns normally, so the message is deleted and the queue never retries it**; a stale request therefore can never rebuild on a later GPS fix. If the runner throws (an audit or record error) it logs the same line, the release has already cleared the request, and the queue's retries run an ordinary incremental run, not a second Rebuild. A Rebuild whose passage log step finished and whose stats step failed is not aborted: the stats are owed and the retry recounts them.
- **The Owner sees the failure once.** `GET /api/tracking/process/last` carries `rebuildFailure` `{message, at}`; its words end "It was not retried. The passages may be incomplete: check them and run Rebuild again." (after a purge nothing can be promised about what was left). GET never writes. The card, after it has rendered the failure, calls `POST /api/tracking/process/failure/acknowledge` `{at}` (Owner only, role first), which clears the failure only if `at` matches the one on the record, so a newer failure is never cleared unseen and a second browser shows nothing after the first has acknowledged.
- If a live lease holds the lock, the runner answers Conflict and the handler puts a fresh message back on the queue after the delay.
- Otherwise the runner takes the lock, audits, runs steps 1 and 2 in order under the time budget, writes `Idle` with the summary and releases.
- A failed step throws, so the queue retries and then poisons the message ([3.3](#33-where-each-part-runs)).

**A Stay kind change** is a second way into the same queue ([`StayKindApi`](../../Libs/NashaApi/Tracking/StayKindApi.cs), decision [#108](../decisions/README.md#decision-108)). It uses `IProcessRequests.RequestNowAsync`: the same flag, the same single message and the same handler, but the message is visible at once instead of after the process delay, because the Owner just made one deliberate change and is waiting for the counters.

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
        K->>Req: RequestNowAsync
        Req->>Q: ONE message, visible at once (nothing if the flag is already set)
        K-->>Owner: 200
        Q->>H: the consumer polls (Azure: up to about a minute on an idle queue)
        H->>R: RunAsync (source Queue)
        R->>S: step 1 keeps the Owner's kind
        R->>ST: step 2 recounts the nights by kind
    end
    V->>ST: GET /api/stats/lifetime (cached up to one minute)
```

A failed run is not silent: the Process card's last summary says which step failed, the queue retries and then poisons the message, and the poison alert fires ([3.3](#33-where-each-part-runs)). A Stay kind change runs the stats step alone and reads no GPS fix ([3.5](#35-the-two-ways-to-run-the-queue-budget-and-the-late-signal)). Visitor-visible delay after a kind change: the queue's pickup (an idle Azure queue is polled about once a minute), the run (seconds), then the stats cache (`StatsApi.CacheControl`, [section 10](#10-constants-in-code)): about two minutes at the worst. While a run from new GPS fixes is waiting out its process delay the request is merged into the same message (the stats are recounted by that run), so the recount can take as long as that delay.

1. **Lock.** Take the run record with an ETag-checked write: `State = Running`, a lease of [`RunLeaseMinutes`](../guides/settings-reference.md#nasha-tracking-process-runleaseminutes).
   A live lease makes a second request fail with a Conflict ("already running"); an expired one is taken over and audited (`tracking.process.takeover`).
   A run from the queue clears `Requested` in the same write, so GPS fixes arriving mid-run set it again and queue a new message (a hand run leaves the flag alone).
   Three attempts at the ETag write (`LockAttempts`), then "busy".
2. **Audit first** (queue runs): `tracking.process.run` (and `tracking.process.rebuild` for a rebuild) with actor, source and field names. If it cannot be written nothing is processed and the lock is released. A hand run writes no entry of the runner's own: the processor's entry carries the person and `source:cli` (see the CLI row of [3.3](#33-where-each-part-runs)).
3. **The two steps, in order**, with the passage log working in chunks: each chunk is written before the next starts, and the loop stops a margin before the time budget ([`RunBudgetSeconds`](../guides/settings-reference.md#nasha-tracking-process-runbudgetseconds), [`QueueStopMarginSeconds`](../guides/settings-reference.md#nasha-tracking-process-queuestopmarginseconds)). No step starts after the deadline and a running step is cancelled through its token when it passes ([3.5](#35-the-two-ways-to-run-the-queue-budget-and-the-late-signal)).
4. **Release.** Re-read the record (a flag set meanwhile is kept), write `Idle` with the summary. If the lease was taken over meanwhile the record is left alone.
   An exception releases the lock with a failed summary and is rethrown.

| Step | Runs | Skipped or ends when |
|---|---|---|
| 1 Passage log | `PassageLogProcessor` with `Apply`, processing what is unprocessed in chunks; `Rebuild` only from the button or the CLI | A failure stops the chain. Skipped in a stats-only run ([3.5](#35-the-two-ways-to-run-the-queue-budget-and-the-late-signal)). |
| 2 Lifetime stats | `LifetimeStatsProcessor` with `Apply`; reads only the Segments | A failure ends the run as failed. |

- If there is not one stored GPS fix, the run is `Skipped` ("no stored positions") and step 2 is `NotRun`.
- A failed step 1 stops the chain. Steps already applied stay applied and are reported ("Failed at step N").
- If the budget runs out the run stops between steps ("Stopped after step N; run the rest with NashaApp tracking process and tracking stats."); it is **not** re-queued.
- The summary holds counts and plain words only: never a position, a time inside the log or a zone name.

### 3.3 Where each part runs

| Part | Azure | Local |
|---|---|---|
| Queue | Storage queue `process-requests`, poison queue `process-requests-poison` (`AzureProcessQueue`) | `InProcessProcessQueue` (memory; messages do not survive a restart) |
| Consumer | `ProcessRequestsFunction` in NashaFn (thin; calls `ProcessRequestHandler` as actor `system`, source Queue) | `LocalProcessWorker` in NashaWeb runs the same handler after the same delay |
| Failure | A failed step throws, the queue retries (`maxDequeueCount` in `Webs/NashaFn/host.json`, the same number as `ProcessRequestHandler.MaxAttempts`), then the message goes to the poison queue; on the last try the log line `ProcessRequestPoisoned` raises `svnasha-process-poison-alert` | The worker logs the error and says to run `tracking process` by hand |
| Held lock | The handler queues a fresh message after the delay and stops | Same |
| Process button | `POST /api/tracking/process` (Owner) in both hosts: checks, `RequestPressAsync`, answers 202; the consumer above does the run (in NashaWeb the `LocalProcessWorker` takes the message at once) | Same |
| CLI | `NashaApp tracking process` and `tracking stats` **with `--apply`** call `ProcessRunner.RunHandStepAsync`: the same lock and lease as a queue run, held for that one step, source Cli, **one audit entry**, the processor's own, naming the person (the actor) with the field `source:cli` (and `rebuild` for a rebuild) before its counts (`tracking.segments.compute` or `stats.lifetime.compute`; the runner writes none, so a failed append throws out of the step and the lock is released), the other steps not run, and the last summary left as it was. `tracking process` (without `--rebuild`) loops: when the run stops at its margin it takes the lock again and carries on from what is unprocessed until nothing is left, printing one line of counts per loop; a rebuild is one pass (no lease heartbeat). A live lease gives `ErrorKind.Busy` with the button's words and nothing is written; the lock is released after every loop, and on failure and cancellation. A dry run takes no lock and writes nothing | Same |

- A caller can never ask the runner for a Rebuild with source Queue (it refuses); the queue gets one only from the run record, written by an Owner's confirmed press.
- A step that keeps failing for a reason a person must fix (for example a stored segment that cannot be read, which needs `--rebuild`) ends in the poison queue by design.
- Timers and Durable workflows run only in NashaFn; there is no timer here at all.
- Safety alarms never depend on this pipeline.

### 3.4 Failure and staleness behaviour

| Situation | What happens |
|---|---|
| The run service fails or is stuck | The public passages are unaffected: they are computed from the stored Legs at request time, so they carry on with the Legs that exist. The stats keep serving the last stored record, which only gets older. Runbook: [processing stuck](../runbooks/processing-stuck.md). |
| A new closed Leg is stored | It shows in the public passages on the next uncached request, with no run in between. |
| The owner's settings never loaded | Step 2 (the stats) and the public source throw (`InvalidOperationException`) instead of computing on catalog defaults, which would drop every zone. The run fails loudly and is retried; the public endpoint answers its fixed 500. |
| The settings store cannot be read | The public source does not guess: it fails (the endpoint answers an error, never an unchecked list). The failure is remembered for `PublicPassagesApi.FailureCacheLifetime`. |
| A stored document is corrupt | The reader throws `InvalidDataException` naming the document and field; nothing is skipped. The public endpoint answers its fixed 500 with a trace id (a non-boolean `publicVisible` is such a case). |
| A Stay's kind changed but the run fails | The kind is stored and the counters stay as they were; the Process card shows the failed step, the queue retries and then poisons the message. Fix the cause (usually the rebuild after a deploy) and press Process. |
| The audit entry cannot be written | The step fails; there is no quiet success (X4). |

### 3.5 The two ways to run, the queue budget and the late signal

Open items #85 and #86, decisions [#137](../decisions/README.md#decision-137) and [#118](../decisions/README.md#decision-118).
**GPS fixes already analysed are not analysed again.** There are exactly two ways to run the passage log:

| Way | Who asks | Reads |
|---|---|---|
| **Process positions** (incremental) | The queue after new GPS fixes or an Owner's Process press, and `NashaApp tracking process` (its own steps, the same code) | The GPS fixes from the start of the newest stored segment (with the segment before it as context); the first run, with no segment stored, reads everything once |
| **Rebuild** | The Owner: the Process card's Rebuild (queued, run by the handler), `NashaApp tracking process --rebuild` | Every GPS fix; the only full-history path; purges and recomputes, with the Owner-choice carry-over and its confirmation unchanged |

A Stay kind change asks for the stats recount alone (`RequestNowAsync`): the passage log step is `Skipped` and **no GPS fix is read**.

- **Unprocessed is derived from the data**: any GPS fix newer than the end of the newest stored segment. Nothing keeps a time of its own. If nothing is newer, the run says "Nothing to process" and writes nothing. The read ends where a Rebuild's read ends (the day after the last stored GPS fix).
- **The restart** (`PassageLogProcessor.FindRestartAsync`, one small method), decision [#118](../decisions/README.md#decision-118): a run starts at the **start of the newest stored segment**, with the segment before it as context (read only for the cleaner and the speed of the first GPS fix). Everything from there on is read, rebuilt and rewritten; what is behind it is not read. With no segment stored, the run reads from the first GPS fix. **A live run may be a few minutes off near a stop or start until a Rebuild:** the hysteresis confirms a move or a stop only `MovingSpan` after its first GPS fix and then moves the label back to it, so a live run whose data ends within `MovingSpan` of a flip can leave a Stay end and a Leg start a few minutes late (with another Leg id, which keeps the Owner's choices as any rewrite does: a Leg over a hidden Leg's time is hidden, a Stay keeps its flag and kind by id, then by overlap). A Rebuild gives the correct result and is the repair. This is accepted in active development (decision #118; there is no restart margin and no step-back). **When the newest segment is a Leg with a checkpoint** ([3.6](#36-the-checkpoint-in-an-open-leg)) the run carries on from the checkpoint instead of the Leg's start, so a long passage is not read again. A current Stay has no checkpoint: it restarts at its own start (a month at anchor is about 4,300 GPS fixes per run at a 10 minute interval).
- **Tests:** `IncrementalPassageLogFacts` is a small set, not an equality proof: a departure cut 7 to 10 minutes in shows the known limit above (and that a Rebuild of the same data corrects it), Owner choices survive a rewrite, the incremental run reads and writes only its range, and the checkpoint resumes an open Leg and is not used for a Stay or after a rules change. After a rule change the stored segments and the next run differ by design: a run judges only what it builds, and only a Rebuild re-judges history.
- **Late GPS fixes are loud, never silent.** `GpsFixIngest` counts the written GPS fixes at or before the end of the newest stored segment. The count goes into the ingest's audit entry (`late:N`, counts only), onto the run record (`LateGpsFixes`), onto the Process card ("N GPS fixes arrived that are older than the newest segment: run Rebuild.") and into the Garmin import's output. Process positions does not reprocess them; a Rebuild does, and clears the count it saw at its start.
- **Chunks and the budget.** The loop reads and splits a chunk (`ChunkSpan`, 31 days by default) at a time and writes it before the next; the next chunk restarts by the same rule (the start of the newest segment, which the earlier chunk left not open). Before each chunk after the first, the loop checks the clock and stops at the run budget less `QueueStopMarginSeconds`. It leaves a consistent stored state: what is written is final up to the last chunk's last segment, which is not marked open until the data ends.
  - **No endless requeue.** The loop does not start a chunk when one as long as the last would pass the deadline, and a run cancelled by the full budget before a single chunk was finished is a failure (the queue retries it and in the end poisons it), never a stop that requeues for ever. If that happens, lower the chunk size or raise the budget. A requeue that fails on the last attempt logs the poison line too; the owed flags stay set and the next new GPS fix queues them.
  - **A Rebuild cannot be cancelled once it has purged**: from the purge on (purge, upserts, flags, audit) it runs with no cancellation, because the Owner's hidden flags and kinds are only in memory until the upserts. The read and split before the purge can still be cancelled, and nothing is lost then.
  - **The queue** requeues the rest: `PositionsPending` and `StatsPending` stay set, and the handler sends a message at once. If that fails it throws, so the queue retries and in the end poisons the message (loud).
  - **The button** is a queued run too, so a stopped Process run requeues the rest like any queue run; a Rebuild that fails or runs out of time is aborted instead, with the alert at once and the failure shown once on the card ([3.2](#32-the-run-service), decision [#125](../decisions/README.md#decision-125)). The card follows a press until nothing is queued or running.
  - **The CLI** starts again by itself: each loop takes and releases the lock, prints one line of counts and plain words, and the command exits only when nothing is left or a loop fails. A rebuild cannot stop part way (its Owner choices were read before the purge), so it is one pass: it reads only what Cosmos holds and takes seconds to a minute, it is cut off only by the Functions timeout (now 10 minutes, so it still cannot stop part way, and a rebuild that would pass it fails with its purge already done; chunking the rebuild is open under #108), and if it ever outlives the lease (`RunLease`), the lease setting is raised. There is no lease heartbeat.
- **The run record** keeps `Requested`, `PressRequested`, `RebuildFailure`, `RebuildRequested`, `RebuildConfirmHidden`, `RequestedBy`, `PositionsPending` (new GPS fixes arrived or a run stopped part way), `StatsPending` (a recount is owed) and `LateGpsFixes`. A queue run does both steps when positions are pending (or it took over a crashed run's lease) and the stats alone otherwise; a failed or stopped step sets its flag again.
- **A rule change is applied by a Rebuild** (decision #137): no segment, checkpoint or API answer carries a rules version, nothing refuses or marks stale a stored segment because of the rules that built it, and after a change to a threshold, stay-kind guess, zone or splitter rule a Rebuild is always run.
- **What a stats recount costs today** (the stats step stays a full recount of the stored segments by design): one list query of every stored segment of the vessel (26 documents in production when this was written, 13 Legs and 13 Stays), one read of the stored stats record, one upsert and one audit entry; no GPS fix. A run from the command line also reads the newest day of GPS fixes for its freshness line; the queue's run does not.

### 3.6 The checkpoint in an open Leg

Decision [#118](../decisions/README.md#decision-118): the checkpoint is an optimisation, not an exactness guarantee. A passage of 30 to 45 days is 6,500 to 32,000 GPS fixes; re-reading all of them at every run is not acceptable. So the Leg that is still being built (or the last Leg of a chunk) keeps an **internal checkpoint** on its stored segment: the running totals up to a **settled** GPS fix, so the next run reads only what is after it.

```mermaid
flowchart TD
    run["Process positions"] --> newest["The newest stored segment"]
    newest --> kind{"A Leg with a checkpoint built under the same rules?"}
    kind -- no --> start["Start at the Leg's start (or the segment's start): read it all, as a Rebuild does"]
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

- **What it holds** (`SegmentCheckpoint`): the time and position of the settled GPS fix, and the additive totals through it: GPS fix count, distance, moving and stopped seconds, gap count and seconds, the maximum speed and the east and north sums behind the average course. The moving state does not need storing: a settled GPS fix is by definition one where the boat is moving with no stop pending.
- **Settled** (`LegStaySplitter.SettledIndex`): the latest GPS fix of the Leg that is labelled moving and is older than the last by at least `MovingSpan`. A stop that was still pending behind it can later move it, which is the same few-minutes limit as the restart ([3.5](#35-the-two-ways-to-run-the-queue-budget-and-the-late-signal)); a Rebuild corrects it.
- **Carrying on:** the totals start from the stored ones and add in the same order a Rebuild does, the checkpoint's GPS fix serves as the cleaner's last accepted GPS fix and as the previous GPS fix for the first speed and the first gap test, and the moving state starts moving with nothing pending. If the next GPS fixes start a Stay, the Leg ends at the checkpoint and is built from it alone.
- **When it is not used:** no checkpoint (a segment stored before this, a Stay; a Rebuild ignores stored ones and writes fresh ones for the Leg that ends the data); one whose GPS fix is not the first GPS fix read (the run starts again from the segment start, with nothing written). A malformed stored checkpoint is not handled (nothing writes one).
- **A Stay is not checkpointed**: every new GPS fix of a Stay candidate is tested against every earlier one (the diameter), so carrying on needs the whole set, not a few sums. A long open Stay restarts at its own start.
- **Safe to kill**: the checkpoint is a field of the segment's own document, so the segment and its checkpoint are written together; a run killed after its write leaves a state the next run carries on from or repairs (tested).
- **Internal.** The checkpoint is in no API response, no public type, no log line, no audit entry and no run summary (tests pin the property lists). It is stored with the segment in the `logbook` container, which only the server reads.
- **Cost** (45 day Leg at 10 minute intervals, 6,481 GPS fixes, three new): 6,481 GPS fixes read per run without the checkpoint, about 11 with it.
- **Tests:** `IncrementalPassageLogFacts` shows that a 45-day Leg reads about 40 GPS fixes after three new ones with a checkpoint and the whole Leg after a rules change.

## 4. Stored records

All derived documents are in the `logbook` container, partition `/vesselId`, dates as UTC epoch milliseconds; readers refuse ISO text (decisions #82, #83).
Locally the same documents are in Sqlite (`CosmosXxxStore` over `SqliteLogbookDocuments`) or in memory.
`NashaApp logbook verify` knows the types.

| Record | Where and id | Holds | Written by | Read by | Side |
|---|---|---|---|---|---|
| GPS fix | `telemetry` container, partition `/vesselId` + `/day`; id `{source}:{sourceGpsFixId}`; `type: gpsFix` | The GPS fix and `rawRef` | `GpsFixIngest` through `IGpsFixStore` | Step 1, the public source, step 2 (newest only), `latest`, `SegmentsApi` (tracks) | Private |
| Raw payload | blob `raw/{source}/{yyyy}/{MM}/{hash}.{ext}.gz` | What a door received, gzip, never changed | `GpsFixIngest` | The archive job later | Private |
| Segment | `logbook`; id `segment:{vessel}:{leg or stay}:{startMs}`; `type: segment` | Kind, start, end, positions, counts, distances, speeds and course (Leg only; null on a Stay), gap count and seconds, `Open`, **`startTimeZone` and `endTimeZone` (IANA ids, internal, absent on older documents), `country` (a Stay only, ISO 3166-1 alpha-2, internal, set by the processor, absent until a Rebuild fills it), `place` and `placeSource` (a Stay only; the place is public with the Stay, the source never; [5.3 item 6](#53-the-splitter-legstaysplitter) and decisions [#131](../decisions/README.md#decision-131) and [#133](../decisions/README.md#decision-133)), and an internal `checkpoint` on an open Leg ([3.6](#36-the-checkpoint-in-an-open-leg))**, centre and radius (Stay), **`PublicVisible` (S5, default true, on a Leg and on a Stay)**, **`stayKind` and `stayKindSource` (Stay only; Leg none)** | Step 1 (`CosmosSegmentStore`: upsert by id, an identical document is left alone, 3 write attempts; **an upsert never changes a stored flag, an Owner-set kind or an Owner-set place**); the toggle, the kind route and a rebuild's carry-over write the flag and the kind | Step 2, `SegmentsApi`, `PublicPassageSource`, `SegmentSetFingerprint` | Private (the public sees only the builder's output) |
| Lifetime stats | `logbook`; id `lifetime-stats:{vessel}`; `type: lifetime-stats` | Eight counters (miles, passages, the three nights by kind, the nights on passage, the days sailed and the countries visited), `Since`, `ComputedAt` | Step 2 (`CosmosLifetimeStatsStore`) | `StatsApi` | Public |
| Run record | `logbook`; id `tracking-run:{vessel}`; `type: tracking-run` | State, start and finish, lease end, actor, source, `Requested`, `RequestedAt`, `PositionsPending`, `StatsPending`, `LateGpsFixes` (a count), last summary | `ProcessRequests`, `ProcessRunner` (ETag writes) | `ProcessApi` (Owner; the late count only) | Private |
| Audit entry | audit log | Action, actor, target, field names only | Every step and the ingest | Owner tooling | Private |

Stamps:

- There is no stamp and no stored public record any more ([section 6](#6-the-public-passages-computed-at-request-time)). A `public-passages` document written earlier may still sit in the logbook container; nothing reads or writes it, and `logbook verify` still knows its type.
- Audit actions: `tracking.segments.compute` (actor `segments`; the person on a hand run), `stats.lifetime.compute` (actor `owner:<oid>` on prod, `local:<user>` locally, or the run's actor), `tracking.process.run`, `.rebuild` (queue and button runs only; a hand run's one entry is the processor's, with `source:cli`; its actor is the person for both steps), `.takeover`, `.request.failed`, `tracking.passage.visibility` (field name `hidden` or `shown`, no id or time, for a Leg or a Stay), `tracking.stay.kind` (field name `kind`, no id, time or value), `telemetry.import`, `telemetry.ingest`. All carry field names or counts only.

## 5. Step 1, the passage log (private)

[`PassageLogProcessor`](../../Libs/NashaLib/Tracking/Stats/PassageLogProcessor.cs) turns the position log into Segments.
A **Rebuild** reads **every GPS fix of the vessel from every source** (found from the day counts, in windows of `PassageLogProcessor.ReadWindow`); Process positions reads from the restart ([3.5](#35-the-two-ways-to-run-the-queue-budget-and-the-late-signal)). It splits, compares with what is stored, and with `Apply` upserts and then removes stale Segments (write first, so a crash never leaves a hole).

### 5.1 The settings it reads

All are [`SegmentOptions`](../../Libs/NashaLib/Tracking/SegmentOptions.cs) read through `IOptionsMonitor<SegmentOptions>`, so a stored owner setting replaces appsettings ([settings guide](../guides/admin-settings.md)).

| Setting | What it does | Step |
|---|---|---|
| [`Nasha:Tracking:Segments:MaxPlausibleSpeedKn`](../guides/settings-reference.md#nasha-tracking-segments-maxplausiblespeedkn) | The speed gate of the cleaner: a GPS fix implying a faster move than this from the last accepted GPS fix is an outlier. Also the cleaner of the public source and the segments API. | 1, 2, API |
| [`Nasha:Tracking:Segments:GapHours`](../guides/settings-reference.md#nasha-tracking-segments-gaphours) | Silence strictly longer than this is a gap (equal is not). | 1, 2 (through the cleaner) |
| [`Nasha:Tracking:Segments:MovingSpeedKn`](../guides/settings-reference.md#nasha-tracking-segments-movingspeedkn) | Faster than this over ground is underway; also the speed a gap must stay under to count as a stop. | 1 |
| [`Nasha:Tracking:Segments:MovingMinutes`](../guides/settings-reference.md#nasha-tracking-segments-movingminutes) | A change between moving and stopped counts only after the new state has lasted this long. | 1 |
| [`Nasha:Tracking:Segments:StayMinMinutes`](../guides/settings-reference.md#nasha-tracking-segments-stayminminutes) | The least time a stop must last to be a Stay candidate. | 1 |
| [`Nasha:Tracking:Segments:StayDiameterM`](../guides/settings-reference.md#nasha-tracking-segments-staydiameterm) | The largest distance allowed between any two GPS fixes of a Stay candidate, within one stretch of unbroken tracking. | 1 |
| [`Nasha:Tracking:Segments:MinLegGpsFixes`](../guides/settings-reference.md#nasha-tracking-segments-minleggpsfixes) | A Leg of fewer GPS fixes is dropped and counted, not stored. | 1 |
| [`Nasha:Tracking:Segments:LaidUpNights`](../guides/settings-reference.md#nasha-tracking-segments-laidupnights) | A Stay of this many nights or more is Laid up (`StayKindDetector.Guess`, called from `Measure`) and created hidden. | 1 |
| [`Nasha:Logbook:BoatTimeZone`](../guides/settings-reference.md#nasha-logbook-boattimezone) | The fallback zone, used by the splitter only when no zone can be found from a position; the site shows crew times in the same zone. It is system-written from the last valid GPS fix a process run handled (one lookup per run, written only when it changes, decision #139). No counter reads it. | 1 |
| `Nasha:Tracking:Segments:ApiMaxRangeDays`, `ApiMaxSegments` | The segments API's widest range, and the most segments the page loads in all ([5.6](#56-the-segments-api)). | API |

### 5.2 Cleaning (`PositionLogCleaner`)

1. Sort by time, then id (the store's order), so a caller's order never changes the answer.
2. Drop a GPS fix with `Valid = false` (counted `Invalid`).
3. Drop a repeated id or a time equal to the last accepted GPS fix's (counted `Duplicates`).
4. **Speed gate:** a GPS fix whose distance from the **last accepted** GPS fix, divided by the time between them, is above the gate is an outlier (counted, never stored). The check is made only when the two are within the gap setting of each other: nothing is compared across a gap.
   It is a gate, not a filter: it compares with one earlier GPS fix, so a bad first GPS fix can make later good ones look wrong, and a jump slow enough gets through.

### 5.3 The splitter (`LegStaySplitter`)

Pure and clock-free ([`LegStaySplitter.cs`](../../Libs/NashaLib/Tracking/Domain/LegStaySplitter.cs), no rules version: a rule change is applied by a Rebuild, decision [#137](../decisions/README.md#decision-137)).
**The tracker is often off**, so a Stay is about nights, not about how long the GPS fixes say the boat sat: **a Stay exists only if the boat spends a local midnight there.**

1. **Clean** ([5.2](#52-cleaning-positionlogcleaner)).
2. **Speed per GPS fix:** the GPS fix's SOG when present, else the distance to the previous GPS fix over the time (the first GPS fix uses the next one).
3. **Motion labels** (`LabelMotion`) with hysteresis: a change of state counts only after the new state has lasted the moving-minutes setting, and then counts from where it began. A brief spike or dip splits nothing.
4. **Gaps** (inside `LabelMotion`): when two consecutive accepted GPS fixes are further apart than the gap setting, the implied speed across the gap decides **the GPS fix before the gap and the state going into the one after it**; the GPS fix after the gap is not forced and not skipped, it is tested like any other on its own speed (its SOG when present, else derived as in step 2, which across a gap is the same average, so data without SOG behaves as before). The hysteresis candidate is reset at the gap.
   - At or below the moving speed: the boat sat still with the tracker off. The GPS fix before the gap is stopped and the state going in is stopped, so a stopped GPS fix after it joins the same stop candidate (no diameter check is made across the gap); a **fast** one (its own SOG above the moving speed) starts the moving candidate at that GPS fix, so the Leg starts there (backdated once it lasts the moving-minutes setting). That GPS fix is not a member of the Stay, but the Stay's **time** runs to it (step 5).
   - Faster: the boat was underway untracked. The GPS fix before the gap is moving and the state going in is moving, so a fast GPS fix after it carries on the Leg, and a **stopped** one (its own SOG) starts a stopped candidate at that GPS fix: the Stay starts there once it lasts the moving-minutes setting.
   - Either way a gap **never ends a segment**, no position is invented, the straight line across it is not counted as distance or course, and the gap goes into `gapCount` and `gapSeconds`.
5. **Stay points** (`MarkStays`, Li et al. 2008 with a diameter, in each stopped stretch): from an anchor GPS fix the candidate grows while no two of its GPS fixes (within one unbroken stretch) are further apart than the diameter setting.
   A candidate is a **Stay** if it lasts at least the stay-minutes setting **and** spans a local midnight (`SpansLocalMidnight`).
   **Leaving time (decision [#129](../decisions/README.md#decision-129)):** when a candidate's last member is the last GPS fix of its stopped stretch and a sat-still gap follows (step 4), the candidate lasts until the first GPS fix after the gap (`LeaveTime`). That time is used for the stay-minutes test, the midnight test and the Stay's `End`; the GPS fix itself is not a member (it starts the Leg), so the member count, centre, radius and `EndPosition` are unchanged. A candidate cut short by the diameter, a stretch ended by ordinary movement, an under-way gap and the end of the data are unchanged.
   Everything else, including every stop without a midnight, stays part of a Leg.
6. **Midnight and the zone:** the zone is where the candidate is, not one setting for the whole log (decision #112). A Stay candidate takes the zone at its **centre** (`CentreOf`) from `IPositionZones` (GeoTimeZone 7.0.0, an offline lookup of the IANA zone, [tech stack](tech-stack.md)); the midnight is a local 00:00 in that zone that lies in the closed span from the candidate's first GPS fix to its last, gap included. A stop whose last GPS fix is exactly 00:00 spent it. Daylight saving follows the zone's rules; a zone that skips its midnight starts its day at the first valid time. The zone is **stored once on the segment** when the splitter builds it: `Segment.StartTimeZone` and `EndTimeZone` (IANA ids, additive, nullable; a Leg takes the zones at its first and last position, a Stay the zone of its centre for both). The setting `Nasha:Logbook:BoatTimeZone` is used **only when the lookup cannot answer**. A zone id is coarse location, so it is internal: in no API response and never in the public answer. Beside the zones a **Stay** (never a Leg) has `Country` (ISO 3166-1 alpha-2, for example `US`), `Place` and `PlaceSource`, stored as `country`, `place` and `placeSource` (decisions [#131](../decisions/README.md#decision-131) and [#133](../decisions/README.md#decision-133); a Leg's two ends can lie inside a privacy zone, so a Leg carries no country and no name). **`PassageLogProcessor` sets them after the split** (the splitter stays pure and does no lookup, and the lookup is async), from the Stay's **centre**, by `IPositionCountries` (`GeoNamesCountries`, `Libs/NashaLib/Mapping/GeoNames/`). The country is that of the **nearest GeoNames place that has a country**, within the near radius; if there is none, within the far radius (12 nautical miles); otherwise null (open ocean). The two radii are `GeoNamesCountries.NearMetres` and `FarMetres` ([settings reference](../guides/settings-reference.md)). The place is the name found by `PlaceNameAtAsync` (kind priority marina, anchorage, harbour, bay, island, town, each with its radius; [place index](../guides/place-index.md)), stored trimmed and at most 120 characters with `PlaceSource` `Detected`; no name leaves both null. The data is the zoom 11 GeoNames PMTiles file ([place index](../guides/place-index.md)), read by byte range (`PmTilesReader`: the header and directories once per process, a few tiles per lookup): the `geonames-<yyyymmdd>.pmtiles` the Owner chose in `Nasha:Places:GeoNamesFile` (in the private `basemap` container in Azure, no fallback; decision [#132](../decisions/README.md#decision-132)), `Nasha:Places:File` on a local host. If it cannot be read the answers are null, one warning is logged and the run goes on (the values stay empty until a Rebuild with the file in place). They follow the zones' rules where they apply: additive and absent on old documents, a country that is not exactly two upper-case letters reads as null, an ordinary run keeps a stored value and only a Rebuild derives it again (`SegmentChecks.KeepOwnerChoices`). **The place follows the Stay kind:** an `Owner` place and source are never overwritten by an ordinary run, an upsert or a Rebuild; a Rebuild carries them to the new Stay by id and by overlap with the same warning and confirmation as the kind (`StayChoices`, `OwnerChoiceLoss.Places`); a `Detected` one is replaced by a newer lookup (on a Rebuild) and a null lookup clears it, never an Owner's. Editing the place by hand is not built yet. The country and the place source are in no API response and no public type; the place is in the public Stay record only (the public region text is computed from the last public GPS fix, not stored: [public site values](public-site-values.md)).
7. **Min Leg GPS fixes:** a Leg of fewer than the `MinLegGpsFixes` setting is dropped and counted (`DroppedLegs`, `DroppedLegGpsFixes`). The minimum is judged on the Leg's **own** GPS fixes, not counting the shared ones of step 7a.
   - **7a. Shared boundary GPS fix (decision [#126](../decisions/README.md#decision-126)):** a Leg that follows a Stay starts **at the Stay's last GPS fix**, and a Leg that is followed by a Stay ends **at that Stay's first GPS fix**, so that one GPS fix is in two adjacent segments and the step between them is in the Leg (distance, time and map line). It is shared only when the two GPS fixes either side of the boundary are **not more than the gap setting apart**; across a longer gap nothing is shared (the boat may have sat still with the tracker off), and the Leg starts at its own first GPS fix. The first Leg of a window, a Leg after a dropped Leg and a Stay next to a dropped Leg share nothing. The Stay is never changed by it: its GPS fix count, centre, radius, first and last are exactly what `MarkStays` decided. The Leg's `GpsFixes` counts every GPS fix in its range, shared ones included; nothing sums it across segments.
8. **Metrics** (`Measure`): start, end, first and last position, GPS fix count, distance along the path (gaps excluded; for a Leg it includes the departure step from the Stay's last GPS fix and the arrival step to the next Stay's first, and both count as moving time), straight-line distance, moving and stopped seconds, average and maximum speed and average course (**Legs only: all three are null on a Stay**, where they were noise; `AvgSogMps` and `MaxSogMps` are nullable, a stored Stay that still holds numbers reads them until a rebuild), gap count and seconds. A Stay also has a centre (mean of unit vectors, so it works across the antimeridian) and the largest distance from it as its radius, and a **kind** (Anchor, Mooring or Marina) with its source: the splitter writes whatever `StayKindDetector.Guess` says, which today is Marina with source Default (open item #75, decision [#107](../decisions/README.md#decision-107)). The detector is the only place the guess is made; a better guess shows in the stored segments after a Rebuild. An Owner's choice (source Owner) is never overwritten by a run or a rebuild ([6.9](#69-hiding-a-passage-s5)).
   - **8a. Kind** (`Measure`, Stays only): `StayKindDetector.Guess` gives LaidUp (source Detected, and the Stay is created with `PublicVisible = false`) when the Stay's local midnights in its own zone reach `LaidUpNights`, an open Stay judged on its span so far; any other Stay is Marina (Default). The Owner's show of a hidden Laid up Stay is kept without a new field: the detector always hides one, so a stored visible LaidUp (Detected) Stay can only be the Owner's show; a Rebuild carries it by id (`StayChoices._shownIds`), a run keeps the stored flag, a Stay that turns Laid up in a run is hidden, and the hidden-by-overlap rule still wins. Decision [#136](../decisions/README.md#decision-136).
9. **Open:** the last segment is marked `Open` when it ends at the last accepted GPS fix.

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

**Trace hooks (developer tool).** `SplitRequest.Trace` is an optional `ISplitTrace` ([`SplitTrace.cs`](../../Libs/NashaLib/Tracking/Domain/SplitTrace.cs)), null in production. The cleaner, `LabelMotion`, `MarkStays` and the segment building then emit events (the cleaner's verdict per input GPS fix, a label step per accepted GPS fix with the hysteresis candidate and the backdate that relabels it, each Stay candidate with its diameter, duration and midnight test, the segments built, the Legs dropped and the checkpoint). The observer only watches: every emission is guarded by a null check, so with none set nothing extra is allocated, and `SplitTraceFacts` proves that `Split` returns the same segments with and without one over a sweep of tracks. It feeds the local-only [splitter analyzer](../guides/splitter-analyzer.md) and nothing else.

**Unknown (a live state, never stored).** While a run is going, the state it is in is Unknown at the start of a window and right after a segment closes, until the data decides: movement that lasts the moving-minutes setting makes it a Leg, and a stop inside the Stay diameter that spans a local midnight (and lasts the stay-minutes setting) makes it a Stay. The GPS fixes collected while Unknown are given their label backdated when it resolves, which is exactly the hysteresis candidate and the backdate of step 3: the results do not change. A stop in the middle of a Leg does not make it Unknown. If it ends unresolved (the end of the data, or a gap) the existing rules apply: a Leg if it has enough GPS fixes, else dropped. Unknown is never a segment kind: stored and public kinds stay Leg and Stay. Say "Unknown", not "pending", for this state; the analyzer shows it in its own colour.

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

**The shared boundary rule (step 7a, decision [#126](../decisions/README.md#decision-126)).** A Leg reaches back to the Stay's last GPS fix and on to the next Stay's first, so the step between them is in the Leg. The test is made for each boundary:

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

**What changes the result** (the values and ranges are only in the [settings reference](../guides/settings-reference.md)):

| Tunable | What it does in the splitter | Settings reference |
|---|---|---|
| `MovingSpeedKn` | The speed above which a GPS fix is fast, and the line for a gap's average speed | [row](../guides/settings-reference.md#nasha-tracking-segments-movingspeedkn) |
| `MovingMinutes` | How long a candidate must last before the state changes | [row](../guides/settings-reference.md#nasha-tracking-segments-movingminutes) |
| `StayDiameterM` | The largest distance between any two GPS fixes of a Stay candidate | [row](../guides/settings-reference.md#nasha-tracking-segments-staydiameterm) |
| `StayMinMinutes` | The least time a stop must last to be a Stay candidate | [row](../guides/settings-reference.md#nasha-tracking-segments-stayminminutes) |
| `GapHours` | What a gap is, which also bounds the shared boundary GPS fix | [row](../guides/settings-reference.md#nasha-tracking-segments-gaphours) |
| `MaxPlausibleSpeedKn` | The cleaner's speed gate (an outlier is dropped before the splitter sees it) | [row](../guides/settings-reference.md#nasha-tracking-segments-maxplausiblespeedkn) |
| `MinLegGpsFixes` | The fewest own GPS fixes a Leg needs, or it is dropped | [row](../guides/settings-reference.md#nasha-tracking-segments-minleggpsfixes) |

The fixed rules are not settings: a Stay must span a local midnight in the zone at its centre (its time runs to the first GPS fix after a sat-still gap, step 5), a GPS fix's speed is its SOG when present and derived from the distance otherwise, and the shared boundary uses the gap setting. The Process timing settings (`Nasha:Tracking:Process:*`, the chunk span) change when and how a run is done, never what it produces.

Every accepted GPS fix is in at least one Segment, except the GPS fixes of dropped short Legs; a boundary GPS fix between a Stay and a Leg is in both (step 7a; decision #126 supersedes the earlier "exactly one Segment" rule). No GPS fix is in one Segment twice.
Distances are haversine on a sphere ([10](#10-constants-in-code)), within about 0.5% of the ellipsoid.
Limits: a boat moving faster than the moving speed for the moving time is a Leg even if it circles in a small area; a night whose GPS fixes spread over more than the diameter splits into candidates that may each miss the midnight and so become pauses; the step between a Leg and a Stay is in the Leg, but a step across a gap longer than the gap setting is in neither; a Leg with gaps reads short.

### 5.4 Running it and the segment store

- `PassageLogProcessor.RunAsync`: read, split, list stored Segments, plan created, updated and unchanged, then with `Apply`: upsert, remove stale, audit (`tracking.segments.compute`, field names `created`, `updated`, `removed`). It is the incremental run of [3.5](#35-the-two-ways-to-run-the-queue-budget-and-the-late-signal), or with `Rebuild` the one full-history run.
- Segments that the GPS fixes no longer produce are removed on apply (a run removes only within its own range, and only a Rebuild removes what a late GPS fix or a rule change would make stale).
- **An applied `Rebuild` first removes every stored segment of the vessel without reading it** (`ISegmentStore.DeleteAllAsync`), so a document in an old stored shape, which cannot be read, goes too; the run then writes the new ones, and a crash in between leaves a gap that the next run fills. **Before that purge, the rebuild reads each stored segment's id and public flag tolerantly** (`ISegmentStore.ListVisibilityAsync`: an old-shape document still lists, and a flag that is not a boolean reads as hidden) and carries the hidden ids (Legs and Stays) and the Owner-set Stay kinds over to the new segments with the same id ([6.9](#69-hiding-a-passage-s5)). **An ordinary run keeps the stored zones of a segment with an unchanged id**, as it keeps the Owner's choices (`SegmentChecks.KeepOwnerChoices`); a stored zone this machine does not know counts as absent. Only a rebuild derives a stored zone again. A Stay with another zone after a rebuild keeps its hidden flag and Owner kind by id; if the zone changes whether a Stay exists or where it starts, the overlap rule and the loss confirmation of any rebuild apply (`RebuildWithAnotherZoneFacts`).
- `ISegmentStore`: `UpsertAsync` writes by id, leaves an identical document alone and **keeps the stored public flag and an Owner-set Stay kind**; `SetPublicVisibleAsync` and `SetStayKindAsync` are the only calls that change them (a Stay with no kind reads as Marina, Default; a stored kind or source that is none of the allowed values, or one of the two without the other, fails the read with `InvalidDataException`); `ListAsync` returns Segments overlapping a range, oldest first; `DeleteAsync` removes by id.
- A corrupt document throws `InvalidDataException` naming the document and field.
- **What a rebuild carries over** (`StayChoices`, `PassageLogProcessor`):

```mermaid
flowchart TD
    start["tracking process --rebuild --apply"] --> list["Read every stored segment's id, flag and Stay kind, tolerantly"]
    list --> purge["Delete every stored segment of the vessel"]
    purge --> split["Split the position log again: new Legs and Stays, kind by StayKindDetector.Guess"]
    split --> sameid{"A new segment has the same id as a hidden one or an Owner's kind?"}
    sameid -- yes --> carry["Carry the flag and the Owner's kind to it"]
    sameid -- no --> span{"Does it overlap a hidden span or an Owner-kind span?"}
    span -- yes --> inherit["Hide it too, or give it the kind of the longest overlap, source Owner"]
    span -- no --> plain["Keep the default: visible, the detector's kind"]
    carry --> write["Write the new segments"]
    inherit --> write
    plain --> write
    list --> count["Count what could not be carried: hidden and kinds with no matching segment"]
    count --> ask{"Any lost, and not confirmed?"}
    ask -- yes --> refuse["Refuse before purging; the dry run lists the counts"]
    ask -- no --> purge
```

- Output (CLI) is counts, the longest and shortest duration and a `Took` line, never a position.

### 5.5 Who may read Segments

`GET /api/tracking/segments?from=&until=` (optional `vessel`): Crew, Lookout, Editor, Owner ([section 8](#8-who-sees-what)). No page calls any other track route.

### 5.6 The segments API

[`SegmentsApi`](../../Libs/NashaApi/Tracking/SegmentsApi.cs), mapped in NashaWeb `TrackingEndpoints.cs` and NashaFn `GetSegments.cs`; `no-store`, never anonymous.

- **With a range** (`from` or `until`; the timelapse's crew year is one): the Segments overlapping it, all at once. The widest range and the most segments are the two `Api*` segment settings; an explicit `from` is held to the widest range, and an answer with more segments than the setting is refused ("narrow it").
- **With no range** (the Where we are page): the whole log, **newest first, `SegmentsApi.PageSize` (40, a constant in code, not a setting) at a time**, by a cursor. `SegmentCursor` is an opaque base64url JSON `{vessel, start ticks, id, loaded}`: the oldest segment sent so far and how many have been sent. The next page is the segments strictly before that `(start, id)`, so a Rebuild or a new Stay arriving between pages cannot shift or repeat a row (a position, not an offset). A cursor for another vessel, a bad one or one sent with a range is a 400, never an exception. The total sent stops at `ApiMaxSegments` (the cursor carries `loaded`): the last page is cut to fit, carries `capped: true` and no `nextCursor` when older segments remain, and the page says "Older passages are not shown." A page of 40 can never trip the refusal above, because the smallest `ApiMaxSegments` is 100.
- The answer also carries `olderStay` (the Stay just older than the page when the next older segment is one, never counted in the 40, so the oldest Leg can be titled "X to Y" before the older page loads) and `legsOlder` (the Legs older than the page, so a Leg's number does not change as pages arrive). Both are sent to every role allowed to read segments, like the Stays themselves.
- Distances in nautical miles, speeds in knots.
- Each Leg carries its line as a GeoJSON Feature of a LineString with one time per coordinate: the GPS fixes in `[start, end]` from one range read, **cleaned with the current options**, simplified by `TrackSimplifier` with one tolerance for all Legs, doubled until the whole answer fits `TrackingApi.MaxPoints`. The cap on GPS fixes and points applies to each answer, so to each page: the simplification tolerance is one per answer, so a Leg is always on the same page and looks the same on every load; it differs from a Leg on another page only when that page's cap made the tolerance double. A page holding more than `TrackingApi.MaxGpsFixes` GPS fixes is refused.
- Stays carry centre and radius instead of a line, no speeds (`avgSogKn` and `maxSogKn` are null; both are nullable in the answer), and `stayKind` and `stayKindSource` (to every role allowed to read segments).
- Each Leg and each Stay carries `publicVisible` for the **Owner only** (null for every other role): the Owner's own flag, [6.9](#69-hiding-a-passage-s5).
- Exact positions, including inside privacy zones (S6). Logging is counts only.
- Tests: `Tests/NashaLib.Tests/Hosts/SegmentsApiFacts.cs`, `Hosts/LocationAccessFacts.cs`.

## 6. The public passages, computed at request time

[`PublicPassageSource`](../../Libs/NashaLib/Tracking/Stats/PublicPassageSource.cs) (behind `IPublicPassageSource`) gathers inputs on every uncached request; the pure [`PublicPassagesBuilder.Build`](../../Libs/NashaLib/Tracking/Domain/PublicPassagesBuilder.cs) applies the rules.
Decision [#103](../decisions/README.md#decision-103) replaced the stored `public-passages` record, its stamp and the processing step with this. The source returns **only** a `PublicPassageSet` (the allow-listed `PublicPassage`, `PublicPoint` and `PublicStay` records, `StayKind` and the rules-off flag), so no segment, GPS fix or position outside the builder's output reaches the anonymous path; `PublicPassageSourceFacts` and `PublicPassagesApiFacts` assert the types.
It never rebuilds the segments.

### 6.1 Inputs

1. Read the owner's settings through `ISettingsReader.GetAsync` (cached for `SettingsReader.CacheLifetime`); if they never loaded or cannot be read, throw (no publishing on catalog defaults).
2. `since` = [`Nasha:Stats:Since`](../guides/settings-reference.md#nasha-stats-since); `cutoff` = now (to the millisecond) minus [`Nasha:Public:DelayMinutes`](../guides/settings-reference.md#nasha-public-delayminutes) (with the delay at 0 the cutoff is now and the rules-off mode applies, [6.8](#68-the-rules-off-mode-delay-0)).
3. **With the rules on and no privacy zone saved the answer is empty** (the home berth would be published) and a fixed warning is logged; with the rules off (delay 0) no zone is needed.
4. List the stored segments. The **Legs** go through the rules below with their public flag. The **Stays** go through the same rules ([6.10](#610-stays-in-the-public-answer)). A segment that cannot be read (including a `publicVisible` that is not a boolean, or a Stay kind that is not allowed, or a Stay with no centre) throws, so the answer is an error, never an unchecked list.
5. For each Leg that ends at or after `since`, read **the cleaned GPS fixes from its start to its end** (one range read across all Legs, cleaned like the splitter, then sliced per Leg).
6. If there are any Legs or Stays, one more read of the GPS fixes: from the newest UTC day strictly before today (or the cutoff, if earlier) up to the newest day the store holds (`GpsFixReads.ReadNewestAsync`). These are the **reference GPS fixes**: the newest GPS fix, every GPS fix newer than the cutoff, and any GPS fix dated ahead of the clock.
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
    round --> write["Return the passages"]
```

In words:

- A Leg with fewer than two valid GPS fixes since `Since` is dropped and counted.
- With the delay at 0 (rules off), the Leg skips the three withholding rules and goes straight to the jump cut. There are no zones, so the zone trims do nothing.
- Otherwise the Leg is withheld if it is the latest Leg or an open Leg, then if it ends after the delay cutoff, then if any point or straight run of it is within the hold-back distance of a reference (the latest Leg's line, an open or untrusted Leg's line, every GPS fix newer than the cutoff, the newest trusted GPS fix, and where the newest stored segment of any kind ends).
- A Leg that passes is cut at impossible jumps, then trimmed against every privacy zone (GPS fixes inside the zone plus margin are dropped, the line is split, and each piece ends at the last real GPS fix outside the zone).
- Each piece is simplified and trimmed again, rounded, and capped to the newest passages. The passages are returned.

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

The builder output also carries counts for tests (too recent, latest, near the newest GPS fix, dropped short, dropped oldest, zone GPS fixes removed, zone pieces dropped, zone splits, ignored future GPS fixes, jump cuts, Legs removed because the Owner hid them); none is stored, served or logged.

Notes:

- **A bad coordinate fails closed.** A non-finite or out-of-range latitude or longitude (NaN, Infinity, latitude beyond 90, longitude beyond 180) in a reference GPS fix or the newest segment end means the builder cannot say where the boat is, so it publishes nothing; a Leg whose own line holds one is withheld whole, never drawn without the point. Ingest already refuses such values, so this guards hand-edited data.
- Hold-back, rule 7, uses the stored GPS fixes, **not the clock and not the segments**: the feed or the segments may be stale. The newest GPS fix is read apart so a Leg that ended near where the boat is now is withheld even when no segment says the boat came back.
- A lone glitch as the newest GPS fix cannot move the reference away from the real latest Leg, because the newest **trusted** GPS fix is also a reference, and so is where the newest stored segment (a Stay included, open or closed) ends: the passage log built it from cleaned GPS fixes, so a glitch in the raw reference read cannot fake it. It is a point only (`PublicPassagesRequest.NewestSegmentEnd`), never stored, served or logged; with no segment stored nothing is added.
- A GPS fix dated ahead of the clock can be the newest day in the store, so the read starts at the newest day strictly before today: a glitch dated later the same UTC day cannot hide the real newest GPS fix either (`GpsFixReadsFacts`, `PublicPassageSourceFacts`). The raw reference reads are not cleaned, so a glitch with a plausible present time can still become the newest trusted GPS fix and push the real one out of the set; the newest segment's end is the backstop (see L7).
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

### 6.4 The answer (nothing is stored)

`PublicPassageSet`: the passages (time and position per point, length) and whether the rules are off. Nothing about a withheld, hidden or in-zone Leg is in it. No document is written for the public passages.

### 6.5 What changes the answer, and when

Because it is computed from the stored Legs and the current settings, **every input takes effect on the next uncached request, with no run and no rebuild** (decision #103; this replaced the stamp, which blanked the whole list after any change, open item #48):

- a new closed Leg (it shows once it is past the delay and clear of the boat);
- the Owner hiding or showing a Leg or a Stay ([6.9](#69-hiding-a-passage-s5)); each has its own eye;
- the Owner changing a Stay's kind (the kind is public; the route clears the answer on its host, [3.2](#32-the-run-service));
- a changed delay, hold-back or zone (the settings reader refreshes within `SettingsReader.CacheLifetime`);
- the newest GPS fix moving the hold-back reference (read at request time);
- a rebuilt log (empty until the rebuild, with a fixed warning).

What can lag is only the cache windows of [6.6](#66-the-anonymous-endpoint). A visitor can see a just-hidden passage or Stay, or a Stay's old kind, until the memory cache (`PublicPassagesApi.CacheLifetime`) and the browser or edge cache (`PublicPassagesApi.CacheControl`) have expired.

**Fail closed.** An unreadable Leg, a `publicVisible` that is not a boolean, a store failure or a settings store that cannot be read gives an error or an empty answer (never an unchecked one), and the logs say it in fixed words with no data.

### 6.6 The anonymous endpoint

`GET /api/public/passages`, [`PublicPassagesApi`](../../Libs/NashaApi/Tracking/PublicPassagesApi.cs), anonymous, no parameters (a query string is ignored and never part of a key), vessel fixed to `nasha`.

```mermaid
flowchart TD
    visit["GET /api/public/passages"] --> http{"HTTP cache already holds the answer?"}
    http -- yes --> served["Served from the HTTP cache"]
    http -- no --> rate{"Over the rate limit?"}
    rate -- yes --> r429["429, no computation"]
    rate -- no --> apicache{"PublicPassagesApi memory cache fresh?"}
    apicache -- yes --> serve["Serve the kept answer"]
    apicache -- no --> compute["PublicPassageSource: read Legs, GPS fixes, settings; run the builder"]
    compute --> ok{"Readable and valid?"}
    ok -- no --> fail["An error, remembered briefly, never an unchecked answer"]
    ok -- yes --> serve
```

In words:

- A shared or browser HTTP cache may answer first (`PublicPassagesApi.CacheControl`, set by the hosts; the Static Web Apps route rule sets no header).
- Otherwise the request meets the rate limit, and over it the answer is 429 with no computation.
- Then `PublicPassagesApi` uses its own memory cache of the answer if it is fresh; otherwise one request at a time asks the source and keeps the result.
- The toggle **and any change to a stored setting** (the delay, the hold-back, a zone: `ISettingsReader.GetChangeToken`) clear this memory cache on **their own host** (`IPublicAnswerCache`); a computation that began before the clear never puts its older answer back (a generation counter); another host instance catches up within the cache windows. **A hide therefore shows up for visitors within the cache windows, not at once.**
- A failed or corrupt computation is remembered briefly (`FailureCacheLifetime`), so a failing store is not hit once per request.

- Answer: a GeoJSON-like `FeatureCollection` of `LineString`s, oldest first. Each feature has `type`, `id` (`passage-<n>`), `geometry` (`coordinates` as `[lon, lat]` to `CoordinateDecimals`), and `properties` (`startedAt`, `endedAt`, `times` one per coordinate to whole seconds, `distanceNm` to 0.1 nm); the collection has `privacyRulesOff`. Nothing else: no position of the boat, no count of withheld or hidden Legs, no reason.
- The answer has no field about hidden passages: no flag, count, id or time (`PublicPassagesApiFacts` checks the serialised text).
- **One narrow entry point:** `PublicPassagesApi` takes `IPublicPassageSource`, a clock, the limiter and the site options, and nothing else. It holds no segment store and no `IGpsFixStore`; the source's return type holds only `PublicPassage` records. The season timelapse and any other public reader of passages call the same source.
- Rate limit (decision #95: one shared limiter, the caller address is the last forwarded entry): policy `public-passages`, limit [`Nasha:Site:PublicRateLimitPerMinute`](../guides/settings-reference.md#nasha-site-publicratelimitperminute) per caller address; over it the answer is 429 with `Retry-After`-free fixed words and no computation.
- **UNVERIFIED until after a deploy:** the static web app rule for this route sets no `Cache-Control`, so the host's header should pass through. Check with a read-only `curl -sI https://<site>/api/public/passages`: with the rules on expect `PublicPassagesApi.CacheControl` ([section 10](#10-constants-in-code)); if ever tested with the rules off, `no-store`. No test pretends to verify it.
- **While the rules are off** (delay 0) the answer is served `no-store` (`PublicPassagesApi.CacheControlRulesOff`), so switching them on is not held back by a browser or edge copy; the memory copy is cleared by the settings change on the host that took it.
- **Caches** (three windows in a row, so allow about seven minutes from a setting change to a visitor in the worst case):
  1. the settings reader's refresh, `SettingsReader.CacheLifetime`;
  2. the API's own cache of the answer, `PublicPassagesApi.CacheLifetime` (the answer is computed at most once per window per host instance);
  3. the HTTP cache, `PublicPassagesApi.CacheControl`, set by the hosts on success only; the `/api/public/passages` rule in `staticwebapp.config.json` sets no header and sits before the `/api/*` no-store rule so that the host's header stands.
- **Cost:** every computation reads the Legs and the GPS fixes they span; the memory cache and the rate limit bound how often.
- **Errors are never cached:** both hosts set `Cache-Control: no-store` on every failure.
- Tests: `PublicPassagesApiFacts`, `PublicPassageSourceFacts`, `StatsApiFacts`, `TrackingHostFacts`.

### 6.7 No command

There is no `NashaApp tracking public` verb any more: nothing is stored to refresh. To see what the public sees, call `GET /api/public/passages` (locally through NashaWeb).

### 6.8 The rules-off mode (delay 0)

The privacy boundary is best effort (decision #94: AIS already shows the position), so the Owner may switch the public privacy rules off by **setting the delay to 00:00** on the settings page. There is no other switch (`PublicTrackingOptions.RulesOff`, one early branch in `PublicPassagesBuilder.Build`).

With the delay at 0:
- every stored Leg is public, **the newest and the open one included** (the open one up to its last stored GPS fix);
- there is no delay cutoff, no hold-back and no zone cut (the builder is given no zones);
- a GPS fix dated more than `FutureTolerance` ahead of the clock is left out of the line, so a bad clock cannot draw a wild line;
- kept as before: only a time and a position per point, the data-hygiene cuts (rule 8), simplification, rounding and the caps (rules 10 to 13), and Stays never published; a Leg the Owner hid stays out;
- no privacy zone is needed for the answer to be non-empty;
- the lifetime miles are never affected by the mode ([7.2](#72-live-no-delay)); they never read the public passages.

Switching to or from 0 takes effect on the next uncached request.
While the delay is 0 the response carries `privacyRulesOff: true`.
On the settings page the delay is a slider and an hh:mm field; saving 0 asks for a confirmation in plain words and the page shows a notice while the value is 0 (`DelayCtl.tsx`, `delay-clock.ts`).
"Live" with the rules off is only as fresh as the cache windows ([6.6](#66-the-anonymous-endpoint)).
Tests: `PublicPassagesBuilderFacts`, `PublicPassagesApiFacts` and the settings page tests (`DelayCtl.test.tsx`).

### 6.9 Hiding a passage (S5)

The Owner can hide any one passage (a Leg, decision #99) from the public and show it again, with one click on the eye in the corner of its card ([where we are](../guides/where-we-are.md)).
Decision [#100](../decisions/README.md#decision-100). **Default is visible**: nothing changes for a passage until the Owner hides it. **A Stay has its own eye** ([6.10](#610-stays-in-the-public-answer)): it is the same field, route and rules, and **hiding a Leg never hides the Stays at its ends** (nor hiding a Stay the Legs); the rest of this section is written about Legs, and the Stay differences are listed at its end.

- **The flag is a field on the Leg.** `Segment.PublicVisible` (default true) is stored in the Leg's own `segment` document ([section 4](#4-stored-records)); there is no other store, no time span and no id list. The live source reads it with the Leg, so there is no stamp or hash to keep in step.
- **Same id, same flag.** `ISegmentStore.UpsertAsync` never changes the stored flag, so a normal run keeps it when a Leg grows or is rewritten under the same id. Only `SetPublicVisibleAsync` (the toggle) changes it.
- **A Leg that overlaps a hidden Leg is hidden too (the overlap rule).** On every run, normal or rebuild, a Leg in the new output whose time range overlaps (more than a touching instant) a Leg that was hidden before the run is written hidden: a hidden Leg that splits is hidden in every part, a replacement whose start moved is hidden, and a merge of a hidden Leg with a visible neighbour is **hidden** (hidden wins). A stored Leg that is visible but now overlaps is set hidden after the upsert. It over-hides on purpose; the Owner shows a Leg again with the eye, and a Leg that does not overlap stays as it was. A hidden Leg removed altogether leaves nothing new. The run reports the count (`HiddenByOverlap`) and the audit entry names the field `hidden`. `PassageVisibilityOverlapFacts` covers each case on a normal run and a rebuild, over memory and the Cosmos store.
- **A rebuild carries the flag over by Leg id.** Before the purge it reads each stored segment's id and flag tolerantly (`ListVisibilityAsync`), keeps the set of hidden ids and writes `PublicVisible = false` on every new Leg with one of those ids. A hidden Leg whose id is **not** among the new ones (the splitter now starts the Leg at another time) is gone; the report and the confirmation below are about those ids.
  - **The dry run and the apply both warn** with that count (`NashaApp tracking process --rebuild`: "N hidden passage(s) have no matching leg ... a leg over the same time is hidden in its place; check the passages afterwards and hide again any that you want hidden").
  - **An apply with a count above zero is refused unless confirmed**, before anything is purged: the CLI dry run prints the count and `--apply` accepts it (the CLI sets `ConfirmHiddenLoss`, decision #123), `ProcessRunRequest.ConfirmHiddenLoss` in the runner (the first step fails with the same words), and on the button a **second confirmation** that quotes the count (`confirmHidden` in the request; `ProcessApi` runs a dry-run preview first, so nothing is changed before it is confirmed). The hand-run and runner paths call the same `PassageLogProcessor` rule.
  - After a confirmed rebuild the Process answer says how many hidden passages had no matching Leg, that a Leg over the same time is hidden in its place, and to check them. The report and the confirmation by id stay exactly as built even though the overlap rule now hides the replacement.
- **A flag that is not a boolean fails closed.** A segment document whose `publicVisible` is a string, null or a number is refused by the segment read (`InvalidDataException`, which the public path turns into a failure, never an answer), and reads as hidden when only ids and flags are listed for a rebuild.
- **Applies with the rules off** (delay 0): hiding is the Owner's explicit choice. It is applied last, so a hidden Leg still counts as a reference for the hold-back and the newest-GPS-fix rules (`PassageVisibilityBuilderFacts` pins it, for the latest Leg and for an open one).
- **The open Leg** can be hidden. It keeps its id while it grows, so the flag stays with it; it is never public while it is open.
- **The toggle:** `PUT /api/tracking/passages/{segmentId}/visibility`, body `{ "visible": bool }` (a body without `visible` is refused, never read as hide), Owner only and checked before the body is read on both hosts, `no-store`, body at most `PassageVisibilityRoutes.MaxRequestBytes`. Idempotent. An id that is not a stored Leg or Stay is NotFound. It writes one audit entry first (`tracking.passage.visibility`, field name `hidden` or `shown`, no id or time), sets the flag on the stored Leg document (ETag-checked, `CosmosSegmentStore.MaxWriteAttempts` tries), then clears the public answer kept in memory on this host. It starts no processing run: the public answer reads the flag live.
- **Hiding hides that passage only (decision #64 of the review).** The places where a hidden Leg starts and ends can still show where the neighbouring public Legs end and start. Neighbouring Legs are **not** trimmed; the eye says so and the Owner can hide those Legs too. The eye's words are in `passage-visibility.ts` (`VISIBILITY_ENDS_NOTE`).
- **A hide during a rebuild** can be lost: the rebuild reads the flags before the purge and writes the new Legs after it, so a toggle in between is overwritten and the Owner's card would still say hidden until reloaded. It needs a click inside the minutes a rebuild takes; check the passages after a rebuild (open item list).
- **The segments answer** carries `publicVisible` on each Leg and Stay for the **Owner only**. It means "not hidden by the Owner", **not** "the public can see it": the delay, the hold-back and the zones still apply. The eye's words say so.
- **When it shows.** The next uncached request sees the flag. On the host that took the toggle the memory cache is cleared at once; elsewhere, and for a visitor's browser or the edge, the cache windows apply ([6.6](#66-the-anonymous-endpoint)): `PublicPassagesApi.CacheLifetime` in each host instance and `PublicPassagesApi.CacheControl` for browsers and the edge, so a passage hidden a moment ago can stay visible for up to the sum of those two windows to a visitor whose browser or the edge already holds the older answer; nothing can recall a response already delivered. **The list is never blank while it waits** (open item #48 is replaced by this).
- **The lifetime stats are not affected** (decision #98: they read only the Segments' distances).
- **Stays (open item #75):** `StayChoices` carries a Stay's flag and an Owner-set kind over a run and a rebuild exactly as the Leg arithmetic above does, on the Stays' own spans: by id (a rebuild), then by overlap (a new Stay overlapping a hidden Stay is hidden; a new Stay overlapping an Owner-kind Stay takes its kind and source Owner, the largest overlap winning when two differ). The run counts them apart from the Legs (`HiddenStaysKept`, `HiddenStaysLost`, `HiddenStaysByOverlap`, `StayKindsKept`, `StayKindsLost`, `StayKindsByOverlap`); an unmatched hidden Stay or Owner kind adds to the same dry-run and apply warning, with its count (`PassageLogProcessor.LossMessage`), and an apply needs the same confirmation. A stored kind that cannot be read counts as lost, so the rebuild asks first. Every other Stay (source Default or Detected) gets the detector's current guess.
- Tests: `PassageVisibilityFacts` (builder, processor and rebuild, runner, button API, toggle API, segments flag), `SegmentStoreContract` and `SegmentDocumentFacts` (the flag in every store, tolerant reads, malformed flags), `PublicPassageSourceFacts`, `PublicPassagesApiFacts`, `ProcessHostFacts` (both hosts); site: `where.test.tsx`, `ProcessPositionsCtl.test.tsx`, `e2e/where-we-are.spec.ts`, `e2e/admin-settings.spec.ts`.

### 6.10 Stays in the public answer

Open item #75, decision [#107](../decisions/README.md#decision-107). The public answer has a second list, `stays`, beside the passages. **A Stay goes through the same rules as a Leg, in the same order, with the same functions** (`PublicPassagesBuilder.BuildStays` reuses the reference list, `NearAny`, the zone limit and the rounding of the Leg code; no rule, number or order of the Leg path changed, and `PublicPassagesNoChangeFacts` pins the Leg output by SHA-256 fingerprints recorded before the change, with and without Stays present).

| Order | Rule for a Stay | Same as the Leg rule |
|---|---|---|
| 0 | A Stay whose centre or radius is not a real number, or that starts before `Since`, is withheld whole (fail closed; a Stay stored without a centre or radius throws in the source) | rule 2 and the bad-coordinate note; a Leg is cut at `Since`, a Stay is a place, so it must start at or after it |
| 1 | The newest Stay (the one that ends last, with a trusted time) and an open Stay are withheld, **also with the rules off** | rule 4 (with the rules off a Leg's newest and open are published; a Stay's never are) |
| 2 | A Stay that ends further ahead of the clock than `FutureTolerance` has an untrusted time and is withheld, also with the rules off | rule 5 |
| 3 | (Rules on.) Public only if its end is at or before the cutoff; exactly on it is public | rule 6 |
| 4 | (Rules on.) Withheld if its **centre** is within the hold-back distance (inclusive) of any reference: the same list the Legs use, including the lines of the latest, open and untrusted Legs | rule 7 |
| 5 | Withheld if the Owner hid it (its own `PublicVisible`), also with the rules off | rule 15 |
| 6 | (Rules on.) Withheld if its circle touches a zone: the centre is within the zone's radius plus `ZoneSegmentMarginNm` plus **the Stay's own radius** (edge counts as inside) | rule 9 (a Leg is trimmed, a Stay is dropped whole) |
| 7 | Rounded like a Leg's points (`OutputDecimals`), times to whole seconds; at most `MaxPassages` kept, the newest, oldest first | rules 11 and 12 |

**Where a Stay is stricter than a Leg** (it can only publish less, never more): rows 0 (a Stay starting before `Since` is withheld whole), 1 (the newest and an open Stay are withheld also with the rules off), 2 (an untrusted time is withheld in every mode), 6 (a Stay is dropped whole at a zone, with its own radius added, where a Leg is trimmed) and 7 (the same cap), plus a Stay whose centre or radius is not a real number being withheld whole. Row 4 differs in the other direction only in form: the hold-back is measured from the centre because the centre is all that is published. Decision [#107](../decisions/README.md#decision-107) records the choice.

- **What leaves:** `PublicStay`: start, end, one position, the kind (Anchor, Mooring or Marina) and the Stay's place name (`Place`, null when none; decision [#133](../decisions/README.md#decision-133)). The name rides the same record, so rows 0 to 7 act on it as on the position: a Stay withheld, hidden, delayed, held back or inside a zone carries no name, and a Leg never does. No radius, no counts, no speeds, no flag, no stored id, no country and no source (`PlaceSource` stays internal). The API names them `stay-0`, `stay-1` ... by their place in the answer. The kind is public on purpose (decision #107).
- **Never from a Stay:** it adds nothing to a Leg's references, so no Leg's output changes whatever Stays exist.
- **Not built, by design:** the season timelapse stays Legs only.
- **Fails closed like a Leg:** a Stay that cannot be read (a malformed `publicVisible`, a kind or source that is not allowed, one without a centre) makes the whole call an error; settings that never loaded throw before anything is read. Same cache, same rate limit, same `Cache-Control` as the passages.
- **A hidden Leg does not hide the Stay at its ends**, and a hidden Stay does not hide a Leg: each has its own eye.
- **The kind route:** `PUT /api/tracking/stays/{segmentId}/kind`, body `{ "kind": "Anchor" | "Mooring" | "Marina" }` (a body without a valid `kind` is refused), Owner only and checked before the body is read on both hosts, `no-store`, body at most `StayKindRoutes.MaxRequestBytes`. It refuses an id that is a Leg or unknown (NotFound). It writes one audit entry first (`tracking.stay.kind`, field name `kind`, no id, time or value), sets the kind and the source Owner on the stored Stay (ETag-checked), clears the public answer on this host, and, only when something changed, asks for a processing run through `IProcessRequests` (the process-request queue, the same one new positions use) so step 2 recounts the nights. Idempotent: a repeat changes nothing and asks for nothing.
- Tests: `PublicStaysFacts` (each rule above, the Leg fingerprints), `PublicPassageSourceFacts`, `PublicPassagesApiFacts`, `PublicPassagesBuilderFacts` (the allow-lists), `StayKindFacts`, `StayNightFacts`, `ProcessHostFacts` (both hosts).

## 7. Step 2, the lifetime stats

[`LifetimeStatsProcessor`](../../Libs/NashaLib/Tracking/Stats/LifetimeStatsProcessor.cs) and [`LifetimeStatsCalculator`](../../Libs/NashaLib/Tracking/Domain/LifetimeStatsCalculator.cs).

### 7.1 What is counted

- Eight counters: miles sailed, passages, nights at anchor, nights on moorings, nights in marinas, **nights on passage**, **days sailed**, countries visited. **Nights on passage** (`nightsOnPassage`, decision [#114](../decisions/README.md#decision-114)) are the local midnights between the start and the end of every stored Leg that starts at or after `Since` (the open Leg and a hidden one too, live like the miles), in the Leg's stored `StartTimeZone`, by the same rule as a Stay's nights (`LegStaySplitter.LocalMidnightsBetween`). For a passage through several zones this is approximate by at most one night per zone change, and the ship's clocks are not modelled.
- **Days sailed** (`daysSailed`, decision [#119](../decisions/README.md#decision-119)): the distinct local calendar dates (yyyy-MM-dd) from the start date to the end date, inclusive, of every stored Leg that starts at or after `Since` (open and hidden Legs included), each in the Leg's stored `StartTimeZone` with the nights' fallback, counted once across all Legs (`LifetimeStatsCalculator`). Public stats response field `daysSailed`, no site UI yet.
- **Every counter is measured from the stored segments.** **Countries visited** (`countriesVisited`, decision [#131](../decisions/README.md#decision-131)) is the number of distinct non-null stored countries over every stored Stay that starts at or after `Since` (its country, from its centre; decision [#133](../decisions/README.md#decision-133)); a Leg has no country and counts nothing, so a country the boat only sailed through adds nothing. An open and a hidden Stay count, and a Stay with no stored country counts for nothing until a Rebuild fills it (the counter reads 0 until the production Rebuild has run). The endpoint answers zeros while no record is stored.
- **The miles come from the stored Segments only**: the sum of `DistanceM` of **every Leg segment, the open one included, that starts at or after `Since`**, rounded to 0.1 nm. Stays add no miles. The open Leg's distance runs to the newest processed GPS fix, so the miles tick up while the boat sails.
- **A passage is one Leg** (decision #99): the count of the same Leg segments, with the same rule. A Stay needs a local midnight (decision #91), so a Leg is a journey with no night in it; the where-we-are page already shows each Leg as a passage.
- **The nights come from the stored Stays only** (decision [#108](../decisions/README.md#decision-108)): a night is a local midnight in **the Stay's own stored zone** (`StartTimeZone`; an older document without one is derived from its centre with the same lookup, and one the lookup cannot answer counts in UTC) inside the Stay's closed span from its start to its end (`LegStaySplitter.LocalMidnightsBetween`, which uses the splitter's own midnight rule, so daylight saving and a skipped midnight behave alike); the counters never read the boat time zone setting, so a changed setting changes no counter. A Stay spanning three midnights is three nights, and one that ends or starts exactly at 00:00 counts that midnight. **Every stored Stay that starts at or after `Since` counts**, the open one, a hidden one and one inside a privacy zone included, summed by kind into nights at anchor, on a mooring and in a marina. A Stay with no kind is a Marina. A change of kind is recounted by the stats-only run that `PUT /api/tracking/stays/{segmentId}/kind` asks for through the process-request queue ([3.5](#35-the-two-ways-to-run-the-queue-budget-and-the-late-signal)).
- The stats apply no zones and no hold-back: distance sailed inside a privacy zone or on a Leg the public page holds back **counts** (true miles). There is no delay: the miles are live (decision #98).
- The processor and the calculator take nothing from the public passages (a test fails if a public-passages type appears in them).
- A straight line between GPS fixes cuts corners: expect a few percent low on a winding track, never high.

### 7.2 Live, no delay

- The stats have **no cutoff**: the public delay, the rules-off switch, the zones and the hold-back play no part, and no time is rounded. The record is as fresh as the last step 2 (it runs after every processing run).
- The processor lists the stored Segments (the stats step is always a full recount of them: small data, so it cannot drift; it reads every stored segment, [3.5](#35-the-two-ways-to-run-the-queue-budget-and-the-late-signal)). It reads the newest GPS fixes only to print the freshness line for a person at the command line; the queue's recount reads none.
- No public setting is read: the delay, the zones, the hold-back and the public passages do not matter to it.
- With `Apply`: upsert, then one audit entry with the changed counter names (`stats.lifetime.compute`). The actor is required.

### 7.3 The record and the endpoint

- Fields: the seven counters, `Since`, `ComputedAt`. **The record has no stamp and does not depend on the public record, so it can be newer or older than the public page** (it moves only when step 2 runs).
- `GET /api/stats/lifetime` ([`StatsApi`](../../Libs/NashaApi/Tracking/StatsApi.cs)), anonymous: no record gives zeros; a stored record is served as it is, whatever the delay.
- It returns `milesSailed` (nm), the five counts, `since` and `sources`; **no computed-at time**. It reads only the stored record.
- The query string is never read. Rate limit: the shared limiter, policy `public-stats`, the same site setting as the public passages. `Cache-Control` is `StatsApi.CacheControl` ([section 10](#10-constants-in-code)) on success only (the Static Web Apps config has the same rule before its `/api/*` no-store, and a test keeps the two equal). It is short on purpose: the counters are live (decision #108), so a Stay kind change must show within about the queue's own latency.
- **Consequence:** a change to the zones, hold-back or delay changes the public passages on the next uncached request and never changes the stats; a change to `Since` shows at the next step 2 run (and moves the public passages' earliest Leg too).
- `Nasha:Stats:Since` is the start of "lifetime"; UTC only, validated at startup ([reference](../guides/settings-reference.md#nasha-stats-since)).
- The stats are live (decision #98): no count is cut by the delay or by the current stay.
- Run by hand: `NashaApp tracking stats [--vessel nasha] [--apply] --env local|prod`.

## 8. Who sees what

| Data | Anonymous | Guest | Lookout | Crew | Editor | Owner | Route or setting | Role check in code |
|---|---|---|---|---|---|---|---|---|
| Current position | no | no | exact | exact | exact | exact | `GET /api/tracking/latest` (the simulated vessel needs Editor) | `TrackingApi.GetLatestAsync` (`TrackingApi.cs:57`, `:63`), `RoleGuard.RequireLocationAccess` (`RoleGuard.cs:37`) |
| Past passages | yes (delayed, trimmed) | yes | yes | yes | yes | yes | `GET /api/public/passages` | none: anonymous by design; reads only the live source's output |
| Season timelapse (a year's Legs) | yes (the public passages, delayed, trimmed) | yes (same) | exact | exact | exact | exact | `GET /api/timelapse/years`, `/years/{year}` | `TimelapseApi.ReadsExactLegs`, then `SegmentsApi.Authorise` for the exact source; the public source is the seam `ITimelapsePublicLegs` ([timelapse](timelapse.md#2-the-endpoints)) |
| Stays, exact (centre, radius, times) | no | no | exact | exact | exact | exact | in `GET /api/tracking/segments` | `SegmentsApi.GetSegmentsAsync` (`SegmentsApi.cs:57`, `:63`) |
| Stays, public (kind, two times, one rounded position) | yes (delayed, filtered like a passage) | yes | yes | yes | yes | yes | `GET /api/public/passages`, field `stays` | none: anonymous by design; reads only the live source's output ([6.10](#610-stays-in-the-public-answer)) |
| Segments and Leg lines | no | no | exact | exact | exact | exact | `GET /api/tracking/segments` | same; SWA route `/api/tracking/segments` allows `crew`, `lookout`, `editor`, `owner` |
| Raw GPS fixes | no | no | no | no | no | no | no route returns them; the CLI reads them for Navin with his sign-in | `ProductionGuard` on `NashaApp` (prod: `--env prod`, owner sign-in, confirmation) |
| Lifetime stats | yes | yes | yes | yes | yes | yes | `GET /api/stats/lifetime` | none: anonymous by design |
| Privacy zones | no | no | no | no | no | read and write | settings `Nasha:Public:PrivacyZones` (`/api/settings*`) | settings API read and edit roles (Owner), checked on every call; the page route `/admin*` is Owner |
| The tracking and public settings | no | no | no | no | no | read and write | the settings catalog rows of [section 9](#9-settings) | same (Editor sees only the rows whose read role allows it; these are Owner only) |
| Hide or show one passage (S5) | no | no | no | no | no | yes | `PUT /api/tracking/passages/{segmentId}/visibility`; SWA route `/api/tracking/passages/*` allows `owner` | `PassageVisibilityApi.CheckAccess` first, before a body is read, on both hosts (`NashaFn` test: `ProcessHostFacts`) |
| Which Legs and Stays the Owner hid (`publicVisible`) | no | no | no | no | no | yes | on the Leg or Stay in `GET /api/tracking/segments` | `SegmentsApi` sends it to the Owner only |
| Set the kind of a Stay (S3) | no | no | no | no | no | yes | `PUT /api/tracking/stays/{segmentId}/kind`; SWA route `/api/tracking/stays/*` allows `owner` | `StayKindApi.CheckAccess` first, before a body is read, on both hosts (`ProcessHostFacts`) |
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
| [`Nasha:Tracking:Segments:ApiMaxRangeDays`](../guides/settings-reference.md#nasha-tracking-segments-apimaxrangedays) | Widest segments range | Widest range one request may ask for | API | `SegmentsApi.ParseQuery` |
| [`Nasha:Tracking:Segments:ApiMaxSegments`](../guides/settings-reference.md#nasha-tracking-segments-apimaxsegments) | Most segments loaded in all | The page stops loading older passages here; a range with more is refused | API | `SegmentsApi.GetSegmentsAsync` |
| [`Nasha:Tracking:Process:DelayMinutes`](../guides/settings-reference.md#nasha-tracking-process-delayminutes) | Wait after new positions | The queue message's visibility delay (and of a message put back). A Stay kind change does not wait for it ([3.2](#32-the-run-service)). | run | `ProcessRequests`, `ProcessRequestHandler` |
| [`Nasha:Tracking:Process:RunLeaseMinutes`](../guides/settings-reference.md#nasha-tracking-process-runleaseminutes) | How long a run may hold the lock | The lease before another run may take over | run | `ProcessRunner.AcquireAsync` |
| [`Nasha:Tracking:Process:RunBudgetSeconds`](../guides/settings-reference.md#nasha-tracking-process-runbudgetseconds) | Time one run may use | The time budget of a run; the processing loop stops a margin before it | run | `ProcessRunner.RunStepsAsync` |
| [`Nasha:Tracking:Process:QueueStopMarginSeconds`](../guides/settings-reference.md#nasha-tracking-process-queuestopmarginseconds) | Stop this long before the time limit | How long before the budget the loop stops, after writing what it finished | run | `ProcessRunner.RunStepsAsync` |
| [`Nasha:Public:DelayMinutes`](../guides/settings-reference.md#nasha-public-delayminutes) | Public delay after departure | Rule 6 of [6.2](#62-the-rules-in-the-order-the-builder-applies-them); **0 switches the public privacy rules off** ([6.8](#68-the-rules-off-mode-delay-0)); saving 0 asks for a confirmation and the page shows a notice while it is 0. The page has a slider and an hh:mm field. | public | `PublicPassageSource` (`PublicTrackingOptions.Delay`, `RulesOff`), `DelayCtl.tsx` |
| [`Nasha:Public:HoldBackNm`](../guides/settings-reference.md#nasha-public-holdbacknm) | Keep clear of the boat's current position | Rule 7; not an anti-inference control (a Leg's end time and a cruising speed already bound where the boat can be); it stops a hop that ends where the boat is now | public | `PublicPassagesBuilder.NearAny` |
| [`Nasha:Public:PrivacyZones`](../guides/settings-reference.md#nasha-public-privacyzones) | Privacy zones | The circles trimmed out ([6.3](#63-zone-trimming-zonetrimmer)); with none and the rules on the answer is empty | public | `PublicTrackingOptions.ZoneAreas`, `ZoneTrimmer` |
| [`Nasha:Stats:Since`](../guides/settings-reference.md#nasha-stats-since) | Count lifetime stats from | Start of "lifetime"; also the public builder's earliest GPS fix | 2, public | `LifetimeStatsOptions` |
| [`Nasha:Site:PublicRateLimitPerMinute`](../guides/settings-reference.md#nasha-site-publicratelimitperminute) | Rate limit on public pages | Per-address limit of the two anonymous endpoints (and other public routes) | API | `PublicPassagesApi`, `StatsApi` |
| [`Nasha:Logbook:BoatTimeZone`](../guides/settings-reference.md#nasha-logbook-boattimezone) | Boat time zone | The zone the site shows crew times in; set by the system from the last valid GPS fix a run handled, not by a person (decision #139). For the splitter it is only the fallback when no zone can be found from a position (open item #87); the splitter and the counters no longer depend on it, so changing it re-judges nothing. | display, 1 (fallback) | `LogbookOptions`, `LegStaySplitter.Split` |

**In the catalog but not used by GPS fix processing today:** `Nasha:Tracking:PollMinutes`, `Nasha:Tracking:FastStoreDays`, `Nasha:Public:PassageVisibility`, `AisReminder`. See each entry's wired state in the reference.
The basemap settings (`Nasha:Basemap:*`) affect how the map loads, not how GPS fixes are processed.
A stored value replaces the appsettings one; the public source and `tracking stats` reload settings (the settings reader's cache) on every run or request ([settings guide](../guides/admin-settings.md)).

## 10. Constants in code

These are **not** catalog settings; their values live here and nowhere else.
Changing one needs a code change.

| Constant | Value | Where | Why |
|---|---|---|---|
| `PublicPassagesBuilder.ZoneSegmentMarginNm` | 0.2 nm | `PublicPassagesBuilder.cs` | The zone's only extra safety margin; covers rounding and map-line straightness |
| `PublicPassagesBuilder.MaxPlausibleSpeedKnots` | 40 kn | same | Jump cut: no line through a glitch (geometry only) |
| `PublicPassagesBuilder.MinStepMetres` (private) | 25 m | same | GPS fixes this close at the same time are not an impossible speed |
| `PublicPassagesBuilder.MaxPointsPerPassage` | 100 | same | Size of a published piece |
| `PublicPassagesBuilder.MaxPassages` | 100 | same | Keeps the answer small; the newest Stays are capped at the same number |
| `StayKindRoutes.MaxRequestBytes`, `MaxSegmentIdLength` | listed in the [settings reference](../guides/settings-reference.md#constants-not-settings) | `StayKindApi.cs` | Bounds of the kind route; their values are stated there only |
| `PublicPassagesBuilder.StartToleranceM` | 20 m (doubled until it fits; stops past 1,000,000 m) | same | Simplification start |
| `PublicPassagesBuilder.FutureTolerance` | 15 minutes | same | A GPS fix dated further ahead has no trusted time |
| `PublicPassagesBuilder.OutputDecimals` (private) | 4 decimals (about 11 m) | same | Rounding of published positions |
| Earth radius | 6,371,008.8 m | `TrackSimplifier`, `ArcDistance` | One constant for every distance (haversine) |
| `PositionLogCleaner.MetresPerSecondPerKnot` | 1852/3600 | `PositionLogCleaner.cs` | Unit |
| `LifetimeStatsCalculator.MetresPerNauticalMile` | 1852 | `LifetimeStatsCalculator.cs` | Unit |
| `PublicPassagesApi.CacheLifetime` | 60 s | `PublicPassagesApi.cs` | One computation a minute per host instance |
| `PublicPassagesApi.FailureCacheLifetime` | 5 s | same | A failing computation is not repeated per request |
| `PublicPassagesApi.CacheControl` | `public, max-age=300` | same | Browser and shared cache window (the host sets it; the static web app rule sets none) |
| `PublicPassagesApi.CacheControlRulesOff` | `no-store` | same | The answer while the delay is 0 holds the live position, so no browser or edge keeps it. `staticwebapp.config.json` sets no header on this route, so the host's choice stands (unverified live) |
| `PublicPassagesApi.CoordinateDecimals` | 4 | same | Served rounding |
| `StatsApi.CacheControl` | `public, max-age=60` | `StatsApi.cs` and `staticwebapp.config.json` | The counters are live; a short window lets a Stay kind change show within a couple of minutes (it was an hour until 2026-12-12) |
| `SettingsReader.CacheLifetime` | 30 s | `SettingsReader.cs` | First of the three windows |
| `SegmentsApi.PageSize` | 40 | `SegmentsApi.cs` | Segments in one whole-log answer (not a setting) |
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
| Functions timeout | 10 minutes | `Webs/NashaFn/host.json` (`functionTimeout`) | App-wide (no per-function timeout in the isolated worker); the budget setting's range plus the stop margin stays under it, and the lease must outlast both (checked at start-up). Decision #128 |
| Course guard | 1e-6 m | `LegStaySplitter.Measure` | A course is not reported below it |
| Delay slider step on the settings page | 5 minutes (`DELAY_STEP_MINUTES` in `delay-clock.ts`; any whole minute is valid in the field and the API) | `Webs/NashaSite/src/components/admin/settings/delay-clock.ts` | Convenience only; not a rule |
| Process queue names | `process-requests`, `process-requests-poison` | `AzureProcessQueue` | Infrastructure names |

## 11. Known limits and what this protects

**The standard is best effort** (decision #94).
The boat's AIS transmits her position publicly all the time, so this pipeline does not try to stop a determined person who watches AIS or who combines responses over time.
What it does: the public sees only past passages, at least the delay old, never the newest Leg, never the places inside a privacy zone, and never a position that is not a real recorded GPS fix.
The rules stay simple so they are easy to read, test and keep correct.

Limits, in plain words (L1 to L7 are named so other docs can point at them; they are not the labels of any earlier review):

- **L1, the boat's clock (no received-at stamp):** GPS fixes carry the boat's own clock, so a boat with a wrong clock can bypass the delay. A server received-at stamp on each GPS fix, and a delay measured from it, is not built.
- **L2, no real privacy zones yet (the home berth and other places):** **no real privacy zones are configured yet.** The mechanism is built and tested, and with the rules on and no zone saved the public answer is empty (a fixed warning is logged), so nothing is published until a zone is set. S4 places are not hidden until a zone is set.
- **L3, a published Leg can vanish when the boat comes back near it.** The hold-back is re-checked on every uncached request, so a Leg that was shown can disappear from the next answer once the boat is within the hold-back distance again. Someone who compares answers over time could learn the boat is back in that area. Accepted: making a published Leg permanent would break the rule that a Leg near the boat is withheld.
- **L4, the hold-back compares points, not straight lines, of the latest Leg.** A Leg whose end is near a long straight run of the latest Leg (a silent gap) is not held back unless a point of the latest Leg is also near. (The reverse is covered: a Leg's own runs are tested against every reference point.)
- **L5, map lines are straight in the map's projection** (Mercator), not great-circle arcs. Over a very long straight run (hundreds of miles with no GPS fix) the drawn line can pass inside a zone's radius even though the great-circle test passed. No position inside the zone is published, but the line is drawn across it.
- **L6, cache windows.** After a change (a zone, the delay, the hold-back, a hide, a new Leg) the old answer can still be served for up to the cache windows ([6.6](#66-the-anonymous-endpoint)). The hold-back reads the newest GPS fix at request time, so a boat coming back near a published Leg is withheld on the next uncached request.
- **L7, the glitch backstop is only as fresh as the segments.** A glitch with a plausible time can still be the raw newest GPS fix. The end of the newest stored segment covers it only while the segments reach the boat's real place; if the boat has moved since step 1 last ran (or the tracker is off after a short last hop that made no segment), the real newest GPS fix may be missing from the references. Best effort ([decision #94](../decisions/README.md)); the raw read is not cleaned and no threshold was added.
- **An end shows the anchorage.** Consecutive passages show where the boat stopped (the end of one) and for how long (the gap to the next start). Inherent in publishing passages with times. **Public Stays make it explicit** (decision [#107](../decisions/README.md#decision-107)): after the delay and the same rules, the place, the dates and the kind of a stay are published on purpose.
- **The kind is public and unverified.** Every Stay reads Marina until the Owner says otherwise, so a public "Marina" may only mean "not set yet".
- **A kind change is not instant for visitors:** the queue's pickup, the run and the stats cache add up to about two minutes ([3.2](#32-the-run-service)), longer while a run from new GPS fixes is still waiting out its process delay; the public answer's own caches are the L6 windows.
- **`NashaApp tracking process` and `tracking stats` ignore stored Owner settings** (open item #79, found while testing the stay work): the CLI used `StayDiameterM` 400 after the Owner stored 450, so a threshold changed on the settings page leaves the CLI and the hosts on different thresholds. Until it is fixed, change segment thresholds in the settings and run the Process button (the hosts' own run) instead of the CLI.
- A Leg is public up to its true start and end, so its start can be a place the boat left days ago and has not returned to. The hold-back protects only against the boat's present place.
- The hold-back does not stop inference from timing and speed; the delay does.
- A Leg with a long pause or a silent gap is one passage with its straight line across the gap; the hold-back and the zones apply to that line like any other.
- **S5:** the hide half is built ([6.9](#69-hiding-a-passage-s5)); the **override text** ("Somewhere in the Gulf Islands") is **not built** and its two settings are dropped from the catalog (no setting hides the public location or overrides its text). A passage hidden a moment ago can stay visible for a visitor whose cache holds the older answer.
- **The lifetime stats record has no stamp** ([7.3](#73-the-record-and-the-endpoint)): a change to the delay, zones or hold-back never changes the miles.
- **The caller address rule is unverified live.** The rate limiter takes the last `X-Forwarded-For` entry; if the platform adds its own address there, every visitor shares one limit. It is not a privacy control ([rate limiting](rate-limiting.md)).
- Whether Static Web Apps compresses `/api` answers, and whether it caches an error on the public route, is unverified.
- The live Cosmos containers were not exercised by the tests (fakes and Sqlite); nothing here has been proven against production data.
- A hand run has no time budget: a step that outlives the lease (`RunLeaseMinutes`) lets a queued run take over the lock, and the hand run's release then leaves the record alone.
- A Leg's start and end zones are stored, and a crossing into another zone shows as different `StartTimeZone` and `EndTimeZone`; the Stay's zone is the one at its centre. In open water the lookup answers with a fixed-offset `Etc/GMT` zone, so a midnight there is where the offset puts it, not where the ship's clocks were.

- **With the rules off nothing is held back** (the newest and the open Leg and every zone are public); a short delay above 0 publishes a passage soon after it ends, while the newest Leg, the open one and the hold-back still apply.
- **Stats versus published** (best effort, decision #94): the lifetime miles are the true live miles of the stored Legs (decision #98), so they include distance inside a zone and on Legs the public page holds back. They show the total, never where.

**Reviewer checklist for leaks.**
1. `PublicPassagesApi`, `IPublicPassageSource` and `PublicPassage`/`PublicPoint`: no field other than time and position per point and the length; no segment store and no `IGpsFixStore` in the public API.
2. `PublicPassagesBuilder.Build`: the latest, open and newer-than-cutoff Legs never reach the output; the hold-back uses the newest GPS fix read apart; `ZoneTrimmer` runs before and after simplification and every published point is a real GPS fix.
3. `PublicPassageSource` reads only the Leg and Stay segments, the newest GPS fixes and the settings; its logs carry fixed text only, and the toggle's audit entry carries field names only.
4. The anonymous route is the only public one; its cache rule is success only; the page calls no tracking, latest or logbook route when signed out (`e2e/where-we-are.spec.ts`).
5. Rounding: 4 decimals, whole seconds, 0.1 nm.
6. Hidden passages: the public answer, its logs and the stats carry no flag, count, id or time of a hidden passage; `PublicLeg.PublicVisible` has no default, so a caller cannot forget it; the flag in the segments answer goes to the Owner only; a flag that cannot be read as a boolean fails the read (never reads as visible).
7. Stays: a public Stay has only a start, an end, one rounded position and the kind; no radius, count, speed, flag, id or source ([6.10](#610-stays-in-the-public-answer)); the kind route and the eye are Owner only on both hosts and in the Static Web Apps rules.
8. One door: `PublicPassagesApi` takes only `IPublicPassageSource`, whose return type holds only the allow-listed public records (`PublicPassageSourceFacts` walks the type graph).

## 12. Operations

| I want to | Run | Notes |
|---|---|---|
| Check the Legs and Stays | `NashaApp tracking process --env local` | Dry run; prints counts. Compare with what you remember. |
| Store them | `NashaApp tracking process --apply [--env prod]` | Processes what is unprocessed, in loops until nothing is left (a loop line of counts each). `--rebuild` removes every stored segment and works them all out again (keeps hidden Legs hidden by id; with hidden Legs that no longer match the dry run prints a WARNING and `--apply` accepts it, [6.9](#69-hiding-a-passage-s5)); it is the only way to take in late GPS fixes and the only run that derives a stored zone again. A rule or zone change applies forward only, so a rebuild is optional. Prod: `--env prod`, owner sign-in, typed `prod`. |
| Refresh the lifetime miles | `NashaApp tracking stats --apply --env prod` | After step 1. |
| Do both in order, with the lock | the **Process positions** button on the settings page (Owner) | `Rebuild` asks first, and asks a second time with the count when hidden passages would lose their Leg id ([6.9](#69-hiding-a-passage-s5)). The same service as the queue. |
| Wait for it | nothing | New positions queue one run after the process delay. |

- Order when running by hand: step 1, step 2. A run that stops ("Stopped after step N") is finished by hand.
- After a deploy that changes a rule: the public passages change at once; the miles are stale until the processing run (or step 2 by hand) runs.
- **Deploying a splitter rule change needs one Rebuild** (decision #137): the zones, countries and shared boundary GPS fixes are filled in only by a Rebuild. The Countries visited counter reads 0 until a Rebuild fills the countries (decision #131).
- A Stay kind that does not move the counters: look at the Process card's last summary first (a failed step names itself), then [processing stuck](../runbooks/processing-stuck.md).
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
| `ProcessRequests`, `ProcessRequestHandler` | `Process/` | The flag, the message (`RequestAsync` after the delay, `RequestNowAsync` at once), the handler | `ProcessRunFacts` |
| `ProcessRunner` | `Process/ProcessRunner.cs` | Lock, lease, budget, audit, the two steps | `ProcessRunFacts`, `Hosts/ProcessHostFacts` |
| `PositionLogCleaner` | `Domain/PositionLogCleaner.cs` | Cleaning and the speed gate | `LegStaySplitterFacts` |
| `LegStaySplitter` | `Domain/LegStaySplitter.cs` | Legs, Stays, metrics | `LegStaySplitterFacts` |
| `PassageLogProcessor` | `Stats/PassageLogProcessor.cs` | Step 1 | `PassageLogProcessorFacts` |
| `ISegmentStore` and stores | `Storage/` | Segment documents, including the public flag (`SetPublicVisibleAsync`, `ListVisibilityAsync`) and the Stay kind (`SetStayKindAsync`) | `SegmentStoreContract`, `SegmentDocumentFacts`, `StayKindFacts` |
| `StayKindDetector` | `Domain/StayKindDetector.cs` | The kind guess | `StayKindFacts` |
| `StayChoices` | `Stats/StayChoices.cs` | Carries the Owner's hides and kinds over a run and a rebuild | `StayKindFacts`, `PassageLogProcessorFacts` |
| `StayKindApi` (`Libs/NashaApi/Tracking/`) | `StayKindApi.cs` | The Owner's kind route: audit, store, clear the cache, request a run at once | `StayKindFacts`, `StayKindRecountFacts`, `Hosts/ProcessHostFacts` |
| `PublicStay`, `PublicStaySegment` | `Domain/PublicPassages.cs`, `Domain/PublicPassagesBuilder.cs` | The public Stay and what the rules need of a stored one | `PublicStaysFacts`, `PublicPassagesNoChangeFacts` |
| `WhereView` and friends (`Webs/NashaSite/src/components/where/`) | `WhereView.tsx`, `StayKindButton.tsx`, `public-api.ts` | The one Where we are view for crew and public; the Owner's eye and kind control | `e2e/where-we-are.spec.ts`, `stays.test.tsx` |
| `PassageVisibilityApi` (`Libs/NashaApi/Tracking/`) | `PassageVisibilityApi.cs` | The Owner's toggle | `PassageVisibilityFacts`, `Hosts/ProcessHostFacts` |
| `SegmentsApi` (`Libs/NashaApi/Tracking/`) | `SegmentsApi.cs` | The private segments route | `Hosts/SegmentsApiFacts` |
| `PublicPassagesBuilder` | `Domain/PublicPassagesBuilder.cs` | Every public rule (pure) | `PublicPassagesBuilderFacts`, `PublicPassagesReviewFacts`, `PublicPassagesSegmentFacts` |
| `ZoneTrimmer`, `ArcDistance` | `Domain/` | Zone trimming | `PublicPassagesBuilderFacts` |
| `TrackSimplifier` | `Domain/TrackSimplifier.cs` | Douglas-Peucker with time, distances | `TrackingApiFacts` |
| `GpsFixReads` | `Stats/GpsFixReads.cs` | Window and newest-GPS-fix reads | `GpsFixReadsFacts` |
| `PublicPassageSource`, `IPublicPassageSource` | `Stats/PublicPassageSource.cs` | The live source: inputs, builder, fail closed | `PublicPassageSourceFacts`, `PublicPassagesSettingsFacts` |
| `PublicPassagesApi`, `IPublicAnswerCache` (`Libs/NashaApi/Tracking/`) | `PublicPassagesApi.cs` | The anonymous route and its memory cache | `Hosts/PublicPassagesApiFacts` |
| `LifetimeStatsProcessor`, `LifetimeStatsCalculator` | `Stats/`, `Domain/` | Step 2 | `LifetimeStatsProcessorFacts`, `LifetimeStatsCalculatorFacts` |
| `StatsApi` (`Libs/NashaApi/Tracking/`) | `StatsApi.cs` | The anonymous stats route | `Hosts/StatsApiFacts` |
| `ProcessApi` (`Libs/NashaApi/Tracking/`) | `ProcessApi.cs` | The Process button's routes | `Hosts/ProcessHostFacts` |
| `ProcessRequestsFunction` (`Webs/NashaFn/Apis/Queue/`), `LocalProcessWorker` (`Libs/NashaApi/Common/`) | | The queue consumers | `ProcessRunFacts`, `Hosts/ProcessHostFacts` |
| `TrackingCommands`, `ProcessCommand`, `StatsCommand`, `ImportGarminCommand` | `Commands/` | The CLI verbs | `PassageLogProcessorFacts`, `ImportGarminFacts` |
| `RoleGuard` (`Libs/NashaApi/Common/Auth/`) | | Location access | `Hosts/LocationAccessFacts` |

## 14. Changes in flight (not built)

Nothing here is current behaviour.
The delay in minutes with 0 meaning rules off is **built** and described in [6.8](#68-the-rules-off-mode-delay-0), [6.5](#65-what-changes-the-answer-and-when), [7.2](#72-live-no-delay) and [9](#9-settings).

**Built (2026-12-12, open item #75, not deployed):** Stay kinds, the Owner's kind route, public Stays and the night counters by kind (decisions [#107](../decisions/README.md#decision-107) and [#108](../decisions/README.md#decision-108)), and one Where we are view for crew and public ([#109](../decisions/README.md#decision-109)). Open: a detector that guesses anything but Marina; Stays in the season timelapse; open item #79 (the CLI ignores stored settings).

**Built (2026-12-11):** the lifetime stats count the stored Leg segments, the open one included, with no delay at all, and no longer depend on the public passages, so they count distance inside a privacy zone ([7](#7-step-2-the-lifetime-stats)). Decision #98 records it. **Also built:** the public passages are computed at request time (decision #103), so there is no stored public record, stamp or public processing step.

### Requirements that disagree with the code

Navin decides requirements; this lists where they differ from what is built:

- **S2**: the requirement was updated on 2026-12-11 to match the code (past passages as lines of real GPS fixes after the delay; no regions).
- **S3**: the requirement was updated on 2026-12-11 (a delay in minutes, 0 switches the rules off). The code publishes by Leg age and distance from the boat; with the delay at 0 the newest and the open Leg are public.
- **S4**: the requirement was updated on 2026-12-11 (trimmed at radius plus a margin, not applied at delay 0).
- **S2** also: with the rules off the newest passage, which ends where the boat is, is public.
- **S5** (hide or override at any time): the hide half is built ([6.9](#69-hiding-a-passage-s5)); the override text is not built.
- **S6** (Crew and Lookout see exact, live, inside zones): matches; there is no live feed, only the last known GPS fix.
- **S8**: nights by kind are measured from the stored Stays since 2026-12-12 (decision #108); countries are counted from the stored segments since 2026-12-12 (decision #131).
- **S11**: nothing in GPS fix processing; the reminder setting is not read here.

## 15. Simplification candidates

**These are observations for Navin to discuss, not decisions.**

| Candidate | Where | Cost today | What would go | What must stay |
|---|---|---|---|---|
| Three caches in a row | `SettingsReader.CacheLifetime`, `PublicPassagesApi.CacheLifetime`, `PublicPassagesApi.CacheControl` ([section 10](#10-constants-in-code)) | A setting change or a hide takes the sum of the windows to reach a visitor; hard to reason about | Drop the middle one (the computation is now the cost it would save) | A cache or limiter that protects the anonymous route and its cost |
| One more special case in the builder: `RulesOff` | `PublicPassagesBuilder.Build`, `PublicPassageSource` (no zone needed), `PublicPassagesApi` (`privacyRulesOff`) | The mode touches three places | Drop the mode if it is not used | The Owner's one switch and its confirmation |
| Many small rules in the builder | `PublicPassagesBuilder.Build` (15 rules, 2 trims, untrusted-time handling) | Each rule is tested but the interactions (future-dated GPS fixes, two trims, caps) are the hardest part to review | Drop untrusted-time handling if the trusted-clock assumption is acceptable; one trim if simplification is done first or never | Delay, latest Leg never, open Leg never, hold-back, zones |
| Steps 1 and 2 are separate steps | `PassageLogProcessor`, `LifetimeStatsProcessor` | Step 2 reads only the Segments | Nothing needed now | Two steps with a clear order |
| Duplicated limits | `TrackingApi.MaxGpsFixes` and `MaxPoints`, `PublicPassagesBuilder.MaxPointsPerPassage` and `StartToleranceM`, two simplification tolerance loops, two rounding places (builder, API), two `ToSeconds` helpers | Same idea, several numbers | One simplification helper and one rounding helper | The numbers themselves |
| `GapHours` in two roles | cleaner (gate not compared across a gap) and splitter (gap speed rule) | One number, two meanings, and the catalog text says a gap "ends a segment" | Fix the label; no code change needed to simplify | The gap handling itself (the tracker is often off) |
| Two time zone settings (merged) | Was `Nasha:Tracking:Segments:BoatTimeZone` plus `Nasha:Logbook:BoatTimeZone`; now only the latter, which is the display zone and the splitter's fallback | Easy to set one and forget the other | Done: one zone setting, now written by the system from the last GPS fix a run handled (decision #139) | The splitter needing a zone |
| Unused or placeholder settings | the catalog rows listed in [section 9](#9-settings) | A setting that changes nothing looks live | Mark them "Coming soon" or remove them | n/a |

Ruled out by Navin (2026-12-11): a stored cleaned line on each Leg. The public source reads and cleans the GPS fixes of each Leg itself, and decision [#103](../decisions/README.md#decision-103) lists that cost as accepted.

Things that must stay whatever is simplified:
- the one narrow source as the only thing the anonymous passages endpoint reads, returning only the builder's output type;
- the hold-back and the latest and open Leg exclusions, the delay, and zone trimming with real GPS fixes;
- audit first and fail loudly on every step;
- the splitter's rule that a Stay needs a midnight (Navin's rule, 2026-12-10).
