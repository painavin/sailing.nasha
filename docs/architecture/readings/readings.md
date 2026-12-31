# Readings: the boat's counters, gauges and events, kept with their history

> Feature: [Readings](../../features.md#readings).
> Last updated: 2026-12-21. **Phase 2 built, on `main`:** the area, the three stores (memory, SQLite, Cosmos `readings`), the one writer, the five routes, counters, gauges and events, the "On board today" tiles on the stats page, the Add reading and Add a meter dialogs and the correction icon. **Not built:** the check-in wiring (there is no check-in handler in the code yet; `ReadingsFeed` is the one call it makes), charts, derived counters, a poller, (phase 3, the maintenance jobs following a counter series, is built on `main`: see [maintenance](../logbook/maintenance.md)).
> The boat's own values arrive through the [boat check-in](../boat/boat-checkin.md), the stats page and the logbook read them, and nothing else decides what a reading means.

## 1. The design in short

- **A reading is a value of a named series at a time, with a source.** A series is one thing the boat measures: "Port engine hours", "Watermaker hours", "Fridge temperature", "Bilge pump runs". Anything may read a series; no feature owns one.
- **Three kinds of series, all built.** A **counter** only goes up (hours, cycles, miles): the only kind maintenance will use. A **gauge** is a value now (a temperature, wind, current). An **event** is a run with a start and a length (the bilge pump ran for 40 seconds). Nothing is done with the data yet except to record it and show it: no charts, no derived counters.
- **Three sources, one way in.** `manual` (typed on the site), `poll` (the server asks something; not built) and `push` (the boat's gateway sends it in the check-in). All go through one function, so the rules (newest wins, sanity checks, how often history is kept) are written once.
- **Our id and the boat's key are separate.** A series has its own id that never changes and that jobs will point at. The boat's Signal K path (`propulsion.port.runTime`) is a field on the series (the **feed**), with a scale and an offset to our unit. Renaming or remapping a series never touches its readings.
- **Every stored reading expires 90 days after it is written,** by Cosmos's own time-to-live, which counts from the **last write** of a document (a corrected reading, or a gauge hour document rewritten for a new point, lives 90 days from that write), so no timer is needed. The **series document** (the definition, and a copy of the latest value) never expires, so a quiet watermaker keeps its value and jobs keep their series. **Deleting a series deletes everything stored for it.**
- **Each series has a category and an audience.** The category groups the tiles on the stats page (Engines, Power, Water, Fuel, Refrigeration, Other). The **audience** is who may read the series; the Owner chooses it, and a new series starts as Crew.
- **Readings are a new area** (`Libs/NashaLib/Readings/`) with its own store, API and container, so the stats page and the logbook both read it without depending on each other.

## 2. Words

| Word | Meaning |
|---|---|
| Series | One named measurement of the boat, with a kind, a unit, a category, an audience and optionally a feed. |
| Kind | `Counter`, `Gauge` or `Event`. Fixed when the series is made. |
| Reading | A counter's value at a time, a gauge's one-minute point, or an event's run (`at` is its start, the value its length in seconds). |
| Source | `Manual`, `Poll` or `Push`. |
| Feed | The Signal K path a series is filled from, with a scale and an offset to our unit. A series with no feed is manual only. |
| Latest | The newest reading of a series by time, kept in the series document (for an event, the last run). |
| Audience | Who reads the series: Public, Crew, Lookout, Editor or Owner ([section 4](#4-who-may-do-what)). |
| Category | One of Engines, Power, Water, Fuel, Refrigeration, Other. A stored value that is missing or unknown reads as Other. |
| History | The stored readings behind the latest, kept 90 days. |

## 3. The schema

One Cosmos container **`readings`**, partition key `/vesselId`, with the container's default time-to-live switched on (`-1`: nothing expires unless a document carries its own `ttl`) and an index only on `type`, `seriesId` and `at`, with the composite index `at` descending then `id` descending that the history query orders by (`Infra/modules/cosmos.bicep`). SQLite for local runs has the same documents in the table `reading_documents` (created at start) and deletes expired rows at start in place of the time-to-live. Every date is UTC epoch milliseconds ([time and dates](../common/time-and-dates.md)). Only reading documents carry `ttl`; the series and meta documents have none.

**The series document** (one per series, never expires):

```json
{
  "id": "series:m-7k2q9xvd",
  "vesselId": "nasha",
  "type": "series",
  "name": "Port engine hours",
  "kind": "counter",
  "unit": "h",
  "category": "Engines",
  "audience": "Public",
  "feed": { "path": "propulsion.port.runTime", "scale": 0.0002777778, "offset": 0 },
  "latest": { "value": 1340.0, "at": 1766222040000, "source": "push", "key": "propulsion.port.runTime" },
  "lastHistory": { "at": 1766222040000, "value": 1340.0, "step": 1.0 },
  "createdAt": 1766311200000
}
```

`lastHistory` is the thinning mark of a counter's feed (the last history document written and the rise since the one before); it is never sent to the site.

**A counter reading, or an event run** (one document each, all expire; `value` is the counter's value, or the run's length in seconds):

```json
{
  "id": "reading:m-7k2q9xvd:20261220T091400Z:push",
  "vesselId": "nasha",
  "type": "reading",
  "seriesId": "m-7k2q9xvd",
  "value": 1340.0,
  "at": 1766222040000,
  "source": "push",
  "key": "propulsion.port.runTime",
  "ttl": 7776000
}
```

- **The id of a reading** is the series, the time (whole seconds) and the source, so a repeated check-in or a double click writes the same document and nothing twice (the check-in's rule 1 for deltas). For an event, the time is the run's start.
- **`key`** is the path the boat sent, kept so a number can be traced to what the boat said. It is null for a manual reading.
- **`ttl`** is `Nasha:Readings:RetainDays` in seconds, set when the document is written.
- **A gauge's hour document** holds up to 60 one-minute points (`min`, `avg`, `max`, `at`, `source`, `key`) of one series for one hour, so 90 days of a gauge is about 2,200 documents. It is the same `type` and `seriesId` (so the delete reaches it) and has `at` = the start of the hour and `points`; its id is `reading:{series}:h{yyyyMMddTHH}`. A point is keyed by its minute alone: a repeat, or a second source for that minute, is the same point. The document's `ttl` is set when its first point is written. The series' `latest` holds the newest point's average.
- **Counter values** have at most 2 decimals; every value is rounded to that when written.
- **Meta document** (one per vessel, id `meta`): `recordedPathsVersion` (the version the boat compares with, raised when the set of feed paths changes) and the **seen paths**, the Signal K paths that arrived but are in no series, names and the time last seen only, no values; at most 200, the oldest drop out, and a path already listed is rewritten only after an hour.

```mermaid
flowchart TD
    M[Add reading dialog] --> W[One writer in NashaLib]
    P[Boat check-in: Signal K deltas] --> W
    Q[Poll, not built] --> W
    W --> S[(series: latest, never expires)]
    W --> H[(readings: history, expires in 90 days)]
    S --> ST[Stats page: On board today]
    S --> LG[Logbook: jobs, phase 3]
```

## 4. Who may do what

The levels are **Public** (anonymous and guest), **Crew**, **Lookout**, **Editor** and **Owner**, in that order: each sees everything the one before sees, and more. A Lookout reads whatever Crew reads and cannot edit. The comparison is `SeriesAudiences` in `Libs/NashaLib/Readings/Domain/ReadingModels.cs`, inside this area.

| Action | Public | Crew | Lookout | Editor | Owner |
|---|---|---|---|---|---|
| Read the series whose audience is at or below the caller's level (the latest, as tiles) | Public ones | yes | yes | yes | yes |
| Read the feed, the key and the history | no | yes | yes | yes | yes |
| Add a reading | no | no | no | yes | yes |
| Correct the latest reading | no | no | no | manual only | any |
| Make, change or delete a series, and choose its category and audience | no | no | no | no | yes |
| Send a reading from the boat | the boat's own token only ([boat check-in](../boat/boat-checkin.md)) | | | | |

- **A series above the caller's level is simply absent** from the list and is 404 on its history, on every read. The check runs on the server for each request; hiding a tile in the page is not access control.
- **The Owner decides the audience.** Whether a value that could be matched to a place (a depth, a local wind) is public is the Owner's choice; no automatic check is made. No series ever carries a position.
- **Accepted races, no guard:** a job save can pass its meter check just before the series is deleted (the usage count was 0), leaving a job on a deleted meter; and two series saves at the same instant can both pass the name and feed-path uniqueness checks. Both windows are tiny and for the Owner or an Editor only; nothing is added for them.
- **A reading at the latest's own second** from the site with another value is refused (409, "a reading at that time already exists, use the edit icon"); the same value is accepted again and changes nothing. A manual gauge point in the latest's minute replaces that point and moves `latest` with it.
- **Simulated vessels** follow the logbook's rule: a write on a `sim` vessel needs an Editor.
- **A series that is in use cannot be deleted.** Before deleting, Readings asks the logbook through one small interface (`IReadingsUsage`: how many jobs follow this series?). The logbook registers its own answer (`LogbookReadingsUsage`: one count of the jobs, of any status, that follow the series); `NotUsedReadingsUsage` is only the default when nothing else is registered. If any job does follow it, the delete is refused (409, "used by N maintenance jobs"). Nothing is stored for this check. When the series is not in use, its documents are deleted with it: every reading, hour and run document of the series (a query by `seriesId`, in batches of 100 in the vessel's partition), then the series document last. If the call is cut short, the leftover documents are unreachable and expire by their own time-to-live.
- **Every write is audited** (`reading.add`, `reading.correct`, `series.save`, `series.remove`, and `reading.boat.lower` for a boat reading below the latest): the names of the fields, and for a correction the old and the new value (`value.old=`, `value.new=`), never the whole document.

## 5. The API

Five routes. Route constants are in `Libs/NashaApi/Readings/ReadingsContracts.cs`; the hosts only map them (NashaWeb endpoints and NashaFn triggers).

| Method | Route | Who | Does |
|---|---|---|---|
| GET | `/api/readings` | anyone; **the answer follows the caller's level** | Anonymous and guest: the Public series, `{ series: [ { id, name, kind, unit, category, value, at, source } ] }` (an event also has `runsLast24Hours`), with no feed, key, audience or history. Crew and above: every series at or below their level, each with its audience, feed and key; with `?series=<id>&from=&to=&cursor=&limit=` also that series' history, newest first, at most 500, with a cursor (a counter's readings, a gauge's one-minute points with `min` and `max`, an event's runs with the length as the value). The Owner also gets `seenPaths`. |
| PUT | `vessels/{v}/readings/series/{id}` | Owner | Makes or changes a series (`name`, `kind` on create only, `unit`, `category`, `audience`, `feed`). `DELETE` on the same route removes it. |
| POST | `vessels/{v}/readings/series/{id}/readings` | Editor, Owner | `{ value, at, acceptLower }`: adds a manual reading. For an event, `value` is the length in seconds and `at` the start. |
| PUT | `vessels/{v}/readings/series/{id}/latest` | Editor, Owner | `{ value }`: replaces the value of the latest reading (and of its stored document), keeping its time and source. For an event, the length of the last run. |

- **One answer per page.** The stats card and the Add reading dialog both come from the one `GET`. The reading route has no vessel in it (it is `nasha`), as the public stats route has none; the writes take the vessel as the logbook does.
- **One `GET`, the answer by role, as posts do** ([posts](../content/posts.md)): an answer for a caller who is not signed in is `Cache-Control: public, max-age=60` (`ReadingsApi.PublicCacheControl`); an answer for a signed-in caller, a Lookout included, is `private, no-store`, so one person's answer is never cached for another. The `/api/readings` rule in `staticwebapp.config.json` sits before `/api/*` and sets **no** header, so the host's header stands (as for `/api/public/passages`); a test checks the rule's place and that it sets none.
- **Rate limits:** the public answer is limited per address like the public stats route (`SiteOptions.PublicRateLimitPerMinute`); writes are limited per person (`ReadingsApi.WritesPerMinute`).
- **Concurrency: last write wins, no ETag for the caller.** The store replaces a document conditionally and applies the change again if another write landed in between (at most three tries, then 409), so a rename and a feed write never undo each other.
- **The feed has no route of its own.** Deltas arrive in the check-in; the server routes each one whose path equals a series' feed to the writer ([section 6](#6-the-one-writer-and-the-feed)).

## 6. The one writer and the feed

`ReadingsWriter` (`Libs/NashaLib/Readings/Domain/`, a plain state machine with an injected clock, no I/O) decides; `ReadingsRecorder` applies the decision to the store; every source calls the recorder.

1. **Refuse** a value outside its kind's range (counter: 0 or more and below 100,000,000; gauge: absolute value below 100,000,000; event: a length from 0 to 86,400 seconds), a value that is not finite, or an `at` more than five minutes ahead of now.
2. **A counter lower than the series' latest** is refused (400, field `acceptLower`) unless the request says `acceptLower` (a meter may be replaced or reset). A boat reading lower than the latest is stored but flagged in the audit log, never refused, because the boat is the sensor. A reading older than the latest (a backfill) is kept and is not held to this rule. Gauges and events have no such rule.
3. **Write the history document** by id (a repeat is a no-op), with its `ttl`. A gauge's point goes into its hour document (a point identical to the one there writes nothing).
4. **Move the latest** only when this reading's `at` is newer than the latest's. An older reading is kept and leaves the latest alone.
5. **The boat's feed is thinned.** A counter's latest moves at most once a minute and a history document is written at most once an hour (and at once when the value rises by more than twice the last step, or is lower than the latest). A gauge keeps one point per minute (a second value in a minute already held is dropped; an older point is kept without moving the latest). Every event run is kept once, by its start. The two intervals are limits ([section 8](#8-limits)).

```mermaid
sequenceDiagram
    participant G as Boat gateway
    participant K as Check-in handler (not built)
    participant F as ReadingsFeed
    participant W as ReadingsRecorder and writer
    participant S as Store
    G->>K: POST check-in with Signal K deltas
    K->>F: ApplyAsync(vessel, deltas)
    F->>W: add value, at, push, path (scaled)
    W->>W: check the value, apply the thinning rule
    W->>S: write the history document, then move the latest
    K-->>G: 200 with recordedPathsVersion from GetRecordedPathsAsync
```

- **`ReadingsFeed`** (`Libs/NashaLib/Readings/ReadingsFeed.cs`) is the entry point the check-in will call: `ApplyAsync` for Signal K deltas (plain values for counters and gauges; a plain value for an event is rejected), `ApplyPointsAsync` for a gauge's one-minute summaries (`min`, `avg`, `max`, `at`) and `ApplyRunsAsync` for finished event runs (`start`, length). It also notes the paths in no series, and `GetRecordedPathsAsync` gives the list and version for the check-in's response. **The check-in handler does not exist yet, so none of this is wired; wiring it is these calls.**
- **The recorded-paths list the check-in will use is the list of feed paths** of all series. Changing a feed raises `recordedPathsVersion`, and the gateway fetches the new list. Paths in no series are discarded on arrival, as the check-in says, except that their **names** go to the seen-paths list.
- **The scale and offset** turn Signal K's SI value into our unit (seconds to hours: 1/3600; kelvin to degrees Celsius: offset -273.15). The writer rounds after scaling.
- **Idempotent and order-tolerant:** the reading id carries the time and source, so the check-in's replayed buffer after an outage writes nothing twice and out-of-order readings land in the history without moving the latest backwards.

## 7. The site

- **The stats page** has a card **On board today**, drawn from `GET /api/readings` after the page loads (the page is static, so no value is built into it). It shows **tiles grouped under a heading for each category** that has one, in the order Engines, Power, Water, Fuel, Refrigeration, Other. A tile shows the name, the value and unit (for an event, the last run's length, and "N runs in the last 24 hours"), and where it came from and how long ago ("boat, 2 minutes ago", "manual, 12 days ago"). A manual series that has not been read for 30 days (`QUIET_DAYS`) shows its age in the warning style, as text and an icon, never colour alone. An Editor and the Owner also see the tile's audience as text.
- **Two small icons on each tile, for an Editor and the Owner only:** **add** ("Add a reading for Port engine hours") opens the Add reading dialog with that series chosen, and **correct** ("Correct the latest Port engine hours reading") turns the value into an editable box in place (Enter saves with `PUT .../latest`, Escape cancels; an Editor on a manual reading only, the Owner on any, with the note "The boat will replace this at its next update" on a boat reading). There is no global Add reading button.
- **The Add reading dialog:**
  - **Meter:** a choice of every series (the Maintenance page passes a `filter` so it offers counters only), preselected from the tile it was opened from. The Owner is offered "Add a meter" under it.
  - **Reading** (a counter or a gauge): a number labelled with the unit, and under it "Last: 412 h, manual, 12 days ago". For an event the box is the **length in seconds** and the time is **Started**.
  - **When:** a date and time on the boat's calendar, now by default.
  - **Save** and **Cancel**; Enter saves and Escape cancels, focus is trapped in the dialog and goes back to the icon. A counter value below the latest shows "Lower than the last reading. Save anyway?" and sends `acceptLower`. On a phone the dialog is a full-width sheet with the numeric keypad.
- **The Owner makes a series on the same card,** with one **Add a meter** button in the card header (also offered under the meter choice in the Add reading dialog). The dialog asks for the name, the unit, the **kind** (Counter, Gauge or Event), the **category**, **who sees it** (the audience) and an optional "feed from the boat" that lists the seen paths and takes the scale and offset. Each tile's menu has **Edit the meter** (the same dialog; the kind cannot change) and **Delete the meter** (after a confirmation; a refusal is shown in words). Settings holds only `Nasha:Readings:RetainDays` and the two thinning intervals.
- **Light and dark themes, WCAG 2.2 AA:** every control is labelled, the dialogs trap and return focus, both icons have an accessible name, and nothing relies on colour.

## 8. Limits

This document owns these numbers. The constants are in `ReadingsOptions.cs` (`ReadingLimits`) and `ReadingsApi.cs`, and are listed in the [settings reference](../../guides/settings-reference.md).

| Limit | Value |
|---|---|
| Series per vessel | 50 |
| Name | up to 60 characters, unique among the vessel's series (ignoring case) |
| Unit | up to 10 characters |
| Category | one of Engines, Power, Water, Fuel, Refrigeration, Other |
| Audience | one of Public, Crew, Lookout, Editor, Owner (default Crew) |
| Feed path | up to 200 characters, one series per path |
| Counter value | finite, 0 or more, below 100,000,000, 2 decimals |
| Gauge value (and its min and max) | finite, absolute value below 100,000,000, 2 decimals |
| Event length | 0 to 86,400 seconds (24 hours) |
| A reading ahead of the clock | at most 5 minutes |
| Points in one gauge hour document | 60 |
| History kept (`Nasha:Readings:RetainDays`) | 90 days (1 to 365) |
| Feed: latest moves at most (`Nasha:Readings:LatestIntervalSeconds`) | once a minute per series (1 to 3600 seconds) |
| Feed: history written at most (`Nasha:Readings:HistoryIntervalMinutes`) | once an hour per series (1 to 1440 minutes) |
| A history answer | at most 500 readings, newest first |
| Seen paths kept | 200 names, oldest drop out |
| Request body | 4 KB |
| Public answer cache | 60 seconds |
| Writes per person | 60 a minute |

## 9. Privacy and safety

- **No safety path goes through here.** The bilge, anchor and other alarms keep their own path ([alarms](../notify/alarms.md)). A series records what happened; it never raises, delays or silences an alert, and nothing here changes who gets alerts.
- **The Owner's choice is the rule.** Who sees each series is the Owner's decision (its audience); there is no automatic privacy check. A series never carries a position, and making a series Public is the Owner's decision.
- **The boat's key and the path names** are never in the public answer, since they reveal what is on the boat.
- **No personal data** is stored. A manual reading records no name; the audit entry records the signed-in account as every audit entry does.
- **The seen-paths list holds names only,** never values.
- **Photos and files:** none.

## 10. Build phases

| Phase | What | Notes |
|---|---|---|
| 1 | The design. | Done. |
| 2 | **Built on `main`:** the area, the stores (Cosmos, SQLite, memory), the writer, the five routes, counters, gauges and events, the audience and category, the feed entry points (`ReadingsFeed`), the On board today tiles, the Add reading and Add a meter dialogs and the correction icon, the `readings` container and its time-to-live in Bicep. | Navin deploys the Bicep after a what-if. The check-in is not built, so the feed is not wired. |
| 3 | **Maintenance hooks up.** A job's `meter` becomes a series id (`meterId`); the form picks a counter series; the job's current reading is the series' latest; a job saves with a series id and the save checks that the series exists (400, no such meter); the logbook answers `IReadingsUsage` for the delete check; the `Nasha:Maintenance:Meters` setting goes; the job's own `doneReading` stays as its history and as the base of the next due reading. The Add reading button on the logbook's Maintenance page comes with this phase. | **Built, on `main`.** The logbook reads series through `IReadingsReader` (`ListSeriesAsync`: id, name, unit, kind, audience and latest of each series) and keeps only the counters the caller may read; a job's `meterId` must be one of them. |
| Later | Charts with notes pinned to points in time, derived counters, a poller, the Owner's choice of which paths are recorded and on which page ([Signal K data and charts](../../features.md#signal-k-data-and-charts)). | Needs a short trial of the write cost and the gateway's one-minute summaries first. |

## 11. Not built

- Charts; a counter derived from events; the poller; the check-in wiring (the handler does not exist); an edit or delete of an older reading than the latest; an export; a "rate of use" estimate; alerts of any kind on a reading.

## 12. Code layout and tests

```text
Libs/NashaLib/Readings/Domain/            ReadingModels (series, reading, audience, category), ReadingsWriter (the rules)
Libs/NashaLib/Readings/Storage/           IReadingsStore, the document store over memory, SQLite and Cosmos (container readings)
Libs/NashaLib/Readings/                   ReadingsOptions, ReadingsRecorder, ReadingsFeed, ReadingsServices
Libs/NashaApi/Readings/                   ReadingsApi, ReadingsContracts
Apps/NashaWeb/Apis/Readings/              endpoints (mapping only)
Webs/NashaFn/Apis/Http/Readings/          triggers (mapping only)
Webs/NashaSite/src/components/readings/   the card, the dialogs, the model and the API calls
```

- **Tests** (`Tests/NashaLib.Tests/Readings/`): the writer's rules with edge cases for each kind (a value on each limit, a reading exactly five minutes ahead and one second more, an equal time, an older manual reading, a repeated check-in, a replayed buffer out of order, a counter reset with and without `acceptLower`, thinning on the minute and hour boundaries, gauge points on the minute and across hour documents, an event exactly at its limits); the stores through one shared contract (memory and SQLite; the Cosmos store is the same code over the container, whose query text and Bicep are tested); the delete cascade leaving none of the series' documents and none of another's; the role matrix with literal expectations for every route and caller (in the API and over HTTP on NashaWeb); the public answer holding only Public series and no feed, key, audience or history; the cache header per role; the static web app rule; the options validation.
- **Site tests:** unit tests for the model, the dialogs and the icon rule; a dist test that the built stats page holds no value; e2e (`readings.spec.ts`) for the tiles, the dialogs, the correction, the Owner's meter dialog and menu, a phone width and axe in both themes, with every `/api/*` call stubbed.
- **The architecture rule** that no area reads another area's folder allows the logbook and the stats page to call Readings through one small interface, `IReadingsReader` (the latest of a series), and Readings to call the logbook through one, `IReadingsUsage`, and nothing else.
