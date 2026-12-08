# SV Nasha: architecture

> Status: **DRAFT** (2026-12-08; §3.1 and §4 updated for trial 2 and decision #35; §8 dates are `DateTimeOffset` in UTC; §8 project notes are a dated log, decision #40).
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
- Users are identified by their External ID object id (never an email, §4). Their roles are **Entra app roles** on `svnasha-web`, held in Entra, not in Cosmos (decision #35).
- Containers are created by Bicep when the phase that needs them starts. Indexing policies are tuned per container (telemetry indexes only what history charts query).
- **Telemetry volume** must fit the free tier alongside everything else: the check-in interval and the recorded paths are set after **trial 4**.

### 3.2 Blob Storage (`svnashastorage`, keys disabled, Entra only)

| Container | Holds | Access |
|---|---|---|
| `app-package` | Flex deployment package | the Functions platform |
| `media-originals` | photos and videos as uploaded (originals kept, F7) | Private; never served directly |
| `media-renditions` | resized AVIF/WebP with location data stripped (S7) | served by the API after the area's role check |
| `documents` | manuals, invoices, surveys (F1) | API with the Documents area role check |
| `exports` | export packages and backups (X1, X5) | Owner only |
| `audit` | the audit log (X4, decision #38): one append blob per day of JSON lines, under a **time-based immutability policy with protected append writes**, so entries can be added but never changed or deleted, even by `svnasha-fn` | written by `svnasha-fn` through one NashaApi helper; read by the Owner |

Public renditions are served through `/api/media/...` with long cache headers, so the area's role check still runs on every first request.

## 4. Security model

**Roles:** `Public` (no sign-in, A1), `Crew` (A2), `ShoreContact` (A8), `Editor` (A3), `Owner` (A4). They are **Entra app roles** on the `svnasha-web` registration (decision #35, Microsoft's standard pattern), with the values `crew`, `shorecontact`, `editor`, `owner`; these are also the names `staticwebapp.config.json` uses. Roles are the same on every vessel, so the simulated vessel's data follows them too.

- **Sign-in (decision #34):** Entra External ID (tenant `svnasha`) with an **email one-time code only, for everyone**: one Static Web Apps custom OpenID Connect provider, **`entra`**, and one app registration, `svnasha-web`. There is no second factor and no second sign-in; what someone may do depends only on their roles, checked on the server. Trial 2's findings behind this are in [trials.md, Trial 2](../plan/trials.md#trial-2-sign-in-with-entra-external-id-through-static-web-apps-roles-from-entra-app-roles).
- **Who may sign in:** `svnasha-web` has **assignment required**, and self-service sign-up is turned off in the user flow, so only people the Owner has created in the tenant and assigned a role can get in (A2: invited). Someone without an assignment sees Entra's own error page (AADSTS50105) and never gets a session. Global Administrators skip the assignment check, so never test with one.
- **Managing roles:** the Owner assigns, changes and removes roles in the Entra admin center (Enterprise apps → `svnasha-web` → Users and groups); to invite someone, the Owner briefly turns sign-up on, the person signs up with their email and the code, then the Owner assigns their role and turns sign-up off again (creating people in the admin center makes email-with-password accounts; [trials, T2 results](../plan/trials.md#t2-results)). Entra's audit log records every assignment change (X4 for roles). The portal may later show or change assignments through Microsoft Graph; that needs a permission to change app role assignments and its own decision. **Crew dates (CR3) are not automatic:** the Owner removes the assignment when the trip ends.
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
  | Money | budget, cost and invoice fields, purchase records | Editor, Owner | Editor, Owner | API fields only, left out of responses for other roles |
  | Documents | manuals, invoices, surveys, papers | Editor, Owner | Editor, Owner | `/documents/*` |
  | Crew documents | e.g. safety briefings | Crew, Editor, Owner | Editor, Owner | `/documents/crew/*` |
  | Admin | settings, alarm recipients | Owner | Owner | `/admin/*` |

  Blog and journal drafts are Editor and Owner only until published. ShoreContact sees only its own pages (A8: emergency information, float plans, the position during passages).
- **Location privacy** (S2–S6, S11) is applied in NashaLib before anything reaches a public response: regions only, hysteresis at borders, release after departure plus the delay, privacy zones trimmed, owner override.
- **Azure access:** managed identity everywhere. `svnasha-fn`'s identity has Storage Blob/Queue/Table roles, Key Vault Secrets User, Monitoring Metrics Publisher, Cosmos DB Built-in Data Contributor (database `nasha`), and the custom "SV Nasha email sender" role. No account keys exist in configuration (storage and Cosmos keys are disabled).
- **Deploys:** GitHub signs in as `svnasha-id-github` through OIDC (Contributor on `svnasha-swa`, Website Contributor on `svnasha-fn` only). Bicep is applied by Navin's own sign-in after a `what-if`.
- **Local development:** NashaWeb refuses to start unless `Nasha:Environment` is Local or Test (design rule 2), and always drops an `x-ms-client-principal` sent by the browser. Its development sign-in (`/.auth/login/dev?user=owner|editor|crew|shore|public`, `Apps/NashaWeb/Helpers/DevSignIn.cs`) is registered **only for Local**; it mimics `/.auth/me` and the header with sample users, each carrying its app role in a `roles` claim through the real roles function code.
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

The contract for project tracking slice 1, with project notes as a dated log (decision #40). Code: records in `Libs/NashaLib/Domain/Logbook/`, the store and audit interfaces in `Libs/NashaLib/Storage/`, requests, responses and routes in `Libs/NashaApi/Apis/LogbookContracts.cs`, operations in `Libs/NashaApi/Apis/LogbookApi.cs`, and the NashaWeb mapping in `Apps/NashaWeb/Apis/LogbookEndpoints.cs`.

**Routes** (all under `/api`, all `Cache-Control: no-store`):

| Method | Route | Who | Returns |
|---|---|---|---|
| GET | `vessels/{vesselId}/logbook/settings` | Logbook readers | categories, assignees, the status and priority lists, and `canEdit` / `canSeeMoney` for drawing the page |
| GET | `vessels/{vesselId}/logbook/dashboard` | Logbook readers | P3's project panels: active, planned, blocked, high priority, recently updated, recently completed |
| GET | `vessels/{vesselId}/projects` | Logbook readers | every project of the vessel |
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
- **Then the area** (§4, decision #36): reading needs the Logbook area (Crew, Editor, Owner; not ShoreContact), writing needs Editor. **Money** (`budget`, `actualCost`) is returned only to callers who may read the Money area (Editor, Owner): for anyone else `money` is `null`, whatever is stored. A request carrying money from someone who can't edit the Money area is refused (400), not silently dropped.
- **Optimistic concurrency:** every response carries the record's `etag`. `PUT` and `DELETE` must send it back as `If-Match`; if the record changed meanwhile the answer is **412** and nothing changes. The site reloads and lets the person redo their edit.
- **Errors** are RFC 9457 problem details (`Libs/NashaApi/Helpers/ApiProblems.cs`), the same from NashaWeb and NashaFn: validation 400, not signed in 401, signed in without the role 403, not found 404, changed since read 412, boat offline 503.
- **Audit (X4, decision #38):** after every successful write, one `AuditEntry` (actor object id, vessel, action such as `project.update`, target, and the **names** of the fields that changed, never their values) is appended to `IAuditLog`. If the append fails the request fails with a 500 and is logged at Error: an edit that can't be audited never looks successful.
- **Dates:** every date is a `DateTimeOffset` (OpenAPI `format: date-time`), stored in UTC (Q3): the API converts what it receives with `ToUniversalTime()`, and the site shows it in the **boat's** local time zone (Q3), which changes as she cruises, so a date reads the same for everyone. `createdAt` is set by the server when the project is entered and never changes; `startDate`, `completedDate` and the optional `dueDate` are set by the editor. `completedDate` and `dueDate` can't be before `startDate` when both are set.
- **Blocked:** a project with status `Blocked` must say why in `blockedReason` (waiting for parts, a rigger, the weather); any other status has none (P1).
- **Assignees and categories** come from `Nasha:Logbook` (`LogbookOptions`, decision #37); a task's `assignedTo` is an assignee key (`navin`, `shannon`), never a name or email.
- **Project notes (decision #40)** are a log of dated entries, not one text field (`ProjectNote` in `Projects.cs`). Each note has its text, `recordedAt` (set by the server when the note is created, UTC, never changed), its author and its attachments, and the log is shown newest first (`recordedAt`, then id, descending). `PUT` changes only the text; `recordedAt`, the author and the attachments stay as stored, and `updatedAt` shows it was edited. A task keeps a single short `notes` field.
- **Note authors:** the note stores the author's object id (`stamp.createdBy`) and whether they wrote it as Owner or Editor (`authorRole`). Responses carry `authorName`: the `Nasha:Logbook:Assignees` entry whose `ObjectId` matches, else "Owner" or "Editor". The object ids are set in app settings at deploy time (for example `Nasha__Logbook__Assignees__0__ObjectId`; the list replaces the defaults, so set `Key`, `Name` and `ObjectId` for each person) and are **never committed**: the committed defaults have none. They never leave the server; the settings response leaves them out.
- **Note attachments** are photos and PDF documents (receipts, invoices, manuals) with a kind, file name, content type, size, status (`Pending` until processed, then `Ready`) and `isMoney`. They belong to the note, so they're in the **Logbook** area, except receipts and invoices: `isMoney: true` puts an attachment in the **Money** area, and it's **left out of every response** (note lists, the project detail) for anyone who can't read Money; `notesTotal` still counts the note. A request that sets `isMoney` from someone who can't edit the Money area is refused (400). **Slice 1 refuses every attachment** (400 "attachments arrive in slice 2"): uploading, HEIC conversion, location stripping (S7) and PDF handling are slice 2, which adds the upload routes and where to fetch each file.

**Limits** (`LogbookLimits` in `Libs/NashaLib/Domain/Logbook/Projects.cs`; this table owns the values):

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

**Generated client:** NashaWeb publishes the OpenAPI 3.1 document at `/openapi/v1.json` (Local only; `Apps/NashaWeb/Helpers/OpenApiSetup.cs`). The committed snapshot `Webs/NashaSite/src/api/openapi.json` must match it (`Tests/NashaLib.Tests/OpenApiSnapshotFacts.cs`; `NASHA_UPDATE_OPENAPI=1 dotnet test -m:1` rewrites it), and `src/api/schema.d.ts` is generated from it by `pnpm api:types` (checked by `pnpm api:types:check` in `scripts/check.sh` and CI). The site calls the API through `src/api/client.ts` (openapi-fetch). Never hand-edit the two generated files.

**Storage per environment** (`Libs/NashaLib/Storage/NashaStorageServices.cs`): Local uses `InMemoryLogbookStore` and `InMemoryAuditLog` (design rule 2: never production data). Test and Prod get the Cosmos store (container `logbook`, partition `/vesselId`, Cosmos `_etag` as the ETag) and the write-once `audit` blob container from stream B; until then every logbook call there fails loudly with a 500. **Project delete can't be one transactional batch:** Cosmos allows at most 100 operations (and 2 MB) per batch, and a project can have up to 100 tasks and 500 notes. Stream B makes the delete look atomic to callers instead, for example by first marking the project deleted with its `If-Match` (reads then answer 404), then deleting its tasks and notes in batches, then the project, with an interrupted delete finished on the next attempt.
