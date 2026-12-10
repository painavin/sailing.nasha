# SV Nasha documentation

This is the table of contents for every project document. **Add new documents here** when you create them.

## Current status and next steps
*Last updated 2026-12-09. Update this section at the end of each working session.*

**Note text optional with an attachment (decision #68, 2026-12-09, built in a worktree, not deployed):** a project note may have empty text when it has a photo, PDF or link; `filesFollow` on note create; empty notes are deleted when their only pending file goes. See architecture §8.

**Slow first logbook load (2026-12-09, fix built in a worktree, not deployed):** production measured 8.3-9.4 s per call on a fresh instance (warm dashboard 2.1 s); Cosmos itself was fast (1-3 ms server side, ~107 RU for a whole load, no 429s), so the cost is the client's first use. Fixed in code by a host-start warm-up and by running the dashboard's and list's independent reads together; the remaining cold start of the instance is an infra choice (always-ready instance), see [architecture §3.2](architecture/architecture.md). **HTTP 500s:** over 30 days the functions logged one real 500 (2026-12-09 17:12, dashboard, a stored project row whose status was the old value `Active`) and five 499s from cold starts (host `Timed out waiting for the function start call`, 15-16 s); none in the 45 minutes before Navin's latest 500, so that one was answered before the worker (host start or the Static Web Apps proxy). An unhandled exception now returns a fixed 500 with a trace id and no internals (`UnhandledFailure`, `UnhandledFailureMiddleware`; the middleware is not exercised locally). **Confirm after deploy** by reloading `/logbook/` after idle and comparing the three request durations in Application Insights.

**Live:** **https://www.sailingnasha.com** (the bare domain redirects to it): the Phase 1 landing page in light and dark, on `svnasha-swa` (Standard), linked to the API on `svnasha-fn` (footer shows "API: ok").

**Sign-in live (2026-12-08):** Entra External ID tenant `svnasha`, email one-time code only (decision #34), roles as **Entra app roles** on `svnasha-web` (decision #35). Navin is signed in as **Owner**. Trial 2 results, the real claim shape and how to invite someone (a short sign-up window, not the admin center) are in [plan/trials.md, T2 results](plan/trials.md#t2-results). CI proves after every API publish that a forged identity is refused (`scripts/check-live-auth.sh`). **Sign-in loop fixed (2026-12-08):** Static Web Apps sends `globalHeaders` on its own sign-in redirects, and the old `public, max-age=300` let the browser replay a 302 and loop sign-in until a 500; the global `Cache-Control` is now `no-cache`, kept so by `swa-config.test.ts` and checked live by `scripts/check-live-auth.sh` ([site plumbing §3](architecture/site-plumbing.md)).

**Former crew (decision #63, 2026-12-09):** a person who leaves keeps their name (and privately their email) on their tasks, projects and notes: their `person` record is never deleted. Since decision #66, `users remove --apply` also retires them in the same run (after the Entra delete, behind the typed `prod` guard; `--no-retire` skips it). `NashaApp logbook retire-person` marks them former (`LeftAt`): not offered for new assignments (a 400 if tried; editing other fields of existing work is fine), shown as "Name (former)" in the site; `--erase` blanks name and email for someone who asks, keeping ids and history; `logbook people` lists them; a returning sign-in clears "former". Built and tested locally (Sqlite); **not run on production**: [guide](guides/import-projects.md#retiring-a-person-logbook-retire-person-and-logbook-people), [runbook](runbooks/users.md#5-removing-people).

**Guest and Lookout (decision #61, 2026-12-09, built and tested in a worktree, not deployed):** a signed-in person with no role is a **Guest** (the public's rights; the roles function answers `guest`, `/account/` says "Thanks for signing up...", `users` shows Guest instead of NO ROLE), and `ShoreContact` is renamed **`Lookout`** (code, site, CLI, docs). **Navin's order:** (1) deploy the code, (2) `pwsh Infra/entra/Set-AssignmentRequired.ps1` (dry run, then `-Apply`) to turn "assignment required" off on `svnasha-web`, (3) `pwsh Infra/entra/Rename-ShoreContactRole.ps1` (dry run, then `-Apply`) to rename the Entra app role; neither script has been run ([users runbook](runbooks/users.md)). `NashaApp users` now shows the operator's own name and address unmasked on the `Tenant:` line.

**Guest landing (decision #65, 2026-12-09, built in a worktree, not deployed):** after signing in, a Guest goes to the home page (a client-side `location.replace("/")` on arrival; the sign-up email link is now `.../.auth/login/entra?post_login_redirect_uri=/account/%3Ffrom%3Dsignin`; the 403 override is a 302 to `/`; the menu shows "Guest: private areas need a role from Navin."). `users list` shows `guest`, the tenant administrator as `admin (tenant)`, and `login.live.com` as `microsoft`. **Navin's order:** deploy first, then `pwsh Infra/entra/Set-AssignmentRequired.ps1` (dry run, `-Apply`), so a no-role sign-up lands as a Guest instead of Entra's AADSTS50105 page. [Site design §7.3a](architecture/site-design.md#73a-the-account-page-for-a-guest), [users runbook](runbooks/users.md).

**People (2026-12-09, not yet run live):** `NashaApp users <verb>` manages the site's people in the svnasha tenant with your own Azure CLI login (invite with an emailed sign-up link, then `users finish` gives the role and closes sign-up, decision #59; roles, remove): [runbook](runbooks/users.md), decision #55. Needs the one-time email sender role ([runbook §2.3](runbooks/users.md#23-the-email-sender-role-one-time-needs-navins-approval)).

**Note attachments in the site (2026-12-09):** one **Attach** control on the note form (photo, PDF, link), browser-side photo shrinking with EXIF/GPS dropped, one-at-a-time uploads with block upload for large PDFs, the photo grid and viewer, PDF rows, autolinked addresses and the 12-item fold ([site-design §8](architecture/site-design.md), decision #60). Tested end to end against NashaWeb Local; **not yet tried** against real Azure storage (CORS, block upload, SAS expiry), real phone photos or HEIC. Needs the blob CORS rule from decision #58 deployed before it works on the live site.

**Before pushing:** `scripts/check.sh` runs everything CI runs, end-to-end tests included ([dev-setup §4](guides/dev-setup.md#4-tests-and-checks)); inside the Claude sandbox, `scripts/check.sh --skip-e2e`.

**Trial 1 prepared, not run:** boat sign-in with Entra client credentials (decision #32). Needs Navin's approval for `svnasha-api` (with the `idtyp` optional claim) and `svnasha-boat-gateway` in the workforce tenant, plus the three `Nasha__Boat__*` settings ([trials §1](plan/trials.md)).

**Merging two sign-ins of one person (decision #62, 2026-12-09):** `NashaApp logbook reassign-person --from --to [--include-authors] [--retire-from] [--apply]` moves projects' and tasks' `assignedTo` (and, with the flag, authorship) from the old object id to the new, retires the old person document and leaves updated times alone; built and tested locally on Sqlite, **not yet run in production**. Order and commands are in the [import guide](guides/import-projects.md#moving-one-persons-work-to-another-sign-in-logbook-reassign-person): dry run, apply, `logbook verify`, then `users remove` of the old account.

**Faster Back to the logbook (decision #51, 2026-12-09):** `/logbook*` is `private, no-cache` (was `no-store`) so the browser can restore it from the back/forward cache, and the landing page remembers its list and settings in the tab (5 and 30 minutes, role-scoped, cleared on sign-out and after any edit) and restores the saved place in one request. Not measured on the live site yet: compare Back in DevTools before and after the next publish ([site-design §8](architecture/site-design.md)).

**API timing (decision #71, 2026-12-09, built in a worktree, not deployed):** every Functions HTTP call gets a `Server-Timing` header and, when slow or the first of its process, a structured log line; Cosmos and Blob calls become Application Insights dependencies; host start is logged. Queries: [reading API timing](runbooks/api-timing.md). After the first deploy, run the checks in its §6.

**Photos and PDFs on project notes, backend (decision #58, slice 2b, 2026-12-09):** the server side is built and tested, the upload page is not (a UI prototype awaits Navin's approval). The browser will shrink photos under 1 MB and re-encode them (no EXIF, no server image processing, no originals kept, no Event Grid trigger); the API issues short-lived write-only user-delegation SAS links for a server-named blob in the private `media` container, checks the upload on `complete` (size and magic number) and serves reads through short-lived read-only links. Where and when a photo was taken (`capture`) is returned to Owner and Editors only. A note holds up to **1000** attachments (it was 10; links share the count). Local dev and curl work without Azure (NashaWeb's Local-only `/api/local-media`), and `NashaApp logbook clean-pending` removes stale Pending uploads ([architecture §3.2 and §8](architecture/architecture.md), [dev-setup](guides/dev-setup.md#photos-and-pdfs-locally-decision-58), [import guide](guides/import-projects.md#cleaning-unfinished-uploads-logbook-clean-pending)). **Needs Navin before it works in Azure:** approve and deploy the `media` container and blob CORS rule (what-if shows exactly those two changes, no role or setting) before publishing the API: [deploy runbook §4.1](runbooks/deploy.md). Not proven: a real SAS link, the CORS rule and a browser's block upload and resume, which only Azure can show. Run in worktree only: not merged or deployed.

**Links on project notes (decision #57, slice 2a, 2026-12-09):** a note can carry links, the first attachment kind: https only, never fetched by the server, and YouTube links play only after a click through `youtube-nocookie.com` (the CSP gains `frame-src https://www.youtube-nocookie.com` in both halves). Photos and PDFs share the same attachment list (decision #58). Run in worktree only: not yet merged, deployed or checked on Static Web Apps (the CSP header half is only exercised live).

**Testing retired, InProgress is now Active (decision #54, 2026-12-09):** project statuses are Planned, Active, Blocked, Complete, Cancelled; the compatibility window was removed once `NashaApp logbook migrate-statuses --apply` had run on production and found nothing left (decision #56), so a stored `InProgress`, `Testing` or unknown status now fails loudly on read. The `migrate-statuses` and `carry-over-costs` verbs stay for local databases and restores ([import guide](guides/import-projects.md)). `NashaApp logbook verify` is a read-only consistency report (8 checks) to run after each migration.

**Project owner and task checkbox (decision #49, 2026-12-09):** projects have `assignedTo`, new projects and tasks start on the signed-in person (`currentAssignee`), the task mark is a checkbox for Editor and Owner, and `import projects --assign-owners` backfills owners. Not yet run in production: the backfill is Navin's to run (dry run first).

**Project tracking (decision #37), slice 1:** the **shared contract is written** (2026-12-08): records, area rules, `ILogbookStore`/`IAuditLog` with in-memory versions, routes and request/response records, the NashaWeb mapping, and the OpenAPI snapshot with generated TypeScript types ([architecture §8](architecture/architecture.md#8-logbook-api-p1p3-decision-37)). **Notes became a dated log (decision #40, same day):** `ProjectNote` entries with server-set `recordedAt`, author names from the assignees' object ids (set in app settings, never committed), four note routes, and attachment records whose upload is slice 2 (slice 1 refuses them); receipts and invoices are Money. Found: Cosmos batches hold at most 100 operations, so project delete can't be one batch (stream B, §8). **Next:** streams A (operations and NashaFn), B (Cosmos store, write-once audit log, Bicep with a what-if for Navin) and C (`/logbook` pages) in parallel; Navin is picking one of three UI prototypes (`design/prototypes/projects/`).

**Streams A, B and C merged (integration worktree, 2026-12-08):** the logbook API, the Cosmos store and audit blob, and the tabbed site with the logbook pages. **The people list is built from sign-ins (decision #43)**, not Entra Graph (it needs a premium add-on): `RolesApi` records each sign-in, and roles are as fresh as the last sign-in ([architecture §8](architecture/architecture.md#8-logbook-api-p1p3-decision-37)). Not yet built: a person editing their display name, and an Owner view of who has signed in.

**Projects page is one list again (decision #46, 2026-12-08):** the stacked sections of decision #44 changed the approved prototype D without approval and are withdrawn. The landing page is one list pane: the count tiles (pressable, second click clears) pick its set (the Show select was removed, and a Cancelled tile added, by decision #53), with Tasks for, sorting and the URL state as approved, and it never loads every project. `GET projects?view=` pages each set with an exact `total` that equals its tile's count; `?section=` stays for compatibility. The paging, exact counts, cursors and one-query-per-page store reads of #44 stand. No Bicep change is needed. Details: [architecture §8](architecture/architecture.md#8-logbook-api-p1p3-decision-37), [site-design §8](architecture/site-design.md#8-logbook-pages-p1p3-decisions-3641).

**Local SQLite store (decision #48, 2026-12-09):** set `Nasha__Storage__Provider=Sqlite` (Local only) and NashaWeb and NashaApp share `.local/nasha.db`, running the Cosmos store logic on SQLite; `import projects --env local --apply` seeds it. Default Local stays in memory. How to run, seed and wipe it, with PowerShell equivalents, and what it can't prove: [dev-setup §3](guides/dev-setup.md#local-data-in-sqlite-decision-48).

**Still open with Navin:** trial 2 tests 3, 5, 8b and 9 (need a second test email); test 6 (session length, started 2026-12-08 13:40 UTC); the secret-rotation reminder for 2027-05-06; which other items from the standard-offerings review to adopt (backups as configuration, Astro blog tooling, geometry libraries, ACS suppression lists, Cosmos full-text search, App Insights page views, an availability-test alarm path); the LICENSE; whether `/api/health` shows only the status.

**Done**
- Requirements collected: [product/requirements.md](product/requirements.md) (DRAFT, about 140 requirements with IDs).
- Technology proposal: [architecture/tech-stack.md](architecture/tech-stack.md) (DRAFT).
- Decision log started: [decisions/README.md](decisions/README.md) (decisions #1–29).
- Docs reorganised. Shannon's PDF copied to `design/concepts/`.
- Project rules for Claude Code written: [`.claude/CLAUDE.md`](../.claude/CLAUDE.md), adapted from paisa.
- MCP connectors **working** (checked 2026-12-07): `microsoft-learn` and `playwright` in `.mcp.json`, and `azure` in local scope, read-only. VS Code launches Claude through `~/.local/bin/claude-vscode-wrapper`, which supports the latest extension.
- Mac cleaned up: one Claude Code installation (Homebrew), the Xcode leftovers removed, and stale lines removed from `~/.zshrc`.
- First commit pushed to `main` on 2026-12-07 (docs, CLAUDE.md, `.mcp.json`, `.claude/apple/`, `.gitignore`, `.nvmrc`, Shannon's PDF).
- Execution plan drafted: [plan/plan.md](plan/plan.md) (DRAFT): phases 0–6, milestones M0–M6, what counts as done, and the Phase 0 task list. Order (decision #23): public face → accounts and publishing → **logbook** → boat link → stats and timelapse → alarms → crew and cameras, with placeholder boat data until live data arrives.

**Next steps**
1. Navin reviews the requirements and tech-stack drafts.
2. ~~Pending proposals~~: decided 2026-12-07. Node 24 and Astro with React islands for the front end, and **C# on .NET 11 (isolated worker)** for the back end (decision log #17–19).
3. ✅ First commit, on `main` (decision #22). Still to decide: the **LICENSE** (currently MIT), because the repo also holds Shannon's designs and personal photos.
4. Navin reviews [plan/plan.md](plan/plan.md).
5. ✅ **Phase 0a: solution skeleton (2026-12-07)**, by three agents in parallel, then System.CommandLine (decision #27) and paisa-style date versions. 105 .NET tests and 10 site tests pass; NashaWeb serves the site and `/api/health` on **port 7180** (7080 is held by Claude Code), checked in light and dark with Playwright; an independent review found no serious problems. **Still open:** `func start` for NashaFn (needs an allowlist entry).
6. **Next:** `architecture/architecture.md` (components, data model, security model, the boat check-in contract).
7. Then the first production Bicep (the Phase 0c resources in [tech-stack §6](architecture/tech-stack.md#6-azure-layout), names per decision #29), with trials 1–2 run on those real resources. **Navin approves the `what-if` preview before anything is created.**

**Tool setup** (done step by step, 2026-12-07)
- ✅ Node 24.23.0 through nvm, pinned in `.nvmrc`. pnpm 12.26.0 through corepack.
- ✅ Bicep CLI 0.49.2 (`~/.azure/bin/bicep`, used by `az deployment`).
- ⏸ Command Line Tools: **deferred** (2026-12-07). Software Update offers none for the seed build, and the project doesn't strictly need them (.NET and the front-end packages ship prebuilt binaries). Install them only if a native npm build or a Homebrew source build fails.
- Note: downloads from this Mac often fail on the first try and succeed when retried (pnpm, Bicep).

**Waiting on Navin, outside the project**
- Install the Command Line Tools (`xcode-select --install`, or the download that matches the seed build). The current `/Library/Developer/CommandLineTools` holds only an SDK.
- Rotate the Azure Storage key that's in plain text on line 1 of `~/.zshrc`, and move it out of that file.
- Get Shannon's vector design files (D4) and full-resolution photos (L5).
- Add domains to the Claude Code allowlist as they're needed (see [tech-stack §9](architecture/tech-stack.md#9-claude-code-setup)).

## How the docs are organised

| Folder | What goes in it |
|---|---|
| [`product/`](product/) | **What** we're building and why: requirements, user-facing behaviour |
| [`architecture/`](architecture/) | **How** it's built: technology, components, data model, security, contracts with the boat |
| [`decisions/`](decisions/) | **Decision log**: what was decided, when, and why, including the options we rejected |
| [`plan/`](plan/) | **When**: the execution plan, phases and milestones, and trial results |
| [`guides/`](guides/) | **How to work on it**: developer setup, conventions, testing |
| [`runbooks/`](runbooks/) | **How to operate it**: deploying, rotating certificates, what to do when alarms fail |

**Conventions**
- Every document starts with a **Status** line: `DRAFT`, `IN REVIEW`, `APPROVED` or `SUPERSEDED`, plus the date it was last updated.
- Requirements have **IDs** (for example `S2`, `T6`, `CR4`). Other docs cite these IDs rather than repeating the text.
- Significant decisions get an entry in the [decision log](decisions/README.md) as soon as they're made.
- Link between documents with relative links, so the links work on GitHub and in VS Code.

## Documents

| Document | Status | Summary |
|---|---|---|
| [Requirements](product/requirements.md) | DRAFT | All requirements, with IDs: access, brand, landing page, content, location privacy, logbook, maintenance, alarms, boat link, cameras, crew, data, platform, later phases, open questions |
| [Architecture](architecture/architecture.md) | DRAFT | Components, request flows, the data model (Cosmos containers, blob containers), the security model, and the boat check-in contract |
| [Technology and tools](architecture/tech-stack.md) | DRAFT | The technology stack, repo layout, Azure layout, CI/CD, local development tools, Claude Code setup, trials to run first |
| [Boat data on the site](architecture/boat-data.md) | DRAFT | The front end's `BoatDataSource` contract, the `PlaceholderBoatData` rules ("Sample data", a fictional track far from the boat), and the stats bar and timelapse teaser |
| [Site plumbing](architecture/site-plumbing.md) | DRAFT | Canonical addresses, link previews, sitemap, the Static Web Apps config (CSP, caching, 404), the analytics recommendation (Q16) and the privacy policy page (Q17) |
| [Site design](architecture/site-design.md) | DRAFT | The site's look: colour tokens and their contrast in light and dark, type, the theme switch, interim wordmark and emblem, photos, the header with its tabs and account menu, and the tab pages |
| [Decision log](decisions/README.md) | Live | Decisions made so far, with the reasons |
| [Developer setup](guides/dev-setup.md) | DRAFT | Setting up a Mac from scratch, running NashaWeb, the site, NashaFn and the tests, and what CI checks |
| [Importing the old projects sheet](guides/import-projects.md) | DRAFT | `NashaApp import projects` and the `logbook` verbs (carry-over, migrate-statuses, reassign-person, verify): usage, dry run and `--apply`, idempotence, and the mapping from the sheet to projects and notes (one-off) |
| [Deploying and publishing](runbooks/deploy.md) | DRAFT | Operating the Azure infrastructure: routine Bicep deploys with what-if, rebuilding from nothing (two-pass deploy, email verification, the bare domain), CI's OIDC identity, DNS ownership, rollback, Key Vault and Cosmos recovery, troubleshooting |
| [Managing the people of the site](runbooks/users.md) | DRAFT | `NashaApp users`: status, list, invite (sign-up window plus invitation email), roles, remove, the experimental create; the two Azure CLI logins, the one-time email sender role, safety rules |
| [Reading API timing](runbooks/api-timing.md) | DRAFT | `Server-Timing` header, the `ApiSlow`, `ApiColdStart` and `HostStart` log lines, Cosmos and Blob dependencies, and ready-to-paste KQL (slowest calls, p50/p95, cold starts, restarts, RU per call) |
| [Parallel work with agents](plan/parallel-work.md) | DRAFT | How each phase is split into streams for agents working in parallel, what stays in the main session, and the rules agents follow |
| [Execution plan](plan/plan.md) | DRAFT | Order of work: phases 0–6 with milestones, what counts as done, the Phase 0 task list, and the inputs needed from Navin by phase |
| [Trials](plan/trials.md) | DRAFT | Trial questions, setup, the exact steps to run and the results. Trial 1 (boat sign-in with Entra client credentials through the site's `/api`, decision #32) and trial 2 (sign-in with an External ID email code, roles from Entra app roles, decisions #34 and #35) are prepared, not run |

## Source material
- [Shannon's design concepts](../design/concepts/50%20Nasha%20Exterior%20Graphics.pdf): **page 4 is the chosen design**. Pages 6 and 7 must never be used.
- `design/`: design assets. **Still needed:** Shannon's original vector files (requirement D4) and full-resolution photos (L5). They go in `design/brand/` and `design/photos/`.
