# Observability

> Feature: [Monitoring and diagnostics](../../features.md#monitoring-and-diagnostics).
> Last updated: 2026-12-30 (docs review: the site's address `www.svnasha.com`, closed item numbers removed, links and statuses corrected). Earlier: 2026-12-19 (the run lock lease telemetry, section 8.6). How the site watches itself and how a failure is diagnosed. How to read the timing and diagnose an error: [section 8](#8-operations-diagnosing-a-failure-and-reading-timing). Rate limits: [rate-limiting](rate-limiting.md).

Code: `Libs/NashaApi/Common/Diagnostics/` (`TraceReference`, `RequestTimer`, `ApiTiming`, `DependencyTimingListener`, `ProcessInfo`, `HostStartLogger`, `UnhandledFailure`), `Libs/NashaApi/Diagnostics/` (`HealthApi`, `ClientLogApi`), `Infra/modules/{monitoring,budget,availabilityTest,actionGroup,processPoisonAlert}.bicep`.

## 1. Trace reference in every error

Every `/api` answer carries `X-Trace-Id` (the Application Insights operation id), shown to people as "Reference" with a shortened id. Server lines are structured (`ILogger`), with counts and ids only, never free text from a request.

The sign-in line names the person (`Signed in: <name> <email> <oid> roles=...`; values pass `UntrustedText.ForLog` against log injection) because a failed recording could not be diagnosed without knowing whose it was. Never logged: tokens, secrets, client secrets, the raw request body, the full claim set (claim types only) or an exception's message.

## 2. The browser reports its own failures

`POST /api/client-log` is a first-party endpoint that takes a small, validated, rate-limited failure record (a blob write refused, an upload interrupted). The Application Insights JavaScript SDK is not used: it would add an origin and storage and loosen what is sent.

## 3. Timing and dependencies

Every API call is timed in four places: the host's own request record, the `Server-Timing` response header, one warning per slow call plus one line per cold-start call, and Cosmos and Blob calls as Application Insights dependencies (Cosmos with its request charge). The host start is logged so restarts can be counted.

The slow-call threshold is owned by `ApiTiming.SlowThreshold`; [section 8.2](#82-read-api-timing) explains how to read the tables. The documented Application Insights integration for isolated-worker apps and the SDKs' own Activity sources are used; OpenTelemetry mode is not (it switches the whole app's telemetry model).

## 4. Health and keep-warm

`GET /api/health` (`HealthApi`) answers `status`, the service name, the build version and the environment; it touches no store and is public on purpose. The footer health badge re-checks it periodically from the browser, which also keeps the Functions HTTP instance warm (a timer wakes the wrong instance on Flex, always-ready instances cost a baseline, and an outside ping would also fire when nobody is browsing).

## 5. Timeouts, retries and concurrency on the site

Logbook reads time out and retry once on the site (`AbortSignal.timeout` and `AbortSignal.any`); writes are never retried (a repeated POST could create a second note).

The server states its own timeouts: `functionTimeout` in `Webs/NashaFn/host.json` is ten minutes, an app-wide fixed bound (never -1) well under the scale-in grace and with room for a Reprocess; one passage-log run may use up to nine of them (values: [settings reference](../../guides/settings-reference.md)).

## 6. The outside availability test

> **Deferred: off by default, to be evaluated last** (Navin, 2026-12-08). `deployAvailabilityTest` is `false` in `Infra/main.bicep`, so nothing below is deployed; `Infra/modules/availabilityTest.bicep` is kept ready to switch on. The options being weighed:
> - **a standard availability test**, as described below but at 2 locations every 15 minutes: roughly $7 a month (price not verified: the pricing page was unreachable from the sandbox);
> - **a classic URL ping test**: free, but retired on 30 September 2028;
> - **a scheduled GitHub Actions check** of `/api/health`;
> - **nothing until server alarms are built** (the boat watchdog).
>
> Whichever is chosen, the check must run **outside** `svnasha-fn`: a stopped app can't alert about itself.

`svnasha-fn` refuses to start when a required setting is missing (for example the storage endpoints, §3.1), and then nothing it runs works:

- the API,
- boat check-ins,
- and later the watchdog and alarms.

So a check from **outside** has to watch it.
If the standard test is chosen, it's this (`Infra/modules/availabilityTest.bicep`, production only; this section owns the values, which are the module's current defaults):

- **`svnasha-webtest`**: an Application Insights **standard** availability test (not the deprecated URL ping test) on `GET https://www.svnasha.com/api/health`.
  - It runs every **5 minutes** (the shortest a standard test allows) from **3 locations**:
    - East US (`us-va-ash-azr`)
    - South Central US (`us-tx-sn1-azr`)
    - West US (`us-ca-sjc-azr`)
  - It passes only on HTTP 200 with `"status":"ok"` in the body, within 30 s, with one retry, and also checks the TLS certificate has at least 7 days left.
  - Going through `www` means it also fails if the Static Web Apps backend link is lost.
  - The function app's own hostname can't be tested directly: the link answers 401 there whether the app is up or not.
- **`svnasha-webtest-alert`**: a metric alert (severity 1) when **2 or more** of the 3 locations fail within 5 minutes, sent to `svnasha-alerts` (the `NASHA_ALERT_EMAIL` address).
  - It's skipped, like `svnasha-alerts`, when that variable isn't set at deploy time; the test still runs and shows in the portal.
  - Email is not the alarm path (§2.6), so this is an operations alert, not a boat alarm.
- **What `/api/health` shows** (`Libs/NashaApi/Diagnostics/HealthApi.cs`): `status`, the service name, its build version and the environment name.
  - Nothing secret or personal, and it's public on purpose.
  - It touches no store, so it answers whenever the host is running, and not at all when the host failed to start.

## 7. Spending alerts and the poison queue

- `Infra/modules/budget.bicep`: an Azure budget with alerts at set amounts and billing-problem alerts; if Azure suspends the subscription the alarms stop working.
- `Infra/modules/processPoisonAlert.bicep`: an alert when a passage-log run message lands on the poison queue.
- `Infra/modules/actionGroup.bicep` (`svnasha-alerts`, the `NASHA_ALERT_EMAIL` address): the destination of operations alerts. Email is not the alarm path; a boat alarm is Pushover ([alarm-delivery](../notify/alarm-delivery.md)).

## 8. Operations: diagnosing a failure and reading timing

Everything lands in Application Insights `svnasha-appi`, which writes to the Log Analytics workspace `svnasha-log` ([architecture](../architecture.md)). Code: `Libs/NashaApi/Common/Diagnostics/` (`TraceReference`, `RequestTimer`, `ApiTiming`, `ProcessInfo`, `DependencyTimingListener`, `HostStartLogger`), `Webs/NashaFn/ApiTimingMiddleware.cs`, `Libs/NashaApi/Logbook/LogbookApi.Media.cs` (the upload lines), `Libs/NashaApi/Diagnostics/ClientLogApi.cs` and `Webs/NashaFn/Apis/Http/Diagnostics/ClientLog.cs` (the browser's reports), and on the site `Webs/NashaSite/src/lib/client-log.ts`, `src/lib/trace-reference.ts`, `src/api/report.ts`. The queries are written from the SDKs' documented schemas: run each once after a deploy that changes telemetry and correct a column name if it differs (8.5).

### 8.1 Diagnose a failure from the logs

Use this when an error appeared (for example "PDF upload failed") and you must find out why **without asking anyone to open DevTools**.

#### 8.1.1 Ask for the reference

Every API answer carries an `X-Trace-Id` header (the W3C trace id, which is the Application Insights `OperationId`).
The site shows its first 12 characters in the error text:

> The logbook answered with an error (HTTP 500).
> Press Try again in a moment.
> **Reference: 4bf92f3577b3.**

Ask for that, or for the time and what he was doing.
Find it with `OperationId startswith "<reference>"` (the "everything about one reference" query).
A 500 body also carries the full `traceId`.

**No reference in the message** means the answer did not come from our code (the host or the Static Web Apps proxy failed first), or the browser never got an answer (network, CSP, CORS).
The browser reports that case itself (table below), so look for a `ClientEvent` near the time (the "browser reports by event" query).

#### 8.1.2 What is logged, and where

| Failure | Where you see it | Table and message |
|---|---|---|
| Any call the server refused (400 validation, 401/403, 404, 412) | the server, one line per call with the reason | `AppTraces`, `ApiOutcome <Function> refused status <n> kind <Kind> fields <names> reason <text>` (400, 404, 412 at Information; 401, 403 at Warning) |
| A 5xx we returned or the host returned after our middleware started | the server | `AppTraces` `ApiOutcome <Function> failed status 5xx`, plus `AppExceptions` and the `Unhandled failure` error for an exception |
| A 5xx or hang before our code ran | only the host's own record and the browser report | `AppRequests` (`ResultCode`), `ClientEvent api.call-failed ... reference` empty |
| Upload steps | the server | `AppTraces`: `UploadRequested`, `SasIssued write`, `UploadRenewed`, `UploadVerified`, `UploadAlreadyReady`, `AttachmentRemoved`; failures `UploadBlobMissing`, `UploadVerifyFailed` (Warning) |
| A read link issued | the server | `AppTraces` `SasIssued read ... valid <s> s` (lifetime only, never the link) |
| A note written | the server | `AppTraces` `NoteWritten create/update ...` (counts and flags, never the text) |
| Cosmos status and request charge, Blob operations | the server | `AppDependencies` (the Cosmos and blob dependency queries in 8.2.2) |
| The browser's direct write to blob storage refused, blocked (CORS, CSP), lost or aborted | the browser, reported | `AppTraces` `ClientEvent upload.failed step put/block/commit ...` |
| A link renewal that failed | the browser, reported | `ClientEvent upload.link-renew-failed` |
| Photo EXIF read, decode, encode or "too large" failed | the browser, reported | `ClientEvent photo.failed step exif/decode/encode/too-large` |
| A script error or unhandled promise rejection on a logbook page | the browser, reported | `ClientEvent page.error step error/unhandledrejection` (error class and a hash of the message only) |
| A logbook API call that ended in a network error, timeout, abort or 5xx | the browser, reported | `ClientEvent api.call-failed step network/timeout/aborted/server-error` |
| Reports the server refused (bad shape) | the server | `ApiOutcome PostClientLog refused status 400 ... fields <field>` (the field name, never the value) |

The `ClientEvent` line has a fixed template, so its named properties are in `customDimensions` (`Properties`): `Event`, `Step`, `Operation`, `Status`, `ErrorCode` (Azure's `x-ms-error-code` when the browser could read it), `ErrorName`, `BlockIndex`, `BlockCount`, `Bytes`, `Attempt`, `DurationMs`, `Page`, `Reference`, `Fingerprint`, `ContentType`, `Browser`, `Os`, `ServerTiming`, `ColdStart`, `Online`.

**What the browser sends is limited** (the rules are enforced in `ClientLogApi` and again in `client-log.ts`):

- a fixed event name and step;
- bounded numbers;
- a short token for error codes and names;
- the page **path without query**;
- the route template (`GET /api/vessels/{vesselId}/projects`);
- a hex reference and fingerprint;
- a browser and system family.

Never: a URL with a query or SAS, a token, an email, a name, note text, a file name, caption, EXIF or location.
The report is skipped for a visitor with data-saver on, capped per page load (`MAX_EVENTS_PER_PAGE` in `client-log.ts`), and sent as one request per distinct failure.

The limits on `POST /api/client-log` are in `ClientLogApi` (`PerCallerLimit`, `TotalLimit`, `MaxRequestBytes`) and the shared window in [rate limiting](rate-limiting.md); change them there only.
Over the limit the endpoint answers 429 and the browser ignores it.

#### 8.1.3 Queries (diagnosing)

Run them in the Azure portal: `svnasha-log`, Logs.
`ago(24h)` is the window.

#### Find everything about one reference

```kusto
let reference = "4bf92f3577b3";
union AppRequests, AppDependencies, AppTraces, AppExceptions
| where TimeGenerated > ago(7d) and OperationId startswith reference
| project TimeGenerated, ItemType, Name = coalesce(Name, OperationName), DurationMs, Message, ResultCode, Success, OperationId
| order by TimeGenerated asc
```

The `ApiOutcome` line gives the reason; the `Upload*` lines give the step; the dependencies give Cosmos and Blob status.

#### Every failure in the last N hours, server and browser together

```kusto
let window = 24h;
AppTraces
| where TimeGenerated > ago(window)
| where Message startswith "ApiOutcome " or Message startswith "ClientEvent " or Message startswith "UploadBlobMissing" or Message startswith "UploadVerifyFailed"
| extend Kind = case(Message startswith "ClientEvent ", "browser", Message startswith "ApiOutcome ", "server", "upload")
| project TimeGenerated, Kind, SeverityLevel, Message, OperationId
| order by TimeGenerated desc
```

Add the unhandled exceptions:

```kusto
AppExceptions
| where TimeGenerated > ago(24h)
| project TimeGenerated, OperationName, ExceptionType = Type, OuterMessage, OperationId
| order by TimeGenerated desc
```

#### Browser reports, by event and step

```kusto
AppTraces
| where TimeGenerated > ago(24h) and Message startswith "ClientEvent "
| extend p = Properties
| summarize reports = count(), lastSeen = max(TimeGenerated) by Event = tostring(p.Event), Step = tostring(p.Step), Status = tostring(p.Status), ErrorCode = tostring(p.ErrorCode), ErrorName = tostring(p.ErrorName), Browser = tostring(p.Browser), Os = tostring(p.Os)
| order by reports desc
```

#### Upload failures by step

```kusto
AppTraces
| where TimeGenerated > ago(7d)
| where Message startswith "ClientEvent upload." or Message startswith "UploadBlobMissing" or Message startswith "UploadVerifyFailed"
| extend p = Properties
| extend Where = case(
    Message startswith "UploadBlobMissing", "server: complete found no blob",
    Message startswith "UploadVerifyFailed", "server: verify failed",
    strcat("browser: ", tostring(p.Step)))
| summarize failures = count(), lastSeen = max(TimeGenerated) by Where, Status = tostring(p.Status), ErrorCode = tostring(p.ErrorCode), ErrorName = tostring(p.ErrorName)
| order by failures desc
```

How to read it:

- `put` or `block` with `Status` 403 and `ErrorCode` `AuthorizationPermissionMismatch` or `AuthenticationFailed` is a refused link (permissions, clock or expiry).
- `Status` empty and `ErrorName` `NetworkError` or `TypeError` is a connection lost **or blocked by CORS or the page's CSP** (check the blob CORS rule and `connect-src`).
- `commit` with `InvalidBlockList` means a block was lost.
- `request` or `complete` with a `Status` and `Reference` is a server answer: look that reference up ("everything about one reference" query).

#### Blob errors from the server side

```kusto
AppDependencies
| where TimeGenerated > ago(24h) and (Type has "Blob" or Target has "blob.core.windows.net") and Success == false
| project TimeGenerated, Name, Target, ResultCode, DurationMs, OperationId
| order by TimeGenerated desc
```

The browser's direct writes are not dependencies of our app; those are the `ClientEvent` rows ("upload failures by step" query).
Azure Storage's own logs would show them too, if diagnostics settings are ever turned on (a change that needs Navin's approval).

#### Server verification of uploads: expected against actual

```kusto
AppTraces
| where TimeGenerated > ago(7d) and (Message startswith "UploadVerifyFailed" or Message startswith "UploadBlobMissing")
| extend p = Properties
| project TimeGenerated, Message, Kind = tostring(p.Kind), Reason = tostring(p.Reason), Expected = tolong(p.ExpectedBytes), Actual = tolong(p.ActualBytes), AttachmentId = tostring(p.AttachmentId), OperationId
| order by TimeGenerated desc
```

`Reason` is one of:

- `size`: the blob size differs from what was announced.
- `signature`: the first bytes are not a real JPEG, WebP or PDF.

A missing blob row means `complete` was called before any write landed.

#### Validation refusals by reason

```kusto
AppTraces
| where TimeGenerated > ago(7d) and Message startswith "ApiOutcome " and Message has " refused "
| extend p = Properties
| summarize refusals = count(), lastSeen = max(TimeGenerated) by Function = tostring(p.FunctionName), Status = tostring(p.StatusCode), Kind = tostring(p.ErrorKind), Fields = tostring(p.Fields), Reason = tostring(p.Reason)
| order by refusals desc
```

#### 5xx and failed calls (ours and the host's)

```kusto
AppRequests
| where TimeGenerated > ago(24h) and toint(ResultCode) >= 500
| join kind=leftouter (AppTraces | where Message startswith "ApiOutcome " | project OperationId, Outcome = Message) on OperationId
| project TimeGenerated, OperationName, ResultCode, DurationMs, Outcome, OperationId
| order by TimeGenerated desc
```

A row with no `Outcome` is a 5xx the host returned **before our middleware logged anything**: match it with a browser `api.call-failed` event of the same time ("browser reports by event" query) and see the "time before our code ran" query below.

#### Page errors by fingerprint

```kusto
AppTraces
| where TimeGenerated > ago(7d) and Message startswith "ClientEvent page.error"
| extend p = Properties
| summarize reports = count(), lastSeen = max(TimeGenerated) by Step = tostring(p.Step), ErrorName = tostring(p.ErrorName), Fingerprint = tostring(p.Fingerprint), Page = tostring(p.Page), Browser = tostring(p.Browser), Os = tostring(p.Os)
| order by reports desc
```

The same `Fingerprint` is the same message text (hashed on the page, so the text itself is never stored).

### 8.2 Read API timing

Use this when a page felt slow or hung and the server log showed nothing.
For an error rather than slowness, start at section 8.1.
Every API call is timed in four places , and the host start is logged too (row 5):

| Where | What it tells you | Table |
|---|---|---|
| The Functions host's own request record | Total time the host saw, including time **before** our code ran | `AppRequests` (`DurationMs`) |
| `Server-Timing` response header | Our time, split by phase, visible in the browser (8.2.1) | the browser's Network tab |
| One warning per slow call, one line per cold-start call | Which function, how long, which phases, whether it was the first call of the process | `AppTraces` (`ApiSlow …`, `ApiColdStart …`) |
| Cosmos and Blob dependencies | Each store call's time, status, and for Cosmos its request charge (RU) | `AppDependencies` |
| One line when the host starts | Process start time and instance id, so restarts can be counted | `AppTraces` (`HostStart …`) |

**The slow-call threshold** is `ApiTiming.SlowThreshold` in `Libs/NashaApi/Common/Diagnostics/ApiTiming.cs` .
It owns the value; any call strictly over it logs one `ApiSlow` warning.

#### 8.2.1 In the browser

Open DevTools, Network, click the call, Timing tab: a "Server Timing" section lists the entries.
Example value:

```text
Server-Timing: coldstart;dur=812, cosmos;dur=120, total;dur=951
```

- `total` is our time from when our middleware started to when the response began.
  The browser's **Waiting (TTFB)** minus `total` is time spent outside our code: network, the Static Web Apps proxy, and the host starting the worker.
- `coldstart` appears only on the **first call a process serves**; its value is how many milliseconds the process had been alive when that call arrived.
  If `total` is large and `coldstart` is present, the call paid a cold start.
- `cosmos` and `blob` are the **summed** time of the store calls the call made, so parallel reads can add up to more than `total`.
  Other phase names come from `RequestTimer.Phase(...)` if code ever adds one.
- Same numbers for every role.
  The header holds no ids, paths, roles or emails.

#### 8.2.2 Queries (timing)

Run them in the Azure portal: `svnasha-log`, Logs.
Each is a copy-paste block.
`ago(24h)` is the window; change it freely.

#### Slowest calls by function (24 h)

```kusto
AppRequests
| where TimeGenerated > ago(24h)
| summarize calls = count(), maxMs = max(DurationMs), p95Ms = percentile(DurationMs, 95), avgMs = avg(DurationMs) by OperationName
| order by maxMs desc
```

#### p50 and p95 by function

```kusto
AppRequests
| where TimeGenerated > ago(24h)
| summarize calls = count(), p50Ms = percentile(DurationMs, 50), p95Ms = percentile(DurationMs, 95), p99Ms = percentile(DurationMs, 99) by OperationName
| order by p95Ms desc
```

#### Calls over the threshold, with the phase breakdown

```kusto
AppTraces
| where TimeGenerated > ago(24h) and Message startswith "ApiSlow "
| extend FunctionName = extract(@"^ApiSlow (\S+) took", 1, Message),
         TotalMs = tolong(extract(@"took (\d+) ms", 1, Message)),
         ColdStart = extract(@"coldStart (\w+)", 1, Message) == "True",
         Phases = extract(@"phases ([^)]*)\)", 1, Message)
| project TimeGenerated, FunctionName, TotalMs, ColdStart, Phases, OperationId, AppRoleInstance
| order by TimeGenerated desc
```

`Phases` reads `cosmos=412ms/9,blob=4ms/1`: summed time, then the number of calls.
A big `TotalMs` with small phases means the time went outside the store calls (our code, or waiting before it ran: see "time before our code ran" query).

#### Cold-start calls (first call of each process)

```kusto
AppTraces
| where TimeGenerated > ago(7d) and Message startswith "ApiColdStart "
| extend FunctionName = extract(@"^ApiColdStart (\S+) ", 1, Message),
         TotalMs = tolong(extract(@"took (\d+) ms,", 1, Message)),
         ProcessAgeMs = tolong(extract(@", (\d+) ms after process start", 1, Message))
| project TimeGenerated, FunctionName, TotalMs, ProcessAgeMs, AppRoleInstance
| order by TimeGenerated desc
```

#### Restarts per day, and which instances

```kusto
AppTraces
| where TimeGenerated > ago(14d) and Message startswith "HostStart "
| summarize starts = count(), instances = dcount(AppRoleInstance) by day = bin(TimeGenerated, 1d)
| order by day desc
```

The message also carries the process start time and instance id: `HostStart NashaFn <version> instance <id> process started <time>, <n> ms ago`.
The `<n>` is how long the process had been alive when the host started (its own start-up cost).

#### Time before our code ran (host time minus our time)

Our `total` is in the header, not the tables, so compare through the trace of a slow call: `AppRequests.DurationMs` is the host's whole time; `ApiSlow` shows ours.

```kusto
AppRequests
| where TimeGenerated > ago(24h) and DurationMs > 3000
| join kind=leftouter (
    AppTraces
    | where Message startswith "ApiSlow "
    | project OperationId, OurMs = tolong(extract(@"took (\d+) ms", 1, Message)), Message
  ) on OperationId
| extend OutsideOurCodeMs = DurationMs - OurMs
| project TimeGenerated, OperationName, HostMs = DurationMs, OurMs, OutsideOurCodeMs, ResultCode
| order by HostMs desc
```

Rows with no `OurMs` took over 3 s at the host but never logged `ApiSlow`: the time went **before our middleware started** (worker start, queueing).
That is the "browser waited 35 s and the server logged nothing" case.
The `3000` in the query is the current `ApiTiming.SlowThreshold`; if that changes, change the query to match.

#### Cosmos time and request charge per call

```kusto
AppDependencies
| where TimeGenerated > ago(24h) and (Type has "Cosmos" or Type has "DocumentDB" or Target has "documents.azure.com")
| extend RU = todouble(Properties["db.cosmosdb.request_charge"]), StatusCode = tostring(Properties["db.cosmosdb.status_code"])
| summarize ops = count(), totalMs = sum(DurationMs), p95Ms = percentile(DurationMs, 95), totalRU = sum(RU), maxRU = max(RU), failed = countif(Success == false) by Name
| order by totalMs desc
```

Per request, to see which calls make many round trips:

```kusto
AppDependencies
| where TimeGenerated > ago(24h) and (Type has "Cosmos" or Type has "DocumentDB" or Target has "documents.azure.com")
| extend RU = todouble(Properties["db.cosmosdb.request_charge"])
| summarize storeCalls = count(), storeMs = sum(DurationMs), ru = sum(RU) by OperationId
| join kind=inner (AppRequests | project OperationId, OperationName, HostMs = DurationMs) on OperationId
| project OperationName, HostMs, storeCalls, storeMs, ru, OperationId
| order by HostMs desc
```

#### Blob dependencies

```kusto
AppDependencies
| where TimeGenerated > ago(24h) and (Type has "Blob" or Target has "blob.core.windows.net")
| summarize ops = count(), p95Ms = percentile(DurationMs, 95), maxMs = max(DurationMs), failed = countif(Success == false) by Name, ResultCode
| order by maxMs desc
```

#### One slow request end to end

Take an `OperationId` from "calls over the threshold" query or "time before our code ran" query (also shown in the portal's "End-to-end transaction details"):

```kusto
union AppRequests, AppDependencies, AppTraces, AppExceptions
| where OperationId == "<operation id>"
| project TimeGenerated, ItemType, Name = coalesce(Name, OperationName), DurationMs, Message, ResultCode, Success
| order by TimeGenerated asc
```

### 8.3 What the telemetry costs and never holds

- **Volume.** The workspace has a daily cap (`dailyQuotaGb` in `Infra/modules/monitoring.bicep`, the one place the value is stated), and a capped day stops ingesting.
  - `Webs/NashaFn/host.json` excludes `Request`, `Exception` and `Dependency` from the host's adaptive sampling, so a slow call's records are never dropped. The worker's own adaptive sampling is off (`Webs/NashaFn/Program.cs`) for the same reason.
  - Every call writes one request, a handful of dependencies and a few traces: for a personal site that is a few MB a day. If a busy day gets close to the cap, re-enable sampling for `Dependency` first (remove it from `excludedTypes`; keep `Request` and `Exception`).
  - Server lines are one per refused or failed call, a handful per upload, one per slow or cold-start call and one per process start. Browser reports are capped per page load (`MAX_EVENTS_PER_PAGE`) and per person (the window is in [rate limiting](rate-limiting.md)), so a quiet personal site stays well under the cap.
  - Cosmos dependency records are one per SDK operation, not per network request.
- **Never held:**
  - request or response bodies, URL paths beyond the fixed function name, query strings;
  - tokens, SAS links (the lifetime and permission are logged, not the address), emails, names, roles or ids of people, file names, captions, note text, capture dates, locations;
  - the caller's identity on a `ClientEvent` line. Asking for the reference is how a failure is tied to a person: they give the reference, you read the rows.
  - A phase name is a fixed word (`cosmos`, `blob`).

### 8.4 Local use

Locally (`NashaWeb`) there is no Application Insights and no `Server-Timing` header: the timing middleware is in `NashaFn` only. Use `func start` for the Functions host to see the header and the log lines in the console.

### 8.5 After a deploy, check

1. A call shows `X-Trace-Id` and a `Server-Timing` header in DevTools (try `/api/health`), and the first 12 characters of the id match `OperationId` in `AppRequests` ("everything about one reference" query).
   - **If Static Web Apps drops the header**, the 500 body's `traceId` still carries it (the site uses it as a fallback) and other responses show no reference: say so in the next change and move the id into the body or `Server-Timing`.
2. A refusal shows an `ApiOutcome ... refused` row (for example open a project that does not exist) and "validation refusals" query returns it. If `Properties` has no `FunctionName`, run `AppTraces | where Message startswith "ApiOutcome " | take 1` and correct the property names in the queries.
3. `HostStart` appears in `AppTraces` after a restart ("restarts per day" query) and `ApiColdStart` after the next call ("cold-start calls" query).
4. `AppDependencies` has Cosmos rows ("Cosmos time and request charge" query). If they are missing, or `db.cosmosdb.request_charge` is not the property name, run `AppDependencies | where Target has "documents.azure.com" | take 5`, read the `Properties` column and correct the name in "Cosmos time and request charge" query.
5. Blob rows ("blob dependencies" query) appear after a photo upload or download. The Blob SDK's activity source needs the `Azure.Experimental.EnableActivitySource` switch (set in `Webs/NashaFn/Program.cs`); if there are none, the Azure SDK version may need a newer `Azure.Core`.
6. Trigger a harmless failure on a logbook page (offline, then Try again) and see a `ClientEvent` row ("browser reports by event" query). If the call is refused with 401 or 403 the request did not carry the sign-in; if 404 the route did not deploy.
7. Start a photo upload and block `svnashastorage.blob.core.windows.net` in DevTools: the `put` event should arrive with `ErrorName` `NetworkError`.
8. `ErrorCode` on a refused blob write comes from the `x-ms-error-code` response header, which the page can read because the blob CORS rule exposes `x-ms-*` (`Infra/modules/storage.bicep`). If it is always empty on a refused write, the rule was changed; the status still arrives. Changing it is a Bicep change that needs Navin's approval.

### 8.6 Tune the run lock lease

A processing run holds a 60 second lock that it renews after every successful operation ([GPS fix processing, renewing the lock](../tracking/gps-fix-processing.md)). To see whether 60 seconds is right, read how long a run went between two renewals.
Each run logs one line per chunk, one for its start listing and one for its end delete, with named template properties (so they are in `customDimensions`): `RunId`, `Vessel`, `ChunkIndex`, `ReadMs`, `SplitMs`, `LookupMs`, `WriteMs`, `LongestGapMs` and `Renewals`. They hold counts and milliseconds only: no position, no name, no person.
The run record's last summary also keeps `Renewals` and `LongestRenewalGapMs`; they are not in the API answer.

```kusto
// The longest gap between two lease renewals, per run, worst first.
AppTraces
| where Message startswith "Run " and Message has " longest renewal gap "
| extend RunId = tostring(Properties.RunId), LongestGapMs = tolong(Properties.LongestGapMs)
| summarize LongestGapMs = max(LongestGapMs), Lines = count(), First = min(TimeGenerated) by RunId
| order by LongestGapMs desc
```

A gap near 60000 means a run came close to losing its lock: a step is too long (look at the chunk line with the large `ReadMs`, `SplitMs`, `LookupMs` or `WriteMs`) and should be made smaller or renewed inside. A run that did lose its lock logs `ProcessLeaseLost` and the audit entry `tracking.process.lease-lost`.
