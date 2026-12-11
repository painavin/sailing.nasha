# Runbook: diagnosing a failure from the logs

> Status: **DRAFT** (2026-12-09). Why it is built this way: [decision #73](../decisions/README.md). Code: `Libs/NashaApi/Common/Diagnostics/TraceReference.cs`, `ApiTiming.cs` (the `ApiOutcome` line), `Libs/NashaApi/Logbook/LogbookApi.Media.cs` (attachment steps), `Libs/NashaApi/Diagnostics/ClientLogApi.cs` and `Webs/NashaFn/Apis/Http/Diagnostics/ClientLog.cs` (the browser's reports), and on the site `Webs/NashaSite/src/lib/client-log.ts`, `src/lib/trace-reference.ts`, `src/api/report.ts`. Timing and slow calls are in [reading API timing](api-timing.md). Not deployed yet: the queries are written from the SDKs' documented schemas, so run each once after the first deploy (§6).

Use this when Navin says "PDF upload failed" or any other error appeared, and you must find out why **without asking him to open DevTools**.
Everything lands in Application Insights `svnasha-appi` (Log Analytics `svnasha-log`).

## 1. The one thing to ask for: the reference

Every API answer carries an `X-Trace-Id` header (the W3C trace id, which is the Application Insights `OperationId`).
The site shows its first 12 characters in the error text:

> The logbook answered with an error (HTTP 500).
> Press Try again in a moment.
> **Reference: 4bf92f3577b3.**

Ask for that, or for the time and what he was doing.
Find it with `OperationId startswith "<reference>"` (§3.1).
A 500 body also carries the full `traceId`.

**No reference in the message** means the answer did not come from our code (the host or the Static Web Apps proxy failed first), or the browser never got an answer (network, CSP, CORS).
The browser reports that case itself (§2), so look for a `ClientEvent` near the time (§3.3).

## 2. What is logged, and where

| Failure | Where you see it | Table and message |
|---|---|---|
| Any call the server refused (400 validation, 401/403, 404, 412) | the server, one line per call with the reason | `AppTraces`, `ApiOutcome <Function> refused status <n> kind <Kind> fields <names> reason <text>` (400, 404, 412 at Information; 401, 403 at Warning) |
| A 5xx we returned or the host returned after our middleware started | the server | `AppTraces` `ApiOutcome <Function> failed status 5xx`, plus `AppExceptions` and the `Unhandled failure` error for an exception |
| A 5xx or hang before our code ran | only the host's own record and the browser report | `AppRequests` (`ResultCode`), `ClientEvent api.call-failed ... reference` empty |
| Upload steps | the server | `AppTraces`: `UploadRequested`, `SasIssued write`, `UploadRenewed`, `UploadVerified`, `UploadAlreadyReady`, `AttachmentRemoved`; failures `UploadBlobMissing`, `UploadVerifyFailed` (Warning) |
| A read link issued | the server | `AppTraces` `SasIssued read ... valid <s> s` (lifetime only, never the link) |
| A note written | the server | `AppTraces` `NoteWritten create/update ...` (counts and flags, never the text) |
| Cosmos status and request charge, Blob operations | the server | `AppDependencies` ([api-timing §2.7, §2.8](api-timing.md)) |
| The browser's direct write to blob storage refused, blocked (CORS, CSP), lost or aborted | the browser, reported | `AppTraces` `ClientEvent upload.failed step put/block/commit ...` |
| A link renewal that failed | the browser, reported | `ClientEvent upload.link-renew-failed` |
| Photo EXIF read, decode, encode or "too large" failed | the browser, reported | `ClientEvent photo.failed step exif/decode/encode/too-large` |
| A script error or unhandled promise rejection on a logbook page | the browser, reported | `ClientEvent page.error step error/unhandledrejection` (error class and a hash of the message only) |
| A logbook API call that ended in a network error, timeout, abort or 5xx | the browser, reported | `ClientEvent api.call-failed step network/timeout/aborted/server-error` |
| Reports the server refused (bad shape) | the server | `ApiOutcome PostClientLog refused status 400 ... fields <field>` (the field name, never the value) |

The `ClientEvent` line has a fixed template, so its named properties are in `customDimensions` (`Properties`): `Event`, `Step`, `Operation`, `Status`, `ErrorCode` (Azure's `x-ms-error-code` when the browser could read it), `ErrorName`, `BlockIndex`, `BlockCount`, `Bytes`, `Attempt`, `DurationMs`, `Page`, `Reference`, `Fingerprint`, `ContentType`, `Browser`, `Os`, `ServerTiming`, `ColdStart`, `Online`.

**What the browser sends is limited** (the rules are in [decision #73](../decisions/README.md) and enforced in `ClientLogApi`, and again in `client-log.ts`):

- a fixed event name and step;
- bounded numbers;
- a short token for error codes and names;
- the page **path without query**;
- the route template (`GET /api/vessels/{vesselId}/projects`);
- a hex reference and fingerprint;
- a browser and system family.

Never: a URL with a query or SAS, a token, an email, a name, note text, a file name, caption, EXIF or location.
The report is skipped for a visitor with data-saver on, capped per page load, and sent as one request per distinct failure.

The limits on `POST /api/client-log` are in `ClientLogApi` (`PerCallerLimit`, `TotalLimit`, `MaxRequestBytes`) and the shared window in [rate limiting](../architecture/rate-limiting.md); change them there only.
Over the limit the endpoint answers 429 and the browser ignores it.

## 3. Queries

Run them in the Azure portal: `svnasha-log`, Logs.
`ago(24h)` is the window.

### 3.1 Find everything about one reference

```kusto
let reference = "4bf92f3577b3";
union AppRequests, AppDependencies, AppTraces, AppExceptions
| where TimeGenerated > ago(7d) and OperationId startswith reference
| project TimeGenerated, ItemType, Name = coalesce(Name, OperationName), DurationMs, Message, ResultCode, Success, OperationId
| order by TimeGenerated asc
```

The `ApiOutcome` line gives the reason; the `Upload*` lines give the step; the dependencies give Cosmos and Blob status.

### 3.2 Every failure in the last N hours, server and browser together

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

### 3.3 Browser reports, by event and step

```kusto
AppTraces
| where TimeGenerated > ago(24h) and Message startswith "ClientEvent "
| extend p = Properties
| summarize reports = count(), lastSeen = max(TimeGenerated) by Event = tostring(p.Event), Step = tostring(p.Step), Status = tostring(p.Status), ErrorCode = tostring(p.ErrorCode), ErrorName = tostring(p.ErrorName), Browser = tostring(p.Browser), Os = tostring(p.Os)
| order by reports desc
```

### 3.4 Upload failures by step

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
- `request` or `complete` with a `Status` and `Reference` is a server answer: look that reference up (§3.1).

### 3.5 Blob errors from the server side

```kusto
AppDependencies
| where TimeGenerated > ago(24h) and (Type has "Blob" or Target has "blob.core.windows.net") and Success == false
| project TimeGenerated, Name, Target, ResultCode, DurationMs, OperationId
| order by TimeGenerated desc
```

The browser's direct writes are not dependencies of our app; those are the `ClientEvent` rows (§3.4).
Azure Storage's own logs would show them too, if diagnostics settings are ever turned on (a change that needs Navin's approval).

### 3.6 Server verification of uploads: expected against actual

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

### 3.7 Validation refusals by reason

```kusto
AppTraces
| where TimeGenerated > ago(7d) and Message startswith "ApiOutcome " and Message has " refused "
| extend p = Properties
| summarize refusals = count(), lastSeen = max(TimeGenerated) by Function = tostring(p.FunctionName), Status = tostring(p.StatusCode), Kind = tostring(p.ErrorKind), Fields = tostring(p.Fields), Reason = tostring(p.Reason)
| order by refusals desc
```

### 3.8 5xx and failed calls (ours and the host's)

```kusto
AppRequests
| where TimeGenerated > ago(24h) and toint(ResultCode) >= 500
| join kind=leftouter (AppTraces | where Message startswith "ApiOutcome " | project OperationId, Outcome = Message) on OperationId
| project TimeGenerated, OperationName, ResultCode, DurationMs, Outcome, OperationId
| order by TimeGenerated desc
```

A row with no `Outcome` is a 5xx the host returned **before our middleware logged anything**: match it with a browser `api.call-failed` event of the same time (§3.3) and see [api-timing §2.6](api-timing.md).

### 3.9 Page errors by fingerprint

```kusto
AppTraces
| where TimeGenerated > ago(7d) and Message startswith "ClientEvent page.error"
| extend p = Properties
| summarize reports = count(), lastSeen = max(TimeGenerated) by Step = tostring(p.Step), ErrorName = tostring(p.ErrorName), Fingerprint = tostring(p.Fingerprint), Page = tostring(p.Page), Browser = tostring(p.Browser), Os = tostring(p.Os)
| order by reports desc
```

The same `Fingerprint` is the same message text (hashed on the page, so the text itself is never stored).

## 4. What it costs

Server lines are one per refused or failed call plus a handful per upload (tens of bytes each), and browser reports are capped at 20 per page load and 30 per person per minute per instance, so a quiet personal site stays well under the 0.2 GB daily cap ([api-timing §3](api-timing.md#3-what-each-piece-costs)).

## 5. What it never holds

No SAS link or token (the lifetime and permission are logged, not the address), no file name, caption or note text, no capture date or location, no emails or names, no query strings.
The caller's identity is not on a `ClientEvent` line.
Asking for a reference is how a failure is tied to a person: Navin gives the reference, you read the rows.

## 6. After the first deploy, check

- A call shows `X-Trace-Id` in DevTools and its first 12 characters match `OperationId` in `AppRequests` (try `/api/health`, then §3.1).
  **If Static Web Apps drops the header**, the 500 body's `traceId` still carries it (the site uses it as a fallback) and the other responses show no reference: say so in the next change and move the id into the body or `Server-Timing`.
- A refusal shows an `ApiOutcome ... refused` row (for example open a project that does not exist) and §3.7 returns it.
  If `Properties` has no `FunctionName`, run `AppTraces | where Message startswith "ApiOutcome " | take 1` and fix the property names above.
- Trigger a harmless failure on a logbook page (offline, then Try again) and see a `ClientEvent` row (§3.3).
  If the call is refused with 401 or 403, the request did not carry the sign-in; if 404, the route did not deploy.
- Start a photo upload and block `svnashastorage.blob.core.windows.net` in DevTools; the `put` event should arrive with `ErrorName` `NetworkError`.
- `ErrorCode` on a refused blob write comes from the `x-ms-error-code` response header, which the page can read because the blob CORS rule exposes `x-ms-*` (`Infra/modules/storage.bicep`).
  If it is always empty on a refused write, the rule was changed; the status still arrives.
  Changing it is a Bicep change that needs Navin's approval.
