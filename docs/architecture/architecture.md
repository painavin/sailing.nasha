# SV Nasha: architecture

> Feature: [Sign-in and account](../features.md#sign-in-and-account), [Roles and area access](../features.md#roles-and-area-access), [Boat check-in](../features.md#boat-check-in), [Audit log](../features.md#audit-log), [Hosting and cost](../features.md#hosting-and-cost).
> Last updated: 2026-12-30 (every document has a row in the map; the site's address is `www.svnasha.com`; earlier: 2026-12-21 (the float plan overdue alarm is dropped; earlier: 2026-12-15 (cut down to the 30,000-foot view: the data model, the security model, the boat check-in contract and the environments moved to the documents in the map below).
> How everything in [features](../features.md) fits together. Technology choices are in [tech-stack](tech-stack.md); the detail of each part is in the document linked from it. This page holds no contracts, keys or settings.

## 1. Components

SV Nasha is a static website with a private logbook, a monitoring and alarm link to the boat, and a small set of Azure services behind them. Visitors and the boat reach one site; its API runs on Azure Functions and keeps its data in Cosmos DB and Blob Storage.

```mermaid
flowchart TD
    visitors["Visitors, crew, editors (browsers, phones)"]
    boat["Boat gateway (Entra access token)"]
    swa["svnasha-swa: Static Web Apps, www.svnasha.com"]
    fn["svnasha-fn: Functions (Flex, .NET 11), at most one instance"]
    cosmos[("svnasha-cosmos: data")]
    storage[("svnashastorage: files, Durable state, package")]
    kv["svnasha-kv: secrets, device CA"]
    acs["svnasha-acs"]
    email["Email (donotreply@)"]
    push["Pushover"]
    phones["Phones (alarms)"]
    mon["svnasha-appi and svnasha-log: telemetry, alerts"]
    visitors -->|HTTPS| swa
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
```

| Box | What it is | Detail |
|---|---|---|
| Static Web Apps (`svnasha-swa`) | The static pages and the sign-in; forwards `/api/*` to the Functions app | [site design](site/site-design.md), [domain and email](site/domain-and-email.md), [people §5](people/people.md#5-sign-in-and-how-roles-reach-the-api) |
| Functions (`svnasha-fn`) | The API, the timers, the Durable orchestrations | [tech-stack](tech-stack.md), [observability](common/observability.md) |
| Cosmos DB (`svnasha-cosmos`) | All records | [storage §1](common/storage.md#1-cosmos-db-svnasha-cosmos-database-nasha-1000-rus-shared-free-tier) |
| Blob Storage (`svnashastorage`) | Files, the audit log, the processing queue | [storage §2](common/storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only) |
| Key Vault (`svnasha-kv`) | Secrets and the device certificate authority | [security §2](common/security.md#2-azure-access-and-deploys) |
| Email (`svnasha-acs`), Pushover | Email, and alarms to phones (email is never the alarm path) | [alarm delivery](notify/alarm-delivery.md), [domain and email](site/domain-and-email.md) |
| Monitoring (`svnasha-appi`, `svnasha-log`, `svnasha-alerts`) | Telemetry, logs and alert rules | [observability](common/observability.md) |
| Boat gateway | Sends position and state with an Entra token; built to meet the server's contract | [boat check-in](boat/boat-checkin.md) |

| Part | Code | Runs |
|---|---|---|
| Static site | `Webs/NashaSite` (Astro static + React islands) | `svnasha-swa`; locally NashaWeb serves `dist/` |
| API | `Libs/NashaApi` (host-independent operations) | `Webs/NashaFn` in Azure, `Apps/NashaWeb` locally |
| Logic | `Libs/NashaLib` (`Domain/`, `Storage/`, `Notify/`, `Boat/`, `Commands/`) | every host |
| CLI | `Apps/NashaApp` (System.CommandLine) | Navin's Mac |
| Infrastructure | `Infra/main.bicep` + `modules/` | `az deployment sub create` after a `what-if` ([deploy guide](../guides/deploy.md)) |

**Rules that shape everything** (from [tech-stack §2](tech-stack.md#2-repository-layout)):

- Hosts stay thin.
- Safety logic is a pure state machine in `NashaLib/Domain` driven by timers/Durable.
- Timers run only in NashaFn.
- Every I/O goes through an interface so NashaWeb and the tests can use a local store.

## 2. Request flows

1. **Public page.** The browser gets pre-built HTML from `svnasha-swa`, with nothing Private or Crew in it. Islands may call public `/api` endpoints. Privacy: [GPS fix privacy](tracking/gps-fix-privacy.md).
2. **Signed-in call.** The browser calls `/api/...`; Static Web Apps authenticates the session and forwards it with `x-ms-client-principal`; NashaApi checks the role on the server for every operation. Roles: [security §1](common/security.md#1-roles-and-visibility-by-area-and-role); sign-in: [people §5](people/people.md#5-sign-in-and-how-roles-reach-the-api).
3. **Boat check-in.** The gateway posts to `/api/boat/checkin` with an Entra access token every few seconds, and the server answers with commands. Contract and token checks: [boat check-in](boat/boat-checkin.md).
4. **Scheduled and long-running work** runs in NashaFn only: timers and Durable orchestrations call a `NashaLib/Domain` state machine and perform the actions it returns. The jobs are the boat watchdog, alarm escalation, command expiry, public-location publishing, maintenance and expiry reminders, storm watch, the weekly test alarm and the off-Azure export. Alarm rules: [alarms](notify/alarms.md); delivery: [alarm delivery](notify/alarm-delivery.md).
5. **Uploads** go straight from the browser to a private blob with a short-lived signed link. Flow and limits: [photos and attachments](logbook/photos-and-attachments.md); containers: [storage §2](common/storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only).

## 3. Azure at a glance

Everything is in subscription `sub-free`, resource group `svnasha-rg`, region East US 2. The full list, with the Bicep, is in [tech-stack §6](tech-stack.md#6-azure-layout).

| Resource | Holds | Detail |
|---|---|---|
| `svnasha-swa` | the site and the sign-in | [site plumbing](site/site-plumbing.md) |
| `svnasha-fn` | the API and the timers | [tech-stack](tech-stack.md) |
| `svnasha-cosmos` | records | [storage §1](common/storage.md#1-cosmos-db-svnasha-cosmos-database-nasha-1000-rus-shared-free-tier) |
| `svnashastorage` | files, audit log, queue, Durable state | [storage §2](common/storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only) |
| `svnasha-kv` | secrets | [security §2](common/security.md#2-azure-access-and-deploys) |
| `svnasha-acs` | outgoing email | [domain and email](site/domain-and-email.md) |
| `svnasha-appi`, `svnasha-log`, `svnasha-alerts` | telemetry and alerts | [observability](common/observability.md) |

## 4. Environments

Production only, in `svnasha-rg`; the simulated vessel `sim` shares it and its data is marked [SIM]. Local development uses NashaWeb with a local store and never touches production data. Details: [security §4](common/security.md#4-environments-and-data-separation).

## 5. Trials

The trials still open are listed in [tech-stack §10](tech-stack.md#10-trials-to-run-first) and recorded in [trials](../instructions/trials.md), with the document each one's result lands in.

## 6. Architecture map

Each document is named for the feature it belongs to in [features](../features.md). The logbook API pointer that used to be a section here is now the logbook row.

| Document | Feature | What it holds |
|---|---|---|
| [tech-stack](tech-stack.md) | Hosting and cost, ways of working | Technology choices, repository layout, the Azure layout, trials |
| [common/storage](common/storage.md) | Hosting and cost | Cosmos containers and Blob containers, clients, the audit container |
| [common/security](common/security.md) | Roles and area access | Roles, area visibility, Azure access, deploys, environments |
| [common/observability](common/observability.md) | Monitoring and diagnostics | Trace references, timing, outside availability test, queries |
| [common/rate-limiting](common/rate-limiting.md) | Public passages, Monitoring | Limits on public and signed-in calls |
| [common/time-and-dates](common/time-and-dates.md) | Time and dates | UTC storage, the boat's time zone |
| [export/export-and-backups](export/export-and-backups.md) | Export and backups | Exports and off-Azure copies |
| [people/people](people/people.md) | People administration, sign-in | People list, `NashaApp users`, sign-in and roles delivery |
| [boat/boat-checkin](boat/boat-checkin.md) | Boat check-in | The check-in contract, token checks and renewal, device credentials |
| [boat/vessels](boat/vessels.md) | Vessels and sale | Vessel records, the simulator, the sale |
| [logbook/logbook](logbook/logbook.md) | Projects, tasks and notes; dashboard and search | The logbook API |
| [logbook/photos-and-attachments](logbook/photos-and-attachments.md) | Photos and PDF attachments | Upload flow, limits, orphans |
| [tracking/position-data](tracking/position-data.md) | GPS fix intake | GPS fixes, the telemetry store, the Garmin import |
| [tracking/gps-fix-processing](tracking/gps-fix-processing.md) | Passage log, stats | How GPS fixes become Legs, Stays and counters |
| [tracking/gps-fix-privacy](tracking/gps-fix-privacy.md) | Public passages and location privacy | What may leave and what never does |
| [tracking/gps-fix-serving](tracking/gps-fix-serving.md) | Public passages, stats | Who may call what, and the cache windows |
| [tracking/timelapse](tracking/timelapse.md) | Season timelapse | The season replay |
| [mapping/basemap-and-places](mapping/basemap-and-places.md) | Basemap and place names | Tiles, fonts, sprites, GeoNames |
| [notify/alarms](notify/alarms.md) | Alarm rules | Alarm rules and escalation |
| [notify/alarm-delivery](notify/alarm-delivery.md) | Alarm delivery | Pushover, alert people, secrets |
| [settings/settings](settings/settings.md) | Owner settings | How the settings system works |
| [site/site-design](site/site-design.md) | Brand and themes, tabs, logbook pages | The site's look and pages |
| [site/site-plumbing](site/site-plumbing.md) | Search engines and privacy policy | SEO, security headers, analytics |
| [site/where-we-are](site/where-we-are.md) | Where we are | The location page |
| [site/public-site-values](site/public-site-values.md) | Public site values | Owner-edited public text |
| [site/domain-and-email](site/domain-and-email.md) | Domain and email | Hosts, DNS, mail |
| [site/accessibility-and-performance](site/accessibility-and-performance.md) | Accessibility and speed | The accessibility and speed rules |
| [common/mcp-connector](common/mcp-connector.md) | AI assistant connector | The MCP server, sign-in, token check, role gate and audit |
| [common/mcp-tools](common/mcp-tools.md) | AI assistant connector | The 19 read tools and who may use each |
| [common/visit-telemetry](common/visit-telemetry.md) | Visit telemetry | Page views without personal data, the Stats card |
| [content/posts](content/posts.md) | Blog and journal | The post schema, audiences and privacy rules |
| [content/post-api](content/post-api.md) | Blog and journal | Read, save and delete routes |
| [content/post-storage](content/post-storage.md) | Blog and journal | The `content` container and its store |
| [content/post-media](content/post-media.md) | Blog and journal | Photo and PDF upload routes for posts |
| [content/post-blocks](content/post-blocks.md) | Captain's Locker | The layout blocks of a post |
| [readings/readings](readings/readings.md) | Readings | Counters, gauges and events with their history |
| [logbook/maintenance](logbook/maintenance.md) | Maintenance and safety expiry | Jobs as projects of a second kind |
| [tracking/reprocess-failure-matrix](tracking/reprocess-failure-matrix.md) | Passage log | What a failed Reprocess shows |
| [site/journal-design](site/journal-design.md) | Blog and journal | The Journal pages and the editor page |
| [site/post-editor](site/post-editor.md) | Blog and journal | The TipTap editor |
| [site/locker](site/locker.md) | Captain's Locker | The Locker list and sheet pages |
| [site/public-files](site/public-files.md) | Public files | One token route for public containers |
| [site/public-files-api](site/public-files-api.md) | Public files | The server side of public files |
| [site/public-files-site](site/public-files-site.md) | Public files | The site side of public files |
