# SV Nasha: architecture

> Status: **DRAFT** (2026-12-09; §8 a note's cost and the computed `money.spent`, decision #52; §9 outside monitoring; §3.1, §3.2 and §8 storage: the `logbook` container and the `audit` blob container as built; §3.1 and §4 updated for trial 2 and decision #35; §8 dates are `DateTimeOffset` in UTC; §8 project notes are a dated log, decision #40; §8 updated to match the built `LogbookApi` and NashaFn triggers, with prototype D's dashboard, per-field 400s, the boat time zone and people from sign-ins, decision #43; §8 the project list in sections with cursors and counts, decision #44; §8 sign-in logs may name the person, decision #47; §3.1 the Local SQLite store and provider setting, decision #48).
> The *how it fits together* for everything in [requirements.md](../product/requirements.md). Technology choices are in [tech-stack.md](tech-stack.md); the order of work is in [plan.md](../plan/plan.md). This doc **owns the data model, the security model and the boat check-in contract**. Values marked *(trial n)* are settled by that trial and recorded here when it ends.

## 1. Components

```
      Visitors, crew, editors (browsers, phones)   Boat gateway (OAuth access token, decision #32)
                                         │ HTTPS
                     ┌───────────────────▼────────────────────┐
  sailingnasha.com ─►│ svnasha-swa  Static Web Apps (Standard) │  static pages from Webs/NashaSite/dist
  (301 to www)       │  www.sailingnasha.com                   │  sign-in (Entra External ID, trial 2)
                     └───────────────────┬────────────────────┘
                                         │ /api/* (linked backend; adds x-ms-client-principal)
                     ┌───────────────────▼────────────────────┐
                     │ svnasha-fn  Functions (Flex, .NET 11)   │  NashaApi over HTTP triggers
                     │  max 1 instance (decision #30)          │  timers + Durable orchestrations
                     └──┬──────────┬───────────┬────────┬─────┘  blob-event processing
                        │          │           │        │
               svnasha-cosmos  svnashastorage  svnasha-kv  svnasha-acs ─► email (donotreply@)
               (data)          (files, Durable (secrets,   Pushover ─► phones (alarms)
                                state, package) device CA)
                        svnasha-appi / svnasha-log (telemetry, alerts) ─► svnasha-alerts
```

| Component | Code | Runs |
|---|---|---|
| Static site | `Webs/NashaSite` (Astro static + React islands) | `svnasha-swa`; locally NashaWeb serves `dist/` |
| API | `Libs/NashaApi` (host-independent operations) | `Webs/NashaFn` in Azure, `Apps/NashaWeb` locally |
| Logic | `Libs/NashaLib` (`Domain/`, `Storage/`, `Notify/`, `Boat/`, `Commands/`) | every host |
| CLI | `Apps/NashaApp` (System.CommandLine, decision #27) | Navin's Mac |
| Infrastructure | `Infra/main.bicep` + `modules/` | `az deployment sub create` after a `what-if` ([runbook](../runbooks/deploy.md)) |

**Rules that shape everything** (from [tech-stack §2](tech-stack.md#2-repository-layout)): hosts stay thin; safety logic is a pure state machine in `NashaLib/Domain` driven by timers/Durable; timers run only in NashaFn; every I/O goes through an interface so NashaWeb and the tests can use a local store.

## 2. Request flows

1. **Public page.** The browser gets pre-built HTML from `svnasha-swa`. Nothing Private or Crew is ever in it ([CLAUDE.md](../../.claude/CLAUDE.md#code-style-front-end)). Islands may call public `/api` endpoints (for example health, public stats).
2. **Signed-in call.** The browser calls `/api/...` on `www`. Static Web Apps authenticates the session and forwards the request to `svnasha-fn` with the `x-ms-client-principal` header. NashaApi turns that header into a `NashaPrincipal` (user id + the Entra app roles Static Web Apps set at sign-in, §4), and **every operation checks visibility and role on the server** (A5). Direct calls to `svnasha-fn.azurewebsites.net` are refused (401) because of the link.
3. **Boat check-in.** The gateway calls `https://www.sailingnasha.com/api/boat/checkin` every few seconds, the same linked route as the website, with an **Entra access token** in `Authorization: Bearer` (decision #32, §5). **Trial 1** confirms that the Static Web Apps proxy passes the token through to `svnasha-fn` unchanged. Requests are well under the proxy's 45 s limit.
4. **Scheduled and long-running work** (NashaFn only): the boat watchdog (N7), alarm escalation (N5), float-plan deadlines (N9), command expiry (T6), public-location publishing (S3), maintenance and expiry reminders (M5, F5), storm watch (N10), the weekly test alarm (N11), off-Azure export (X5). Each timer or Durable orchestration calls a `NashaLib/Domain` state machine and performs the actions it returns.
5. **Uploads.** The browser gets a short-lived user-delegation SAS from the API and uploads straight to `svnashastorage` (F3). "Blob created" goes through `svnasha-evgt` to the photo-processing trigger, which converts HEIC, makes renditions and strips location data (S7, F7). Locally, NashaWeb calls the same NashaLib processing right after the upload.
6. **Email** goes out through `svnasha-acs` as `donotreply@sailingnasha.com` (LP16). **Alarms** go out through Pushover (N2); email is never the alarm path.

## 3. Data model

### 3.1 Cosmos DB (`svnasha-cosmos`, database `nasha`, 1000 RU/s shared, free tier)

Every record carries `vesselId` (X7) and a `type` discriminator. Content records carry no visibility of their own (visibility is by area, decision #36) and carry `createdBy/updatedBy/updatedAt` (UTC, Q3). Containers group records **by owner on a sale** (X6): boat records go with the boat, personal content stays with Navin and Shannon.

| Container | Partition key | Holds | Goes with the boat on a sale (X6)? |
|---|---|---|---|
| `vessels` | `/vesselId` | vessel profile and specs (F6), settings, recorded-path choices (T10), privacy zones (S4), public-region overrides (S5) | yes |
| `logbook` | `/vesselId` | projects, tasks and project notes (P1–P2, decision #40), maintenance entries and schedules (P4, M1–M6), equipment (F4), document metadata (F1), ship's log (P6), passages and stays (P5, S8) | yes |
| `boat` | `/vesselId` | devices and their certificate registry (T3, T9), commands and results (T6), desired vs reported state (T7), last check-in | yes |
| `telemetry` | hierarchical `/vesselId`, `/day` | raw Signal K values by path, with a TTL (T8); summaries are kept in `logbook` | yes |
| `alarms` | `/vesselId` | alarm instances, acknowledgements, escalation history (N4–N5), float plans (N9) | yes |
| `content` | `/vesselId` | blog posts, journal entries, pages, series (B1–B7), later recipes (LP13) | no |
| `people` | `/vesselId` | crew records and onboarding (CR1–CR6), consents (A10), subscribers (B4); **not** roles, which are Entra app roles (§4) | no |

- `vesselId` values: `nasha` (the real boat) and **`sim`** (the simulated vessel, always Private, never in public pages or stats, deletable in one go; [plan §1 point 7](../plan/plan.md#1-principles-for-the-order-of-work)).
- **Sensitive crew data** (CR5: passport, medical) is stored **encrypted by the application** with a key in `svnasha-kv`, readable only by the Owner, deleted on its retention date.
- Users are identified by their External ID object id (never an email, §4); the one stored email is the sign-in people list's (it may also appear in sign-in log lines, decision #47), on `person:{objectId}` in `logbook` (§8, decision #43). Their roles are **Entra app roles** on `svnasha-web`, held in Entra, not in Cosmos (decision #35).
- Containers are created by Bicep when the phase that needs them starts. Indexing policies are tuned per container (telemetry indexes only what history charts query).
- **`logbook` as built** (`Infra/modules/cosmos.bicep`, `Libs/NashaLib/Storage/Cosmos/CosmosDocumentMapping.cs`): under the database's shared throughput; everything indexed, plus the composite index (`recordedAt` DESC, `id` DESC) that a project's notes need for newest-first order. Each document is the record's own JSON (System.Text.Json, camelCase, enums as names) with an envelope: `id` is `project:{projectId}`, `task:{projectId}:{taskId}` or `note:{projectId}:{noteId}` (so task and note ids only need to be unique within their project, as in memory), `type` is `project`, `task` or `note`, and the record's own id is `projectId`, `taskId` or `noteId`. Every date is written as fixed-width UTC (`2026-12-08T14:30:00.0000000Z`), which Cosmos recommends so that comparing and ordering the strings is comparing and ordering the times. Record ids may not contain `/ \ ? #` (Cosmos), `:` (the separator) or spaces, and are at most 100 characters; the API's ids (`LogbookIds.NewId`) always fit. **Money** (`budget`, `actualCost`) is stored as a JSON number, which Cosmos keeps as a double, so a value keeps about 15 significant digits: exact for any boat budget in cents, but not for arbitrary `decimal` precision.
- **No index change for the sectioned and view project lists (decisions #44 and #46):** its queries filter on `status`, `priority`, `projectId` and `dueDate`, which the default `/*` index covers, and none orders by more than one property, so the composite index above stays the only one. Per-partition `COUNT` and `IN (...)` queries (parameters only) serve the totals and the shown projects' tasks and notes.
- **Clients** (`Libs/NashaLib/Storage/NashaStorageServices.cs`): one `CosmosClient` and one `BlobServiceClient` per app, signed in with `DefaultAzureCredential`, which in `svnasha-fn` is narrowed to the managed identity by the app setting `AZURE_TOKEN_CREDENTIALS=ManagedIdentityCredential` (Microsoft's production guidance). The endpoints come from `Nasha:Storage` (`StorageOptions`: `CosmosEndpoint`, `BlobEndpoint`, `CosmosDatabase`, default `nasha`), set by `Infra/modules/functionApp.bicep` and validated at startup; a Test or Prod API host without them doesn't start. **Only Prod may use the production accounts** (design rule 2): any other environment is refused at startup if its endpoints are `svnasha-cosmos` (or a regional endpoint such as `svnasha-cosmos-eastus2`: a single token naming a region) or `svnashastorage` (or `svnashastorage-secondary`). An environment name must therefore never be a region name. The environment is parsed as `EnvironmentGuard` parses it (any case, spaces trimmed); Local registers no Azure client at all.
- **Storage provider** (`Nasha:Storage:Provider`, decision #48; `StorageOptions`, validated at startup): `Memory`, `Sqlite` or `Cosmos`. **Defaults: Local `Memory`, Test and Prod `Cosmos`.** `Sqlite` (a local file, `Nasha:Storage:SqlitePath`, default `.local/nasha.db` under the repo root, gitignored, shared by NashaWeb and NashaApp) is accepted **only in Local**; `Memory` and `Sqlite` in Test or Prod, `Cosmos` in Local, and any unknown value are refused at startup, and the SQLite services are registered only on the Local path of `NashaStorageServices`. `SqliteLogbookDocuments` implements the same `ILogbookDocuments` seam as `CosmosLogbookContainer`, so `CosmosLogbookStore` and `CosmosPeopleStore` run unchanged (documents are rows keyed by vessel and id, with a random quoted-GUID ETag); `SqliteAuditLog` keeps the audit entries in a table of the same file (same `AuditLimits` and one `entryId` per entry, no immutability). It doesn't model RU charges, throttling, indexing policy or Cosmos's ETag format ([dev-setup §3](../guides/dev-setup.md#local-data-in-sqlite-decision-48)).
- **Telemetry volume** must fit the free tier alongside everything else: the check-in interval and the recorded paths are set after **trial 4**.

### 3.2 Blob Storage (`svnashastorage`, keys disabled, Entra only)

| Container | Holds | Access |
|---|---|---|
| `app-package` | Flex deployment package | the Functions platform |
| `media-originals` | photos and videos as uploaded (originals kept, F7) | Private; never served directly |
| `media-renditions` | resized AVIF/WebP with location data stripped (S7) | served by the API after the area's role check |
| `documents` | manuals, invoices, surveys (F1) | API with the Documents area role check |
| `exports` | export packages and backups (X1, X5) | Owner only |
| `audit` | the audit log (X4, decision #38): one append blob per vessel and UTC day (`nasha/2026/12/08.jsonl`, `sim/...`), one JSON line per entry, under a **time-based immutability policy with protected append writes**, so entries can be added but never changed or deleted, even by `svnasha-fn` | written by `svnasha-fn` through `IAuditLog` (`Libs/NashaLib/Storage/BlobAuditLog.cs`); read by the Owner |

Public renditions are served through `/api/media/...` with long cache headers, so the area's role check still runs on every first request.

**The audit container's retention** (`auditRetentionDays` in `Infra/modules/storage.bicep`; this paragraph owns the value): **2,555 days (7 years)** from each blob's creation. Seven years is a common keep-records period for costs, invoices and repair records, and it covers a sale (X6), when the boat's history goes with her; the log holds field names and object ids only, so the storage costs cents. The policy is **unlocked** (decision #38): it protects every blob now, but an Owner can still shorten or remove it. **Locking it is Navin's call and is one-way**: a locked period can only be extended, and nothing in the container can be deleted until each blob's period ends. Azure accepts only an *extend* on a locked policy, so a Bicep PUT of it would fail: after locking, deploy with `auditPolicyLocked=true` (`Infra/main.bicep`), which leaves the policy alone, and lengthen it only with `az storage container immutability-policy extend` ([deploy runbook §4](../runbooks/deploy.md#4-routine-infrastructure-deploy)). Each vessel has its own blobs, and the simulator's entries (`sim/`) are kept for the same period as everything else, because immutability covers the whole container. **On a sale (X6) the audit blobs are never handed over as they are**: each line carries the actor's External ID object id, so the boat's history goes to the new owner only as an export that strips or replaces **every** object id, mapping each person to a stable alias ("Person 1", "Person 2") or to their role. The original blobs stay where they are, immutable. (No export code yet; X1/X5 build it.)

**Audit lines** (`BlobAuditLog`): each line is the `AuditEntry` as JSON plus an `entryId` chosen before the first attempt. A transient failure that the SDK retries after the append actually landed can write **the same line twice**; the two copies share their `entryId`, so readers drop the duplicate. An append blob holds at most 50,000 blocks (one per entry), so a full day carries on in `08.1.jsonl`, `08.2.jsonl` and so on, up to `BlobAuditLog.MaxPartsPerDay` parts. Entries are refused (a bug in the caller, so the request fails) when the vessel is unknown or they're over `AuditLimits` (`Libs/NashaLib/Storage/IAuditLog.cs`; these values are owned here): `TargetId` at most 200 characters, at most 50 `ChangedFields`, each 1 to 100 characters. The in-memory log applies the same checks.

## 4. Security model

**Roles:** `Public` (no sign-in, A1), `Crew` (A2), `ShoreContact` (A8), `Editor` (A3), `Owner` (A4). They are **Entra app roles** on the `svnasha-web` registration (decision #35, Microsoft's standard pattern), with the values `crew`, `shorecontact`, `editor`, `owner`; these are also the names `staticwebapp.config.json` uses. Roles are the same on every vessel, so the simulated vessel's data follows them too.

- **Sign-in (decision #34):** Entra External ID (tenant `svnasha`) with an **email one-time code only, for everyone**: one Static Web Apps custom OpenID Connect provider, **`entra`**, and one app registration, `svnasha-web`. There is no second factor and no second sign-in; what someone may do depends only on their roles, checked on the server. Trial 2's findings behind this are in [trials.md, Trial 2](../plan/trials.md#trial-2-sign-in-with-entra-external-id-through-static-web-apps-roles-from-entra-app-roles).
- **Who may sign in:** `svnasha-web` has **assignment required**, and self-service sign-up is turned off in the user flow, so only people the Owner has created in the tenant and assigned a role can get in (A2: invited). Someone without an assignment sees Entra's own error page (AADSTS50105) and never gets a session. Global Administrators skip the assignment check, so never test with one.
- **Managing roles:** the Owner assigns, changes and removes roles in the Entra admin center (Enterprise apps → `svnasha-web` → Users and groups); to invite someone, the Owner briefly turns sign-up on, the person signs up with their email and the code, then the Owner assigns their role and turns sign-up off again (creating people in the admin center makes email-with-password accounts; [trials, T2 results](../plan/trials.md#t2-results)). Entra's audit log records every assignment change (X4 for roles). The logbook doesn't read the assignments (Graph app-only access needs a premium add-on, decision #43): it lists the people who have **signed in**, with the roles their token carried (§8). Changing assignments from the portal would need a permission to write app role assignments and its own decision. **Crew dates (CR3) are not automatic:** the Owner removes the assignment when the trip ends.
- **How roles reach the API:** at each sign-in Static Web Apps calls our roles function (`POST /api/GetRoles`, `Libs/NashaApi/Apis/RolesApi.cs`) with the sign-in's claims. It passes on the `roles` claim, keeping only the four known names, exactly and case-sensitively; it reads no store and changes nothing. Static Web Apps then puts those roles in `x-ms-client-principal` on every request, and NashaApi **checks them on the server for every call** (`Libs/NashaApi/Helpers/RoleGuard.cs`); a malformed, duplicated or unknown header is anonymous, and unknown role names don't count (`NashaPrincipal.cs`). Static Web Apps documents that a `rolesSource` function can't be called from outside, and NashaWeb maps it only in Local.
- **When changes take effect:** roles are fixed for the session, so an assignment or removal in Entra applies at the person's **next sign-in**. Static Web Apps doesn't document its session length; App Service authentication, which it follows, keeps a session for 8 hours (trial 2 measures it). Blocking someone's account in Entra stops new sign-ins, but a session already open lasts until it ends. **Never gate sensitive data on route rules alone**; the API is the access control.
- **Identity key:** `login.nameClaimType: "http://schemas.microsoft.com/identity/claims/objectidentifier"` (App Service authentication maps `oid` to this long name, so the short name isn't found; confirmed by trial 2, which also showed the app roles arrive as short `roles` claims, one per role) makes `userDetails` the External ID object id. **Object ids are the only key** (`Libs/NashaLib/Domain/IdentityKey.cs`): an email-shaped identity is anonymous. `/account` shows a person's **account id** (from `/api/me`), which the Owner can look up in the admin center. Per-user answers (`/api/me`, `/api/GetRoles`, and everything under `/api/*` through `staticwebapp.config.json`) send `Cache-Control: no-store`.
- **The website is the management portal:** the Owner manages alarm recipients and, later, boat commands there, each change written to the audit log (X4, the immutable `audit` blob container, decision #38).
- **Role rules** (`Libs/NashaLib/Domain/Roles.cs`): Owner includes Editor; Editor includes Crew and ShoreContact; Crew and ShoreContact don't include each other (A8).
- **Visibility by area and role (A5, decision #36):** items carry no visibility of their own. Each area has a fixed list of roles, and every endpoint declares its area; one check in NashaApi decides from the area and the principal's roles, and every endpoint has a test that a role outside the list can't read or edit (plan §3). Static Web Apps route rules gate each area's pages as well, but the API check is what protects the data.

  | Area | Contents | Read | Edit | Route |
  |---|---|---|---|---|
  | Public | landing page, published blog and journal, the Boat page (F6: equipment names and makes only, no serials, costs or locations aboard) | everyone | Editor, Owner | (none) |
  | Logbook | projects, tasks, maintenance, equipment, ship's log | Crew, Editor, Owner | Editor, Owner | `/logbook*` (API: §8) |
  | Money | budget, notes' costs, the computed total spent (decision #52), invoice fields, purchase records | Editor, Owner | Editor, Owner | API fields only, left out of responses for other roles |
  | Documents | manuals, invoices, surveys, papers | Editor, Owner | Editor, Owner | `/documents*` |
  | Crew documents | e.g. safety briefings | Crew, Editor, Owner | Editor, Owner | `/documents/crew/*` and `/documents/crew` (checked before `/documents*`) |
  | Admin | settings, alarm recipients | Owner | Owner | `/admin*` |

  Blog and journal drafts are Editor and Owner only until published. ShoreContact sees only its own pages (A8: emergency information, float plans, the position during passages).
- **Location privacy** (S2–S6, S11) is applied in NashaLib before anything reaches a public response: regions only, hysteresis at borders, release after departure plus the delay, privacy zones trimmed, owner override.
- **Azure access:** managed identity everywhere. `svnasha-fn`'s identity has Storage Blob/Queue/Table roles, Key Vault Secrets User, Monitoring Metrics Publisher, Cosmos DB Built-in Data Contributor (database `nasha`), and the custom "SV Nasha email sender" role. The Owner (the CLI import) gets Cosmos Data Contributor on database `nasha` and Storage Blob Data Contributor on the `audit` container, from `ownerPrincipalId` ([deploy runbook §3](../runbooks/deploy.md#3-inputs-that-never-go-in-git)). No account keys exist in configuration (storage and Cosmos keys are disabled).
- **Deploys:** GitHub signs in as `svnasha-id-github` through OIDC (Contributor on `svnasha-swa`, Website Contributor on `svnasha-fn` only). Bicep is applied by Navin's own sign-in after a `what-if`.
- **Local development:** NashaWeb refuses to start unless `Nasha:Environment` is Local or Test (design rule 2), and always drops an `x-ms-client-principal` sent by the browser. Its development sign-in (`/.auth/login/dev?user=owner|editor|crew|shore|public`, `Apps/NashaWeb/Helpers/DevSignIn.cs`) is registered **only for Local**; it mimics `/.auth/me` and the header with sample users, each carrying its app role in a `roles` claim through the real roles function code. An optional `name` sets the sample user's display name ([dev-setup](../guides/dev-setup.md)).
- **Device credentials (decision #32):** each device is an Entra app registration **in the workforce tenant** (client credentials in an External ID tenant are a paid add-on, trial 2) with a certificate credential (private key on the device only) and the app role `Boat.CheckIn`. The device registry in `boat` lists each device's client id and status. NashaApi validates every token with Microsoft.IdentityModel (`JsonWebTokenHandler` with the tenant's OpenID Connect metadata, `Libs/NashaApi/Helpers/BoatTokenValidator.cs`): issuer, audience, expiry, role, and a client id that's registered and not revoked. Revoking = removing the credential in Entra and marking the device revoked. `NashaApp device add/revoke` manages both. The boat refreshes its token well before it expires, so a short Entra outage doesn't stop check-ins (N7).

## 5. Boat check-in contract (T2–T6)

The server defines this contract; the gateway is built to meet it ([server first](../../.claude/CLAUDE.md#communication-style)). Version `1`.

**Endpoint:** `POST https://www.sailingnasha.com/api/boat/checkin`, TLS 1.2+, header `Authorization: Bearer <Entra access token>` (decision #32). JSON, UTF-8, gzip allowed.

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

1. **Idempotent and order-tolerant (T5):** a repeated `batchId` is acknowledged without storing anything twice; each value is keyed by (device, path, source, timestamp), so duplicates are discarded and late or out-of-order data is accepted with its original timestamp. After an outage the gateway sends its buffer oldest first, in batches.
2. **Commands (T6):** created only by an Editor or the Owner, checked by role on the server for every request (decision #34); every command has an id, an `expiresAt`, and an audit entry. The server sends a command until the gateway reports a result or it expires; the gateway executes each `commandId` at most once and never after `expiresAt`, checks it against its own allow-list and safety limits, and reports the result in a later check-in. Expired commands are reported as `expired`, never run late.
3. **Heartbeat:** every check-in is a heartbeat. The watchdog raises "boat gone silent" (N7) when check-ins stop for longer than its threshold, unless "offline on purpose" is active (N8).
4. **Errors:** `400` malformed (the gateway logs and drops that batch), `401` token missing or expired (get a new token and retry once), `403` token valid but the device isn't allowed (stop and alert locally), `413` batch too large (send smaller), `429` too fast (wait `Retry-After`), `5xx` retry with backoff, keeping the buffer.
5. **What's recorded (T10):** deltas for paths not in the recorded list are discarded on arrival.
6. **Cameras** (C1–C10) use the same device identity but their own endpoints, defined in Phase 6.

## 6. Environments and data separation

| Environment | Where | Data |
|---|---|---|
| **Local** | NashaWeb (port 7180) + Azurite | a local store behind the `Storage/` interfaces, never production data |
| **Prod** | `svnasha-rg` | the real data, plus the simulated vessel `sim` |

A test environment can be added later without template changes (decision #26).

## 7. Decided by trials (update this doc when each ends)

| Trial | Decides here |
|---|---|
| 1. OAuth tokens through the linked `/api` route | that the token reaches NashaApi intact (§2.3, §5) |
| 2. External ID with Static Web Apps | the sign-in and roles-function details in §4 |
| 3. HEIC on Flex | the photo pipeline in §2.5 |
| 4. Cosmos search and telemetry volume | `nextCheckInSeconds`, the telemetry indexing and TTL in §3.1 |
| 5. Rebuild on publish | how publishing a post rebuilds the static pages |
| 6. Map tiles | where map tiles come from (Phase 4a) |

## 8. Logbook API (P1–P3, decision #37)

The contract for project tracking slice 1, with project notes as a dated log (decision #40). Code: records in `Libs/NashaLib/Domain/Logbook/`, the store and audit interfaces in `Libs/NashaLib/Storage/` (implementations in its `Cosmos/`, `Sqlite/`, `InMemory/` and `Blob/` folders), requests, responses and routes in `Libs/NashaApi/Apis/LogbookContracts.cs`, operations in `Libs/NashaApi/Apis/LogbookApi.cs` with the pure rules in `Libs/NashaLib/Domain/Logbook/LogbookRules.cs` and `LogbookPeople.cs`, people from `Libs/NashaLib/Directory/IPeopleDirectory.cs` (decision #43), the NashaWeb mapping in `Apps/NashaWeb/Apis/LogbookEndpoints.cs`, and one Functions trigger per route in `Webs/NashaFn/Apis/Http/` (named as the NashaWeb endpoints, `GetLogbookSettings` to `DeleteProjectNote`, sharing `LogbookHttp.cs`). Tests: `Tests/NashaLib.Tests/Logbook*Facts.cs`, including a role matrix over every operation, caller and vessel with literal expectations (`LogbookApiRoleFacts.cs`) and every trigger called with a `DefaultHttpContext` (`LogbookFnTriggerFacts.cs`).

**Routes** (all under `/api`, all `Cache-Control: no-store`):

| Method | Route | Who | Returns |
|---|---|---|---|
| GET | `vessels/{vesselId}/logbook/settings` | Logbook readers | categories, assignees, `currentAssignee` (the caller as an assignee, or null), the status and priority lists, `canEdit` / `canSeeMoney` for drawing the page, and `boatTimeZone` |
| GET | `vessels/{vesselId}/logbook/dashboard` | Logbook readers | P3 as prototype D draws it: a count (from a `COUNT` query) and the first projects for each panel, `overdueTaskCount`, the recently updated list, and `money` totals for Money readers |
| GET | `vessels/{vesselId}/projects` | Logbook readers | `?view=` returns **one pane**: a page of the view's projects (each with its task summaries and its note, photo and document counts), the view's accurate `total` and a `nextCursor` (decision #46); `?view=&cursor=&limit=` loads more. Without `view` it returns the five exclusive **sections** (below, decision #44), or one with `?section=` |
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

**Rules every operation follows:**
- **Vessel first:** an unknown `vesselId` is 404; `sim` needs Editor (`Vessels.ReadRole`), so Crew never see simulator data.
- **Then the area** (§4, decision #36): reading needs the Logbook area (Crew, Editor, Owner; not ShoreContact), writing needs Editor. **Money** (`money.budget` and `money.spent`, and every note's `cost`) is returned only to callers who may read the Money area (Editor, Owner): for anyone else `money` is `null`, whatever is stored. A request carrying money from someone who can't edit the Money area is refused (400), not silently dropped, and such a caller's update keeps the stored money. With today's area table everyone who may write the logbook may also edit Money, so this check is defence in depth (`LogbookRules.CheckMoneyEdit`, tested directly); it starts to matter if the table changes. A `PUT` from an Editor replaces the money as sent, so `money: null` clears it.
- **Optimistic concurrency:** every response carries the record's `etag`. `PUT` and `DELETE` must send it back as `If-Match`; if the record changed meanwhile the answer is **412** and nothing changes. The site reloads and lets the person redo their edit. A missing or blank `If-Match`, or `*` (which would match any version), is a 400. A stale `If-Match` is a 412 even when the body is also invalid, so reloading comes first.
- **Errors** are RFC 9457 problem details (`Libs/NashaApi/Helpers/ApiProblems.cs`), the same from NashaWeb and NashaFn: validation 400, not signed in 401, signed in without the role 403, not found 404, changed since read 412, boat offline 503. **A 401 means only that no valid principal arrived**: a missing, malformed, duplicated, oversized or unknown-provider `x-ms-client-principal` is anonymous (`ClientPrincipalHeader.Parse`), so it gets 401; a valid principal without the role gets 403, never 401. **Every 400 from `LogbookApi` is ASP.NET Core's `HttpValidationProblemDetails`**: RFC 9457 with an `errors` map from field name to messages (`Error.FieldErrors`), and `detail` repeats the first message. Field names are the request's wire names (`title`, `category`, `blockedReason`, `dueDate`, `money.budget`, `money.currency`, a note's `cost`, `money` for refused money, a task's `name`, `notes` and `assignedTo`, a note's `text`, `attachments` and `attachments[n]`, and `If-Match` for the header); every bad field is reported, not just the first. A 400 with no field to blame (a missing body) has an empty `errors`. NashaWeb's own binding failures (malformed JSON, a missing `If-Match` header) are the framework's plain 400 and carry no `errors`. The order is: vessel (404), roles (401/403), then the request (400, 413 or 415), then the record (404/412). Both hosts check the vessel and roles before reading the body (`LogbookApi.CheckAccess`): NashaFn's write triggers call it first, and NashaWeb runs it as middleware (`UseLogbookAccess` in `LogbookEndpoints.cs`) on the logbook route templates, before model binding. So a refused caller gets 401/403 whatever their body or `If-Match`, and their body is never read. An id that isn't a `LogbookIds.NewId()` value (32 hex digits) is a 404 without reaching the store. A missing or malformed JSON body is a 400 from both hosts, except that NashaWeb answers 415 to a body that isn't JSON at all (NashaFn: 400). A body over the request cap is a 413: NashaFn stops reading at the cap, and NashaWeb sets it as the endpoints' `RequestSizeLimit`, which Kestrel enforces. **Every `/api` answer is `Cache-Control: no-store`**, binding failures included: NashaWeb sets it in middleware before routing reaches an endpoint (`UseApiNoStore` in `ApiEndpoints.cs`), and each NashaFn trigger sets it first.
- **Audit (X4, decision #38):** after every successful write, one `AuditEntry` (actor object id, vessel, action such as `project.update`, target, and the **names** of the fields that changed, never their values) is appended to `IAuditLog`. `targetType` is `project`, `task` or `note` and `targetId` is that record's id. `changedFields` uses the API's field names (`title`, `status`, `blockedReason`, `money`, `assignedTo`, `text` and so on; money is the one name `money`): a create lists the fields it set, an update lists the fields whose values differ (empty if nothing did, and it is still audited), and a delete lists none. If the append fails, `LogbookApi` logs it at Error (action and target only) and rethrows, so the host answers 500: an edit that can't be audited never looks successful. The write itself has already been stored and is not rolled back. The append runs on its own timeout (the audit append timeout in the limits table), not the request's cancellation token, so a caller who disconnects after the write can't leave it unaudited.
- **Dates:** every date is a `DateTimeOffset` (OpenAPI `format: date-time`), stored in UTC (Q3): the API converts what it receives with `ToUniversalTime()`, and the site shows it in the **boat's** local time zone (Q3), which changes as she cruises, so a date reads the same for everyone. `createdAt` is set by the server when the project is entered and never changes; `startDate`, `completedDate` and the optional `dueDate` are set by the editor. `completedDate` and `dueDate` can't be before `startDate` when both are set, compared as instants. `LogbookRules` refuses a stored date whose offset isn't zero, so a date can't skip the conversion. **The boat's time zone** is `Nasha:Logbook:BoatTimeZone`, an IANA id (default `America/New_York`, since she is in Florida), validated at startup (`TimeZoneInfo.FindSystemTimeZoneById`, and a Windows id is refused) and sent as `boatTimeZone` in the settings response. It comes from configuration for now; later it will follow her position. The server uses it too: a task is overdue only once its due day has passed on the boat's calendar (`BoatCalendar`).
- **Blocked:** a project with status `Blocked` must say why in `blockedReason` (waiting for parts, a rigger, the weather); any other status has none (P1): a `blockedReason` of `""` is accepted and stored as `null`, anything else is a 400. Other optional text (`description`, a task's `notes` and `assignedTo`) is stored as `null` when sent empty.
- **Categories** come from `Nasha:Logbook:Categories` (`LogbookOptions`, decision #37) and match exactly (case-sensitive); the defaults, when nothing is configured, are Electrical, Plumbing, Rigging, Engines, Electronics, Hull, Interior, Safety, Housekeeping, Exterior, Miscellaneous and Imported (`LogbookOptions.DefaultCategories`, placeholders for Navin to edit). Money's `currency` is a three-letter upper-case ISO 4217 code (`USD` by default), and budget and cost can't be negative.
- **People (decision #43):** who can be assigned tasks, and everyone's name, come from **sign-ins**, through `IPeopleDirectory` (`Libs/NashaLib/Directory/`), never from configuration or Entra. `RolesApi` (the roles function) is where a sign-in is recorded, because the name and email claims reach only it (the `x-ms-client-principal` header the API sees carries just the object id, `userId`, the provider and `userRoles`). After it has checked that the request names one account, it calls `IPeopleRecorder.RecordAsync`; anonymous, unaccepted or inconsistent sign-ins record nobody, and a recording failure logs a warning (the exception's type, and for Cosmos its status and sub-status codes, never its message) and still returns the roles; every sign-in also logs one `Signed in: <name> <email> <oid> roles=… recorded=true|false|updated` line (decision #47). Each person is one document `person:{objectId}` in the `logbook` container's `nasha` partition (`CosmosPeopleStore`, `InMemoryPeopleStore` for Local and tests): `displayName`, `roles` (app role values, sorted), `email` (lower case, trimmed, or null) and `lastSeen` (UTC). A sign-in **writes only if** the name, email or roles changed or `lastSeen` is more than `PersonRecord.RefreshAfter` (1 day) old, to save RUs. The display name is the name claim, else the part of the email before the `@`, else the highest role's name (`PersonNames.Derive`); a claim of "unknown" or an address counts as no name. Anyone holding one of `Nasha:Logbook:AssignableRoles` (default `owner`, `editor`, `crew`; validated at startup) is assignable, and the settings response lists them as `{ key, name }`, sorted by name. **Roles are as fresh as the person's last sign-in**: someone whose role was removed stays assignable until they next sign in, and someone who has never signed in isn't listed. `LogbookPeople` reads the directory **once per call**, after the role check, and only for calls that name people (settings, the project list and detail, the notes list, and task and note writes; the dashboard and deletes don't). If the store throws, the call fails with a 5xx: the site never gets an empty or made-up list. **Privacy:** names and the email are personal data. The email is stored so the Owner can see who has signed in, but **no API response, audit entry or public page carries it** (`StoredEmailStaysPrivateFacts` sweeps the responses). Logs may name the person (decision #47; values go through `UntrustedText.ForLog`), but never tokens, secrets, the raw body or the full claim set (`RecordingInRolesApiFacts`). `GetRoles` is reachable only by Static Web Apps (trials §2), which is what stops someone posting made-up sign-ins. A person editing their own display name is a later feature, as is a view of who has signed in.
- **Person keys:** a task stores its assignee's **object id** in `assignedTo`, but object ids never leave the server (§4), so every response carries an opaque **person key** instead and every request sends one. `PersonKeys.For` derives it: base64url of the first 12 bytes of SHA-256 over `svnasha.person-key.v1:` plus the lower-case object id, so 16 characters. It's stable (the same person always has the same key, so the site can cache it and filter by it), one-way (the key can't be turned back into the object id) and needs no secret, so there is nothing to rotate. Someone who already knows an object id can confirm it against a key; that's acceptable because the key only stands in for an id the site never sees, and grants nothing. The `v1` prefix lets a later derivation change without colliding. A request's key is mapped back only to someone **assignable now**; anything else (an unknown key, a name, an email, a raw object id, someone without an assignable role) is a 400 with an `assignedTo` field error. The one exception is the task's current assignee, which an edit may keep even after they've lost their role. Responses carry `assignedTo` (the key) and `assignedToName`: their recorded name if the people list still has them (even without an assignable role), else **"Former member"**, never an error. **Projects work the same way (decision #49):** `Project.AssignedTo` is an optional object id (an init property, so documents written before it existed read as nobody, with no migration), `ProjectRequest.assignedTo` is a key or empty, a key that isn't assignable now is a 400 on `assignedTo` unless it is the project's current owner, `ProjectResponse` carries `assignedTo` and `assignedToName`, and an update that changes it lists `assignedTo` in the audit entry's fields. The dashboard reads no people list, so its projects carry the key and no name. `LogbookSettingsResponse.currentAssignee` is the caller's own `{ key, name }` (derived with `PersonKeys.For`, never an object id), or null when they aren't assignable.
- **Project notes (decision #40)** are a log of dated entries, not one text field (`ProjectNote` in `Projects.cs`). Each note has its text, `recordedAt` (set by the server when the note is created, UTC, never changed), its author and its attachments, and the log is shown newest first (`recordedAt`, then id, descending). `PUT` changes the text and the cost (decision #52; a null `cost` clears it); `recordedAt`, the author and the attachments stay as stored, and `updatedAt` shows it was edited. A note's optional `cost` (decimal, not negative, 400 on `cost`) is Money-area data: `null` in every response to a caller who can't read the Money area, a request carrying one from a caller who can't edit it is refused like other money (`CheckMoneyEdit`), and the audit entry names `cost` when it is set or changed. A task keeps a single short `notes` field.
- **What a project spent (decision #52)** is not stored: `money.spent` is the sum of all the project's notes' costs (a missing cost counts as nothing; `null` when no note has one, which the site shows as $0), computed on read from the `NoteTallies` projection (`projectId`, `attachments`, `cost` of the shown projects' notes; `NoteTally.Cost`), so the list and the detail get it with no extra query, and the dashboard reads one such projection over the open and panel projects (Crew skip it). The same projection serves Cosmos, SQLite and memory. `ProjectMoney` stores only `budget` and `currency`; an old document's `money.actualCost` is ignored on read and dropped the next time the project is written, a client's `actualCost` or `spent` in a request is ignored, and `NashaApp logbook carry-over-costs` ([import guide](../guides/import-projects.md)) turns existing ones into notes.
- **Note authors:** the note stores the author's object id (`stamp.createdBy`) and whether they wrote it as Owner or Editor (`authorRole`). Responses carry `authorName`: the author's display name from the people list, by object id (compared as object ids, so case and GUID format don't matter); once the list no longer has them, "Owner" or "Editor" from `authorRole` (decision #43). `authorRole` is Owner for a caller with the Owner role, else Editor. The object id is never sent.
- **Note attachments** are photos and PDF documents (receipts, invoices, manuals) with a kind, file name, content type, size, status (`Pending` until processed, then `Ready`) and `isMoney`. Each needs a file name and a content type, an `image/*` type for a photo and `application/pdf` for a document (case-insensitive), and a size of 1 byte up to the attachment size limit. They belong to the note, so they're in the **Logbook** area, except receipts and invoices: `isMoney: true` puts an attachment in the **Money** area, and it's **left out of every response** (note lists, the project detail) for anyone who can't read Money; `notesTotal` still counts the note. A request that sets `isMoney` from someone who can't edit the Money area is refused (400). **Slice 1 refuses every attachment** (400 "attachments arrive in slice 2"; an empty list is no attachments): uploading, HEIC conversion, location stripping (S7) and PDF handling are slice 2, which adds the upload routes and where to fetch each file.
- **The project list in sections (decision #44; the site uses the views below, decision #46).** `GET projects` without `view` still returns five sections, and `?section=` pages one. Every project is in exactly one, so the page never shows one twice and the totals add up to the project count. `ProjectSections` (`Libs/NashaLib/Domain/Logbook/ProjectSections.cs`) owns the rules and the response lists them in this order:

| Section | Holds | Order inside it | First response |
|---|---|---|---|
| `Blocked` | status Blocked, any priority | latest update | all of it |
| `Active` | In progress or Testing | latest update | all of it |
| `HighPriority` | Planned and High (the other open High projects are already in Blocked or Active) | latest update | all of it |
| `Planned` | Planned, not High | priority (High, Normal, Low), then latest update | the first page |
| `Completed` | Complete **and Cancelled** | completion date (`completedDate`, else the last update), newest first | the first page |

  The id breaks every tie, so no two projects have the same place. "All of it" is capped at `OpenSectionLimit`; past that a section gets a cursor like the others. Each item (`ProjectListItemResponse`) carries the project (money redacted as everywhere), its task summaries (`id`, `name`, `status`, `assignedTo`, `dueDate`; at most the list task limit, with `tasksTotal`), `noteCount`, and the photo and document counts over the attachments the caller may see (a receipt isn't counted for Crew; both are 0 until slice 2). A response is `{ sections: [{ section, items, total, nextCursor }] }`; with `?section=` it holds that section only.
- **The single-pane views (decision #46).** The landing page shows one list, so `?view=` names the set a count tile or the Show select picks. A view is a **filter**: unlike the sections, a project can be in several (a Blocked High project is in Blocked and High priority, as the approved tile was). `ProjectViews` (`Libs/NashaLib/Domain/Logbook/ProjectViews.cs`) owns the filter and order of each; the tile views use the dashboard panels' filters (`ProjectSections.FilterOf(DashboardPanel)`), so a tile's `total` and its list's `total` are the same `COUNT` by construction, and a test checks every tile.

| View | Holds | Order | First response |
|---|---|---|---|
| `Open` (the default) | every open project | Blocked, Active, Planned High, Planned Normal, Planned Low (`OpenFirst`), latest update inside each | all Blocked, Active and Planned-High projects, then one page of the rest, up to `OpenSectionLimit` |
| `All` | `Open`, then Complete and Cancelled | `OpenFirst`, closed work by completion date | the same as `Open` |
| `Active`, `Blocked` | the dashboard panel (In progress or Testing; Blocked) | priority, then latest update | all of it |
| `HighPriority` | open projects with High priority, whatever the status | latest update | all of it |
| `Planned` | status Planned, any priority | priority, then latest update | the first page |
| `Completed` | status Complete (Cancelled is not counted, as on the dashboard) | completion date, newest first | the first page |
| `InProgress`, `Testing` | that status | priority, then latest update | all of it |
| `Cancelled` | that status | completion date, newest first | the first page |
| `Overdue` | open projects with an unfinished task due before the boat's day | priority, then latest update | all of it |

  `Overdue` is worked out as the dashboard does (one tasks query, then the open projects among them), so its `total` is the dashboard panel's; the tile's own number counts tasks. A response with `view` is `{ sections: [], pane: { view, items, total, nextCursor } }`. The id breaks every tie. "All of it" is capped at `OpenSectionLimit`; past that the view gets a cursor like the others.
- **Query:** `section` or `view` (not both) is one of the names above (case-insensitive); `cursor` is the `nextCursor` of the previous answer for that section or view; `limit` is a whole number of 1 or more, cut to `MaxPageSize`. `cursor` and `limit` without a `section` or `view` are a 400, and so is an unknown name, both together or a bad limit. Both hosts read the same four strings and `LogbookApi` parses them, so NashaWeb and NashaFn answer a bad query the same way. The vessel and role are checked **before** the query is looked at, so a refused caller never learns whether their cursor was good.
- **Cursors** (`Libs/NashaApi/Apis/ProjectCursor.cs`) are base64url JSON of a version, the vessel, the section or view (`section:Planned`, `view:Open`, so a section's cursor can't open a view of the same name) and the last project shown (its rank, time and id), at most 512 characters. They are positions, not permission: the vessel in the path decides what is read, so a cursor from another vessel, section or view is refused (400) rather than followed, and a forged one only moves the page. They are not signed because they hold nothing to protect. A project that changes or goes between two requests can't make the next page repeat or skip one, because the cursor is a place in the order, not a count of rows.
- **Page sizes** (`LogbookOptions`, section `Nasha:Logbook`, validated at startup; this table owns the values):

| Setting | Default | Meaning |
|---|---|---|
| `PlannedPageSize` | 10 | the Planned section's first page, and a "load more" without a `limit`; also the page of Planned that follows the open work in the `Open` and `All` views, and the `Planned` view's page |
| `CompletedPageSize` | 10 | the same for Completed (and the `Completed` and `Cancelled` views) |
| `OpenSectionLimit` | 200 | the most Blocked, Active or High-priority projects one answer carries |
| `MaxPageSize` | 100 | the largest `limit` a caller may ask for; more is cut to this |

- **Cost of a page** (store reads; the numbers don't depend on how many projects there are, except as noted; a view costs the same as one section, plus three `COUNT` queries to size the `Open` and `All` first page, and the `Overdue` view is the dashboard's tasks query): each section or view is a `COUNT` query for its total, then, when the section doesn't fit its page or isn't starting at the top, one read of the matching rows' **sort fields only** (id, status, priority, update and completion time: no documents, and no composite index, because the order is worked out in memory by `ProjectSections.Page` over the rows) and one read of the page's documents; a section that fits its first page skips the row read. A response then makes **one** query for the tasks of every project shown and **one** for their note counts and attachment kinds (a projection without the note text). That replaces the old 1 + 2N reads. The row read grows with the size of the section, about 100 bytes a project, so it is cheap at this boat's scale; if a section ever reaches many thousands, replace it with keyset paging on a composite index (`ORDER BY` update, id) in `Infra/modules/cosmos.bicep`. Counters stored on the project were rejected: a task or note write and the counter write are two requests, so they could disagree, where a query is always right (decision #44).

**Dashboard (P3, `LogbookRules.PanelsFor`), as prototype D draws it (decision #41):** every panel is in every response, in the `DashboardPanel` order, each with its `total` (the tile's count) and at most the panel size of projects. A project can be in several panels. The landing page draws its tiles from this and its one list from the project list's view, so the counts stay right however few projects are loaded. Each panel is a `COUNT` plus one page of ten (`ProjectSections.FilterOf`/`OrderOf` for the panel; `LogbookRules.PanelsFor` stays the membership rule, and a test checks the two agree), `overdueTaskCount` and the OverdueTasks panel come from **one** query for unfinished tasks due before the start of the boat's day (`BoatCalendar.StartOfToday`) joined to the open projects, and `money` reads the open projects only. No panel lists every project.

| Panel | Holds | Order |
|---|---|---|
| `Active` | status `InProgress` or `Testing` | priority (High first), then latest update |
| `Planned` | status `Planned` | priority, then latest update |
| `Blocked` | status `Blocked` | priority, then latest update |
| `HighPriority` | priority `High` and still open (not `Complete` or `Cancelled`) | latest update |
| `Completed` | status `Complete` | latest completion first (`completedDate`, else `updatedAt`) |
| `OverdueTasks` | open projects with at least one overdue task: not `Done`, with a due day before today on the boat's calendar (due today isn't overdue) | priority, then latest update |
| `RecentlyUpdated` | every project: a list, not a count | latest update first |

`overdueTaskCount` counts the overdue tasks themselves (the tile reads "N overdue tasks in M projects"). **`money`** is prototype D's money tile: for open projects with money or note costs, per currency, the summed `budget` and `spent` and the `projectCount`. It is `null` for anyone who can't read the Money area (decision #36), like every other money field.

**Limits** (`LogbookLimits` in `Libs/NashaLib/Domain/Logbook/Projects.cs`, and the two `LogbookApi` constants named below; this table owns the values):

| Limit | Value |
|---|---|
| Project title | 200 characters |
| Project description | 4,000 characters |
| Task notes | 4,000 characters |
| Note text | 4,000 characters (a few paragraphs: what was done, what's next; the same as a description) |
| Notes per project | 500 (a long refit logged daily for over a year fits; it also bounds the unpaged notes list) |
| Notes on the project detail | 5 newest (`notesTotal` counts them all; the full log is one call away) |
| Attachments per note | 10 (a receipt plus before-and-after photos, with room to spare) |
| Attachment size | 50 MiB (phone photos are a few MiB; large PDF manuals reach tens of MiB) |
| Blocked reason | 500 characters |
| Task name | 200 characters |
| Tasks per project | 100 |
| Projects per dashboard panel | 10 (the panel's `total` counts them all) |
| Task summaries per project list item (`TasksOnProjectList`) | 100, the same as tasks per project, so the list carries every task (`tasksTotal` counts them all) |
| Request body (`LogbookApi.MaxRequestBytes`) | 32 KiB (the largest valid request, a project with a full title, description and blocked reason, is 4,700 characters; even with every character JSON-escaped to six bytes that's under 29 KB) |
| Audit append timeout (`LogbookApi.AuditAppendTimeout`) | 30 seconds (long enough for a slow blob append, short enough not to hold a request forever) |

**Generated client:** NashaWeb publishes the OpenAPI 3.1 document at `/openapi/v1.json` (Local only; `Apps/NashaWeb/Helpers/OpenApiSetup.cs`). The committed snapshot `Webs/NashaSite/src/api/openapi.json` must match it (`Tests/NashaLib.Tests/OpenApiSnapshotFacts.cs`; `NASHA_UPDATE_OPENAPI=1 dotnet test -m:1` rewrites it), and `src/api/schema.d.ts` is generated from it by `pnpm api:types` (checked by `pnpm api:types:check` in `scripts/check.sh` and CI). The site calls the API through `src/api/client.ts` (openapi-fetch). Never hand-edit the two generated files.

**Storage per environment** (`Libs/NashaLib/Storage/NashaStorageServices.cs`, registered by `AddNashaApi`): Local uses `InMemoryLogbookStore` and `InMemoryAuditLog` (design rule 2: never production data) and creates no Azure client. Test and Prod use `CosmosLogbookStore` on the `logbook` container (partition `/vesselId`, document shape in §3.1; the ETag is Cosmos's `_etag`, so `If-Match` is checked by Cosmos itself) and `BlobAuditLog` on the write-once `audit` container (§3.2). Both stores pass the same contract facts (`Tests/NashaLib.Tests/LogbookStoreContract.cs`). How the Cosmos store keeps the contract:
- **Children follow their project.** Every task and note read, write and list first reads the project (one point read) and answers 404 if it's missing or being deleted; a list reads it again after its query, so a list that a starting delete swept halfway is a 404, never a partial list. A task or note created while its project's delete starts is taken back out: after writing it, the store reads the project again and deletes the new record if the project is gone or marked. If that take-back itself fails, the request fails, and the child is left orphaned: unreachable (every child operation checks the project) until a delete of that project id sweeps it.
- **`If-Match`** that is missing, blank or `*` is a 412 before any Cosmos call: Cosmos would read `*` as "any version" and a missing one as no condition at all. The shared contract checks every store does this.
- **Limits** (`MaxTasksPerProject`, `MaxNotesPerProject`) are checked with a count before the create. Two creates at the same moment can both pass at the limit, leaving one over; nothing depends on the exact count, and the delete below handles any number.
- **Notes newest first** come from the query (`ORDER BY c.recordedAt DESC, c.id DESC`, on the composite index in §3.1).
- **Project delete looks atomic to every caller.** Cosmos allows at most 100 operations (and 2 MB) per transactional batch, and a project can hold 1 + 100 tasks + 500 notes, so it can't be one batch. Instead: (1) the project document is replaced, with the caller's `If-Match`, by a copy marked `deleting: true` that also records that `If-Match`; from then on every read, list and child operation answers 404, and a stale `If-Match` gets 412 with nothing marked. (2) Its tasks and notes are deleted in transactional batches of up to 100 (one query for their ids, repeated until none are left). (3) The project document is deleted, with the mark's own ETag. Steps 2 and 3 run on their own timeout (`CosmosLogbookStore.FinishTimeout`, 60 s), not the request's, so a caller who gives up or a proxy timeout doesn't stop them. If they're interrupted anyway (a crash, a restart, the timeout), the mark stays and callers keep seeing 404; there is **no background sweeper**, so the mark and the children stay in Cosmos until the **next delete** of that project finishes the job (it returns 204 to a retry with the original `If-Match` and 404 to anyone else), or **creating a project with the same id** finishes it first, so the new project never inherits old tasks or notes. Each step is idempotent and tied to the marked version: every sweep round re-reads the project and stops if it's gone or no longer that mark, and the final delete is conditional on the mark's ETag, so a project re-created with the same id is never deleted by a stale attempt. When two creates race on a marked id, both finish the old delete and exactly one creates the new project; the other gets "already exists".

## 9. Outside monitoring

> **Deferred: off by default, to be evaluated last** (Navin, 2026-12-08). `deployAvailabilityTest` is `false` in `Infra/main.bicep`, so nothing below is deployed; `Infra/modules/availabilityTest.bicep` is kept ready to switch on. The options being weighed:
> - **a standard availability test**, as described below but at 2 locations every 15 minutes: roughly $7 a month (price not verified: the pricing page was unreachable from the sandbox);
> - **a classic URL ping test**: free, but retired on 30 September 2028;
> - **a scheduled GitHub Actions check** of `/api/health`;
> - **nothing until the Phase 5 alarms** (the boat watchdog, N7).
>
> Whichever is chosen, the check must run **outside** `svnasha-fn`: a stopped app can't alert about itself.

`svnasha-fn` refuses to start when a required setting is missing (for example the storage endpoints, §3.1), and then nothing it runs works: the API, boat check-ins, and later the watchdog and alarms (N7). So a check from **outside** has to watch it. If the standard test is chosen, it's this (`Infra/modules/availabilityTest.bicep`, production only; this section owns the values, which are the module's current defaults):

- **`svnasha-webtest`**: an Application Insights **standard** availability test (not the deprecated URL ping test) on `GET https://www.sailingnasha.com/api/health`, every **5 minutes** (the shortest a standard test allows) from **3 locations**: East US (`us-va-ash-azr`), South Central US (`us-tx-sn1-azr`) and West US (`us-ca-sjc-azr`). It passes only on HTTP 200 with `"status":"ok"` in the body, within 30 s, with one retry, and also checks the TLS certificate has at least 7 days left. Going through `www` means it also fails if the Static Web Apps backend link is lost. The function app's own hostname can't be tested directly: the link answers 401 there whether the app is up or not.
- **`svnasha-webtest-alert`**: a metric alert (severity 1) when **2 or more** of the 3 locations fail within 5 minutes, sent to `svnasha-alerts` (the `NASHA_ALERT_EMAIL` address). It's skipped, like `svnasha-alerts`, when that variable isn't set at deploy time; the test still runs and shows in the portal. Email is not the alarm path (§2.6), so this is an operations alert, not a boat alarm.
- **What `/api/health` shows** (`Libs/NashaApi/Apis/HealthApi.cs`): `status`, the service name, its build version and the environment name. Nothing secret or personal, and it's public on purpose. It touches no store, so it answers whenever the host is running, and not at all when the host failed to start.
