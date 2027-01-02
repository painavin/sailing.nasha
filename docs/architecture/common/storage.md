# Storage: Cosmos DB and Blob Storage

> Feature: [Hosting and cost](../../features.md#hosting-and-cost), [Audit log](../../features.md#audit-log), [Photos and PDF attachments](../../features.md#photos-and-pdf-attachments), [Basemap and place names](../../features.md#basemap-and-place-names), [GPS fix intake](../../features.md#gps-fix-intake).
> Last updated: 2027-01-02 (the audit container gains an `imported/` area; Local files are rows of the SQLite file; earlier: the Cosmos `audit` container: a searchable copy of the audit blobs; the CORS note names `primaryDomainLive`; earlier: 2026-12-30 (the CORS origins list `svnasha.com` first; the blob container list follows Bicep: no `documents` container, no document metadata; earlier: 2026-12-21 (float plans are gone from the alarms container; the ship's log is gone from the container list; earlier: 2026-12-16, media stores now in Common/Media; moved here from the architecture overview: the Cosmos containers and the Blob containers).
> The data model: what is stored where, how the stores are reached and which values are owned here. The overview is in [architecture](../architecture.md); the roles that guard the data are in [security](security.md).

## 1. Cosmos DB (`svnasha-cosmos`, database `nasha`, 1000 RU/s shared, free tier)

### Records and containers

Every record carries `vesselId` and a `type` discriminator.
Content records carry no visibility of their own (visibility is by area) and carry `createdBy/updatedBy/updatedAt` (UTC).

Containers group records **by owner on a sale**: boat records go with the boat, personal content stays with Navin and Shannon.

| Container | Partition key | Holds | Goes with the boat on a sale? |
|---|---|---|---|
| `vessels` | `/vesselId` | vessel profile and specs, settings, recorded-path choices, privacy zones, the public location override (not built) | yes |
| `logbook` | `/vesselId` | projects, tasks and project notes, maintenance entries and schedules, equipment, passages and stays | yes |
| `boat` | `/vesselId` | devices and their certificate registry, commands and results, desired vs reported state, last check-in | yes |
| `telemetry` | hierarchical `/vesselId`, `/day` | GPS fixes (GPS, inReach) now, one item per GPS fix with a deterministic id, **no TTL until the archive tier exists** ([position-data.md](../tracking/position-data.md)); raw Signal K values by path later | yes |
| `alarms` | `/vesselId` | alarm instances, acknowledgements, escalation history | yes |
| `content` | `/vesselId` | blog posts, journal entries, pages, series, later recipes | no |
| `readings` | `/vesselId` | series of counters, gauges and events and their readings; the container's **default time-to-live is on**, and each reading document carries its own `ttl` (90 days), the series and meta documents none ([readings](../readings/readings.md#3-the-schema)) | yes |
| `audit` | `/vesselId` | a searchable copy of the audit blobs, one document per entry (document id = the entry's own id); made again from the blobs by `NashaApp audit reindex`, so never the record and never exported ([audit search](audit-search.md)) | no (the alias-replaced export only) |
| `people` | `/vesselId` | crew records and onboarding, consents, subscribers; **not** roles, which are Entra app roles ([security](security.md#1-roles-and-visibility-by-area-and-role)) | no |

- `vesselId` values: `nasha` (the real boat) and **`sim`** (the simulated vessel, always Private, never in public pages or stats, deletable in one go; the simulator reports as `sim`, and its alarms are marked [SIM] on the phones).
- **Sensitive crew data** (passport, medical) is stored **encrypted by the application** with a key in `svnasha-kv`, readable only by the Owner, deleted on its retention date.
- Users are identified by their External ID object id (never an email; [people, sign-in](../people/people.md#5-sign-in-and-how-roles-reach-the-api)).
- The one stored email is the sign-in people list's (it may also appear in sign-in log lines), on `person:{objectId}` in `logbook` ([logbook](../logbook/logbook.md)).
- Their roles are **Entra app roles** on `svnasha-web`, held in Entra, not in Cosmos.
- Containers are created by Bicep when the phase that needs them starts. Indexing policies are tuned per container (telemetry indexes only what history charts query).

### The `logbook` container as built

- **`logbook` as built** (`Infra/modules/cosmos.bicep`, `Libs/NashaLib/Logbook/Storage/Cosmos/CosmosDocumentMapping.cs`):
  - It is under the database's shared throughput; everything indexed, plus the composite index (`recordedAt` DESC, `id` DESC) that a project's notes need for newest-first order.
  - Each document is the record's own JSON (System.Text.Json, camelCase, enums as names) with an envelope:
    - `id` is `project:{projectId}`, `task:{projectId}:{taskId}` or `note:{projectId}:{noteId}` (so task and note ids only need to be unique within their project, as in memory).
    - `type` is `project`, `task` or `note`.
    - The record's own id is `projectId`, `taskId` or `noteId`.
  - Every date is written as UTC epoch milliseconds, a JSON integer (`1796740200000`), so comparing and ordering is numeric.
  - Reads accept only that form: the earlier fixed-width ISO text (`2026-12-08T14:30:00.0000000Z`) is an error naming the document and field.
  - Ticks below a millisecond are dropped.
  - SQLite keeps the same number as text in `updated_at` and the audit `at` column.
  - Record ids may not contain `/ \ ? #` (Cosmos), `:` (the separator) or spaces, and are at most 100 characters; the API's ids (`LogbookIds.NewId`) always fit.
  - **Money** (`budget`, `actualCost`) is stored as a JSON number, which Cosmos keeps as a double, so a value keeps about 15 significant digits: exact for any boat budget in cents, but not for arbitrary `decimal` precision.
- **No index change for the sectioned and view project lists:**
  - Its queries filter on `status`, `priority`, `projectId` and `dueDate`, which the default `/*` index covers, and none orders by more than one property, so the composite index above stays the only one.
  - Per-partition `COUNT` and `IN (...)` queries (parameters only) serve the totals and the shown projects' tasks and notes.

### The `content` container as built

- **`content` as built** (`Infra/modules/cosmos.bicep`, `Libs/NashaLib/Content/Storage/`): one document per post, id `post:{postId}`, `type` `post`, the record's own JSON plus a derived `sortAt`; the shared throughput, the body not indexed and one composite index (`sortAt` DESC, `postId` DESC) for the newest-first list. Layout, cursor and update rules: [post storage](../content/post-storage.md). Local uses memory or SQLite (`Nasha:Storage:Provider`), never Azure.

### Clients, warm-up and timeouts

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
  - **API timeouts:** this doc owns the server's limits.
    - `Webs/NashaFn/host.json` sets `functionTimeout` to **10 minutes** (which supersedes the earlier 60 s; Flex's default is 30 minutes and it has no maximum; a fixed bound, under the 60 minute scale-in grace; on a timeout the host restarts the language worker, so this is a backstop, not a routine limit).
    - The value is app-wide: the isolated worker has no per-function timeout (the WebJobs `[Timeout]` attribute is for the in-process model).
      - HTTP functions are cut at 230 s by the load balancer whatever it says, so a stuck HTTP call is ended by the Cosmos limits below, by the client's own 20 s timeout and at worst by that 230 s; nothing in the Cosmos limits assumed 60 s (their worst case, about 20 s, is far under either).
    - `CosmosClientSettings` (`Libs/NashaLib/Common/Storage/Cosmos`) sets the Cosmos client's:
      - `RequestTimeout` to **10 s** (SDK default 6 s),
      - `MaxRetryAttemptsOnRateLimitedRequests` to **3** (default 9),
      - `MaxRetryWaitTimeOnRateLimitedRequests` to **10 s** (default 30 s),
      - so a stuck or throttled call fails inside the function timeout with the fixed 500 above rather than waiting.
    - A call the caller abandoned is still a 499 warning; a timeout while the caller waits is a 500 error.
    - The site's own limits are in [site design §8](../site/site-design.md).

### Storage provider and telemetry volume

- **Storage provider** (`Nasha:Storage:Provider`; `StorageOptions`, validated at startup): `Memory`, `Sqlite` or `Cosmos`.
  - **Defaults: Local `Memory`, Test and Prod `Cosmos`.**
  - `Sqlite` (a local file, `Nasha:Storage:SqlitePath`, default `.nasha-data/localdb/nasha.db` under the repo root, in the git-ignored `.nasha-data/` folder, shared by NashaWeb and NashaApp) is accepted **only in Local**.
  - `Memory` and `Sqlite` in Test or Prod, `Cosmos` in Local, and any unknown value are refused at startup.
  - The SQLite services are registered only on the Local path of `NashaStorageServices`.
  - `SqliteLogbookDocuments` implements the same `ILogbookDocuments` seam as `CosmosLogbookContainer`, so `CosmosLogbookStore` and `CosmosPeopleStore` run unchanged (documents are rows keyed by vessel and id, with a random quoted-GUID ETag).
  - `SqliteAuditLog` keeps the audit entries in a table of the same file (same `AuditLimits` and one `entryId` per entry, no immutability), with indexes for the search ([audit search §2](audit-search.md#2-the-read-side)).
  - **Local files are in the database too** ([Local files in the database](#local-files-in-the-database)): photos, PDFs, raw payloads and the site's public files are rows, so no folder sits beside `nasha.db`.
  - It doesn't model RU charges, throttling, indexing policy or Cosmos's ETag format ([dev-setup §3](../../guides/dev-setup.md#local-data-in-sqlite)).
- **Telemetry volume** must fit the free tier alongside everything else: `telemetry` indexes only `/time` and `/source` and the container shares the database's 1000 RU/s ([position-data.md](../tracking/position-data.md)).
  The check-in interval and the recorded paths are set after **trial 4**.

## 2. Blob Storage (`svnashastorage`, keys disabled, Entra only)

### Containers

| Container | Holds | Access |
|---|---|---|
| `app-package` | Flex deployment package | the Functions platform |
| `media` | project-note photos (already shrunk and re-encoded by the browser; they carry the camera's EXIF, GPS included, — the server does not read it) and PDFs, one blob per file named `<vessel>/<note>/<attachment>` (originals are not kept) | Private; read and written only through short-lived SAS links the API issues after its role checks |
| `basemap` | the public map: `maptiles-<yyyymmdd>.pmtiles` (the dated map files the Owner chooses between), `fonts/`, `sprites/`, `geonames-<yyyymmdd>.pmtiles` (the GeoNames places, read by range for the country of a segment) and `geonames-<yyyymmdd>.zip` (the GeoNames world file; [basemap and places, operations](../mapping/basemap-and-places.md)). Public map data only (OpenStreetMap, GeoNames), no Nasha positions | Private; read by the browser with a short-lived read-only SAS from `GET /api/public-files/token`; written by the Owner from Azure Cloud Shell ([basemap refresh guide](../../guides/basemap-refresh.md)) (Storage Blob Data Contributor on this container) |
| `site` | photos for pages and the site's own documentation (`our-story/`, `docs/`, ...), changed by the Owner in Storage Explorer. Everything in it is public to a visitor of a page that asks for it; photos are stripped of location by the Owner before upload | Private; read by the browser with a short-lived read-only SAS from `GET /api/public-files/token` ([public files](../site/public-files.md)); written by the Owner (Storage Blob Data Contributor on this container) |
| `raw` | raw position payloads: the KML, check-in body or poll response that GPS fixes came from, gzip, one blob per content hash named `raw/{source}/{yyyy}/{MM}/{hash}.{ext}.gz`, written once and never overwritten. **No immutability policy yet** (retention is open, [position data §10](../tracking/position-data.md#10-planned-not-built)). Declared in `Infra/modules/storage.bicep`; it exists in Azure once the infrastructure deploy in [the deploy runbook](../../guides/deploy.md) has run | Private; written and read only through `IRawPayloadStore` ([position-data §9](../tracking/position-data.md)) by `svnasha-fn` and the Owner's CLI |
| `exports` | export packages and backups (planned: the container is not created; the export writes to a folder today) | Owner only |
| `audit` | the audit log: one append blob per vessel and UTC day (`nasha/2026/12/08.jsonl`, `sim/...`), one JSON line per entry, under a **time-based immutability policy with protected append writes**, so entries can be added but never changed or deleted, even by `svnasha-fn` | written by `svnasha-fn` through `IAuditLog` (`Libs/NashaLib/Common/Audit/Blob/BlobAuditLog.cs`); read by the Owner, and searched through a copy of each entry in the Cosmos `audit` container ([audit search](audit-search.md)) |

### Local files in the database

**Navin's rule (2027-01-02): in Local, all data and files live in the one SQLite file, never in folders beside it.** There is no migration of the old folders (and their settings are gone): pre-production, the data is made again by importing an archive.

- **Schema** (`SqliteDatabase.Schema`): `blobs` (`container`, `name`, `content_type`, `metadata` JSON, `size`, `upload_id`, `updated_at` epoch ms; primary key `(container, name)`, a `WITHOUT ROWID` table, so a prefix listing or delete is a range on the key) and `blob_chunks` (`upload_id`, `seq`, `data`, `staged_at`; primary key `(upload_id, seq)`). The containers are the Blob ones: `media`, `raw`, `site`.
- **Chunked** (`SqliteBlobs`, 512 KiB a chunk): a write stages its chunks under a fresh `upload_id`, each its own short commit, then ONE `BEGIN IMMEDIATE` transaction points the `blobs` row at them and the old chunks are deleted after. A half-written or failed upload is never visible (no `blobs` row points at its chunks), the old bytes survive, and other requests are never held for the whole upload. Chunks left by a crash are swept by the next delete after an hour. A read is a seekable stream on its own read snapshot, one chunk in memory at a time, so a file is never whole in memory and an overwrite mid-read doesn't change what is being read.
- **WAL** is on (set when the schema is first made), plus a 30 second busy timeout, so readers never block the writer and two processes can use the file.
- **Who uses it:** `SqliteMediaStore` (`media`, behind `IMediaStore` and the signed `/api/local-media` links, which are unchanged), `SqliteRawPayloadStore` (`raw`, created only when absent), `SqliteSiteFiles` (`site`, behind `/site-files`) and `SqliteExportBlobs` (export and import, so a restore into Local writes rows). With the Memory provider, media and raw are in memory and there are no site files.
- **Not in the database, because they are not Local site data:** the export archive file, the settings files of `export settings`, logs, `.nasha-data/tmp`, and the downloaded map files (`.nasha-data/basemap`, `.nasha-data/geonames`), which can be fetched again at any time.

### The processing queue

**The processing queue (D8).** `svnashastorage` also holds the storage queue `process-requests` and its poison queue `process-requests-poison` (`Infra/modules/storage.bicep`).

- When new GPS fixes are written, `GpsFixIngest` sets the vessel's `requested` flag in the `tracking-run:<vessel>` record (ETag-checked).
- `GpsFixIngest` then sends ONE message `{ "vessel": ... }` whose visibility delay is `Nasha:Tracking:Process:DelayMinutes`.
- The queue-triggered `ProcessRequestsFunction` in `svnasha-fn` runs `ProcessRequestHandler`.
- The function's identity reaches the queue through the existing Storage Queue Data Contributor role and the identity-based `NashaQueue__queueServiceUri` app setting (shared keys are off).
- A poison message raises the `svnasha-process-poison-alert` rule (`Infra/modules/processPoisonAlert.bicep`).

How it works, and what to do when it is stuck: [GPS fix processing §3.7](../tracking/gps-fix-processing.md#37-the-process-positions-card-and-its-routes), [when processing is stuck](../tracking/gps-fix-processing.md#when-processing-is-stuck).

### The media container

**The media container (this section owns the values).** `Libs/NashaLib/Common/Media/Blob/BlobMediaStore.cs`; the settings are `Nasha:Media` (`MediaOptions`), validated at startup:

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
- The blob service's CORS rule (`Infra/modules/storage.bicep`) allows PUT, GET, HEAD and OPTIONS with the `x-ms-*`, `content-type`, `range` and conditional headers from `https://www.svnasha.com` and `https://svnasha.com` (`primaryDomainLive`) and from the second name's `https://www.sailingnasha.com` and `https://sailingnasha.com`, and from nowhere else (`http://localhost:7180` only when `allowLocalhostMediaCors` is set, which is never in production).
- Deleting a note or project deletes its blobs afterwards; a failure there is logged (ids only) and leaves orphaned blobs rather than failing a delete whose data is already gone.

### The audit container's retention

**The audit container's retention** (`auditRetentionDays` in `Infra/modules/storage.bicep`; this paragraph owns the value): **2,555 days (7 years)** from each blob's creation.

- Seven years is a common keep-records period for costs, invoices and repair records, and it covers a sale, when the boat's history goes with her; the log holds field names and object ids only, so the storage costs cents.
- The policy is **unlocked**: it protects every blob now, but an Owner can still shorten or remove it.
- **Locking it is Navin's call and is one-way**: a locked period can only be extended, and nothing in the container can be deleted until each blob's period ends.
- Azure accepts only an *extend* on a locked policy, so a Bicep PUT of it would fail: after locking, deploy with `auditPolicyLocked=true` (`Infra/main.bicep`), which leaves the policy alone, and lengthen it only with `az storage container immutability-policy extend` ([deploy runbook §4](../../guides/deploy.md#4-routine-infrastructure-deploy)).
- **`imported/<source>/<vessel>/yyyy/MM/dd.jsonl`** holds entries another site's archive brought in ([SQLite archive §9](../export/sqlite-archive.md#9-the-audit-part)); the same policy covers it, and the site's own log never writes there. Local's `audit_log` has an `imported` column for them; a Local file made before that column existed must be deleted.
- Each vessel has its own blobs, and the simulator's entries (`sim/`) are kept for the same period as everything else, because immutability covers the whole container.
- **On a sale the audit blobs are never handed over as they are**: each line carries the actor's External ID object id, so the boat's history goes to the new owner only as an export that strips or replaces **every** object id, mapping each person to a stable alias ("Person 1", "Person 2") or to their role.
- The original blobs stay where they are, immutable.
- (No export code yet; the export and backup features build it.)

### Audit lines

**Audit lines** (`BlobAuditLog`):

- Each line is the `AuditEntry` as JSON plus an `entryId` chosen before the first attempt. `parentId` (the project of a note, task or attachment) is written only when there is one.
- A transient failure that the SDK retries after the append actually landed can write **the same line twice**; the two copies share their `entryId`, so readers drop the duplicate.
- An append blob holds at most 50,000 blocks (one per entry), so a full day carries on in `08.1.jsonl`, `08.2.jsonl` and so on, up to `BlobAuditLog.MaxPartsPerDay` parts.
- Entries are refused (a bug in the caller, so the request fails) when the vessel is unknown or they're over `AuditLimits` (`Libs/NashaLib/Common/Audit/IAuditLog.cs`; these values are owned here):
  - `TargetId` at most 200 characters,
  - at most 50 `ChangedFields`,
  - each 1 to 100 characters.
- The in-memory log applies the same checks.
- After the blob is written, the entry is upserted into the Cosmos `audit` container (a searchable copy; the blob stays the record). If that fails the request still succeeds and an error is logged ([audit search §3](audit-search.md#3-the-index-in-azure)).
