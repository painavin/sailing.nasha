# Runbook: reading API timing

> Status: **DRAFT** (2026-12-11). Why it is built this way: [decision #71](../decisions/README.md). Code: `Libs/NashaApi/Common/Diagnostics/` (`RequestTimer`, `ApiTiming`, `ProcessInfo`, `DependencyTimingListener`, `HostStartLogger`) and `Webs/NashaFn/ApiTimingMiddleware.cs`. The data lands in Application Insights `svnasha-appi`, which writes to the Log Analytics workspace `svnasha-log` ([architecture](../architecture/architecture.md)). Not deployed yet: the queries below are written from the SDKs' documented schemas, so run each once after the first deploy and fix a column name if it differs (§6).

Use this when a page felt slow or hung and the server log showed nothing.
For an error rather than slowness, start at [diagnosing failures](diagnosing-failures.md).
Every API call is timed in four places (rows 1 to 4), and the host start is logged too (row 5):

| Where | What it tells you | Table |
|---|---|---|
| The Functions host's own request record | Total time the host saw, including time **before** our code ran | `AppRequests` (`DurationMs`) |
| `Server-Timing` response header | Our time, split by phase, visible in the browser (§1) | the browser's Network tab |
| One warning per slow call, one line per cold-start call | Which function, how long, which phases, whether it was the first call of the process | `AppTraces` (`ApiSlow …`, `ApiColdStart …`) |
| Cosmos and Blob dependencies | Each store call's time, status, and for Cosmos its request charge (RU) | `AppDependencies` |
| One line when the host starts | Process start time and instance id, so restarts can be counted | `AppTraces` (`HostStart …`) |

**The slow-call threshold** is `ApiTiming.SlowThreshold` in `Libs/NashaApi/Common/Diagnostics/ApiTiming.cs` (3 seconds; change it there, nowhere else).
Any call strictly over it logs one `ApiSlow` warning.

## 1. In the browser

Open DevTools, Network, click the call, Timing tab: a "Server Timing" section lists the entries.
Example value:

```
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

## 2. Queries

Run them in the Azure portal: `svnasha-log`, Logs.
Each is a copy-paste block.
`ago(24h)` is the window; change it freely.

### 2.1 Slowest calls by function (24 h)

```kusto
AppRequests
| where TimeGenerated > ago(24h)
| summarize calls = count(), maxMs = max(DurationMs), p95Ms = percentile(DurationMs, 95), avgMs = avg(DurationMs) by OperationName
| order by maxMs desc
```

### 2.2 p50 and p95 by function

```kusto
AppRequests
| where TimeGenerated > ago(24h)
| summarize calls = count(), p50Ms = percentile(DurationMs, 50), p95Ms = percentile(DurationMs, 95), p99Ms = percentile(DurationMs, 99) by OperationName
| order by p95Ms desc
```

### 2.3 Calls over the threshold, with the phase breakdown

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
A big `TotalMs` with small phases means the time went outside the store calls (our code, or waiting before it ran: see 2.6).

### 2.4 Cold-start calls (first call of each process)

```kusto
AppTraces
| where TimeGenerated > ago(7d) and Message startswith "ApiColdStart "
| extend FunctionName = extract(@"^ApiColdStart (\S+) ", 1, Message),
         TotalMs = tolong(extract(@"took (\d+) ms,", 1, Message)),
         ProcessAgeMs = tolong(extract(@", (\d+) ms after process start", 1, Message))
| project TimeGenerated, FunctionName, TotalMs, ProcessAgeMs, AppRoleInstance
| order by TimeGenerated desc
```

### 2.5 Restarts per day, and which instances

```kusto
AppTraces
| where TimeGenerated > ago(14d) and Message startswith "HostStart "
| summarize starts = count(), instances = dcount(AppRoleInstance) by day = bin(TimeGenerated, 1d)
| order by day desc
```

The message also carries the process start time and instance id: `HostStart NashaFn <version> instance <id> process started <time>, <n> ms ago`.
The `<n>` is how long the process had been alive when the host started (its own start-up cost).

### 2.6 Time before our code ran (host time minus our time)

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
If the threshold in the query differs from `ApiTiming.SlowThreshold`, change it to match.

### 2.7 Cosmos time and request charge per call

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

### 2.8 Blob dependencies

```kusto
AppDependencies
| where TimeGenerated > ago(24h) and (Type has "Blob" or Target has "blob.core.windows.net")
| summarize ops = count(), p95Ms = percentile(DurationMs, 95), maxMs = max(DurationMs), failed = countif(Success == false) by Name, ResultCode
| order by maxMs desc
```

### 2.9 One slow request end to end

Take an `OperationId` from 2.3 or 2.6 (also shown in the portal's "End-to-end transaction details"):

```kusto
union AppRequests, AppDependencies, AppTraces, AppExceptions
| where OperationId == "<operation id>"
| project TimeGenerated, ItemType, Name = coalesce(Name, OperationName), DurationMs, Message, ResultCode, Success
| order by TimeGenerated asc
```

## 3. What each piece costs

The workspace has a daily cap of 0.2 GB (`Infra/modules/monitoring.bicep`), and a capped day stops ingesting, so telemetry volume matters.

- **Sampling.** `Webs/NashaFn/host.json` excludes `Request`, `Exception` and `Dependency` from the host's adaptive sampling, so a slow call's records are never dropped.
  The worker's own adaptive sampling is off (`Webs/NashaFn/Program.cs`), for the same reason.
  Every call writes one request, a handful of dependencies and a few traces: for a personal site (tens to hundreds of calls an hour) that is a few MB a day.
  If a busy day gets close to the cap, re-enable sampling for `Dependency` first (remove it from `excludedTypes`; keep `Request` and `Exception`).
- **Log lines** are warnings for slow calls and one information line per process start, so they add almost nothing.
- **Cosmos dependency records** are one per SDK operation, not per network request.

## 4. What the telemetry never holds

The telemetry never holds:

- request or response bodies;
- tokens, emails, roles or ids of people;
- URL paths beyond the fixed function name.

A phase name is a fixed word (`cosmos`, `blob`).

## 5. Local use

Locally (`NashaWeb`) there is no Application Insights and no `Server-Timing` header: the timing middleware is in `NashaFn` only.
Use `func start` for the Functions host if you want to see the header and the log lines in the console.

## 6. After the first deploy, check

- A call shows a `Server-Timing` header in DevTools (try `/api/health`).
- `HostStart` appears in `AppTraces` after a restart (2.5) and `ApiColdStart` after the next call (2.4).
- `AppDependencies` has Cosmos rows (2.7).
  If the Cosmos rows are missing, or `db.cosmosdb.request_charge` is not the property name, run `AppDependencies | where Target has "documents.azure.com" | take 5` and read the `Properties` column; fix the property name in 2.7.
- The Blob rows (2.8) appear after a photo upload or download.
  The Blob SDK's activity source needs the `Azure.Experimental.EnableActivitySource` switch (set in `Program.cs`); if there are none, the Azure SDK version may need a newer `Azure.Core`.
