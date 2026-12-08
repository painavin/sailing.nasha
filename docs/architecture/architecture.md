# SV Nasha: architecture

> Status: **DRAFT** (2026-12-07).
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
2. **Signed-in call.** The browser calls `/api/...` on `www`. Static Web Apps authenticates the session and forwards the request to `svnasha-fn` with the `x-ms-client-principal` header. NashaApi turns that header into a `NashaPrincipal` (user id + roles from our own role store, §4), and **every operation checks visibility and role on the server** (A5). Direct calls to `svnasha-fn.azurewebsites.net` are refused (401) because of the link.
3. **Boat check-in.** The gateway calls `https://www.sailingnasha.com/api/boat/checkin` every few seconds, the same linked route as the website, with an **Entra access token** in `Authorization: Bearer` (decision #32, §5). **Trial 1** confirms that the Static Web Apps proxy passes the token through to `svnasha-fn` unchanged. Requests are well under the proxy's 45 s limit.
4. **Scheduled and long-running work** (NashaFn only): the boat watchdog (N7), alarm escalation (N5), float-plan deadlines (N9), command expiry (T6), public-location publishing (S3), maintenance and expiry reminders (M5, F5), storm watch (N10), the weekly test alarm (N11), off-Azure export (X5). Each timer or Durable orchestration calls a `NashaLib/Domain` state machine and performs the actions it returns.
5. **Uploads.** The browser gets a short-lived user-delegation SAS from the API and uploads straight to `svnashastorage` (F3). "Blob created" goes through `svnasha-evgt` to the photo-processing trigger, which converts HEIC, makes renditions and strips location data (S7, F7). Locally, NashaWeb calls the same NashaLib processing right after the upload.
6. **Email** goes out through `svnasha-acs` as `donotreply@sailingnasha.com` (LP16). **Alarms** go out through Pushover (N2); email is never the alarm path.

## 3. Data model

### 3.1 Cosmos DB (`svnasha-cosmos`, database `nasha`, 1000 RU/s shared, free tier)

Every record carries `vesselId` (X7) and a `type` discriminator. Every content record carries `visibility` (`Private` by default, A5) and `createdBy/updatedBy/updatedAt` (UTC, Q3). Containers group records **by owner on a sale** (X6): boat records go with the boat, personal content stays with Navin and Shannon.

| Container | Partition key | Holds | Goes with the boat on a sale (X6)? |
|---|---|---|---|
| `vessels` | `/vesselId` | vessel profile and specs (F6), settings, recorded-path choices (T10), privacy zones (S4), public-region overrides (S5) | yes |
| `logbook` | `/vesselId` | projects, tasks (P1–P2), maintenance entries and schedules (P4, M1–M6), equipment (F4), document metadata (F1), ship's log (P6), passages and stays (P5, S8) | yes |
| `boat` | `/vesselId` | devices and their certificate registry (T3, T9), commands and results (T6), desired vs reported state (T7), last check-in | yes |
| `telemetry` | hierarchical `/vesselId`, `/day` | raw Signal K values by path, with a TTL (T8); summaries are kept in `logbook` | yes |
| `alarms` | `/vesselId` | alarm instances, acknowledgements, escalation history (N4–N5), float plans (N9) | yes |
| `content` | `/vesselId` | blog posts, journal entries, pages, series (B1–B7), later recipes (LP13) | no |
| `people` | `/vesselId` | role assignments, crew records and onboarding (CR1–CR6), consents (A10), subscribers (B4) | no |
| `audit` | `/vesselId` | append-only audit log (X4); no TTL | yes (boat-side entries) |

- `vesselId` values: `nasha` (the real boat) and **`sim`** (the simulated vessel, always Private, never in public pages or stats, deletable in one go; [plan §1 point 7](../plan/plan.md#1-principles-for-the-order-of-work)).
- **Sensitive crew data** (CR5: passport, medical) is stored **encrypted by the application** with a key in `svnasha-kv`, readable only by the Owner, deleted on its retention date.
- Users are identified by their External ID object id; a user's roles are per vessel, in `people`.
- Containers are created by Bicep when the phase that needs them starts. Indexing policies are tuned per container (telemetry indexes only what history charts query).
- **Telemetry volume** must fit the free tier alongside everything else: the check-in interval and the recorded paths are set after **trial 4**.

### 3.2 Blob Storage (`svnashastorage`, keys disabled, Entra only)

| Container | Holds | Access |
|---|---|---|
| `app-package` | Flex deployment package | the Functions platform |
| `media-originals` | photos and videos as uploaded (originals kept, F7) | Private; never served directly |
| `media-renditions` | resized AVIF/WebP with location data stripped (S7) | served by the API after the visibility check |
| `documents` | manuals, invoices, surveys (F1) | API with visibility check |
| `exports` | export packages and backups (X1, X5) | Owner only |

Public renditions are served through `/api/media/...` with long cache headers, so visibility is still checked on every first request.

## 4. Security model

**Roles** (per vessel): `Public` (no sign-in, A1), `Crew` (A2), `ShoreContact` (A8), `Editor` (A3), `Owner` (A4). A Crew role can carry a date range (CR3) and expires automatically.

- **Sign-in:** Entra External ID behind Static Web Apps custom authentication (**trial 2** confirms the setup). Editors and the Owner must use two-factor sign-in (A7); controlling the boat (T6) additionally checks that the session's sign-in used two factors.
- **Roles source:** our `people` container, returned to Static Web Apps at sign-in through its roles function, so `staticwebapp.config.json` route rules and NashaApi agree. NashaApi re-checks roles itself on every call; the route rules are a convenience, not the access control.
- **Visibility check:** one function in NashaApi decides `canRead(principal, item)` from the item's `visibility` and the principal's roles; every endpoint uses it and has a test that a lower role can't read (plan §3).
- **Location privacy** (S2–S6, S11) is applied in NashaLib before anything reaches a public response: regions only, hysteresis at borders, release after departure plus the delay, privacy zones trimmed, owner override.
- **Azure access:** managed identity everywhere. `svnasha-fn`'s identity has Storage Blob/Queue/Table roles, Key Vault Secrets User, Monitoring Metrics Publisher, Cosmos DB Built-in Data Contributor (database `nasha`), and the custom "SV Nasha email sender" role. No account keys exist in configuration (storage and Cosmos keys are disabled).
- **Deploys:** GitHub signs in as `svnasha-id-github` through OIDC (Contributor on `svnasha-swa`, Website Contributor on `svnasha-fn` only). Bicep is applied by Navin's own sign-in after a `what-if`.
- **Local development:** NashaWeb refuses to start unless `Nasha:Environment` is Local or Test (design rule 2); its development sign-in mimics `x-ms-client-principal` with sample users for each role.
- **Device credentials (decision #32):** each device is an Entra app registration with a certificate credential (private key on the device only) and the app role `Boat.CheckIn`. The device registry in `boat` lists each device's client id and status. NashaApi validates every token with Microsoft.Identity.Web: issuer, audience, expiry, role, and a client id that's registered and not revoked. Revoking = removing the credential in Entra and marking the device revoked. `NashaApp device add/revoke` manages both. The boat refreshes its token well before it expires, so a short Entra outage doesn't stop check-ins (N7).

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
2. **Commands (T6):** created only by an Editor or the Owner signed in with two factors; every command has an id, an `expiresAt`, and an audit entry. The server sends a command until the gateway reports a result or it expires; the gateway executes each `commandId` at most once and never after `expiresAt`, checks it against its own allow-list and safety limits, and reports the result in a later check-in. Expired commands are reported as `expired`, never run late.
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
