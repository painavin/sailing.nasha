# SV Nasha: execution plan

> Status: **DRAFT for review** (2026-12-08).
> Goes with [requirements](../product/requirements.md) (the *what*) and [tech stack](../architecture/tech-stack.md) (the *how*).
> This doc owns the **order of work, the milestones and what counts as done**.
> It cites requirement IDs and doesn't repeat them.

## 1. Principles for the order of work

1. **Prove the risky parts before building on them.** The trials (Phase 0b) come before any feature that depends on them. Phase 1 doesn't depend on them, so it runs in parallel with the end of Phase 0 (decision #31).
2. **Something real early.** The landing page goes live on `sailingnasha.com` at the end of Phase 1, so the production path (Bicep, pipeline, DNS, HTTPS) is exercised from the start.
3. **The logbook comes straight after publishing** (Navin's choice, decision #23), so projects, maintenance and documents are tracked from early on.
   The boat link and server alarms follow.
   **Until Phase 5, the alarms on board the boat are the only alarm path**, because the server raises none yet.
   Phase 4b (stats and timelapse) and Phase 5 (alarms) don't depend on each other, so alarms can move ahead if needed.
4. **The simulator comes before the boat.** Every boat-facing feature is built and tested against `NashaApp simulate` (Q12). The real gateway is out of scope and connects whenever it's ready, because it meets the same contract.
5. **Placeholder values until the boat sends live data** (Navin's choice, decision #23). Screens that will show live or calculated boat data (the landing-page stats bar and timelapse, the dashboard's boat status, engine hours, the Stats page) are built early using placeholder values. The rules:
   - They come from one source, `PlaceholderBoatData` in `NashaLib/Boat/`, behind the same interface as the real data. Phase 4a swaps in the real source by configuration, with no change to the screens.
   - Every screen showing them carries a visible **"Sample data"** label.
   - The placeholder position is never the boat's real position, nor near it.
   - Placeholders **never feed alarms, maintenance due dates or exports**. Engine hours entered by hand (M1) always win over a placeholder.
6. **Built in from the first line, never bolted on:**
   - Azure only, within the monthly cost target, on the decided stack (Q1, Q2).
   - Visibility by area and role (A5, decision #36).
   - `vesselId` on every record (X7).
   - Boat records kept apart from personal content (X6).
   - UTC storage (Q3).
   - Everything as code (Q8).
   - An audit log once there's anything to audit (X4).
7. **Production only, for now** (Navin's choice, decision #26). There's no test environment in Azure until the code matures, but nothing may block adding one: names and settings all come from an `environment` parameter. Meanwhile:
   - Local development uses a local store, never production data (tech-stack §8).
   - **The simulator reports as a separate simulated vessel** (`vesselId` `sim`, X7). Its data is always Private, never appears in public pages or stats, and can be deleted in one go. Alarms it raises are marked **[SIM]** on the phones, so nobody mistakes them for the real boat.

## 2. Phases at a glance

| Phase | Name | Main requirements | Milestone when done |
|---|---|---|---|
| **0** | Foundations | Q8, Q11 | **M0: The skeleton runs locally and in production** (on its default Azure address). Trials answered. |
| **1** | Public face | D1–D4, L1–L7, L10–L12, Q7, Q9 (themes), Q10 (domain, HTTPS), Q13–Q17 | **M1: The landing page is live at sailingnasha.com.** |
| **2** | Accounts and publishing | A1–A7, A9, A10, B1–B7, F2, F3, F7, S7, X4, Q3, Q5 (users and roles), Q10 (email), LP16 (no-reply address and contact form only) | **M2: Public launch.** Editors publish posts and journal entries, and readers can subscribe. |
| **3** | Logbook | P1–P4, P6, P7, F1, F4–F6, M1, M3–M6, X1–X3, X5 | **M3: Projects, maintenance, equipment and documents are tracked,** exportable, and backed up outside Azure. |
| **4a** | Boat link and location | T1–T5, T8–T11, M2, Q5 (devices, privacy zones), Q12 (simulator), S1–S6, S10, S11, P5 | **M4a: The simulated boat checks in with its Entra token (decision #32).** Passages are built, engine hours arrive automatically, and the public location shows regions only. |
| **4b** | Stats and timelapse | S8, S9, L8, L9, Q9 (the five boat sections) | **M4b: The season timelapse is on the landing page.** |
| **5** | Alarms and commands | N1–N12 (including N4a), T6, T7, A8, Q6 | **M5: Alarms are trusted.** Every alarm scenario passes end to end in production against the simulated vessel, and the weekly test alarm reaches both phones. |
| **6** | Crew and cameras | CR1–CR7, C1–C8, C10 | **M6: First crew member onboarded through the site; first public live stream.** |
| Later | Later phases | LP1–LP16, C9 | Picked one at a time, after M6. |

Every core requirement ID (sections 2–12 of the requirements) appears in a phase above, or in §1 point 6 if it applies throughout.
- Three are split across phases, with the part noted in brackets: Q5, Q9 and Q10.
- Q12's simulator is in Phase 4a; its separate test environment is deferred (decision #26).
- Two more grow in later phases: the dashboard (P3) gets boat status in 4a and active alarms in 5, and the export (X1) gets GPX tracks in 4a.

## 3. What "done" means for every feature

A feature is done only when all of these hold:

- `scripts/check.sh` passes at the repo root: everything CI checks, end-to-end tests included ([dev-setup §4](../guides/dev-setup.md#4-tests-and-checks)).
- **Safety logic** (alarms, the watchdog, escalation, float plans, anchor watch, commands, boat credentials) has xUnit tests for the edge cases listed in [CLAUDE.md](../../.claude/CLAUDE.md#safety-critical-code).
- **Every new endpoint checks its area's roles on the server** (A5, decision #36), and has a test that a role outside the list can't read or edit it.
- Anything shown publicly has been checked against the location-privacy rules (S2–S6, S11) and photo-location stripping (S7).
- New pages pass the axe-core check and work with a keyboard (Q13), **in both the light and the dark theme** (decision #25).
- It works locally through NashaWeb, and, if it depends on Azure, in production (there's no test environment yet, decision #26).
- The docs in `docs/` are updated, and the status section in [docs/README.md](../README.md) says what changed.

## 4. Phase 0: Foundations

Phase 0 has three parts. **0a** needs no Azure resources. **0b** and **0c** create resources, and **Claude asks Navin before creating any of them.**

### 0a. Solution skeleton (local only)

Goal: the paisa layout ([tech-stack §2](../architecture/tech-stack.md#2-repository-layout)) exists, builds and runs, with no features yet.

- [x] **Root files:** `global.json` (pins the .NET 11 SDK and `Azure.Functions.Sdk` 1.1.0), `Common.targets` (output to `Build/`), `Directory.Packages.props` (central package versions), `Nasha.sln`, `.editorconfig`.
- [x] **`Libs/NashaLib`:** the folders `Domain/`, `Storage/`, `Notify/`, `Boat/`, `Commands/`. The shared basics: `Result<T>`, an injected clock (`TimeProvider`), and `Visibility` (Public, Crew, Private, defaulting to Private).
- [x] **`Libs/NashaApi`:** one operation, `GET /api/health`, written once and independent of the host.
- [x] **`Apps/NashaWeb`:** an ASP.NET Core host on port 7180. It serves `Webs/NashaSite/dist` and `/api/health`. It has the environment guard: it **refuses to start** if it's pointed at production settings (design rule 2).
- [x] **`Apps/NashaApp`:** a CLI with a `version` verb and the `--env` guard (production needs `--env prod`, Navin's Azure sign-in and a confirmation).
- [ ] **`Webs/NashaFn`:** a Functions app (.NET 11 isolated) with an HTTP trigger for `/api/health` that calls NashaApi. It must run with `func start`.
  *Builds and its function metadata is correct; `func start` not yet verified, because the sandbox blocks `func` from listening.*
- [x] **`Webs/NashaSite`:** Astro (static output) with React, Tailwind and strict TypeScript. pnpm is pinned with `packageManager`. One placeholder page using the page-4 colours (navy, teal). `pnpm dev` forwards `/api` to 7180.
- [x] **`Tests/NashaLib.Tests`:** xUnit, with a first `*Facts.cs` covering `Result<T>` and the default visibility. **Site:** Vitest, with tests next to the code (`src/**/*.test.ts`), with one test.
- [x] **`.vscode/`:** build tasks, launch configurations for NashaWeb, NashaApp and NashaFn, and recommended extensions.
- [ ] **CI:** a GitHub Actions workflow on every push to `main`: .NET build and test, site build and test, `dotnet format --verify-no-changes`, ESLint, and gitleaks. Dependabot for NuGet, npm and Actions. *Written; green once pushed.*
- [x] **Docs:** `guides/dev-setup.md` (setting up a new machine and running the project locally).

**Done when:** all four build and test commands pass. `http://localhost:7180` shows the placeholder page, and `/api/health` answers from both NashaWeb and `func start`. CI is green on `main`.

### 0b. Trials

The seven trials are listed in [tech-stack §10](../architecture/tech-stack.md#10-trials-to-run-first). Each runs on the real resources in `svnasha-rg` (decisions #24, #28 and #29), with no separate `-spike` copies. Results go in [trials.md](trials.md), and anything that changes a choice gets a decision-log entry.

| Order | Trial | Needed before | Answers open question |
|---|---|---|---|
| 1 | **Boat sign-in with Entra client credentials** through the site's `/api` (decision #32; replaced mutual TLS) | Phase 0c (decides the boat's token header) | Q-1 |
| 2 | **Static Web Apps + Flex + Entra External ID** sign-in (email code, decision #34), roles | Phase 0c | Q-7 |
| 3 | **Magick.NET with HEIC** on Flex Linux: does it run, package size, cold start (on hold for note photos: decision #58 moves resizing and HEIC conversion to the browser) | Phase 2 | — |
| 4 | **Cosmos DB free tier:** full-text search, and how much telemetry it can take | Phase 3 (search, P7) and Phase 4a (sets how often the boat checks in) | — |
| 5 | **Astro rebuild on publish,** with private content kept out of every build | Phase 2 | — |
| 6 | **Map tiles:** PMTiles on Blob compared with MapTiler and Azure Maps | Phase 4a | Q-9 |
| 7 | **Place names from our own map tiles:** read the PMTiles by byte range from C# and see what the tiles name (open items #6 and #70) | the region name on Where we are, stay names and the stay kind detector | D2 |

*(Q-n refers to item n in [requirements §15](../product/requirements.md#15-open-questions-and-items-to-verify).)*

Trials 1 and 2 shape the architecture, so they run first. The others can run later, just before the phase that needs them.

### 0c. Architecture and the production environment

- [x] **`architecture/architecture.md`:** the components, data flows, Cosmos DB containers and partition keys, the security model (roles, visibility, certificates), and the **boat check-in contract** (T2–T6), written as the contract the gateway must meet. Uses the trial results.
- [ ] **Bicep for production** (in `svnasha-rg`, `sub-free`, East US 2; `svnasha-swa`, `svnasha-fn` and the other names in [tech-stack §6](../architecture/tech-stack.md#6-azure-layout), tagged `env=prod`). An `environment` parameter derives all names, so a test environment can be added later with no template changes (decision #26).
  - Resources: Storage, the Functions app (Flex), Static Web Apps (Standard), Cosmos DB (free tier), Key Vault, Application Insights with Log Analytics, and the Event Grid system topic for blob events.
  - Managed identity everywhere; no keys.
- [ ] **DNS:** a Bicep module scoped to `sub-paid`, ready for Phase 1's `sailingnasha.com` and `www` records. The deployment identity gets DNS Zone Contributor on that zone only.
- [ ] **Deployment:** GitHub OIDC federated credentials (no secrets in GitHub).
  - A workflow that deploys the app to production on every push to `main` that passes CI.
  - Bicep changes run a `what-if` preview and wait for Navin's approval in a GitHub environment.
- [ ] **Billing safeguards (Q11):** budget alerts in Bicep, plus an outside uptime check that alerts through Pushover.
- [x] **Runbook:** `runbooks/deploy.md`.
- [ ] **Anonymous endpoints:** decide what `/api/health` returns publicly before the first deploy. Today it includes the version (the build time) and the environment; low risk, but trimming it to `status` is a one-line change.

**Done when (M0):**
- The static web app's default `*.azurestaticapps.net` address serves the placeholder page, and `/api/health` answers from the Flex app through Static Web Apps.
- A push to `main` deploys the app with no manual steps.
- Budget alerts exist.
- A Bicep `what-if` against the deployed group shows no unexpected changes, and deploying with `environment=test` as a dry run (`what-if` only, nothing created) produces correctly suffixed names.

## 5. Phases 1–6

### Phase 1: Public face

- The custom domain on the production static web app: DNS records through the `sub-paid` module.
- The brand from page 4 as design tokens (D1), the wordmark and emblem (D4), and the site icon.
- The landing page: the name's story, the meanings in their scripts and the agreed order, the photos, the Crew section with Irish and Saoirse, the hero photo or video, and the footer (L1–L7, L10–L12).
- Light and dark themes (Q9), phone layouts (Q7), accessibility (Q13), image sizes and formats (Q14), sitemap and link previews (Q15), privacy-respecting analytics (Q16), and the privacy policy (Q17).
- The L8 timelapse and L9 stats bar appear with placeholder values (§1 point 5) until Phases 4a and 4b provide real data. The L11 posts grid arrives with Phase 2.

**Done when (M1):** `https://sailingnasha.com` and `www` serve the landing page over HTTPS, and Lighthouse and axe-core pass.

### Phase 2: Accounts and publishing

- Sign-in through Entra External ID, roles (email code only, decision #34), recovery, sessions and the backup owner account (A1–A7, A9). Development sign-in in NashaWeb (fails closed outside development).
- Area visibility by role enforced on every request (A5, decision #36), and consent records for people shown publicly (A10).
- The audit log (X4) starts here.
- Blog, journal, categories, series, RSS, drafts, scheduling, autosave, holding a post until after departure (B1–B3, B5–B7). The rebuild on publish (trial 5).
- Email sign-up with confirmation and one-click unsubscribe (B4, Q17). Email sending from the domain with SPF, DKIM and DMARC (Q10), a no-reply address and a contact form (LP16).
- Photo upload from phones: direct to storage, resumable, HEIC converted, thumbnails, and photo location removed from Public and Crew photos (F2, F3, F7, S7). Project-note photos and PDFs follow decision #58 instead:
  - The browser shrinks and re-encodes.
  - The API issues SAS links and checks the upload (no blob trigger).
  - The backend is built, the upload page is not.
- Admin screens for users and roles (Q5). Time zones (Q3) per user.

**Done when (M2):**
- An editor signs in, publishes a post with iPhone photos, and it appears publicly within a few minutes with no location data in the photos.
- A Private post can't be read by any route without permission (tested).
- Subscribers get the email.

### Phase 3: Logbook

**Order change (decision #37):** Phase 3 starts before Phase 2, as soon as sign-in and roles work.

Slice 1 is:
- Projects, tasks, project notes as a dated log (decision #40) and the dashboard's project panels (P1 without attachments, P2, part of P3).
- Area role checks (A5, decision #36).
- The audit log (X4, in the immutable `audit` blob container, decision #38).
- The Cosmos `logbook` container and the generated API client.

Slice 2 adds attachments and photos (F2, F3, F7, S7), **including note attachments**: photos and PDF documents on each note, with receipts and invoices in the Money area (decision #40); slice 1 defines their records and refuses them.
The rest of Phase 3 and Phase 2 follow.

**Slice 1 contract (written first, 2026-12-08; notes added the same day, decision #40):**
- The records, area rules, `ILogbookStore` and `IAuditLog` with in-memory versions.
- The request and response records and routes, the NashaWeb mapping.
- The committed OpenAPI snapshot with its generated TypeScript types ([architecture §8](../architecture/architecture.md#8-logbook-api-p1p3-decision-37)).

Then three streams in parallel:
- **A** the operations (`LogbookApi`, `LogbookRules`) and the NashaFn functions, with a role test for every endpoint.
- **B** the Cosmos store, the write-once audit log and their Bicep (what-if and Navin's approval before anything is created).
- **C** the `/logbook` pages, the dashboard panels and the sign-out link, from the generated client.

- Projects and tasks, the dashboard, the maintenance log, the ship's log, search (P1–P4, P6, P7). The dashboard's boat-status panel shows placeholder values (§1 point 5) until Phase 4a, and the alarm panel arrives in Phase 5.
- Documents, the equipment register, expiry reminders, "The Boat" page (F1, F4–F6).
- Maintenance schedules by date or engine hours, per engine, the templates and the Lagoon 42 inspection list (M1, M3–M6). **Engine hours are entered by hand** until Phase 4a reads them from Signal K (M2).
- Reminders go by email and by Pushover at normal priority to Navin and Shannon (N2's everyday updates). This is the start of the delivery code that Phase 5's alarms build on.
- Export in open formats, the printable logbook and sale package, tested backups, and backups outside Azure (X1–X3, X5). GPX tracks join the export in Phase 4a.

**Done when (M3):**
- A maintenance item due by engine hours (entered by hand) shows as due on the dashboard and sends a reminder, and so does a document nearing its expiry date.
- An equipment item shows "everything ever done to it" across projects, maintenance and documents.
- A full export restores into an empty local store.
- The off-Azure backup runs on its own schedule.

### Phase 4a: Boat link and location

- Device app registrations and `NashaApp device add/revoke`. Token checks on every check-in (T3), with warnings before expiry (T9).
- The check-in endpoint (T2), Signal K deltas (T4), late and duplicate data (T5), choosing what's recorded (T10), keeping raw data for a limited time (T8), history charts with notes (T11).
- `NashaApp simulate`, replaying recorded Signal K data (Q12).
- Passages built automatically, with names, statistics and trip summaries (P5). GPX export of tracks (X1).
- Engine hours read from Signal K for each engine, feeding the maintenance schedules (M2).
- Switch every screen from `PlaceholderBoatData` to the real data source, and remove the "Sample data" labels.
- Public location as regions, hysteresis, release after departure, privacy zones, the owner override, the AIS reminder, share links (S1–S6, S10, S11). Admin screens for devices and privacy zones (Q5).

**Done when (M4a):**
- The simulator checks in to production with its Entra token, as the **simulated vessel** (§1 point 7).
- A removed device is refused.
- A replayed passage appears in the passage log, and simulated engine hours make a maintenance item fall due.
- The public page shows only a region, and tests prove that the exact position never leaks while at anchor or inside a privacy zone.

### Phase 4b: Stats and timelapse

- Lifetime stats and stays detected from the track (S8), the stats bar (L9).
- The timelapse with simplified tracks computed in advance (S9), and the season timelapse on the landing page (L8).
- The five boat sections: Live, Journal, Logs, Stats, Timelapse (Q9).

**Done when (M4b):** a simulated season replays smoothly on a phone, and the public replay follows the privacy rules (delayed, privacy zones trimmed, never the current anchorage).

### Phase 5: Alarms and commands

- Pushover to both phones with emergency priority, built on Phase 3's delivery code, and pluggable delivery (N1–N3).
- The alarm types, context-aware rules, severity, hysteresis, acknowledgement, escalation and quiet hours (N4, N4a, N5). Alarms raised on the boat passed on (N6). Both alarm paths (N7). Offline on purpose (N8).
- Float plans and the Lookout role (N9, A8). Named-storm watch (N10). The weekly end-to-end test alarm (N11). The emergency information page (N12).
- Commands to the boat with expiry, an ID so repeating has no effect, and the audit log (T6). Wanted state compared with reported state (T7).
- Monitoring of the site itself (Q6).

**Done when (M5):**
- Each alarm type has a simulator scenario (for example anchor drag, boat gone silent, bilge running too often).
- Each one passes end to end in production against the simulated vessel: Pushover reaches both phones, escalation fires when nobody acknowledges, and an alarm that can't be delivered raises its own alarm.
- The weekly test alarm has run and been acknowledged.

### Phase 6: Crew and cameras

- The "Sailing with us" pages, the application form, onboarding, signed documents with PDFs, encrypted crew data that's deleted automatically, crew feeding float plans and the emergency page (CR1–CR6).
  **The maritime lawyer's review (CR7) happens before the first real crew member signs.**
- Cameras with modes, mode changes taking effect within seconds, the relay for Crew and Private streams, YouTube Live for Public, snapshots, automatic shut-off and limits (C1–C8, C10).

**Done when (M6):** a test crew member goes through every onboarding step, and their Crew access starts and ends on the right dates. Switching a camera from Public to Private cuts off public viewers and ends the YouTube broadcast.

## 6. Decisions and inputs needed, and when

| Needed from Navin | Needed by | Notes |
|---|---|---|
| Shannon's vector files and full-resolution photos (D4, L5) | Phase 1 | Work can start with images from the PDF |
| Native-speaker check of the Arabic meaning (L4) | M1 | Q-5 |
| Repository LICENSE (currently MIT) | Before the repo is shared or made public | It also holds Shannon's designs and personal photos |
| Email service (Azure Communication Services or an alternative) | Phase 2 | Q-10 |
| How coarse public regions are, and the delay after departure (S2, S3) | Phase 4a | Q-2 |
| Pushover: does emergency priority break through iPhone silent mode? | Phase 5 | Q-6 |
| The third escalation contact and the float-plan shore contact (N5, N9) | Phase 5 | Q-8 |
| Where the off-Azure backups go (X5) | Phase 3 | Q-13 |
| Video service, number of cameras, Starlink plan, YouTube channel (C1–C10) | Phase 6 | Q-11 |
| Maritime lawyer for the waiver and crew agreement (CR7) | Before the first real crew member signs | |

## 7. Working in parallel

Inside each phase, work is split between agents running in parallel, with small work and the shared contracts done in the main session. The streams for every phase and the rules agents follow are in [parallel-work.md](parallel-work.md).

## 8. Keeping this plan current

- Tick off Phase 0 tasks here as they're done. When a phase starts, it gets its own task list in this doc, the same way as Phase 0.
- When the order of phases changes, add a decision-log entry and update §2.
- The status section of [docs/README.md](../README.md) points to the phase in progress.
