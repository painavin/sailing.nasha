# SV Nasha: architecture

> Status: **DRAFT** (2026-12-14: §4 platform facts and §5.1 boat token checks moved here from trials.md; earlier: 2026-12-11; §4 Lookout wording; 2026-12-10: §3.1 the `telemetry` container as declared, decision #82; §2 step 5, §3.2 note photos keep EXIF, decision #75; 2026-12-09: §4 Guest, Lookout and assignment required, decision #61; §2 step 5, §3.2 and §8 photos and PDFs on notes (the `media` container, upload and read links, capture data, 1000 attachments), decision #58; §8 a note's cost and the computed `money.spent`, decision #52; §9 outside monitoring; §3.1, §3.2 and §8 storage: the `logbook` container and the `audit` blob container as built; §3.1 and §4 updated for trial 2 and decision #35; §8 dates are `DateTimeOffset` in UTC; §8 project notes are a dated log, decision #40; §8 updated to match the built `LogbookApi` and NashaFn triggers, with prototype D's dashboard, per-field 400s, the boat time zone and people from sign-ins, decision #43; §8 the project list in sections with cursors and counts, decision #46; §8 sign-in logs may name the person, decision #47; §3.1 the Local SQLite store and provider setting, decision #48).
> The *how it fits together* for everything in [requirements.md](../product/requirements.md). Technology choices are in [tech-stack.md](tech-stack.md); the order of work is in [plan.md](../plan/plan.md). This doc **owns the data model, the security model and the boat check-in contract**. Values marked *(trial n)* are settled by that trial and recorded here when it ends.

## 1. Components

```mermaid
flowchart TD
    visitors["Visitors, crew, editors (browsers, phones)"]
    boat["Boat gateway (Entra access token, decision #32)"]
    dns["sailingnasha.com, svnasha.com (same site, no redirect)"]
    swa["svnasha-swa: Static Web Apps (Standard), www.sailingnasha.com"]
    fn["svnasha-fn: Functions (Flex, .NET 11), at most one instance (decision #30)"]
    cosmos[("svnasha-cosmos: data")]
    storage[("svnashastorage: files, Durable state, package")]
    kv["svnasha-kv: secrets, device CA"]
    acs["svnasha-acs"]
    email["Email (donotreply@)"]
    push["Pushover"]
    phones["Phones (alarms)"]
    mon["svnasha-appi and svnasha-log: telemetry, alerts"]
    alerts["svnasha-alerts"]
    visitors -->|HTTPS| dns
    dns --> swa
    boat -->|HTTPS| swa
    swa -->|"/api/* (linked backend, adds x-ms-client-principal)"| fn
    fn --> cosmos
    fn --> storage
    fn --> kv
    fn --> acs
    acs --> email
    fn --> push
    push --> phones
    fn -.-> mon
    mon --> alerts
```

In words:

- Visitors, crew and editors reach `www.sailingnasha.com`, `sailingnasha.com`, `www.svnasha.com` or `svnasha.com` (the same site on every one, no redirect, [decision #140](../decisions/README.md#decision-140); the canonical host is `www.sailingnasha.com`), served by `svnasha-swa` (Static Web Apps, Standard). It serves the static pages from `Webs/NashaSite/dist` and handles sign-in (Entra External ID, trial 2).
- The boat gateway sends its HTTPS requests with an OAuth access token (decision #32) to the same site.
- `svnasha-swa` forwards `/api/*` through the linked backend, adding `x-ms-client-principal`, to `svnasha-fn`.
- `svnasha-fn` is Azure Functions (Flex, .NET 11) with at most one instance (decision #30). It runs NashaApi over HTTP triggers, timers and Durable orchestrations, and blob-event processing.
- `svnasha-fn` uses `svnasha-cosmos` (data), `svnashastorage` (files, Durable state, package) and `svnasha-kv` (secrets, device CA).
- Email goes out through `svnasha-acs` (from `donotreply@`). Alarms go out through Pushover to phones.
- `svnasha-appi` and `svnasha-log` collect telemetry and alerts, which feed `svnasha-alerts`.

API timing and dependency telemetry (decision #71): [reading API timing](../runbooks/api-timing.md).

Failure diagnostics (decision #73):

- Every API answer carries an `X-Trace-Id` header (the Application Insights operation id, shown to people as "Reference").
- Every refused or failed call logs one `ApiOutcome` line.
- The upload flow logs its steps.
- The browser reports failures the server can't see to `POST /api/client-log`: [diagnosing failures](../runbooks/diagnosing-failures.md).

| Component | Code | Runs |
|---|---|---|
| Static site | `Webs/NashaSite` (Astro static + React islands) | `svnasha-swa`; locally NashaWeb serves `dist/` |
| API | `Libs/NashaApi` (host-independent operations) | `Webs/NashaFn` in Azure, `Apps/NashaWeb` locally |
| Logic | `Libs/NashaLib` (`Domain/`, `Storage/`, `Notify/`, `Boat/`, `Commands/`) | every host |
| CLI | `Apps/NashaApp` (System.CommandLine, decision #27) | Navin's Mac |
| Infrastructure | `Infra/main.bicep` + `modules/` | `az deployment sub create` after a `what-if` ([runbook](../runbooks/deploy.md)) |

**Rules that shape everything** (from [tech-stack §2](tech-stack.md#2-repository-layout)):

- Hosts stay thin.
- Safety logic is a pure state machine in `NashaLib/Domain` driven by timers/Durable.
- Timers run only in NashaFn.
- Every I/O goes through an interface so NashaWeb and the tests can use a local store.

## 2. Request flows

1. **Public page.** The browser gets pre-built HTML from `svnasha-swa`.
   Nothing Private or Crew is ever in it ([CLAUDE.md](../../.claude/CLAUDE.md#code-style-front-end)).
   Islands may call public `/api` endpoints (for example health, public stats).
2. **Signed-in call.** The browser calls `/api/...` on `www`.
   Static Web Apps authenticates the session and forwards the request to `svnasha-fn` with the `x-ms-client-principal` header.
   NashaApi turns that header into a `NashaPrincipal` (user id + the Entra app roles Static Web Apps set at sign-in, §4), and **every operation checks visibility and role on the server** (A5).
   Direct calls to `svnasha-fn.azurewebsites.net` are refused (401) because of the link.
3. **Boat check-in.** The gateway calls `https://www.sailingnasha.com/api/boat/checkin` every few seconds, the same linked route as the website, with an **Entra access token** in `Authorization: Bearer` (decision #32, §5).
   Whether the Static Web Apps proxy passes the token to `svnasha-fn` unchanged is still to be confirmed (§5.1).
   Requests are well under the proxy's 45 s limit.
4. **Scheduled and long-running work** (NashaFn only):
   - the boat watchdog (N7)
   - alarm escalation (N5)
   - float-plan deadlines (N9)
   - command expiry (T6)
   - public-location publishing (S3)
   - maintenance and expiry reminders (M5, F5)
   - storm watch (N10)
   - the weekly test alarm (N11)
   - off-Azure export (X5)

   Each timer or Durable orchestration calls a `NashaLib/Domain` state machine and performs the actions it returns.
5. **Uploads (decision #58).** The steps are:
   1. The browser shrinks a photo to under the [Largest photo setting](../guides/settings-reference.md#nasha-media-maxphotobytes) and re-encodes it as JPEG (which drops all EXIF; for note photos the browser then writes the original EXIF back in, GPS included, decision #75 and [site-design §8](site-design.md)), then asks the API for an upload slot.
   2. The API creates the attachment `Pending`, picks the blob name and returns a short-lived **write-only user-delegation SAS** for that one blob in the private `media` container.
   3. The browser uploads straight to `svnashastorage` in blocks, resuming after a dropped connection (F3, F7), and calls `complete`.
   4. The API then checks the blob (it exists, has the announced size, begins with the right magic number) and only then marks the attachment `Ready`; anything else deletes the blob and the attachment.

   There is no blob trigger and no server image processing, so no Event Grid subscription is involved.
   Locally, NashaWeb's Local-only `/api/local-media` route stands in for the SAS endpoints.
   Details: §3.2 and §8.
6. **Email** goes out through `svnasha-acs` as `donotreply@sailingnasha.com` (LP16).
   **Alarms** go out through Pushover (N2); email is never the alarm path.

## 3. Data model

### 3.1 Cosmos DB (`svnasha-cosmos`, database `nasha`, 1000 RU/s shared, free tier)

Every record carries `vesselId` (X7) and a `type` discriminator.
Content records carry no visibility of their own (visibility is by area, decision #36) and carry `createdBy/updatedBy/updatedAt` (UTC, Q3).

Containers group records **by owner on a sale** (X6): boat records go with the boat, personal content stays with Navin and Shannon.

| Container | Partition key | Holds | Goes with the boat on a sale (X6)? |
|---|---|---|---|
| `vessels` | `/vesselId` | vessel profile and specs (F6), settings, recorded-path choices (T10), privacy zones (S4), the public location override (S5, not built) | yes |
| `logbook` | `/vesselId` | projects, tasks and project notes (P1–P2, decision #40), maintenance entries and schedules (P4, M1–M6), equipment (F4), document metadata (F1), ship's log (P6), passages and stays (P5, S8) | yes |
| `boat` | `/vesselId` | devices and their certificate registry (T3, T9), commands and results (T6), desired vs reported state (T7), last check-in | yes |
| `telemetry` | hierarchical `/vesselId`, `/day` | GPS fixes (GPS, inReach) now, one item per GPS fix with a deterministic id, **no TTL until the archive tier exists** (decision #82, [position-data.md](position-data.md)); raw Signal K values by path later (T8) | yes |
| `alarms` | `/vesselId` | alarm instances, acknowledgements, escalation history (N4–N5), float plans (N9) | yes |
| `content` | `/vesselId` | blog posts, journal entries, pages, series (B1–B7), later recipes (LP13) | no |
| `people` | `/vesselId` | crew records and onboarding (CR1–CR6), consents (A10), subscribers (B4); **not** roles, which are Entra app roles (§4) | no |

- `vesselId` values: `nasha` (the real boat) and **`sim`** (the simulated vessel, always Private, never in public pages or stats, deletable in one go; [plan §1 point 7](../plan/plan.md#1-principles-for-the-order-of-work)).
- **Sensitive crew data** (CR5: passport, medical) is stored **encrypted by the application** with a key in `svnasha-kv`, readable only by the Owner, deleted on its retention date.
- Users are identified by their External ID object id (never an email, §4).
- The one stored email is the sign-in people list's (it may also appear in sign-in log lines, decision #47), on `person:{objectId}` in `logbook` (§8, decision #43).
- Their roles are **Entra app roles** on `svnasha-web`, held in Entra, not in Cosmos (decision #35).
- Containers are created by Bicep when the phase that needs them starts. Indexing policies are tuned per container (telemetry indexes only what history charts query).
- **`logbook` as built** (`Infra/modules/cosmos.bicep`, `Libs/NashaLib/Logbook/Storage/Cosmos/CosmosDocumentMapping.cs`):
  - It is under the database's shared throughput; everything indexed, plus the composite index (`recordedAt` DESC, `id` DESC) that a project's notes need for newest-first order.
  - Each document is the record's own JSON (System.Text.Json, camelCase, enums as names) with an envelope:
    - `id` is `project:{projectId}`, `task:{projectId}:{taskId}` or `note:{projectId}:{noteId}` (so task and note ids only need to be unique within their project, as in memory).
    - `type` is `project`, `task` or `note`.
    - The record's own id is `projectId`, `taskId` or `noteId`.
  - Every date is written as UTC epoch milliseconds, a JSON integer (`1796740200000`, decision #83), so comparing and ordering is numeric.
  - Reads accept only that form: the earlier fixed-width ISO text (`2026-12-08T14:30:00.0000000Z`) is an error naming the document and field, fixed by `logbook migrate-dates` (decision #83, [runbook](../runbooks/migrate-dates.md)).
  - Ticks below a millisecond are dropped.
  - SQLite keeps the same number as text in `updated_at` and the audit `at` column.
  - Record ids may not contain `/ \ ? #` (Cosmos), `:` (the separator) or spaces, and are at most 100 characters; the API's ids (`LogbookIds.NewId`) always fit.
  - **Money** (`budget`, `actualCost`) is stored as a JSON number, which Cosmos keeps as a double, so a value keeps about 15 significant digits: exact for any boat budget in cents, but not for arbitrary `decimal` precision.
- **No index change for the sectioned and view project lists (decision #46):**
  - Its queries filter on `status`, `priority`, `projectId` and `dueDate`, which the default `/*` index covers, and none orders by more than one property, so the composite index above stays the only one.
  - Per-partition `COUNT` and `IN (...)` queries (parameters only) serve the totals and the shown projects' tasks and notes.
- **Clients** (`Libs/NashaLib/Common/Storage/NashaStorageServices.cs`):
  - One `CosmosClient` and one `BlobServiceClient` per app, signed in with `DefaultAzureCredential`, which in `svnasha-fn` is narrowed to the managed identity by the app setting `AZURE_TOKEN_CREDENTIALS=ManagedIdentityCredential` (Microsoft's production guidance).
  - The endpoints come from `Nasha:Storage` (`StorageOptions`: `CosmosEndpoint`, `BlobEndpoint`, `CosmosDatabase`, default `nasha`), set by `Infra/modules/functionApp.bicep` and validated at startup; a Test or Prod API host without them doesn't start.
  - **Only Prod may use the production accounts** (design rule 2): any other environment is refused at startup if its endpoints are `svnasha-cosmos` (or a regional endpoint such as `svnasha-cosmos-eastus2`: a single token naming a region) or `svnashastorage` (or `svnashastorage-secondary`).
  - An environment name must therefore never be a region name.
  - The environment is parsed as `EnvironmentGuard` parses it (any case, spaces trimmed); Local registers no Azure client at all.
  - **Warm-up (2026-12-09):** the first Cosmos call on a fresh Flex instance measured 6-9 s in production (token, account and partition metadata, connections; server latency was 1-3 ms and no 429s), so `StorageWarmUpService` (`Libs/NashaApi`) runs `IStorageWarmUp` in the background at host start (`CosmosWarmUp`: read the container, then a one-row query; Local gets a no-op).
    - A failure is logged as an error and never stops the host.
    - The dashboard and project list also run their independent reads together instead of one after another (warm dashboard 2.1 s before).
  - Unhandled exceptions on HTTP functions are answered by `UnhandledFailure` (`Libs/NashaApi/Common/Diagnostics`, wired by `UnhandledFailureMiddleware` in NashaFn): logged as an error with the full exception, and the client gets a fixed 500 problem body with a trace id only; a request the caller abandoned is a logged 499.
  - **API timeouts (decision #70):** this doc owns the server's limits.
    - `Webs/NashaFn/host.json` sets `functionTimeout` to **10 minutes** (decision #128, which supersedes the 60 s of #70; Flex's default is 30 minutes and it has no maximum; a fixed bound, under the 60 minute scale-in grace; on a timeout the host restarts the language worker, so this is a backstop, not a routine limit).
    - The value is app-wide: the isolated worker has no per-function timeout (the WebJobs `[Timeout]` attribute is for the in-process model). HTTP functions are cut at 230 s by the load balancer whatever it says, so a stuck HTTP call is ended by the Cosmos limits below, by the client's own 20 s timeout and at worst by that 230 s; nothing in the Cosmos limits assumed 60 s (their worst case, about 20 s, is far under either).
    - `CosmosClientSettings` (`Libs/NashaLib/Common/Storage/Cosmos`) sets the Cosmos client's:
      - `RequestTimeout` to **10 s** (SDK default 6 s),
      - `MaxRetryAttemptsOnRateLimitedRequests` to **3** (default 9),
      - `MaxRetryWaitTimeOnRateLimitedRequests` to **10 s** (default 30 s),
      - so a stuck or throttled call fails inside the function timeout with the fixed 500 above rather than waiting.
    - A call the caller abandoned is still a 499 warning; a timeout while the caller waits is a 500 error.
    - The site's own limits are in [site design §8](site-design.md).
- **Storage provider** (`Nasha:Storage:Provider`, decision #48; `StorageOptions`, validated at startup): `Memory`, `Sqlite` or `Cosmos`.
  - **Defaults: Local `Memory`, Test and Prod `Cosmos`.**
  - `Sqlite` (a local file, `Nasha:Storage:SqlitePath`, default `.nasha-data/localdb/nasha.db` under the repo root, in the git-ignored `.nasha-data/` folder (decision #121), shared by NashaWeb and NashaApp) is accepted **only in Local**.
  - `Memory` and `Sqlite` in Test or Prod, `Cosmos` in Local, and any unknown value are refused at startup.
  - The SQLite services are registered only on the Local path of `NashaStorageServices`.
  - `SqliteLogbookDocuments` implements the same `ILogbookDocuments` seam as `CosmosLogbookContainer`, so `CosmosLogbookStore` and `CosmosPeopleStore` run unchanged (documents are rows keyed by vessel and id, with a random quoted-GUID ETag).
  - `SqliteAuditLog` keeps the audit entries in a table of the same file (same `AuditLimits` and one `entryId` per entry, no immutability).
  - It doesn't model RU charges, throttling, indexing policy or Cosmos's ETag format ([dev-setup §3](../guides/dev-setup.md#local-data-in-sqlite-decision-48)).
- **Telemetry volume** must fit the free tier alongside everything else: `telemetry` indexes only `/time` and `/source` and the container shares the database's 1000 RU/s (decision #82, [position-data.md](position-data.md)).
  The check-in interval and the recorded paths are set after **trial 4**.

### 3.2 Blob Storage (`svnashastorage`, keys disabled, Entra only)

| Container | Holds | Access |
|---|---|---|
| `app-package` | Flex deployment package | the Functions platform |
| `media` | project-note photos (already shrunk and re-encoded by the browser; they carry the camera's EXIF, GPS included, by decision #75 — the server does not read it) and PDFs, one blob per file named `<vessel>/<note>/<attachment>` (decision #58; originals are not kept) | Private; read and written only through short-lived SAS links the API issues after its role checks |
| `basemap` | the public map: `maptiles-<yyyymmdd>.pmtiles` (the dated map files the Owner chooses between), `fonts/`, `sprites/`, `geonames-<yyyymmdd>.pmtiles` (the GeoNames places, read by range for the country of a segment) and `geonames-<yyyymmdd>.zip` (the GeoNames world file; docs/guides/basemap.md, docs/runbooks/basemap-refresh.md). Public map data only (OpenStreetMap, GeoNames), no Nasha positions | Private; read by the browser with a short-lived read-only SAS from `GET /api/basemap/token`; written by the Owner from Azure Cloud Shell (`docs/runbooks/basemap-refresh.md`) (Storage Blob Data Contributor on this container) |
| `raw` | raw position payloads (decision #84): the KML, check-in body or poll response that GPS fixes came from, gzip, one blob per content hash named `raw/{source}/{yyyy}/{MM}/{hash}.{ext}.gz`, written once and never overwritten. **No immutability policy yet** (retention is open in [the GPS plan](../plan/gps-tracking.md)). Declared in `Infra/modules/storage.bicep`; it exists in Azure once the infrastructure deploy in [the deploy runbook](../runbooks/deploy.md) has run | Private; written and read only through `IRawPayloadStore` ([position-data §9](position-data.md)) by `svnasha-fn` and the Owner's CLI |
| `documents` | manuals, invoices, surveys (F1) | API with the Documents area role check |
| `exports` | export packages and backups (X1, X5) | Owner only |
| `audit` | the audit log (X4, decision #38): one append blob per vessel and UTC day (`nasha/2026/12/08.jsonl`, `sim/...`), one JSON line per entry, under a **time-based immutability policy with protected append writes**, so entries can be added but never changed or deleted, even by `svnasha-fn` | written by `svnasha-fn` through `IAuditLog` (`Libs/NashaLib/Common/Audit/Blob/BlobAuditLog.cs`); read by the Owner |

**The processing queue (D8).** `svnashastorage` also holds the storage queue `process-requests` and its poison queue `process-requests-poison` (`Infra/modules/storage.bicep`).

- When new GPS fixes are written, `GpsFixIngest` sets the vessel's `requested` flag in the `tracking-run:<vessel>` record (ETag-checked).
- `GpsFixIngest` then sends ONE message `{ "vessel": ... }` whose visibility delay is `Nasha:Tracking:Process:DelayMinutes`.
- The queue-triggered `ProcessRequestsFunction` in `svnasha-fn` runs `ProcessRequestHandler`.
- The function's identity reaches the queue through the existing Storage Queue Data Contributor role and the identity-based `NashaQueue__queueServiceUri` app setting (shared keys are off).
- A poison message raises the `svnasha-process-poison-alert` rule (`Infra/modules/processPoisonAlert.bicep`).

How it works, and what to do when it is stuck: [passage log](../guides/passage-log.md#9-processing-new-positions-d8), [runbook](../runbooks/processing-stuck.md).

**The media container (decision #58; this section owns the values).** `Libs/NashaLib/Logbook/Media/Blob/BlobMediaStore.cs`; the settings are `Nasha:Media` (`MediaOptions`), validated at startup:

| Setting | Default | Why |
|---|---|---|
| `UploadUrlMinutes` | 30 | a PDF at the Largest PDF setting's default (50 MiB) on a slow link still finishes, and a dropped upload resumes within it; a fresh link for a Pending file is `POST .../attachments/{id}/upload` |
| `ReadUrlMinutes` | 3 | long enough to load the file (the page asks for a fresh link a minute before it ends), short enough that a copied link dies quickly (Navin, 2026-12-10, down from 5) |
| `BlockSizeBytes` | 4 MiB | the block size the browser stages (Put Block); a default-size PDF (50 MiB) is 13 blocks, far under the 50,000-block limit |
| `StalePendingHours` | 24 | a Pending upload older than this is what `NashaApp logbook clean-pending` removes |
| User-delegation key lifetime (`BlobMediaStore.KeyLifetime`) | 4 hours | one Entra-issued key signs many links and is replaced before it would not outlive a new link |

- An upload link carries only Create and Write on one blob over https.
- A read link (only Read on one blob, with the stored content type, the file name and `Cache-Control: private, no-store` set by the SAS).

No account key is involved (keys are off).
The key is a user-delegation key, which `svnasha-fn`'s Storage Blob Data Owner on the account already includes (`Infra/modules/functionAppRoles.bicep`), so no role was added.

- **A SAS can't limit a file's size**, so the size is checked at `complete` and a file over the limit is deleted there.
- A Pending file nobody completes is removed by `NashaApp logbook clean-pending` (a dry run unless `--apply`; no timer runs it).
- The blob service's CORS rule (`Infra/modules/storage.bicep`) allows PUT, GET, HEAD and OPTIONS with the `x-ms-*`, `content-type`, `range` and conditional headers from `https://www.sailingnasha.com` and `https://sailingnasha.com` only (`http://localhost:7180` only when `allowLocalhostMediaCors` is set, which is never in production).
- Deleting a note or project deletes its blobs afterwards; a failure there is logged (ids only) and leaves orphaned blobs rather than failing a delete whose data is already gone.

**The audit container's retention** (`auditRetentionDays` in `Infra/modules/storage.bicep`; this paragraph owns the value): **2,555 days (7 years)** from each blob's creation.

- Seven years is a common keep-records period for costs, invoices and repair records, and it covers a sale (X6), when the boat's history goes with her; the log holds field names and object ids only, so the storage costs cents.
- The policy is **unlocked** (decision #38): it protects every blob now, but an Owner can still shorten or remove it.
- **Locking it is Navin's call and is one-way**: a locked period can only be extended, and nothing in the container can be deleted until each blob's period ends.
- Azure accepts only an *extend* on a locked policy, so a Bicep PUT of it would fail: after locking, deploy with `auditPolicyLocked=true` (`Infra/main.bicep`), which leaves the policy alone, and lengthen it only with `az storage container immutability-policy extend` ([deploy runbook §4](../runbooks/deploy.md#4-routine-infrastructure-deploy)).
- Each vessel has its own blobs, and the simulator's entries (`sim/`) are kept for the same period as everything else, because immutability covers the whole container.
- **On a sale (X6) the audit blobs are never handed over as they are**: each line carries the actor's External ID object id, so the boat's history goes to the new owner only as an export that strips or replaces **every** object id, mapping each person to a stable alias ("Person 1", "Person 2") or to their role.
- The original blobs stay where they are, immutable.
- (No export code yet; X1/X5 build it.)

**Audit lines** (`BlobAuditLog`):

- Each line is the `AuditEntry` as JSON plus an `entryId` chosen before the first attempt.
- A transient failure that the SDK retries after the append actually landed can write **the same line twice**; the two copies share their `entryId`, so readers drop the duplicate.
- An append blob holds at most 50,000 blocks (one per entry), so a full day carries on in `08.1.jsonl`, `08.2.jsonl` and so on, up to `BlobAuditLog.MaxPartsPerDay` parts.
- Entries are refused (a bug in the caller, so the request fails) when the vessel is unknown or they're over `AuditLimits` (`Libs/NashaLib/Common/Audit/IAuditLog.cs`; these values are owned here):
  - `TargetId` at most 200 characters,
  - at most 50 `ChangedFields`,
  - each 1 to 100 characters.
- The in-memory log applies the same checks.

## 4. Security model

**Roles:**

- `Public` (no sign-in, A1)
- `Guest` (signed in, no role, A8a)
- `Crew` (A2)
- `Lookout` (A8, earlier Shore contact)
- `Editor` (A3)
- `Owner` (A4)

Crew, Lookout, Editor and Owner are **Entra app roles** on the `svnasha-web` registration (decision #35, Microsoft's standard pattern), with the values `crew`, `lookout`, `editor`, `owner`; these are also the names `staticwebapp.config.json` uses.

**Guest is not an app role** (decision #61): it is the effective role of a signed-in person who holds none, with exactly the public's rights; it is never assigned and every area check is closed to it as to an anonymous caller.

Roles are the same on every vessel, so the simulated vessel's data follows them too.

- **Sign-in (decision #34):** Entra External ID (tenant `svnasha`) with an **email one-time code only, for everyone**: one Static Web Apps custom OpenID Connect provider, **`entra`**, and one app registration, `svnasha-web`.
  There is no second factor and no second sign-in; what someone may do depends only on their roles, checked on the server.
  The platform facts behind this are in "Platform facts" below; how the tenant is set up is in the [users runbook §8](../runbooks/users.md#8-rebuilding-the-sign-in-tenant).
- **Who may sign in:** self-service sign-up is turned off in the user flow except while the Owner has it open to add a person (decision #55), so only people the Owner has let sign up can sign in (A2).
  - **Assignment required** on `svnasha-web` was ON until decision #61: someone without an assignment saw Entra's error page (AADSTS50105) and never got a session.
  - It is turned OFF with `Infra/entra/Set-AssignmentRequired.ps1`, **after the Guest code is deployed**, so a signed-in person with no role reaches the site as a **Guest** (the effective role, A8a) and the account page tells them so.
  - Global Administrators skip any assignment check, so never test with one.
- **Managing roles:** the Owner assigns, changes and removes roles in the Entra admin center (Enterprise apps → `svnasha-web` → Users and groups).
  - To add someone (`users open-window`, `users assign`, `users close-window`):
    1. The Owner briefly turns sign-up on.
    2. The person signs up with their email and the code.
    3. Then the Owner assigns their role and turns sign-up off again (creating people in the admin center makes email-with-password accounts; [users runbook §1](../runbooks/users.md#1-why-sign-up-has-to-be-opened-to-add-someone)).
  - Entra's audit log records every assignment change (X4 for roles).
  - The logbook doesn't read the assignments (Graph app-only access needs a premium add-on, decision #43): it lists the people who have **signed in**, with the roles their token carried (§8).
  - Changing assignments from the portal would need a permission to write app role assignments and its own decision.
  - **Update (decision #55):** `NashaApp users` now changes assignments and opens and closes sign-up, using the Owner's own Azure CLI sign-in (no app permission, no secret) ([runbook](../runbooks/users.md)).
  - **Crew dates (CR3) are not automatic:** the Owner removes the assignment when the trip ends.
- **How roles reach the API:** at each sign-in Static Web Apps calls our roles function (`POST /api/GetRoles`, `Libs/NashaApi/People/RolesApi.cs`) with the sign-in's claims.
  - It passes on the `roles` claim, keeping only the four known names, exactly and case-sensitively, or `guest` when none is left (so a retired or unknown value such as `shorecontact` never counts).
  - It reads no store, changes nothing, and records the person in the people list with their real roles only.
  - Static Web Apps then puts those roles in `x-ms-client-principal` on every request, and NashaApi **checks them on the server for every call** (`Libs/NashaApi/Common/Auth/RoleGuard.cs`).
  - A malformed, duplicated or unknown header is anonymous, and unknown role names don't count (`NashaPrincipal.cs`).
  - A signed-in principal with no app role holds `Guest` alone, derived there, never read from the header.
  - Static Web Apps documents that a `rolesSource` function can't be called from outside, and NashaWeb maps it only in Local.
- **When changes take effect:** roles are fixed for the session, so an assignment or removal in Entra applies at the person's **next sign-in**.
  - Static Web Apps doesn't document its session length; App Service authentication, which it follows, keeps a session for 8 hours. The real length has not been measured (README, "Still open").
  - Blocking someone's account in Entra stops new sign-ins, but a session already open lasts until it ends.
  - **Never gate sensitive data on route rules alone**; the API is the access control.
- **Platform facts (found while building the sign-in, Microsoft Learn 2026-12-07; the claim shape was seen live 2026-12-08):**
  - A Static Web Apps custom OpenID Connect provider needs the Standard plan, **disables every preconfigured provider**, and takes the client id and secret as application-setting **names** (`ENTRA_CLIENT_ID`, `ENTRA_CLIENT_SECRET` on `svnasha-swa`).
    The callback is `https://www.sailingnasha.com/.auth/login/entra/callback`; the metadata URL is `https://svnasha.ciamlogin.com/e467d860-84b4-4c5f-8319-1ca3e6f20db2/v2.0/.well-known/openid-configuration` (the tenant id is public).
  - The **roles function** (`auth.rolesSource: "/api/GetRoles"`, a preview feature) is POSTed `{identityProvider, userId, userDetails, claims[{typ,val}], accessToken}` after each sign-in and must answer `200 {"roles":[...]}`.
    Once configured it can't be called from outside (`www` answers 404, the function app 401), and invitation roles are ignored.
    Limits: 25 roles by invitation, unlimited this way; the config file allows 50 distinct roles and 20 KB.
  - **The claims reach only the roles function and `/.auth/me`:** the `x-ms-client-principal` header sent to the API carries `identityProvider`, `userId`, `userDetails` and `userRoles`, so NashaApi can't read `amr` or any other claim per request.
    `userId` is Static Web Apps' own id (different per app, new if a person is removed and re-added), so it is never our key.
  - **Claim shape seen live** (the log of the roles function names claims, never values): the object id as `http://schemas.microsoft.com/identity/claims/objectidentifier`, the email as `http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress`, `name`, `preferred_username`, and the app roles as short `roles` claims, one per role.
    **One roles call per sign-in is the healthy signature**; many in a row is a sign-in loop (the cause and the remedy are in [site plumbing §3](site-plumbing.md)).
  - **No email binding:** the roles function's body can't be verified on our side, so no email in it ever decides anything; only the app roles Entra issued for that sign-in count.
  - **Route rules are fixed at sign-in:** `/admin*` (Owner) and `/account*` keep the roles from sign-in until sign-out, so pages behind them hold no private data.
  - **If the roles function breaks,** sign-in still works but nobody has roles, in the route rules or the API.
  - **Linked backend:** linking `svnasha-fn` adds the identity provider *Azure Static Web Apps (Linked)*, so direct calls are refused; see the [deploy runbook](../runbooks/deploy.md#4-routine-infrastructure-deploy), step 3.
  - **Client secret:** `svnasha-web` has one 180-day secret (ends 2027-06-05; reminder 2027-05-06) in the `svnasha-swa` application setting `ENTRA_CLIENT_SECRET`.
    A Key Vault reference (`@Microsoft.KeyVault(VaultName=svnasha-kv;SecretName=entra-client-secret)`) also works (Standard plan, the site's system identity, production only) and would let Key Vault's near-expiry event warn through `svnasha-alerts`; not done.
  - **MFA limits (decision #34):** in an external tenant the email code can't also be the second factor, and Conditional Access targets apps, not groups, so a role can't select a policy.
  - **Later options:** Microsoft personal accounts can be added to the user flow without changing our code.
    Email codes only means whoever controls an Owner's mailbox controls the Owner role; server-side role checks and Entra's audit log are the protection.
- **Identity key:** `login.nameClaimType: "http://schemas.microsoft.com/identity/claims/objectidentifier"` (App Service authentication maps `oid` to this long name, so the short name isn't found; confirmed by the live sign-in, which also showed the app roles arrive as short `roles` claims, one per role) makes `userDetails` the External ID object id.
  - **Object ids are the only key** (`Libs/NashaLib/Common/Domain/IdentityKey.cs`): an email-shaped identity is anonymous.
  - `/account` shows a person's **account id** (from `/api/me`), which the Owner can look up in the admin center.
  - Per-user answers (`/api/me`, `/api/GetRoles`, and everything under `/api/*` through `staticwebapp.config.json`) send `Cache-Control: no-store`.
- **The website is the management portal:** the Owner manages alarm recipients and, later, boat commands there, each change written to the audit log (X4, the immutable `audit` blob container, decision #38).
- **Role rules** (`Libs/NashaLib/Common/Domain/Roles.cs`): Owner includes Editor; Editor includes Crew and Lookout; Crew and Lookout don't include each other (A8).
- **Visibility by area and role (A5, decision #36):** items carry no visibility of their own.
  - Each area has a fixed list of roles, and every endpoint declares its area.
  - One check in NashaApi decides from the area and the principal's roles, and every endpoint has a test that a role outside the list can't read or edit (plan §3).
  - Static Web Apps route rules gate each area's pages as well, but the API check is what protects the data.

  | Area | Contents | Read | Edit | Route |
  |---|---|---|---|---|
  | Public | landing page, published blog and journal, the Boat page (F6: equipment names and makes only, no serials, costs or locations aboard) | everyone | Editor, Owner | (none) |
  | Logbook | projects, tasks, maintenance, equipment, ship's log | Crew, Editor, Owner | Editor, Owner | `/logbook*` (API: §8) |
  | Money | budget, notes' costs, the computed total spent (decision #52), invoice fields, purchase records | Editor, Owner | Editor, Owner | API fields only, left out of responses for other roles |
  | Documents | manuals, invoices, surveys, papers | Editor, Owner | Editor, Owner | `/documents*` |
  | Crew documents | e.g. safety briefings | Crew, Editor, Owner | Editor, Owner | `/documents/crew/*` and `/documents/crew` (checked before `/documents*`) |
  | Admin | settings, alarm recipients | Owner | Owner | `/admin*` |

  Blog and journal drafts are Editor and Owner only until published.
  The Lookout sees only its own pages (A8: emergency information, float plans) and the exact position, always.
  `tracking/latest` and `tracking/segments` allow Crew **or** Lookout (`RoleGuard.RequireLocationAccess`; Editor and Owner include both); the full who-sees-what table for position data is [GPS fix processing §8](gps-fix-processing.md#8-who-sees-what).
  The crew cards on Where we are are shown to the Lookout.
  It has no logbook, money, documents or settings.
- **Location privacy** (S2–S6, S11) is applied in NashaLib before anything reaches a public response; the rules that are built (delay, hold-back, privacy zones, computed at request time) are in [GPS fix processing §6](gps-fix-processing.md#6-the-public-passages-computed-at-request-time) and what is not built (the owner's override text; there are no regions or hysteresis, decision #94) in its [§14](gps-fix-processing.md#requirements-that-disagree-with-the-code).
- **Azure access:** managed identity everywhere.
  - `svnasha-fn`'s identity has:
    - Storage Blob/Queue/Table roles
    - Key Vault Secrets User
    - the custom "SV Nasha Key Vault Secret Setter" role at the vault (only `Microsoft.KeyVault/vaults/secrets/setSecret/action`, for saving the Pushover token; [alarm delivery §9](alarm-delivery.md#9-secret-stores-and-the-token))
    - Monitoring Metrics Publisher
    - Cosmos DB Built-in Data Contributor (database `nasha`)
    - the custom "SV Nasha email sender" role
  - The Owner (the CLI import) gets Cosmos Data Contributor on database `nasha` and Storage Blob Data Contributor on the `audit` container, from `ownerPrincipalId` ([deploy runbook §3](../runbooks/deploy.md#3-inputs-that-never-go-in-git)).
  - No account keys exist in configuration (storage and Cosmos keys are disabled).
- **Deploys:** GitHub signs in as `svnasha-id-github` through OIDC (Contributor on `svnasha-swa`, Website Contributor on `svnasha-fn` only).
  Bicep is applied by Navin's own sign-in after a `what-if`.
- **Local development:** NashaWeb refuses to start unless `Nasha:Environment` is Local or Test (design rule 2), and always drops an `x-ms-client-principal` sent by the browser.
  - Its development sign-in (`/.auth/login/dev?user=owner|editor|crew|lookout|public`, `Apps/NashaWeb/Helpers/DevSignIn.cs`) is registered **only for Local**.
  - It mimics `/.auth/me` and the header with sample users, each carrying its app role in a `roles` claim through the real roles function code.
  - An optional `name` sets the sample user's display name ([dev-setup](../guides/dev-setup.md)).
- **Device credentials (decision #32):** each device is an Entra app registration **in the workforce tenant** (client credentials in an External ID tenant are a paid add-on, billed per token) with a certificate credential (private key on the device only) and the app role `Boat.CheckIn`.
  - The device registry in `boat` lists each device's client id and status.
  - NashaApi validates every token with Microsoft.IdentityModel (`JsonWebTokenHandler` with the tenant's OpenID Connect metadata, `Libs/NashaApi/Common/Auth/BoatTokenValidator.cs`): issuer, audience, expiry, role, and a client id that's registered and not revoked.
  - Revoking = removing the credential in Entra and marking the device revoked.
  - `NashaApp device add/revoke` manages both.
  - The boat refreshes its token well before it expires, so a short Entra outage doesn't stop check-ins (N7).

## 5. Boat check-in contract (T2–T6)

The server defines this contract; the gateway is built to meet it ([server first](../../.claude/CLAUDE.md#communication-style)). Version `1`.

**Endpoint:** `POST https://www.sailingnasha.com/api/boat/checkin`, TLS 1.2+, header `Authorization: Bearer <Entra access token>` (decision #32).
JSON, UTF-8, gzip allowed.

**Request**

```json
{
  "contract": 1,
  "batchId": "3f7c…",                     // unique per request; a retried request reuses it
  "sentAt": "2026-12-07T23:59:58.120Z",
  "deltas": [ /* Signal K delta messages, SI units, each update with its own timestamp */ ],
  "commandResults": [
    { "commandId": "c-…", "status": "done|rejected|failed|expired", "completedAt": "…", "detail": "…" }
  ],
  "status": { "uptimeSeconds": 0, "bufferedDeltas": 0, "offlineOnPurposeUntil": null }
}
```

**Response `200`**

```json
{
  "contract": 1,
  "serverTime": "…",
  "nextCheckInSeconds": 10,                // the server sets the pace; placeholder until trial 4
  "commands": [
    { "commandId": "c-…", "path": "navigation.anchor.…", "value": {}, "issuedAt": "…", "expiresAt": "…" }
  ],
  "config": { "recordedPathsVersion": 3 }  // the gateway fetches the new list when this changes
}
```

**Rules**

1. **Idempotent and order-tolerant (T5):**
   - A repeated `batchId` is acknowledged without storing anything twice.
   - Each value is keyed by (device, path, source, timestamp), so duplicates are discarded and late or out-of-order data is accepted with its original timestamp.
   - After an outage the gateway sends its buffer oldest first, in batches.
2. **Commands (T6):** created only by an Editor or the Owner, checked by role on the server for every request (decision #34); every command has an id, an `expiresAt`, and an audit entry.
   - The server sends a command until the gateway reports a result or it expires.
   - The gateway executes each `commandId` at most once and never after `expiresAt`.
   - The gateway checks it against its own allow-list and safety limits, and reports the result in a later check-in.
   - Expired commands are reported as `expired`, never run late.
3. **Heartbeat:** every check-in is a heartbeat.
   The watchdog raises "boat gone silent" (N7) when check-ins stop for longer than its threshold, unless "offline on purpose" is active (N8).
4. **Errors:**
   - `400` malformed (the gateway logs and drops that batch).
   - `401` token missing or expired (get a new token and retry once).
   - `403` token valid but the device isn't allowed (stop and alert locally).
   - `413` batch too large (send smaller).
   - `429` too fast (wait `Retry-After`).
   - `5xx` retry with backoff, keeping the buffer.
5. **What's recorded (T10):** deltas for paths not in the recorded list are discarded on arrival.
6. **Cameras** (C1–C10) use the same device identity but their own endpoints, defined in Phase 6.

### 5.1 How the boat's token is checked and renewed (decision #32)

Each device is an Entra app registration with a certificate credential: the boat signs a JWT (`PS256`, `x5t#S256`; MSAL's `WithCertificate()` does it) and asks for a token for `svnasha-api`.
Whether the Static Web Apps proxy passes `Authorization: Bearer` to `svnasha-fn` unchanged is **not documented and not yet confirmed** (the boat side isn't built); if it replaces it, the boat sends the same token in **`X-Boat-Authorization`**, which `BoatTrialApi` also reads.
Requests are cut at 45 seconds ([apis-overview](https://learn.microsoft.com/azure/static-web-apps/apis-overview#api-constraints)).

`Libs/NashaApi/Common/Auth/BoatTokenValidator.cs` uses Microsoft.IdentityModel (`JsonWebTokenHandler` and the OpenID Connect `ConfigurationManager`; NashaApi stays host-independent) and returns `Result<DeviceIdentity>`, Forbidden for every token fault:

| Check | Rule |
|---|---|
| Header | `Bearer <token>`, scheme case-insensitive, at most `BoatTokenValidator.MaxHeaderLength` (16 KB) |
| Signature | RS256, a key from the tenant's published signing keys, cached and refreshed when an unknown key ID turns up, so Entra's key rollover needs no deploy |
| Issuer | exactly `https://login.microsoftonline.com/{tenant}/v2.0` (v2 tokens only) |
| Audience | the `svnasha-api` client ID (a v2 token's `aud` is the client ID, not the App ID URI) |
| Lifetime | `nbf` and `exp` against the injected `TimeProvider`, with `BoatTokenValidator.ClockSkew` (1 minute) |
| App-only | no `scp` claim of any type (a user token is refused), and `idtyp` must be `app`: an optional access-token claim that `svnasha-api` requests in `Infra/entra/boatIdentity.bicep` |
| Role | `roles` contains `Boat.CheckIn` |
| Device | `azp` is in `Nasha:Boat:AllowedClientIds`; removing a client ID revokes that device on its next request |
| Identity | `oid` (the device's service principal) is present |

An Entra metadata outage **throws** (a 500, logged) instead of refusing the boat, so it is a visible fault, not a false "boat refused".
Configuration is the `Nasha:Boat` section (`BoatAuthOptions`: `TenantId`, `Audience`, `AllowedClientIds`); malformed values stop the host at startup, and an empty section refuses every boat and logs an error on each attempt.
Tests: `Tests/NashaLib.Tests/Boat/BoatTokenValidatorFacts.cs`, `BoatAuthOptionsFacts.cs`, `BoatTrialApiFacts.cs`.

**Token lifetime and the boat's refresh rule (contract):** Entra tokens last a random 60 to 90 minutes and client credentials give no refresh token ([access tokens](https://learn.microsoft.com/entra/identity-platform/access-tokens#token-lifetime)).
- The boat gets a token through MSAL (`AcquireTokenForClient`) before every check-in and lets MSAL's cache and `refresh_in` (about half the lifetime) renew it in the background; if Entra returns no `refresh_in`, renew once less than half the lifetime remains.
- A token that fails to renew is still used until it expires, and a failed renewal is never reported as the server being down.
- The watchdog (N7) allows at least one token lifetime plus the clock skew before it counts a refused boat as silent, and raises a separate "boat can't sign in" alarm when check-ins arrive but are refused.

The registrations and settings are made as in [dev-setup §5b](../guides/dev-setup.md#5b-boat-sign-in-the-entra-registrations-and-settings).
The Microsoft Graph Bicep extension (`microsoftgraph/v1.0:1.0.0`) supports applications, service principals, `appRoleAssignedTo` and certificate `keyCredentials` (not passwords) but has no `what-if`, so it lives in its own file, `Infra/entra/boatIdentity.bicep`, deployed by hand.

## 6. Environments and data separation

| Environment | Where | Data |
|---|---|---|
| **Local** | NashaWeb (port 7180) + Azurite | a local store behind the `Storage/` interfaces, never production data |
| **Prod** | `svnasha-rg` | the real data, plus the simulated vessel `sim` |

A test environment can be added later without template changes (decision #26).

## 7. Decided by trials (update this doc when each ends)

Trial numbers are the ones in [plan §0b](../plan/plan.md#0b-trials) (the same as [tech-stack §10](tech-stack.md#10-trials-to-run-first)). Only trials not yet closed are listed; closed ones are removed (their outcome is in the decision log and the docs they decided). See [plan/trials.md](../plan/trials.md).

| Trial | Decides here |
|---|---|
| 1. OAuth tokens through the linked `/api` route (prepared, never run) | that the token reaches NashaApi intact (§2.3, §5.1) |
| 3. HEIC on Flex | the photo pipeline in §2.5 |
| 4. Cosmos search and telemetry volume | `nextCheckInSeconds`, the telemetry indexing and TTL in §3.1 |
| 5. Rebuild on publish | how publishing a post rebuilds the static pages |
| 6. Map tiles | where map tiles come from (Phase 4a) |

## 8. Logbook API (P1–P3, decision #37)

The contract for project tracking slice 1, with project notes as a dated log (decision #40).

Code:

- Records in `Libs/NashaLib/Logbook/Domain/`.
- The store interface in `Libs/NashaLib/Logbook/Storage/` (implementations in its `Cosmos/`, `Sqlite/` and `InMemory/` folders).
- The audit interface in `Libs/NashaLib/Common/Audit/`.
- Requests, responses and routes in `Libs/NashaApi/Logbook/LogbookContracts.cs`.
- Operations in `Libs/NashaApi/Logbook/LogbookApi*.cs` (one partial class: shared helpers in `LogbookApi.cs`, then `.Dashboard`, `.Projects`, `.Tasks`, `.Notes`, `.Media`) with the pure rules in `Libs/NashaLib/Logbook/Domain/LogbookRules.cs` and `LogbookPeople.cs`.
- People from `Libs/NashaLib/People/Storage/IPeopleDirectory.cs` (decision #43).
- The NashaWeb mapping in `Apps/NashaWeb/Apis/Logbook/LogbookEndpoints.cs`.
- One Functions trigger per route in `Webs/NashaFn/Apis/Http/Logbook/` (named as the NashaWeb endpoints, `GetLogbookSettings` to `DeleteProjectNote`, sharing `LogbookHttp.cs`).

Tests: `Tests/NashaLib.Tests/Logbook/` and `Hosts/`, including:

- a role matrix over every operation, caller and vessel with literal expectations (`Logbook/LogbookApiRoleFacts.cs`);
- every trigger called with a `DefaultHttpContext` (`Hosts/LogbookFnTriggerFacts.cs`).

**Routes** (all under `/api`, all `Cache-Control: no-store`):

| Method | Route | Who | Returns |
|---|---|---|---|
| GET | `vessels/{vesselId}/logbook/settings` | Logbook readers | categories, assignees, `currentAssignee` (the caller as an assignee, or null), the status and priority lists, `canEdit` / `canSeeMoney` for drawing the page, `boatTimeZone`, and `media` (`maxPhotoBytes`, `maxPdfBytes`, `photoLongEdgePx`: the three `Nasha:Media` settings the attach form shrinks and checks against, open item #73) |
| GET | `vessels/{vesselId}/logbook/dashboard` | Logbook readers | P3 as prototype D draws it: a count (from a `COUNT` query) and the first projects for each panel, `overdueTaskCount`, the recently updated list, and `money` totals for Money readers |
| GET | `vessels/{vesselId}/logbook/search?q=` | Logbook readers | P7: every project whose projects, tasks and notes hold all the words of `q` (decision #117, [Search](#search-p7-decision-117)): `results` (each the projects list's item plus `matchedIn`), `total` and `truncated`; `no-store`; 400 for an empty or too long query, 429 when repeated too fast |
| GET | `basemap/token` (not under `vessels/`) | anyone, signed in or not (the public Map card needs it) | `{ baseUrl, token, expiresAt, tilesFile }`, `no-store` (see the route notes below) |
| GET | `tracking/segments?from=&until=&cursor=` (optional `vessel`) | Crew, Lookout, Editor, Owner | Legs and Stays overlapping the range, or with no range the whole log newest first, 40 at a time by `cursor` (the Where we are page), with metrics (nm, knots) and each Leg's simplified GeoJSON track; private, exact positions (S6), never anonymous. See [passage log](../guides/passage-log.md#7-api), [GPS fix processing §5.6](gps-fix-processing.md#56-the-segments-api) |
| GET | `tracking/latest` (optional `vessel`) | Crew, Lookout, Editor, Owner | The newest valid GPS fix (time and position) for the Where we are Live card; 404 when none; exact position (S6). See [map component](../guides/map-component.md#latest-gps-fix-crew-lookout-editor-owner) |
| GET | `timelapse/years`, `timelapse/years/{year}` | Anyone; the role picks the source | The years (newest first) and one consolidated `MultiLineString` for a calendar year in the boat's zone: Crew, Lookout, Editor, Owner get the stored Legs, everyone else the public passages; no Stays; never HTTP-cached. See [timelapse](timelapse.md). |
| GET | `public/passages` | Anonymous | The public passages as GeoJSON lines plus `stays` (the Stays that passed the same rules, [GPS fix processing §6.10](gps-fix-processing.md#610-stays-in-the-public-answer)) plus `privacyRulesOff` (true only while the delay is 0), computed at request time through one narrow source; success-only public cache. Rules and caches: [GPS fix processing §6](gps-fix-processing.md#6-the-public-passages-computed-at-request-time); shape: [public passages](../guides/public-passages.md) |
| GET | `public/site` | Anonymous | The public site values: one fixed record of the settings that publish and are wired (today `generalPlans` and `cruisingRegion`, with the computed `region`) plus a `version` hash; fails closed, success-only public cache. Never a view of `settings`. [Public site values](public-site-values.md) |
| GET | `stats/lifetime` | anyone, signed in or not | The six public lifetime counters, `since` and per-counter `sources`, read from one stored derived record (see the route notes below) |
| GET | `settings` (not under `vessels/`) | Editor, Owner (each row by its own read role) | The categories and every setting the caller may read, with effective value, default, per-setting ETag and the catalog fields; `no-store`. [Settings guide](../guides/admin-settings.md) |
| GET | `settings/{key}` | as above | One setting |
| PUT | `settings/{key}` | Owner | Body `{value, confirm}`, header `If-Match`; 412 carries `current`. Refused for read-only, "Coming soon" and Entra rows |
| DELETE | `settings/{key}?confirm=` | Owner | Reset to default (`If-Match`) |
| GET | `settings/changes` | Editor, Owner | The last 20 changes, for the settings Home. In NashaFn the `settings/{key}` functions use `SettingsFnRoutes.One`, which leaves `changes` and `people` out: the Functions host answers with the first matching route, not the most specific |
| PUT | `tracking/stays/{segmentId}/kind` | Owner | Body `{kind}` (Anchor, Mooring or Marina): sets the Stay's kind and its source to Owner; the role is checked before the body is read, the body is capped; an id that is a Leg or unknown 404; audited by field name; asks for a processing run so the night counters follow; `no-store`. [GPS fix processing §6.10](gps-fix-processing.md#610-stays-in-the-public-answer) |
| POST | `tracking/process` | Owner | Body `{rebuild, confirm, confirmHidden}`: queues the work and answers **202** `{status: "queued", message, rebuild}` at once, running nothing; a rebuild needs `confirm` (else 400) and `confirmHidden` when it would lose Owner choices (else 400); nothing is queued on a refusal; a press while a run is live still queues (never 409); `no-store`. [Passage log](../guides/passage-log.md) |
| POST | `tracking/process/failure/acknowledge` | Owner | Body `{at}`: clears the aborted-Rebuild failure the card showed (only the one with that time); 204; role before body; `no-store` |
| GET | `tracking/process/last` | Owner | The last run's summary, whether a run is going (`running`), a message is queued (`requested`), a Rebuild is queued or running (`rebuildRequested`), an aborted Rebuild's `rebuildFailure`, the late GPS fix count and the delay in words; the card polls it; `no-store` |
| POST | `alerts/test` | Owner | Body `{confirm: true}` (the role is checked before the body is read; the body is capped): sends the test alarm to everyone on the alert list and answers the running test; no confirm 400; one already running 409; inside the cool-down 429; nobody with a working Pushover subscription 400. [Alarm delivery](alarm-delivery.md) |
| GET | `alerts/test` | Owner | The running test (advanced first, reading Pushover's receipts) or the last one, and older results: names, states, times and words only, never a key, an email or a receipt; `no-store` |
| GET | `settings/people` | Editor, Owner | Query `role`, `q`, `take` (1 to 50), `after`: the counts for every role and a page of names (no email, id or time) for the settings page's people list; `no-store`. [Admin settings guide, people list](../guides/admin-settings.md#the-people-list-summary-groups-search-paging) |
| GET | `vessels/{vesselId}/projects` | Logbook readers | `?view=` returns **one pane**: a page of the view's projects (each with its task summaries and its note, photo and document counts), the view's accurate `total` and a `nextCursor` (decision #46); `?view=&cursor=&limit=` loads more. Without `view` it returns the five exclusive **sections** (below, decision #46), or one with `?section=` |
| POST | `vessels/{vesselId}/projects` | Editor, Owner | the created project |
| GET | `vessels/{vesselId}/projects/{projectId}` | Logbook readers | the project, its tasks, its newest notes (`latestNotes`) and `notesTotal` |
| PUT | `vessels/{vesselId}/projects/{projectId}` | Editor, Owner; `If-Match` required | the updated project |
| DELETE | `vessels/{vesselId}/projects/{projectId}` | Editor, Owner; `If-Match` required | 204; its tasks and notes go with it |
| POST | `vessels/{vesselId}/projects/{projectId}/tasks` | Editor, Owner | the created task |
| PUT | `vessels/{vesselId}/projects/{projectId}/tasks/{taskId}` | Editor, Owner; `If-Match` required | the updated task |
| DELETE | `vessels/{vesselId}/projects/{projectId}/tasks/{taskId}` | Editor, Owner; `If-Match` required | 204 |
| GET | `vessels/{vesselId}/projects/{projectId}/notes` | Logbook readers | every note of the project, newest first |
| POST | `vessels/{vesselId}/projects/{projectId}/notes` | Editor, Owner | the created note |
| PUT | `vessels/{vesselId}/projects/{projectId}/notes/{noteId}` | Editor, Owner; `If-Match` required | the note with its new text |
| DELETE | `vessels/{vesselId}/projects/{projectId}/notes/{noteId}` | Editor, Owner; `If-Match` required | 204 |
| POST | `vessels/{vesselId}/projects/{projectId}/notes/{noteId}/attachments` | Editor, Owner | asks for an upload slot (decision #58): the new `Pending` attachment, a write-only upload link (`upload`: `url`, `method`, `headers`, `expiresAt`, `blockUpload`, `blockSizeBytes`) and the note's new `noteEtag` |
| POST | `.../attachments/{attachmentId}/upload` | Editor, Owner | a fresh upload link for a file still `Pending` (409 once it is Ready) |
| POST | `.../attachments/{attachmentId}/complete` | Editor, Owner | checks the uploaded file and returns the note with the attachment `Ready` (400 and the file and attachment removed when the size or magic number is wrong; 400 and nothing removed when nothing was uploaded yet) |
| GET | `.../attachments/{attachmentId}` | Logbook readers (a receipt: Money readers) | `{ url, expiresAt }`: a read-only link to one `Ready` file; 404 for a Pending file, a link, or a receipt the caller can't read |
| DELETE | `.../attachments/{attachmentId}` | Editor, Owner | the note without that file, whose blob is deleted too |
| POST | `client-log` (not under `vessels/`) | any signed-in site role (Owner, Editor, Crew, Lookout); not Guest | 204, 400, 401, 403 or 429 (decision #73): one failure the browser saw, as a fixed-shape record (see the route notes below) |

**Route notes** for the rows above that say "see the route notes below":

- `basemap/token`:
  - It returns a container-scoped read-only user-delegation SAS for the private `basemap` container (about an hour, cached and renewed on the instance), or `/basemap` with an empty token in Local.
  - `tilesFile` is the archive to read, the `maptiles-<yyyymmdd>.pmtiles` the Owner chose in `Nasha:Basemap:TilesFile`, checked against the container listing (cached 5 minutes); with none chosen, or one that is gone, the call is a 404 and there is no fallback (decision #132).
  - 429 when one address asks too often (best effort, per instance).
  - Details and what it protects: [basemap guide](../guides/basemap.md#in-azure-production).
- `stats/lifetime`:
  - All zeros (pending) before the first run; no positions or times finer than the start date.
  - The query string, the rate limit ([rate limiting](rate-limiting.md)), the cache and the delay check are in [GPS fix processing §7.3](gps-fix-processing.md#73-the-record-and-the-endpoint); definitions in [lifetime stats](../guides/lifetime-stats.md).
- `client-log`:
  - The record is `ClientLogRequest`: an allow-listed event and step, bounded numbers, short tokens, the page path without query.
  - Body at most `ClientLogApi.MaxRequestBytes`.
  - Logged as one `ClientEvent` line and nothing else is stored or returned.


**Rules every operation follows:**
- **Vessel first:** an unknown `vesselId` is 404; `sim` needs Editor (`Vessels.ReadRole`), so Crew never see simulator data.
- **Then the area** (§4, decision #36): reading needs the Logbook area (Crew, Editor, Owner; not Lookout), writing needs Editor.
  - **Money** (`money.budget` and `money.spent`, and every note's `cost`) is returned only to callers who may read the Money area (Editor, Owner): for anyone else `money` is `null`, whatever is stored.
  - A request carrying money from someone who can't edit the Money area is refused (400), not silently dropped, and such a caller's update keeps the stored money.
  - With today's area table everyone who may write the logbook may also edit Money, so this check is defence in depth (`LogbookRules.CheckMoneyEdit`, tested directly); it starts to matter if the table changes.
  - A `PUT` from an Editor replaces the money as sent, so `money: null` clears it.
- **Optimistic concurrency:** every response carries the record's `etag`.
  - `PUT` and `DELETE` must send it back as `If-Match`; if the record changed meanwhile the answer is **412** and nothing changes.
  - The site reloads and lets the person redo their edit.
  - A missing or blank `If-Match`, or `*` (which would match any version), is a 400.
  - A stale `If-Match` is a 412 even when the body is also invalid, so reloading comes first.
- **Errors** are RFC 9457 problem details (`Libs/NashaApi/Common/Http/ApiProblems.cs`), the same from NashaWeb and NashaFn:
  - validation 400
  - not signed in 401
  - signed in without the role 403
  - not found 404
  - changed since read 412
  - boat offline 503
- **A 401 means only that no valid principal arrived**: a missing, malformed, duplicated, oversized or unknown-provider `x-ms-client-principal` is anonymous (`ClientPrincipalHeader.Parse`), so it gets 401; a valid principal without the role gets 403, never 401.
- **Every 400 from `LogbookApi` is ASP.NET Core's `HttpValidationProblemDetails`**: RFC 9457 with an `errors` map from field name to messages (`Error.FieldErrors`), and `detail` repeats the first message.
  - Field names are the request's wire names:
    - `title`, `category`, `blockedReason`, `dueDate`
    - `money.budget`, `money.currency`
    - a note's `cost`
    - `money` for refused money
    - a task's `name`, `notes` and `assignedTo`
    - a note's `text`, `attachments` and `attachments[n]`
    - `If-Match` for the header
  - Every bad field is reported, not just the first.
  - A 400 with no field to blame (a missing body) has an empty `errors`.
  - NashaWeb's own binding failures (malformed JSON, a missing `If-Match` header) are the framework's plain 400 and carry no `errors`.
- **The order of checks** is: vessel (404), roles (401/403), then the request (400, 413 or 415), then the record (404/412).
  - Both hosts check the vessel and roles before reading the body (`LogbookApi.CheckAccess`): NashaFn's write triggers call it first, and NashaWeb runs it as middleware (`UseLogbookAccess` in `LogbookEndpoints.cs`) on the logbook route templates, before model binding.
  - So a refused caller gets 401/403 whatever their body or `If-Match`, and their body is never read.
  - An id that isn't a `LogbookIds.NewId()` value (32 hex digits) is a 404 without reaching the store.
  - A missing or malformed JSON body is a 400 from both hosts, except that NashaWeb answers 415 to a body that isn't JSON at all (NashaFn: 400).
  - A body over the request cap is a 413: NashaFn stops reading at the cap, and NashaWeb sets it as the endpoints' `RequestSizeLimit`, which Kestrel enforces.
- **Every `/api` answer carries `X-Trace-Id`** (`TraceReference`, set as the response starts by NashaFn's `ApiTimingMiddleware` and NashaWeb's `UseApiNoStore`).
  - Every refused or failed call logs one `ApiOutcome` line with the status, error kind, field names and the reason the caller was shown (`ApiProblems.ToProblemDetails` records it, `ApiTiming.Finish` logs it).
- **Every `/api` answer is `Cache-Control: no-store`**, binding failures included: NashaWeb sets it in middleware before routing reaches an endpoint (`UseApiNoStore` in `ApiEndpoints.cs`), and each NashaFn trigger sets it first.
- **Audit (X4, decision #38):** after every successful write, one `AuditEntry` (actor object id, vessel, action such as `project.update`, target, and the **names** of the fields that changed, never their values) is appended to `IAuditLog`.
  - `targetType` is `project`, `task` or `note` and `targetId` is that record's id.
  - Photos and PDFs audit as the note with the actions `note.attachment.add` (an upload slot was issued; fields `attachments` and, when given, `caption` and `capture`), `.renew`, `.ready` and `.remove` (a delete, a failed check, or `clean-pending`), naming fields only (decision #58).
  - `changedFields` uses the API's field names (`title`, `status`, `blockedReason`, `money`, `assignedTo`, `text` and so on; money is the one name `money`):
    - a create lists the fields it set,
    - an update lists the fields whose values differ (empty if nothing did, and it is still audited),
    - and a delete lists none.
  - If the append fails, `LogbookApi` logs it at Error (action and target only) and rethrows, so the host answers 500: an edit that can't be audited never looks successful.
  - The write itself has already been stored and is not rolled back.
  - The append runs on its own timeout (the audit append timeout in the limits table), not the request's cancellation token, so a caller who disconnects after the write can't leave it unaudited.
- **Dates:** every date is a `DateTimeOffset` (OpenAPI `format: date-time`, ISO on the wire), stored in UTC as epoch milliseconds, read as nothing else (Q3, decision #83; the storage mapping converts both ways).
  - The API converts what it receives with `ToUniversalTime()`, and the site shows it in the **boat's** local time zone (Q3), which changes as she cruises, so a date reads the same for everyone.
  - `createdAt` is set by the server when the project is entered and never changes; `startDate`, `completedDate` and the optional `dueDate` are set by the editor.
  - `completedDate` and `dueDate` can't be before `startDate` when both are set, compared as instants.
  - `LogbookRules` refuses a stored date whose offset isn't zero, so a date can't skip the conversion.
  - **The boat's time zone** is `Nasha:Logbook:BoatTimeZone`, an IANA id (default `America/New_York`, since she is in Florida), validated at startup (`TimeZoneInfo.FindSystemTimeZoneById`, and a Windows id is refused) and sent as `boatTimeZone` in the (signed-in) settings response. The leg and stay splitter takes the zone from the position (GeoTimeZone) and stores it on each segment; this setting is only its fallback when the lookup cannot answer (decision #112).
  - It follows her position: the system sets it from the last valid GPS fix each process run handled, one lookup per run, written only when it changes (decision #139, [admin settings](../guides/admin-settings.md#the-boat-time-zone-follows-the-boat)). It is crew-only; public answers use UTC.
  - The server uses it too: a task is overdue only once its due day has passed on the boat's calendar (`BoatCalendar`).
- **Blocked:** a project with status `Blocked` must say why in `blockedReason` (waiting for parts, a rigger, the weather); any other status has none (P1): a `blockedReason` of `""` is accepted and stored as `null`, anything else is a 400.
  Other optional text (`description`, a task's `notes` and `assignedTo`) is stored as `null` when sent empty.
- **Categories** come from `Nasha:Logbook:Categories` (`LogbookOptions`, decision #37) and match exactly (case-sensitive).
  - The defaults, when nothing is configured, are Electrical, Plumbing, Rigging, Engines, Electronics, Hull, Interior, Safety, Housekeeping, Exterior, Miscellaneous and Imported (`LogbookOptions.DefaultCategories`, placeholders for Navin to edit).
  - Money's `currency` is a three-letter upper-case ISO 4217 code (`USD` by default), and budget and cost can't be negative.
- **People (decision #43):** who can be assigned tasks, and everyone's name, come from **sign-ins**, through `IPeopleDirectory` (`Libs/NashaLib/People/`), never from configuration or Entra.
  - `RolesApi` (the roles function) is where a sign-in is recorded, because the name and email claims reach only it (the `x-ms-client-principal` header the API sees carries just the object id, `userId`, the provider and `userRoles`).
  - After it has checked that the request names one account, it calls `IPeopleRecorder.RecordAsync`.
  - Anonymous, unaccepted or inconsistent sign-ins record nobody, and a recording failure logs a warning (the exception's type, and for Cosmos its status and sub-status codes, never its message) and still returns the roles.
  - Every sign-in also logs one `Signed in: <name> <email> <oid> roles=… recorded=true|false|updated` line (decision #47).
  - Each person is one document `person:{objectId}` in the `logbook` container's `nasha` partition (`CosmosPeopleStore`, `InMemoryPeopleStore` for Local and tests), with these fields:
    - `displayName`
    - `roles` (app role values, sorted)
    - `email` (lower case, trimmed, or null)
    - `lastSeen` (UTC)
    - the alarm channels, which a sign-in never changes: `pushoverKey`, `pushoverSubscribedAt`, `alertEmail` and the open `pendingPushover` attempt (personal data, never in a response; [alarm delivery](alarm-delivery.md))
  - A sign-in **writes only if** the name, email or roles changed or `lastSeen` is more than `PersonRecord.RefreshAfter` (1 day) old, to save RUs.
  - The display name is the name claim, else the part of the email before the `@`, else the highest role's name (`PersonNames.Derive`); a claim of "unknown" or an address counts as no name.
  - Anyone holding one of `Nasha:Logbook:AssignableRoles` (default `owner`, `editor`, `crew`; validated at startup) is assignable, and the settings response lists them as `{ key, name }`, sorted by name.
  - **Roles are as fresh as the person's last sign-in**: someone whose role was removed stays assignable until they next sign in, and someone who has never signed in isn't listed.
  - `LogbookPeople` reads the directory **once per call**, after the role check, and only for calls that name people (settings, the project list and detail, the notes list, and task and note writes; the dashboard and deletes don't).
  - If the store throws, the call fails with a 5xx: the site never gets an empty or made-up list.
  - **Privacy:** names and the email are personal data.
    - The email is stored so the Owner can see who has signed in, but **no API response, audit entry or public page carries it** (`StoredEmailStaysPrivateFacts` sweeps the responses).
    - Logs may name the person (decision #47; values go through `UntrustedText.ForLog`), but never tokens, secrets, the raw body or the full claim set (`RecordingInRolesApiFacts`).
  - `GetRoles` is reachable only by Static Web Apps (see §4 Platform facts), which is what stops someone posting made-up sign-ins.
  - A sign-in **carries the stored alarm channels over** into what it writes, and a change to them alone never makes a sign-in rewrite the record; the alert routes (`/api/alerts/*`, who may call them, the Pushover subscribe flow and the Owner's alert list) are in [alarm delivery](alarm-delivery.md).
  - A person editing their own display name is a later feature, as is a view of who has signed in.
  - **Former people (decision #63):**
    - `PersonRecord.LeftAt` (optional UTC; absent in older documents) marks someone who has left, set only by `NashaApp logbook retire-person` ([import guide](../guides/import-projects.md#retiring-a-person-logbook-retire-person-and-logbook-people)).
    - `PortalPerson.LeftAt` carries it to `LogbookPeople`, which keeps their name for every lookup but leaves them out of `Assignable`.
    - A sign-in has no `LeftAt`, so `NeedsWrite` is true for a former person and the rewrite clears it.
    - Nothing deletes a person document, and `users remove` touches Entra only, so names on old work survive an account's removal (`FormerPersonFacts`).
- **Person keys:** a task stores its assignee's **object id** in `assignedTo`, but object ids never leave the server (§4), so every response carries an opaque **person key** instead and every request sends one.
  - `PersonKeys.For` derives it: base64url of the first 12 bytes of SHA-256 over `svnasha.person-key.v1:` plus the lower-case object id, so 16 characters.
  - It's stable (the same person always has the same key, so the site can cache it and filter by it), one-way (the key can't be turned back into the object id) and needs no secret, so there is nothing to rotate.
  - Someone who already knows an object id can confirm it against a key; that's acceptable because the key only stands in for an id the site never sees, and grants nothing.
  - The `v1` prefix lets a later derivation change without colliding.
  - A request's key is mapped back only to someone **assignable now**; anything else (an unknown key, a name, an email, a raw object id, someone without an assignable role) is a 400 with an `assignedTo` field error.
  - The one exception is the task's current assignee, which an edit may keep even after they've lost their role.
  - A key that belongs to a **former** person (decision #63) is refused the same way, with a message saying they have left; keeping them as the current assignee is still allowed.
  - Task, project and task-summary responses add `assignedToFormer: true` only when the assignee is former (otherwise null), and the person keeps their name in `assignedToName`.
  - Responses carry `assignedTo` (the key) and `assignedToName`: their recorded name if the people list still has them (even without an assignable role), else **"Former member"**, never an error.
  - **Projects work the same way (decision #49):**
    - `Project.AssignedTo` is an optional object id (an init property, so documents written before it existed read as nobody, with no migration).
    - `ProjectRequest.assignedTo` is a key or empty, and a key that isn't assignable now is a 400 on `assignedTo` unless it is the project's current owner.
    - `ProjectResponse` carries `assignedTo` and `assignedToName`.
    - An update that changes it lists `assignedTo` in the audit entry's fields.
    - The dashboard reads no people list, so its projects carry the key and no name.
  - `LogbookSettingsResponse.currentAssignee` is the caller's own `{ key, name }` (derived with `PersonKeys.For`, never an object id), or null when they aren't assignable.
- **Two sign-ins, one human (decision #62):** people are keyed by object id, so a second account is a second person.
  - `NashaApp logbook reassign-person` moves `assignedTo` (and, with `--include-authors`, the stamps' `createdBy`/`updatedBy`) to the new id and can retire the old `person:{oid}` document; nothing merges on sign-in.
  - Audit action `person.retire` records the retirement; `--merge` (decision #76) removes the old record for one human's two sign-ins and audits `person.merge` ([import guide](../guides/import-projects.md#moving-one-persons-work-to-another-sign-in-logbook-reassign-person)).
- **Project notes (decision #40)** are a log of dated entries, not one text field (`ProjectNote` in `Projects.cs`).
  - Each note has its text (blank is allowed when it has at least one attachment of any kind, decision #68), `recordedAt` (set by the server when the note is created, UTC, never changed), its author and its attachments, and the log is shown newest first (`recordedAt`, then id, descending).
  - `PUT` changes the text and the cost (decision #52; a null `cost` clears it); `recordedAt`, the author and the attachments stay as stored, and `updatedAt` shows it was edited.
  - A note's optional `cost` (decimal, not negative, 400 on `cost`) is Money-area data: `null` in every response to a caller who can't read the Money area, a request carrying one from a caller who can't edit it is refused like other money (`CheckMoneyEdit`), and the audit entry names `cost` when it is set or changed.
  - **A note needs text or an attachment (decision #68):** `LogbookRules.ValidateNote` refuses a note whose text is blank (whitespace counts as blank) and that has no attachment (a link, photo, PDF or `Pending` file all count), as a 400 on `text` ("A note needs some text or an attachment.").
  - Files are added after the note exists, so `ProjectNoteRequest.filesFollow: true` lets a create with blank text and no links through; the note then has no attachment until the first upload request.
  - `DELETE` of a `Pending` file, a failed `complete`, and `NashaApp job run clean-pending` delete a text-less note whose last attachment goes that way, so no empty note is left; removing a `Ready` file or a note's last link (`PUT` with `links: []`) from a text-less note is a 400.
  - A task keeps a single short `notes` field.
- **What a project spent (decision #52)** is not stored: `money.spent` is the sum of all the project's notes' costs (a missing cost counts as nothing; `null` when no note has one, which the site shows as $0).
  - It is computed on read from the `NoteTallies` projection (`projectId`, `attachments`, `cost` of the shown projects' notes; `NoteTally.Cost`), so the list and the detail get it with no extra query, and the dashboard reads one such projection over the open and panel projects (Crew skip it).
  - The same projection serves Cosmos, SQLite and memory.
  - `ProjectMoney` stores only `budget` and `currency`; an old document's `money.actualCost` is ignored on read and dropped the next time the project is written, a client's `actualCost` or `spent` in a request is ignored, and `NashaApp logbook carry-over-costs` ([import guide](../guides/import-projects.md)) turns existing ones into notes.
- **Note authors:** the note stores the author's object id (`stamp.createdBy`) and whether they wrote it as Owner or Editor (`authorRole`).
  - Responses carry `authorName`: the author's display name from the people list, by object id (compared as object ids, so case and GUID format don't matter); once the list no longer has them, "Owner" or "Editor" from `authorRole` (decision #43).
  - `authorRole` is Owner for a caller with the Owner role, else Editor.
  - The object id is never sent.
  - A note written by a former person (decision #63) keeps their name and adds `authorFormer: true` (null otherwise).
- **Note attachments (decision #58)** are photos and PDF documents (receipts, invoices, manuals) with a kind, file name, content type, size, status (`Pending` from the upload request until `complete` has checked the file, then `Ready`), `isMoney`, an optional `caption` and an optional `capture`.
  - **Photos** are `image/jpeg` or `image/webp` only, 1 byte up to the photo size limit below (the browser shrinks and re-encodes them first, so every stored photo has had its EXIF removed; there is no server image processing and originals are not kept).
  - **Documents** are `application/pdf` up to the attachment size limit.
  - Content types are matched case-insensitively and stored lower-case.
  - The server chooses the blob (`<vessel>/<note>/<attachment>`), never the caller.
  - `complete` reads the blob's size and first bytes: JPEG `FF D8 FF`, WebP `RIFF....WEBP`, PDF `%PDF-`; a mismatch deletes the blob and the attachment.
  - Only `Ready` files are readable and counted (`photoCount`, `documentCount`); a `Pending` one is listed with its status so the site can show it uploading.
  - A file is in the **Logbook** area, except receipts and invoices: `isMoney: true` puts an attachment in the **Money** area, and it's **left out of every response** (note lists, the project detail, read, complete and delete) for anyone who can't read Money; `notesTotal` still counts the note.
  - A request that sets `isMoney` from someone who can't edit the Money area is refused (400).
  - **Capture (S2, decision #58):** `capture` is `{ capturedAt (UTC), latitude (-90 to 90), longitude (-180 to 180) }`, both coordinates or neither, read by the browser before it strips the photo.
    - It is accepted only from Owner and Editors (anyone else who could upload would get a 400 on `capture`; today only they can upload at all) and **sent only to Owner and Editors**: `capture` is `null` in every response for Crew, whatever is stored, on the note list, the project detail, the note create and update, and the upload, complete and delete answers (`ToResponse(attachment, roles)` in `LogbookApi.cs` is the one place).
    - It is never logged and never put in an audit entry, which names only the field (`capture`), and validation messages never repeat the values.
  - `caption` (300 characters, one line) is Logbook data for everyone who can see the file.
  - **Links (decision #57)** share the same list: `NoteAttachmentKind` also has `Link` and `YouTube`, set by the server, never the client.
    - A link has `url` (https only, normalised by `Uri`), an optional `title` and, for YouTube, the 11-character `videoId`.
    - It has no blob, so `fileName` and `contentType` are `""`, `sizeBytes` is 0, `status` is `Ready` and `isMoney` is always false (a stored link with any of those otherwise fails `ValidateNote`).
    - Links are Logbook-area data like the note text, so anyone who can read the note gets them.
    - The rules are in `Domain/Logbook/NoteLinks.cs`: an address must start with `https://`, with no spaces, control characters, backslashes or user name and password, and `Uri` must parse it (so `http`, `javascript:`, `data:`, `file:` and the rest are refused).
    - The host `youtube.com`, `www.youtube.com`, `m.youtube.com` or `youtu.be` with a valid id (`/watch?v=`, `/embed/`, `/shorts/`, `/live/`, or `youtu.be/<id>`; `t=` and other parameters are ignored) makes it `YouTube`, any other address is `Link`.
    - **The server never fetches a link** (no previews, no SSRF).
    - `ProjectNoteRequest` and `ProjectNoteUpdateRequest` carry `links: [{ url, title }]`; on create they are the note's links, on `PUT` a list replaces the note's links (file attachments stay) and an omitted list leaves them as they were.
    - Errors are `links[n].url`, `links[n].title` and `links` (more than the limit below, counting files too).
    - The audit entry names `links` when they are set or change.
  - **Files are not sent with the note:** `ProjectNoteRequest.attachments` with anything in it is a 400 on `attachments` ("Add a photo or a PDF with the note's upload route, after the note exists; links can be sent here."; an empty list is none), and photos and PDFs go through the upload routes above.
- **Project statuses (decision #54):** `Planned`, `Active`, `Blocked`, `Complete`, `Cancelled`, stored and sent as names (the enum's numbers are never stored; 3, the retired `Testing`, is left unused).
  - `Active` was `InProgress` and `Testing` was retired: testing is a task, and the project's creator completes it when the testing task is done.
  - The compatibility window is gone (decision #54): the stores read a stored status strictly, so a document still holding `InProgress`, `Testing` or any unknown name fails loudly on read, and a status filter matches exactly the names it lists.
  - The API accepts only the five names (`status` or `view=InProgress|Testing` is a 400).
  - Run `NashaApp logbook verify` (check 1 reports retired and unknown names) and, for a local database or a restore that predates the rename, `NashaApp logbook migrate-statuses` ([import guide](../guides/import-projects.md)), which rewrites the raw documents.
- **The project list in sections (decision #46; the site uses the views below).**
  - `GET projects` without `view` still returns five sections, and `?section=` pages one.
  - Every project is in exactly one, so the page never shows one twice and the totals add up to the project count.
  - `ProjectSections` (`Libs/NashaLib/Logbook/Domain/ProjectSections.cs`) owns the rules and the response lists them in this order:

| Section | Holds | Order inside it | First response |
|---|---|---|---|
| `Blocked` | status Blocked, any priority | latest update | all of it |
| `Active` | status Active | latest update | all of it |
| `HighPriority` | Planned and High (the other open High projects are already in Blocked or Active) | latest update | all of it |
| `Planned` | Planned, not High | priority (High, Normal, Low), then latest update | the first page |
| `Completed` | Complete **and Cancelled** | completion date (`completedDate`, else the last update), newest first | the first page |

  The id breaks every tie, so no two projects have the same place.
  "All of it" is capped at `OpenSectionLimit`; past that a section gets a cursor like the others.

  Each item (`ProjectListItemResponse`) carries:

  - the project (money redacted as everywhere),
  - its task summaries (`id`, `name`, `status`, `assignedTo`, `dueDate`; at most the list task limit, with `tasksTotal`),
  - `noteCount`,
  - and the photo and document counts over the `Ready` attachments the caller may see (a receipt isn't counted for Crew, a Pending upload isn't counted).

  A response is `{ sections: [{ section, items, total, nextCursor }] }`; with `?section=` it holds that section only.
- **The single-pane views (decision #46).** The landing page shows one list, so `?view=` names the set a count tile picks (or the default `Open`; the site no longer uses `All`, which stays in the API, decision #46; the `InProgress` and `Testing` views are gone, decision #54, so those names are a 400).
  - A view is a **filter**: unlike the sections, a project can be in several (a Blocked High project is in Blocked and High priority, as the approved tile was).
  - `ProjectViews` (`Libs/NashaLib/Logbook/Domain/ProjectViews.cs`) owns the filter and order of each; the tile views use the dashboard panels' filters (`ProjectSections.FilterOf(DashboardPanel)`), so a tile's `total` and its list's `total` are the same `COUNT` by construction, and a test checks every tile.

| View | Holds | Order | First response |
|---|---|---|---|
| `Open` (the default) | every open project | Blocked, Active, Planned High, Planned Normal, Planned Low (`OpenFirst`), latest update inside each | all Blocked, Active and Planned-High projects, then one page of the rest, up to `OpenSectionLimit` |
| `All` | `Open`, then Complete and Cancelled | `OpenFirst`, closed work by completion date | the same as `Open` |
| `Active`, `Blocked` | the dashboard panel (status Active; Blocked) | priority, then latest update | all of it |
| `HighPriority` | open projects with High priority, whatever the status | latest update | all of it |
| `Planned` | status Planned, any priority | priority, then latest update | the first page |
| `Completed` | status Complete (Cancelled is not counted, as on the dashboard) | completion date, newest first | the first page |
| `Cancelled` | that status; the Cancelled tile's list, with the dashboard's count-only `Cancelled` panel as its count (the same `COUNT`) | completion date, newest first | the first page |
| `Overdue` | open projects with an unfinished task due before the boat's day | priority, then latest update | all of it |

  - `Overdue` is worked out as the dashboard does (one tasks query, then the open projects among them), so its `total` is the dashboard panel's; the tile's own number counts tasks.
  - A response with `view` is `{ sections: [], pane: { view, items, total, nextCursor } }`.
  - The id breaks every tie.
  - "All of it" is capped at `OpenSectionLimit`; past that the view gets a cursor like the others.
- **Query:**
  - `section` or `view` (not both) is one of the names above (case-insensitive).
  - `cursor` is the `nextCursor` of the previous answer for that section or view.
  - `limit` is a whole number of 1 or more, cut to `MaxPageSize`.
  - `cursor` and `limit` without a `section` or `view` are a 400, and so is an unknown name, both together or a bad limit.
  - Both hosts read the same four strings and `LogbookApi` parses them, so NashaWeb and NashaFn answer a bad query the same way.
  - The vessel and role are checked **before** the query is looked at, so a refused caller never learns whether their cursor was good.
- **Cursors** (`Libs/NashaApi/Logbook/ProjectCursor.cs`) are base64url JSON of the vessel, the section or view (`section:Planned`, `view:Open`, so a section's cursor can't open a view of the same name) and the last project shown (its rank, time and id), at most 512 characters.
  - They are positions, not permission: the vessel in the path decides what is read, so a cursor from another vessel, section or view is refused (400) rather than followed, and a forged one only moves the page.
  - They are not signed because they hold nothing to protect.
  - A project that changes or goes between two requests can't make the next page repeat or skip one, because the cursor is a place in the order, not a count of rows.
- **Page sizes** (`LogbookOptions`, section `Nasha:Logbook`, validated at startup; this table owns the values):

| Setting | Default | Meaning |
|---|---|---|
| `PlannedPageSize` | 10 | the Planned section's first page, and a "load more" without a `limit`; also the page of Planned that follows the open work in the `Open` and `All` views, and the `Planned` view's page |
| `CompletedPageSize` | 10 | the same for Completed (and the `Completed` and `Cancelled` views) |
| `OpenSectionLimit` | 200 | the most Blocked, Active or High-priority projects one answer carries |
| `MaxPageSize` | 100 | the largest `limit` a caller may ask for; more is cut to this |

- **Cost of a page** (store reads; the numbers don't depend on how many projects there are, except as noted; a view costs the same as one section, plus three `COUNT` queries to size the `Open` and `All` first page, and the `Overdue` view is the dashboard's tasks query):
  - Each section or view takes, in order:
    1. a `COUNT` query for its total;
    2. then, when the section doesn't fit its page or isn't starting at the top, one read of the matching rows' **sort fields only** (id, status, priority, update and completion time: no documents, and no composite index, because the order is worked out in memory by `ProjectSections.Page` over the rows);
    3. and one read of the page's documents; a section that fits its first page skips the row read.
  - A response then makes **one** query for the tasks of every project shown and **one** for their note counts and attachment kinds (a projection without the note text).
  - That replaces the old 1 + 2N reads.
  - The row read grows with the size of the section, about 100 bytes a project, so it is cheap at this boat's scale; if a section ever reaches many thousands, replace it with keyset paging on a composite index (`ORDER BY` update, id) in `Infra/modules/cosmos.bicep`.
  - Counters stored on the project were rejected: a task or note write and the counter write are two requests, so they could disagree, where a query is always right (decision #46).

<a id="search-p7-decision-117"></a>

**Search (P7, decision #117)** reads note text, which no other code did before. The code is `LogbookApi.SearchAsync` (`Libs/NashaApi/Logbook/LogbookApi.Search.cs`) and the match rule `LogbookSearch` (`Libs/NashaLib/Logbook/Domain/LogbookSearch.cs`).

- **Route:** `GET vessels/{vesselId}/logbook/search?q=`, the same vessel and Logbook-area check as the projects list (Crew, Editor, Owner; the simulated vessel needs an Editor), run before the query is read. No Static Web Apps route rule is needed: `/api/*` is gated by the server, as for the projects list.
- **Match rule** (the same as the settings page search): `q` is trimmed, lowercased and split on whitespace; every word must be a substring of the searched text, in any order. No accent folding, no fuzziness, no ranking.
- **Across parts:** a project matches when every word is found somewhere in the union of its own text, its tasks' text and its notes' text, so "engine oil" finds a project titled "Engine service" whose task is "Change the oil". The text of one task or note is searched on its own and never joined to another's, but a word may sit in different ones.
- **What is searched:** a project's title, description, blocked reason and category; a task's name and notes; a note's text and the title of its links and YouTube links. **Not searched, never returned:** photos, PDFs and their file names or captions, link addresses, people's names and keys, and every Money field (budget, currency, a note's `cost`). The ship's log (P6) has no stored type yet; when it has one it is one more value of `LogbookSearchSource` and one more chunk in `LogbookSearch.TextOf`.
- **Answer:** `{ results: [{ item, matchedIn }], total, truncated }`. `item` is the projects list's `ProjectListItemResponse` (task summaries, counts, `money` null below Editor), built by the same code. `matchedIn` lists, in the order `Project`, `Task`, `Note`, the parts where at least one word was found: names only, never text. Note text is not in the answer. Completed and Cancelled projects are searched. Order: latest update first, the id breaking ties (as the list). No paging.
- **Limits** (this list owns the values, each a `[FixedLimit]` in the code): the query is at most 100 characters after trimming and at most 8 words (400 on `q` above, and on an empty one; the message never repeats the query); at most 500 projects are returned, with `total` the full count and `truncated` true when the ceiling cut the list; one signed-in person may run 20 searches a minute per server instance (`LogbookApi.SearchesPerMinute`; policy `logbook-search` in [rate limiting](rate-limiting.md); a refused call is a 429 and refused or invalid calls are not counted).
- **How it reads:** `ILogbookStore.ReadSearchDataAsync` makes three fixed-text reads of the vessel's partition (the live projects, every task, and each note's text, attachments and cost), and the matching is done in memory by `LogbookSearch`, the same code for Cosmos, SQLite and in memory. No search word is ever put in a Cosmos query, so there is nothing to inject, and the three stores cannot give different answers (`LogbookStoreContract`). The notes read is a projection (`projectId`, `text`, `attachments`, `cost`); `cost` is read only to total the list item's money for Editor and Owner and is never matched; for Crew it is dropped before the item is built.
- **Cost:** about 3 to 4 MB read for a few hundred projects and a few thousand notes, so roughly 150 to 400 request units a search on Cosmos (an estimate, not measured), which is why the route has its own limit. If a vessel ever holds tens of thousands of notes, replace it with a search index (Cosmos full-text or Azure AI Search) behind the same contract.
- **Logging:** counts only (words, matches, truncated); never the query, a project, or any text.
- **Site:** the search box on `/logbook/` calls this route through the generated client (`createLogbookApi(...).search`); see [site design, logbook](site-design.md).

**Dashboard (P3, `LogbookRules.PanelsFor`), as prototype D draws it (decision #41):**

- Every panel is in every response, in the `DashboardPanel` order, each with its `total` (the tile's count) and at most the panel size of projects.
- A project can be in several panels.
- The landing page draws its tiles from this and its one list from the project list's view, so the counts stay right however few projects are loaded.
- Each panel is a `COUNT` plus one page of ten (`ProjectSections.FilterOf`/`OrderOf` for the panel; `LogbookRules.PanelsFor` stays the membership rule, and a test checks the two agree).
- `overdueTaskCount` and the OverdueTasks panel come from **one** query for unfinished tasks due before the start of the boat's day (`BoatCalendar.StartOfToday`) joined to the open projects.
- `money` reads the open projects only.
- No panel lists every project.

| Panel | Holds | Order |
|---|---|---|
| `Active` | status `Active` | priority (High first), then latest update |
| `Planned` | status `Planned` | priority, then latest update |
| `Blocked` | status `Blocked` | priority, then latest update |
| `HighPriority` | priority `High` and still open (not `Complete` or `Cancelled`) | latest update |
| `Completed` | status `Complete` | latest completion first (`completedDate`, else `updatedAt`) |
| `OverdueTasks` | open projects with at least one overdue task: not `Done`, with a due day before today on the boat's calendar (due today isn't overdue) | priority, then latest update |
| `RecentlyUpdated` | every project: a list, not a count | latest update first |
| `Cancelled` | status `Cancelled`; a **count only** (`Projects` is empty, the panel is read with `Limit` 0), and Cancelled projects stay out of every other panel, the overdue count and the money totals (decision #46) | none |

`overdueTaskCount` counts the overdue tasks themselves (the tile reads "N overdue tasks in M projects").

**`money`** is prototype D's money tile: for open projects with money or note costs, per currency, the summed `budget` and `spent` and the `projectCount`.
It is `null` for anyone who can't read the Money area (decision #36), like every other money field.

**Limits** (`LogbookLimits` in `Libs/NashaLib/Logbook/Domain/Projects.cs`, and the two `LogbookApi` constants named below; this table owns the values):

| Limit | Value |
|---|---|
| Project title | 200 characters |
| Project description | 4,000 characters |
| Task notes | 4,000 characters |
| Note text | 4,000 characters (a few paragraphs: what was done, what's next; the same as a description) |
| Notes per project | 500 (a long refit logged daily for over a year fits; it also bounds the unpaged notes list) |
| Notes on the project detail | 5 newest (`notesTotal` counts them all; the full log is one call away) |
| Attachments per note | 1000, files and links together, Pending uploads included (decision #58; it was 10) |
| Attachments size budget per note (`LogbookLimits.MaxAttachmentsDocumentBytes`) | 1,800,000 bytes of estimated stored size (`NoteMedia.EstimatedBytes`: 512 bytes each plus the UTF-8 bytes of the file name, content type, caption, link title and address), so a note document stays under Cosmos's 2 MB item limit even with 1000 attachments at their longest names and captions; only a note with hundreds of the longest non-ASCII captions or 2,048-character links can hit it (400 on `attachments`) |
| Caption | 300 characters, one line, optional (`LogbookLimits.MaxCaptionLength`) |
| File name | 255 characters, no control characters (`LogbookLimits.MaxFileNameLength`) |
| Photo size | Setting `Nasha:Media:MaxPhotoBytes`, [Largest photo](../guides/settings-reference.md#nasha-media-maxphotobytes); applies to new uploads, a stored file is checked against the range end (`MediaLimits.Ceiling`), so lowering it never invalidates a note; the browser shrinks every photo under it |
| Link address | 2,048 characters, https only (`LogbookLimits.MaxLinkUrlLength`) |
| Link title | 120 characters, optional (`LogbookLimits.MaxLinkTitleLength`) |
| PDF size | Setting `Nasha:Media:MaxPdfMiB`, [Largest PDF](../guides/settings-reference.md#nasha-media-maxpdfmib); same rule as photos; the local upload endpoint is capped at the range end (`LogbookLimits.MaxAttachmentBytes`) |
| Blocked reason | 500 characters |
| Task name | 200 characters |
| Tasks per project | 100 |
| Projects per dashboard panel | 10 (the panel's `total` counts them all) |
| Task summaries per project list item (`TasksOnProjectList`) | 100, the same as tasks per project, so the list carries every task (`tasksTotal` counts them all) |
| Request body (`LogbookApi.MaxRequestBytes`) | 32 KiB (the largest valid request, a project with a full title, description and blocked reason, is 4,700 characters; even with every character JSON-escaped to six bytes that's under 29 KB) |
| Audit append timeout (`LogbookApi.AuditAppendTimeout`) | 30 seconds (long enough for a slow blob append, short enough not to hold a request forever) |

**Generated client:**

- NashaWeb publishes the OpenAPI 3.1 document at `/openapi/v1.json` (Local only; `Apps/NashaWeb/Helpers/OpenApiSetup.cs`).
- The committed snapshot `Webs/NashaSite/src/api/openapi.json` must match it (`Tests/NashaLib.Tests/Hosts/OpenApiSnapshotFacts.cs`; `NASHA_UPDATE_OPENAPI=1 dotnet test -m:1` rewrites it), and `src/api/schema.d.ts` is generated from it by `pnpm api:types` (checked by `pnpm api:types:check` in `scripts/check.sh` and CI).
- The site calls the API through `src/api/client.ts` (openapi-fetch).
- Never hand-edit the two generated files.

**Storage per environment** (`Libs/NashaLib/Common/Storage/NashaStorageServices.cs`, registered by `AddNashaApi`):

- Local uses `InMemoryLogbookStore`, `InMemoryAuditLog` and `InMemoryMediaStore` (with `Nasha:Storage:Provider=Sqlite`, `LocalMediaStore` keeps files under `.nasha-data/localdb/media`; `Nasha:Storage:MediaPath` moves them) (design rule 2: never production data) and creates no Azure client.
- Test and Prod use:
  - `CosmosLogbookStore` on the `logbook` container (partition `/vesselId`, document shape in §3.1; the ETag is Cosmos's `_etag`, so `If-Match` is checked by Cosmos itself),
  - `BlobAuditLog` on the write-once `audit` container,
  - and `BlobMediaStore` on the private `media` container (§3.2).
- The Local media stores answer the signed `/api/local-media/<blob>` links that NashaWeb maps in Local only (never in the OpenAPI document, never registered in Test or Prod).
- Both logbook stores pass the same contract facts (`Tests/NashaLib.Tests/Logbook/Storage/LogbookStoreContract.cs`).

How the Cosmos store keeps the contract:
- **Children follow their project.** Every task and note read, write and list first reads the project (one point read) and answers 404 if it's missing or being deleted; a list reads it again after its query, so a list that a starting delete swept halfway is a 404, never a partial list.
  - A task or note created while its project's delete starts is taken back out: after writing it, the store reads the project again and deletes the new record if the project is gone or marked.
  - If that take-back itself fails, the request fails, and the child is left orphaned: unreachable (every child operation checks the project) until a delete of that project id sweeps it.
- **`If-Match`** that is missing, blank or `*` is a 412 before any Cosmos call: Cosmos would read `*` as "any version" and a missing one as no condition at all.
  The shared contract checks every store does this.
- **Limits** (`MaxTasksPerProject`, `MaxNotesPerProject`) are checked with a count before the create.
  Two creates at the same moment can both pass at the limit, leaving one over; nothing depends on the exact count, and the delete below handles any number.
- **Notes newest first** come from the query (`ORDER BY c.recordedAt DESC, c.id DESC`, on the composite index in §3.1).
- **Project delete looks atomic to every caller.** Cosmos allows at most 100 operations (and 2 MB) per transactional batch, and a project can hold 1 + 100 tasks + 500 notes, so it can't be one batch.
  Instead:
  1. The project document is replaced, with the caller's `If-Match`, by a copy marked `deleting: true` that also records that `If-Match`; from then on every read, list and child operation answers 404, and a stale `If-Match` gets 412 with nothing marked.
  2. Its tasks and notes are deleted in transactional batches of up to 100 (one query for their ids, repeated until none are left).
  3. The project document is deleted, with the mark's own ETag.

  Steps 2 and 3 run on their own timeout (`CosmosLogbookStore.FinishTimeout`, 60 s), not the request's, so a caller who gives up or a proxy timeout doesn't stop them.
  - If they're interrupted anyway (a crash, a restart, the timeout), the mark stays and callers keep seeing 404; there is **no background sweeper**.
  - So the mark and the children stay in Cosmos until either of these happens:
    - the **next delete** of that project finishes the job (it returns 204 to a retry with the original `If-Match` and 404 to anyone else),
    - or **creating a project with the same id** finishes it first, so the new project never inherits old tasks or notes.
  - Each step is idempotent and tied to the marked version: every sweep round re-reads the project and stops if it's gone or no longer that mark, and the final delete is conditional on the mark's ETag, so a project re-created with the same id is never deleted by a stale attempt.
  - When two creates race on a marked id, both finish the old delete and exactly one creates the new project; the other gets "already exists".

## 9. Outside monitoring

> **Deferred: off by default, to be evaluated last** (Navin, 2026-12-08). `deployAvailabilityTest` is `false` in `Infra/main.bicep`, so nothing below is deployed; `Infra/modules/availabilityTest.bicep` is kept ready to switch on. The options being weighed:
> - **a standard availability test**, as described below but at 2 locations every 15 minutes: roughly $7 a month (price not verified: the pricing page was unreachable from the sandbox);
> - **a classic URL ping test**: free, but retired on 30 September 2028;
> - **a scheduled GitHub Actions check** of `/api/health`;
> - **nothing until the Phase 5 alarms** (the boat watchdog, N7).
>
> Whichever is chosen, the check must run **outside** `svnasha-fn`: a stopped app can't alert about itself.

`svnasha-fn` refuses to start when a required setting is missing (for example the storage endpoints, §3.1), and then nothing it runs works:

- the API,
- boat check-ins,
- and later the watchdog and alarms (N7).

So a check from **outside** has to watch it.
If the standard test is chosen, it's this (`Infra/modules/availabilityTest.bicep`, production only; this section owns the values, which are the module's current defaults):

- **`svnasha-webtest`**: an Application Insights **standard** availability test (not the deprecated URL ping test) on `GET https://www.sailingnasha.com/api/health`.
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
