# SV Nasha documentation

This is the table of contents for every project document. **Add new documents here** when you create them.

## Current status and next steps
*Last updated 2026-12-14. Update this section at the end of each working session.*

**Place names and map layers (decision #133, branch `agent/place-names`, not merged):** a Stay stores its country, place name and the place's source (Stays only; a Leg has none); the place is public with the Stay; `GET /api/public/site` has a computed `region` and four display switches for drawing the GeoNames places and the Seamap seamarks on the public and private maps; Settings has "Seamap file in use" and no longer "Default map view" ([place index](guides/place-index.md), [basemap](guides/basemap.md), [public site values](architecture/public-site-values.md)). The new `geonames-<yyyymmdd>.pmtiles` (with `region`) and a `seamap-<yyyymmdd>.pmtiles` must be uploaded and chosen in Settings, then a Rebuild fills the names; the old file has no region.

**What is built today (2026-12-11; merged, not all deployed; the Owner still has to review and deploy):**
- **Processing run:** two steps, the passage log (Legs and Stays) and the lifetime stats, run by the queue handler (the Process and Rebuild buttons queue a request and answer 202, decision #125; the CLI runs its own steps) under one lock ([GPS fix processing §3](architecture/gps-fix-processing.md#3-the-pipeline-end-to-end)). The stats read only the stored Segments ([§7](architecture/gps-fix-processing.md#7-step-2-the-lifetime-stats), [lifetime stats](guides/lifetime-stats.md)). The stored stats keep the old figure until the next stats run after a deploy.
- **Process buttons queue (decision #125, branch `agent/process-via-queue`, not deployed):** Process positions and Rebuild check, record the request on the run record, send one message and answer 202; the queue handler is the only caller of `ProcessRunner` (the CLI runs its own steps); a press has its own message that runs at once; a failed Rebuild is aborted with the poison alert and shown once to the Owner (decision #125); the Process card says "Triggered" and polls the last run about every 5 seconds ([GPS fix processing §3.2](architecture/gps-fix-processing.md#32-the-run-service)).
- **Public passages (decision #103):** `GET /api/public/passages` applies the rules itself on each uncached request, through one narrow source (`IPublicPassageSource`) that returns only the builder's output. There is no stored public record, no stamp, no public processing step and no `tracking public` verb, so a new Leg, a hide or a changed zone, delay or hold-back shows without a run and the list is never blank. A hide shows for visitors within the cache windows ([§6](architecture/gps-fix-processing.md#6-the-public-passages-computed-at-request-time), [public passages](guides/public-passages.md)).
- **Hide a passage (S5 hide half, decision #100):** the Owner can hide any single passage with an eye on its card; the choice is a field on the Leg, applied last by the builder (rules off too). A new or changed Leg that overlaps a hidden one is hidden too; a rebuild also carries it over by Leg id, warns about hidden passages that no longer match; the CLI dry run prints what would be lost and `--apply` accepts it, and the button asks a second confirmation. Hiding hides that passage only (its start and end can show in the neighbours) ([§6.9](architecture/gps-fix-processing.md#69-hiding-a-passage-s5)).
- **Settings export and import (decision #101):** `NashaApp settings export` and `settings import` (dry run unless `--apply`) are built and merged ([admin settings](guides/admin-settings.md)).
- **Private working folder (decision #121, on branch `agent/nasha-data-folder`, not yet merged):** `<repo root>/.nasha-data/` (git-ignored) holds the local database (`localdb/`), the basemap and GeoNames files and settings exports; any `--file` path is accepted for the settings export and import (decision #101).
- **Public site values (decision #104, open item #72 phase 1, built in a worktree, not deployed):** the general plans text of the season card is an Owner setting, served by the anonymous `GET /api/public/site` and cached in the browser; the built pages carry no plans text ([public site values](architecture/public-site-values.md)). The cruising region (`cruisingRegion`) is served the same way and shown on the landing page and the season card; the Where we are heading uses the computed region ([decision #138](decisions/README.md#decision-138)).
- **Alarms and alert people (decision #105, open item #40, merged on the branch `agent/alerts-integration`, built and tested, not deployed, not yet sent to a real phone):** the Pushover client, the secret stores (Key Vault with a set-secret-only role, a local table, memory), the informational email, the test alarm and escalation state machines and the Owner's Test alarm card ([alarm delivery and alert people](architecture/alarm-delivery.md)); each person subscribes from their Account page, the Owner chooses and orders the alert list on the Who is alerted card and sets the write-only token and the subscription address, and a key never leaves the server (same page). Checked together: .NET tests, the site checks and the e2e specs pass, and the three cards were clicked through locally with fake data. Application Insights now drops every dependency's query string, so the Pushover token stays out of telemetry. Not built: real alarm sources, the escalation's wiring, the delivery-failed email, the weekly test timer. Still for Navin: the Pushover dashboard application (web-based, base URL `https://www.sailingnasha.com/`), the token and subscription address in the cards, and the Key Vault role what-if (same page).
- **Stays: kind, eye, public Stays, night counters and one shared Where we are view (decisions #107, #108 and #109, open item #75, integrated and tested on the branch `agent/stay-integration`, not deployed):** every Stay has a kind (Anchor, Mooring, Marina; Marina until the Owner sets it with `PUT /api/tracking/stays/{segmentId}/kind`), the public answer carries the Stays that pass the same rules as the passages ([§6.10](architecture/gps-fix-processing.md#610-stays-in-the-public-answer)), a Stay has its own eye and no speeds, and the three night counters count the stored Stays by kind. The crew and public Where we are pages are one `WhereView` that lists Legs and Stays in time order, with the eye and the kind selector shown to the Owner only ([where we are](guides/where-we-are.md)). **A deploy needs the rebuild step in [the deploy runbook §4.3](runbooks/deploy.md#43-stays-open-item-75-decisions-107-and-108-rebuild-the-passage-log-after-the-publish).**
- **Incremental runs, the rules and the zone from the position (decisions #137 and #118, open items #85 to #87, built on the branch `agent/incremental-passage-log`, not deployed):** there are two ways to run the passage log: Process positions (the queue, the button and the CLI, incremental from the start of the current segment, in chunks that stop a margin before the time budget and are queued or looped on) and Rebuild; late GPS fixes are counted and shown, never reprocessed silently; an open Leg keeps an internal checkpoint of its running totals, so a 45 day passage is not read again at every run (decision #118); a Stay kind change recounts the stats without reading a GPS fix; a Leg or Stay stores the time zone found from its position (GeoTimeZone) and nights count in it; a rule change shows after one Rebuild (no rules version, decision #137) ([GPS fix processing §3.5](architecture/gps-fix-processing.md#35-the-two-ways-to-run-the-queue-budget-and-the-late-signal)). **Simplified (decision #118, 2026-12-12):** a run restarts at the start of the newest segment and a live run may be a few minutes off near a stop or start until a Rebuild; the restart margin, step-back, lease heartbeat and equality proofs are gone, and the checkpoint is an optimisation.
- **Logbook search, backend only (decision #117, requirement P7, built on the branch `agent/logbook-search`, not deployed):** `GET /api/vessels/{vesselId}/logbook/search?q=` returns every project whose own text, tasks and notes together hold all the words ([architecture §8, Search](architecture/architecture.md#search-p7-decision-117)); Money is never searched, note text is never returned, and the route has its own rate limit. The site's search box on `/logbook/` is built on the branch `agent/logbook-search-box` (not deployed; [site design](architecture/site-design.md)): it searches on Enter, in the "All projects" card header.
- **Splitter analyzer, server side (2026-12-13, branch `agent/splitter-analyzer`, local development only, never deployed):** `ISplitTrace` hooks in the splitter (a pure observer, proven to change nothing), a prefix replay (the splitter on the first K accepted GPS fixes against the final run) and threshold overrides with a diff against the stored segments, served as JSON under `/local/splitter/api/` by NashaWeb in Development on Local data, loopback only, database read-only ([guide](guides/splitter-analyzer.md)). The page is phase 2, not built.
- **Shared boundary GPS fix (2026-12-13, decision #126, official until more issues are found, branch `agent/shared-boundary`, not deployed):** a Leg starts at the previous Stay's last GPS fix and ends at the next Stay's first when no gap longer than the gap setting lies between, so the step between them is in the Leg; a Rebuild is needed; the analyzer UI still has to be adapted to the overlapping indexes (open item #109) ([GPS fix processing §5.3](architecture/gps-fix-processing.md#53-the-splitter-legstaysplitter)).
- **Season timelapse (decision #102):** the stats page carries the timelapse card ([timelapse](architecture/timelapse.md)).
- **Not built:** the override text half of S5 ("Somewhere in the Gulf Islands"), the live position feed, the countries counter (it reads 0 and `pending`), and the full public projection with regions. Open work is on [the open items list](plan/open-items.md).


**Settings reference (2026-12-11, built in a worktree, not deployed):**
- [Settings reference](guides/settings-reference.md) lists every setting and its default, generated from the catalog by `NashaApp settings docs`; a unit test fails when it is stale. Link to its anchors instead of restating a default.
- `guides/settings.md` is now [admin-settings.md](guides/admin-settings.md), trimmed to how the system works (with an "Adding a setting" checklist); all links updated.

**One reference for GPS fix processing (2026-12-11, docs only):**
- [GPS fix processing](architecture/gps-fix-processing.md) now owns every rule, setting description and constant on the path from a stored GPS fix to the Legs, Stays, public passages and lifetime stats, who sees what, the known limits and the simplification candidates (observations for Navin, not decisions).
- The passage log, public passages, lifetime stats, Where we are and map component guides, the settings guide, the GPS plan, the architecture route notes and the processing runbook now link to it instead of restating rules and values; defaults and ranges are in the settings reference.
- **Navin:** section 15 of the new page lists simplification candidates to discuss; none is decided.

**Public passages, best-effort boundary (2026-12-11; the stored-record parts are superseded by decision #103):**
- The privacy boundary is best effort: the boat's AIS is public, so the rules stay simple and do not defend against someone combining responses over time.
- Zones are trimmed with real GPS fixes only, and the newest-GPS-fix read starts at the newest UTC day strictly before today, so a GPS fix dated ahead cannot hide the real newest GPS fix.
- Known limits are written down in plain words in [GPS fix processing §11](architecture/gps-fix-processing.md#11-known-limits-and-what-this-protects).
- Details: [public passages](guides/public-passages.md), [lifetime stats](guides/lifetime-stats.md), [passage log](guides/passage-log.md).


**The boat time zone follows the boat (2026-12-15, built on the branch `agent/derived-time-zone`, not deployed; decision [#139](decisions/README.md#decision-139)):**
- "Boat time zone" is no longer an Owner setting with a dropdown. Each finished process run that handled new GPS fixes looks up the zone of the **last valid GPS fix it handled** (one lookup per run, however many GPS fixes it handled) and stores it in the settings store only when it differs; a run with no new GPS fix writes nothing, and a Rebuild re-derives it from the newest GPS fix. The Settings page shows it as information.
- The dropdown, its list of zones and `GET /api/settings/choices/time-zones` are gone.
- **Navin:** `pnpm test:e2e` was not run here (the sandbox cannot run Playwright); run the full `scripts/check.sh` before pushing.
- [Admin settings, the boat time zone](guides/admin-settings.md#the-boat-time-zone-follows-the-boat).

**Processing after new positions (D8 trigger, 2026-12-10, built in a scratch export, not deployed):**
- No timer: new GPS fixes set a flag and queue one message (the process delay setting).
- A queue-triggered function runs the passage log and the lifetime stats in order with a lock, a lease and a time budget (a public passages step existed until decision #103).
- **Navin:** the queue, its poison queue and the poison alert are written in Bicep but not applied: run the what-if from [passage log §9](guides/passage-log.md#9-processing-new-positions-d8) and approve before any deploy.
- The new queue packages are `Azure.Storage.Queues` and the Functions Storage Queues extension.
- [Runbook](runbooks/processing-stuck.md).

**Passage log (D0 and D1, 2026-12-10, built in a worktree, not deployed):**
- The stored GPS fixes are cut into Legs and Stays by `NashaApp tracking process` (dry run by default; `--apply`, `--rebuild`), served privately by `GET /api/tracking/segments`.
- The thresholds are all settings (a stay needs a local midnight); values in the settings reference, rules in [GPS fix processing](architecture/gps-fix-processing.md).
- **Navin:** compare the counts from `tracking process --env local` with what you remember (about 13 legs and 13 stays).
- The public passages and lifetime stats read the stored Leg segments (2026-12-11).
- [Passage log](guides/passage-log.md).

**Lifetime stats (L9, 2026-12-10, built in a worktree, not deployed):**
- "Nasha by the numbers" on Home and Stats now loads from `GET /api/stats/lifetime`, a stored derived record written by `NashaApp tracking stats --apply`.
- Miles sailed and passages (one per Leg) are measured, live from the stored Leg segments; the other four counters are 0 and marked `pending` until their detectors exist.
- **Navin:** run `tracking stats --env prod` (dry run) and then `--apply` after deploy; no timer yet.
- [Lifetime stats](guides/lifetime-stats.md).

**Feature-first code layout (decision #85, 2026-12-10, built in a worktree, not merged):**
- `Libs/NashaLib` is one folder per feature (`Logbook/`, `Tracking/`, `People/`, `Boat/`) plus `Common/`, with the same names in NashaApi, NashaFn, NashaWeb and the tests.
- Namespaces follow the folders.
- `DomainPurityFacts` guards `Domain/` folders.
- Moves only, no behaviour change.
- Rule and table: [code-layout](guides/code-layout.md).

**Header placeholder chip (decision #79, 2026-12-10, built in a worktree, not deployed):**
- The remembered `nasha.roles` entry now also holds the display name and initial (never email or id), and the boot script draws a same-size chip at first paint, so the header no longer pops in and the theme toggle no longer jumps after a tab click ([site design §7.3](architecture/site-design.md)).
- **Confirm after deploy:** click Home, Logbook and Account while signed in and watch the top right.

**Fewer concurrent /api calls per page load (decision #78, 2026-12-10, built in a worktree, not deployed):**
- A /logbook/ load fired five calls at once at a 4-wide instance, so two queued 15-19 s in the platform.
- Now at most 3 in flight: the footer health check waits 3 s and for the page's calls to settle, and the logbook's dashboard follows the first of settings or list ([site design, API calls](architecture/site-design.md)).
- **Confirm after deploy:** `AppRequests` start times of a /logbook/ load, and no 15 s gaps before our code.

**Stored dates are read as epoch milliseconds only (decision #83, 2026-12-10, built in a worktree, not deployed):**
- Production, the production audit log and the local SQLite file are migrated, so the readers no longer accept the old ISO text.
- It is an error naming the document and field and saying to run `NashaApp logbook migrate-dates --apply`; `logbook verify` check 7 reports a leftover as a problem.
- `migrate-dates` stays as the repair tool (also for restoring an older backup, [runbook](runbooks/migrate-dates.md) §6).
- Decision 82 is reserved for another change.

**Orphan media files (decision #72, 2026-12-10, built in a worktree, not deployed or run):**
- `NashaApp logbook clean-orphans` (dry run unless `--apply`, `--min-age-hours 24`, typed `prod` and owner sign-in on prod, one audit entry, cap of 500 per run, stops on an unreadable or empty note list) deletes blobs whose note or attachment is gone.
- `logbook verify` now prints the same count read-only.
- **Navin's order:** after deploy, run `logbook verify --env prod`, then `clean-orphans --env prod` (dry run) and read the list before `--apply`.
- [Runbook](runbooks/clean-orphans.md).

**Slow logbook calls: investigation and timeouts (decision #70, 2026-12-10, built in a worktree, not deployed).**
- Evidence (Log Analytics `svnasha-log` and the function app's platform metrics, 2026-12-09 20:00 to 2026-12-10 00:30 UTC):
  - **(1) Restarts are deploys plus idle stops, not crashes.**
    - The activity log shows nine `publishxml` deploys (21:58, 22:14, 22:45, 23:04, 23:14, 23:20, 23:39, 23:59, 00:13).
    - Each is followed within about 15 s by a burst of "Job host started" traces from freshly specialised hosts that serve nothing and stop about 50 s later, and by the first real host.
    - Between deploys, a host stops **exactly 150 s after its last request** ("Stopping JobHost").
    - The `AppRoleInstance` ids are host starts, not machines: the platform `InstanceCount` metric stayed at **1** (2 for one minute at 23:47, 23:51, 23:57, 00:02, 00:09, while one host replaced another), so `maximumInstanceCount: 1` is respected and overlap is brief.
  - **(2) No memory or health evidence.**
    - No out-of-memory, exit-code or termination messages.
    - One `Process reporting unhealthy` (22:18, `AzureWebJobsStorage` client could not be created, host kept running).
    - `StartupCount` is 3 on every start (normal).
    - `MemoryWorkingSet` reads 590-780 MB all day, already 630 MB on a fresh host before any request, which is above the 512 MB setting without any kill, so the metric is not the container's limit as such.
    - CPU percentage reads 0 (not informative).
    - There is no per-request memory telemetry.
  - **(3) The keep-alive works while someone is browsing.**
    - Since 00:13:33 one host served every call for over 12 minutes with a largest gap of 81 s (health calls roughly once a minute), against 150 s idle stops before.
    - It cannot be judged over a longer, quiet stretch yet (it pauses when the tab is hidden and after 15 minutes without input).
    - The six `Health` calls within 0.5 s at 00:18:31 cannot come from one badge (checks never overlap): they are several tabs, a reload, or a script.
  - **(4) Slow first calls are still cold starts**, now short: on a new host the first requests took 1.2-3.4 s after the Cosmos warm-up (was 8-11 s, three calls at once, before it).
  - **(5) The 35.6 s Navin saw is not in our logs** (server durations around then were under 1 s), so it is before our code: platform specialisation or queueing at deploy time, or the Static Web Apps proxy.
    - Two earlier 15-16 s events were the host's "Timed out waiting for the function start call" (2026-12-08).
- **Built:**
  - Client read timeout 20 s with one retry, a "Still waiting for the server…" status after 4 s, Try again on failure, cancel on leaving ([site design §8](architecture/site-design.md)).
  - `functionTimeout` (10 minutes since decision #128) and explicit Cosmos limits ([architecture §3.1](architecture/architecture.md)).
- **Infra, not changed (Navin's call):**
  - Instance memory 512 MB is not shown to be too small (no kills).
  - An always-ready instance would remove the idle-stop cold start (150 s) for a per-hour baseline charge against the $150 credit, which #28 and #69 ruled out, and would not remove the deploy-time restarts.
  - To settle memory, add a per-request working-set trace or the `MemoryWorkingSet` alert before changing size.
- **Confirm after deploy:** the longest request in `AppRequests` after a quiet gap, and whether anything reaches the 20 s client timeout.

**Note text optional with an attachment (decision #68, 2026-12-09, built in a worktree, not deployed):**
- A project note may have empty text when it has a photo, PDF or link; `filesFollow` on note create; empty notes are deleted when their only pending file goes.
- See architecture §8.

**Slow first logbook load (2026-12-09, GPS fix built in a worktree, not deployed):**
- Production measured 8.3-9.4 s per call on a fresh instance (warm dashboard 2.1 s).
- Cosmos itself was fast (1-3 ms server side, ~107 RU for a whole load, no 429s), so the cost is the client's first use.
- Fixed in code by a host-start warm-up and by running the dashboard's and list's independent reads together.
- The remaining cold start of the instance is an infra choice (always-ready instance), see [architecture §3.2](architecture/architecture.md).
- **HTTP 500s:** over 30 days the functions logged one real 500 (2026-12-09 17:12, dashboard, a stored project row whose status was the old value `Active`) and five 499s from cold starts (host `Timed out waiting for the function start call`, 15-16 s).
- None in the 45 minutes before Navin's latest 500, so that one was answered before the worker (host start or the Static Web Apps proxy).
- An unhandled exception now returns a fixed 500 with a trace id and no internals (`UnhandledFailure`, `UnhandledFailureMiddleware`; the middleware is not exercised locally).
- **Confirm after deploy** by reloading `/logbook/` after idle and comparing the three request durations in Application Insights.

**Live:**
- **https://www.sailingnasha.com** (the bare domain redirects to it today; second domain `svnasha.com`, same site and no redirect, is prepared in the Bicep and waits for Navin's stages, decision #140): the Phase 1 landing page in light and dark, on `svnasha-swa` (Standard), linked to the API on `svnasha-fn` (footer shows "API: ok").

**Sign-in live (2026-12-08):**
- Entra External ID tenant `svnasha`, email one-time code only (decision #34), roles as **Entra app roles** on `svnasha-web` (decision #35).
- Navin is signed in as **Owner**.
- The real claim shape is in [architecture §4](architecture/architecture.md#4-security-model) ("Platform facts"); how to add someone (a short sign-up window, not the admin center) is in the [users runbook §1](runbooks/users.md#1-why-sign-up-has-to-be-opened-to-add-someone).
- CI proves after every API publish that a forged identity is refused (`scripts/check-live-auth.sh`).
- **Sign-in loop fixed (2026-12-08):** Static Web Apps sends `globalHeaders` on its own sign-in redirects, and the old `public, max-age=300` let the browser replay a 302 and loop sign-in until a 500.
- The global `Cache-Control` is now `no-cache`, kept so by `swa-config.test.ts` and checked live by `scripts/check-live-auth.sh` ([site plumbing §3](architecture/site-plumbing.md)).

**Former crew (decision #63, 2026-12-09):**
- A person who leaves keeps their name (and privately their email) on their tasks, projects and notes: their `person` record is never deleted.
- Since decision #66, `users remove --apply` also retires them in the same run (after the Entra delete, behind the typed `prod` guard; `--no-retire` skips it).
- `NashaApp logbook retire-person` marks them former (`LeftAt`): not offered for new assignments (a 400 if tried; editing other fields of existing work is fine), shown as "Name (former)" in the site.
- `--erase` blanks name and email for someone who asks, keeping ids and history.
- `logbook people` lists them.
- A returning sign-in clears "former".
- Built and tested locally (Sqlite).
- **not run on production**: [guide](guides/import-projects.md#retiring-a-person-logbook-retire-person-and-logbook-people), [runbook](runbooks/users.md#5-removing-people).

**Guest and Lookout (decision #61, 2026-12-09, built and tested in a worktree, not deployed):**
- A signed-in person with no role is a **Guest** (the public's rights; the roles function answers `guest`, `/account/` says "Thanks for signing up...", `users` shows Guest instead of NO ROLE), and `ShoreContact` is renamed **`Lookout`** (code, site, CLI, docs).
- **Navin's order:**
  - (1) Deploy the code.
  - (2) `pwsh Infra/entra/Set-AssignmentRequired.ps1` (dry run, then `-Apply`) to turn "assignment required" off on `svnasha-web`.
  - (3) `pwsh Infra/entra/Rename-ShoreContactRole.ps1` (dry run, then `-Apply`) to rename the Entra app role.
- Neither script has been run ([users runbook](runbooks/users.md)).
- `NashaApp users` now shows the operator's own name and address unmasked on the `Tenant:` line.

**Guest landing (decision #65, 2026-12-09, built in a worktree, not deployed):**
- After signing in, a Guest goes to the home page (a client-side `location.replace("/")` on arrival; the sign-up email link is now `.../.auth/login/entra?post_login_redirect_uri=/account/%3Ffrom%3Dsignin`; the 403 override is a 302 to `/`; the menu shows "Guest: private areas need a role from Navin.").
- `users list` shows `guest`, the tenant administrator as `admin (tenant)`, and `login.live.com` as `microsoft`.
- **Navin's order:** deploy first, then `pwsh Infra/entra/Set-AssignmentRequired.ps1` (dry run, `-Apply`), so a no-role sign-up lands as a Guest instead of Entra's AADSTS50105 page.
- [Site design §7.3a](architecture/site-design.md#73a-the-account-page-for-a-guest), [users runbook](runbooks/users.md).

**People (2026-12-09, not yet run live):**
- `NashaApp users <verb>` manages the site's people in the svnasha tenant with your own Azure CLI login (add someone with `open-window`, `assign` and `close-window`, decision #55; roles, remove): [runbook](runbooks/users.md), decision #55.
- Needs the one-time email sender role ([runbook §2.3](runbooks/users.md#23-the-email-sender-role-one-time-needs-navins-approval)).

**Note attachments in the site (2026-12-09):**
- What the site has now ([site-design §8](architecture/site-design.md), decision #60):
  - One **Attach** control on the note form (photo, PDF, link).
  - Browser-side photo shrinking (EXIF/GPS **kept** in the file since decision #75, Navin's choice, one switch `NOTE_PHOTO_METADATA`; S7 still strips every Public photo).
  - One-at-a-time uploads with block upload for large PDFs.
  - The photo grid and viewer, PDF rows, autolinked addresses and the 12-item fold.
- Tested end to end against NashaWeb Local; **not yet tried** against real Azure storage (CORS, block upload, SAS expiry), real phone photos or HEIC.
- Needs the blob CORS rule from decision #58 deployed before it works on the live site.

**Before pushing:**
- `scripts/check.sh` runs everything CI runs, end-to-end tests included ([dev-setup §4](guides/dev-setup.md#4-tests-and-checks)).
- Inside the Claude sandbox run `scripts/check.sh --skip-e2e`, then the end-to-end tests through the serverless harness: `NASHA_E2E_SERVERLESS=1 pnpm exec playwright test` in `Webs/NashaSite` ([writing specs](guides/e2e-specs.md)).

**Trial 1 prepared, not run:**
- Boat sign-in with Entra client credentials (decision #32).
- Needs Navin's approval for `svnasha-api` (with the `idtyp` optional claim) and `svnasha-boat-gateway` in the workforce tenant, plus the three `Nasha__Boat__*` settings ([dev-setup §5b](guides/dev-setup.md#5b-boat-sign-in-the-entra-registrations-and-settings)).

**Merging two sign-ins of one person (decision #62, 2026-12-09):**
- `NashaApp logbook reassign-person --from --to [--include-authors] [--retire-from] [--apply]` moves projects' and tasks' `assignedTo` (and, with the flag, authorship) from the old object id to the new, retires the old person document and leaves updated times alone.
- Built and tested locally on Sqlite, **not yet run in production**.
- Order and commands are in the [import guide](guides/import-projects.md#moving-one-persons-work-to-another-sign-in-logbook-reassign-person): dry run, apply, `logbook verify`, then `users remove` of the old account.

**Merge instead of retire (decision #76, 2026-12-09):**
- `logbook reassign-person --merge` moves everything on every vessel and removes the old person record when one human has two sign-ins.
- Refuses if any reference remains or a vessel can't be read.
- Reminds you that an open session of the old account re-creates the record.
- Built and tested locally, not yet run in production ([guide](guides/import-projects.md#merging-two-sign-ins-of-one-person---merge-decision-76)).

**Faster Back to the logbook (decision #51, 2026-12-09):**
- `/logbook*` is `private, no-cache` (was `no-store`) so the browser can restore it from the back/forward cache, and the landing page remembers its list and settings in the tab (5 and 30 minutes, role-scoped, cleared on sign-out and after any edit) and restores the saved place in one request.
- Not measured on the live site yet: compare Back in DevTools before and after the next publish ([site-design §8](architecture/site-design.md)).

**Failure diagnostics (decision #73, 2026-12-09, built in a worktree, not deployed):**
- An error shown on the site now ends "Reference: <12 characters>" (the `X-Trace-Id` of the call).
- The server logs one `ApiOutcome` line per refused or failed call, the upload steps (`UploadRequested`, `SasIssued`, `UploadVerified`, `UploadVerifyFailed`, `UploadBlobMissing`) and note writes (counts only).
- The browser reports blob-write failures, link renewals, photo EXIF/decode/encode failures, page errors and network/5xx API failures to `POST /api/client-log` (signed-in roles only, fixed fields, 204 only).
- KQL by reference, step and reason: [diagnosing failures](runbooks/diagnosing-failures.md).
- **Confirm after deploy** with its §6; whether Static Web Apps forwards `X-Trace-Id` is the open question.

**API timing (decision #71, 2026-12-09, built in a worktree, not deployed):**
- Every Functions HTTP call gets a `Server-Timing` header and, when slow or the first of its process, a structured log line.
- Cosmos and Blob calls become Application Insights dependencies.
- Host start is logged.
- Queries: [reading API timing](runbooks/api-timing.md).
- After the first deploy, run the checks in its §6.

**Photos and PDFs on project notes, backend (decision #58, slice 2b, 2026-12-09):**
- The server side is built and tested, the upload page is not (a UI prototype awaits Navin's approval).
- The browser will shrink photos under the Largest photo setting and re-encode them (no EXIF, no server image processing, no originals kept, no Event Grid trigger).
- The API issues short-lived write-only user-delegation SAS links for a server-named blob in the private `media` container, checks the upload on `complete` (size and magic number) and serves reads through short-lived read-only links.
- Where and when a photo was taken (`capture`) is returned to Owner and Editors only.
- A note holds up to **1000** attachments (it was 10; links share the count).
- Local dev and curl work without Azure (NashaWeb's Local-only `/api/local-media`), and `NashaApp logbook clean-pending` removes stale Pending uploads ([architecture §3.2 and §8](architecture/architecture.md), [dev-setup](guides/dev-setup.md#photos-and-pdfs-locally-decision-58), [import guide](guides/import-projects.md#cleaning-unfinished-uploads-logbook-clean-pending)).
- **Needs Navin before it works in Azure:** approve and deploy the `media` container and blob CORS rule (what-if shows exactly those two changes, no role or setting) before publishing the API: [deploy runbook §4.1](runbooks/deploy.md).
- Not proven: a real SAS link, the CORS rule and a browser's block upload and resume, which only Azure can show.
- Run in worktree only: not merged or deployed.

**Links on project notes (decision #57, slice 2a, 2026-12-09):**
- A note can carry links, the first attachment kind: https only, never fetched by the server, and YouTube links play only after a click through `youtube-nocookie.com` (the CSP gains `frame-src https://www.youtube-nocookie.com` in both halves).
- Photos and PDFs share the same attachment list (decision #58).
- Run in worktree only: not yet merged, deployed or checked on Static Web Apps (the CSP header half is only exercised live).

**Testing retired, InProgress is now Active (decision #54, 2026-12-09):**
- Project statuses are Planned, Active, Blocked, Complete, Cancelled.
- The compatibility window was removed once `NashaApp logbook migrate-statuses --apply` had run on production and found nothing left (decision #54), so a stored `InProgress`, `Testing` or unknown status now fails loudly on read.
- The `migrate-statuses` and `carry-over-costs` verbs stay for local databases and restores ([import guide](guides/import-projects.md)).
- `NashaApp logbook verify` is a read-only consistency report (8 checks) to run after each migration.

**Project owner and task checkbox (decision #49, 2026-12-09):**
- Projects have `assignedTo`, new projects and tasks start on the signed-in person (`currentAssignee`), the task mark is a checkbox for Editor and Owner, and `import projects --assign-owners` backfills owners.
- Not yet run in production: the backfill is Navin's to run (dry run first).

**Project tracking (decision #37), slice 1:**
- The **shared contract is written** (2026-12-08): records, area rules, `ILogbookStore`/`IAuditLog` with in-memory versions, routes and request/response records, the NashaWeb mapping, and the OpenAPI snapshot with generated TypeScript types ([architecture §8](architecture/architecture.md#8-logbook-api-p1p3-decision-37)).
- **Notes became a dated log (decision #40, same day):** `ProjectNote` entries with server-set `recordedAt`, author names from the assignees' object ids (set in app settings, never committed), four note routes, and attachment records whose upload is slice 2 (slice 1 refuses them).
- Receipts and invoices are Money.
- Found: Cosmos batches hold at most 100 operations, so project delete can't be one batch (stream B, §8).
- **Next:** streams A (operations and NashaFn), B (Cosmos store, write-once audit log, Bicep with a what-if for Navin) and C (`/logbook` pages) in parallel.
- Navin is picking one of three UI prototypes (`design/prototypes/projects/`).

**Streams A, B and C merged (integration worktree, 2026-12-08):**
- The logbook API, the Cosmos store and audit blob, and the tabbed site with the logbook pages.
- **The people list is built from sign-ins (decision #43)**, not Entra Graph (it needs a premium add-on): `RolesApi` records each sign-in, and roles are as fresh as the last sign-in ([architecture §8](architecture/architecture.md#8-logbook-api-p1p3-decision-37)).
- Not yet built: a person editing their display name, and an Owner view of who has signed in.

**Projects page is one list again (decision #46, 2026-12-08):**
- The stacked sections of decision #46 changed the approved prototype D without approval and are withdrawn.
- The landing page is one list pane: the count tiles (pressable, second click clears) pick its set (the Show select was removed, and a Cancelled tile added, by decision #46), with Tasks for, sorting and the URL state as approved, and it never loads every project.
- `GET projects?view=` pages each set with an exact `total` that equals its tile's count; `?section=` stays for compatibility.
- The paging, exact counts, cursors and one-query-per-page store reads of #44 stand.
- No Bicep change is needed.
- Details: [architecture §8](architecture/architecture.md#8-logbook-api-p1p3-decision-37), [site-design §8](architecture/site-design.md#8-logbook-pages-p1p3-decisions-3641).

**Local SQLite store (decision #48, 2026-12-09):**
- Set `Nasha__Storage__Provider=Sqlite` (Local only) and NashaWeb and NashaApp share `.nasha-data/localdb/nasha.db`, running the Cosmos store logic on SQLite; `import projects --env local --apply` seeds it.
- Default Local stays in memory.
- How to run, seed and wipe it, with PowerShell equivalents, and what it can't prove: [dev-setup §3](guides/dev-setup.md#local-data-in-sqlite-decision-48).

**Still open with Navin:**
- Sign-in tests 3, 5, 8b and 9 (a second test email and an unknown email) were never run; whether they are wanted is open item #115.
- Test 6 (session length, started 2026-12-08 13:40 UTC; Static Web Apps' real length is still not measured).
- The secret-rotation reminder for 2027-05-06.
- Which other items from the standard-offerings review to adopt (backups as configuration, Astro blog tooling, geometry libraries, ACS suppression lists, Cosmos full-text search, App Insights page views, an availability-test alarm path).
- The LICENSE.
- Whether `/api/health` shows only the status.

**Done**
- Requirements collected: [product/requirements.md](product/requirements.md) (DRAFT, about 140 requirements with IDs).
- Technology proposal: [architecture/tech-stack.md](architecture/tech-stack.md) (DRAFT).
- Decision log started: [decisions/README.md](decisions/README.md) (decisions #1–29).
- Docs reorganised. Shannon's PDF copied to `docs/design/concepts/`.
- Project rules for Claude Code written: [`.claude/CLAUDE.md`](../.claude/CLAUDE.md), adapted from paisa.
- MCP connectors **working** (checked 2026-12-07): `microsoft-learn` and `playwright` in `.mcp.json`, and `azure` in local scope, read-only. VS Code launches Claude through `~/.local/bin/claude-vscode-wrapper`, which supports the latest extension.
- Mac cleaned up: one Claude Code installation (Homebrew), the Xcode leftovers removed, and stale lines removed from `~/.zshrc`.
- First commit pushed to `main` on 2026-12-07 (docs, CLAUDE.md, `.mcp.json`, `.gitignore`, `.nvmrc`, Shannon's PDF).
- Execution plan drafted: [plan/plan.md](plan/plan.md) (DRAFT): phases 0–6, milestones M0–M6, what counts as done, and the Phase 0 task list. Order (decision #23): public face → accounts and publishing → **logbook** → boat link → stats and timelapse → alarms → crew and cameras, with placeholder boat data until live data arrives.

**Next steps**
1. Navin reviews the requirements and tech-stack drafts.
2. ~~Pending proposals~~: decided 2026-12-07. Node 24 and Astro with React islands for the front end, and **C# on .NET 11 (isolated worker)** for the back end (decision log #17–19).
3. ✅ First commit, on `main` (decision #22). Still to decide: the **LICENSE** (currently MIT), because the repo also holds Shannon's designs and personal photos.
4. Navin reviews [plan/plan.md](plan/plan.md).
5. ✅ **Phase 0a: solution skeleton (2026-12-07)**, by three agents in parallel, then System.CommandLine (decision #27) and paisa-style date versions.
   - 105 .NET tests and 10 site tests pass.
   - NashaWeb serves the site and `/api/health` on **port 7180** (7080 is held by Claude Code), checked in light and dark with Playwright.
   - An independent review found no serious problems.
   - **Still open:** `func start` for NashaFn (needs an allowlist entry).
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
| [`design/`](design/) | **How it looks**: Shannon's concept PDF, the interim brand marks and the source photos (assets, not documents) |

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
| [Rate limiting](architecture/rate-limiting.md) | DRAFT | The one shared rate limiter, its policies and windows, the bounded table, and how the caller's address is read |
| [Season timelapse](architecture/timelapse.md) | DRAFT | The Season timelapse card on the stats page (S9, L8, decision #102): a calendar year in the boat's zone, `GET /api/timelapse/years` and `/years/{year}`, the role-picked source and the code paths that decide it, size, tests, what is not built |
| [Boat data on the site](architecture/boat-data.md) | DRAFT | The front end's `BoatDataSource` contract, the `PlaceholderBoatData` rules ("Sample data", a fictional track far from the boat), and the stats bar and timelapse teaser |
| [Site plumbing](architecture/site-plumbing.md) | DRAFT | Canonical addresses, link previews, sitemap, the Static Web Apps config (CSP, caching, 404), the analytics recommendation (Q16) and the privacy policy page (Q17) |
| [Site design](architecture/site-design.md) | DRAFT | The site's look: colour tokens and their contrast in light and dark, type, the theme switch, interim wordmark and emblem, photos, the header with its tabs and account menu, and the tab pages |
| [Position data](architecture/position-data.md) | DRAFT | The GPS fix, the Cosmos `telemetry` document (id, hierarchical partition by the GPS fix's UTC day, index policy, no TTL yet), the Garmin KML mapping, the ingest core and raw payloads (decision #84) and `NashaApp tracking import-garmin` (decision #82) |
| [GPS fix processing](architecture/gps-fix-processing.md) | DRAFT | **The one reference** for how a stored GPS fix becomes Legs, Stays, public passages and lifetime miles: the pipeline and its run service, the stored records, every rule of the splitter and the public builder, the stamp, who sees what, what each setting does, the constants in code, known limits, operations, the code map, changes in flight and simplification candidates |
| [Decision log](decisions/README.md) | Live | Decisions made so far, with the reasons |
| [Code layout](guides/code-layout.md) | DRAFT | One folder per feature, the fixed sub-folder vocabulary, a "where does this go?" table, the namespaces rule and the Domain purity guard (decision #85) |
| [Basemap](guides/basemap.md) | DRAFT | The map's PMTiles file, glyphs and sprites: where they live, how to extract and refresh them, the `/basemap` URL contract, and production: the private `basemap` container, the read-only token (`GET /api/basemap/token`), upload, cost and what the token protects |
| [Place index](guides/place-index.md) | DRAFT | The GeoNames source and its columns, the place kind table, the row rules and the measured world numbers; the index format is under trial |
| [Public site values](architecture/public-site-values.md) | DRAFT | The one anonymous read `GET /api/public/site` (a fixed record of the settings that publish and are wired), its cache windows, the browser store, and how to add a value (decision #104) |
| [Alarm delivery and alert people](architecture/alarm-delivery.md) | DRAFT | The one reference for alarms (open item #40, decision #105): what was measured of Pushover, the alert fields on a person and who is alerted, the subscribe flow and its `rand`, the Pushover client and its failure kinds, the secret stores and the token flow (Key Vault, a local table, memory, a set-secret-only role), the test alarm and escalation state machines, the send loop and its abort and cancel retry, every alert route, the settings, the three cards, failure cases, tests and what is not built |
| [Public passages](guides/public-passages.md) | DRAFT | How to review the public passages (computed at request time, decision #103): the answer's shape of `GET /api/public/passages`, the change runbook and the leak checklist (the rules, settings and limits are in [GPS fix processing](architecture/gps-fix-processing.md)) |
| [Where we are](guides/where-we-are.md) | DRAFT | The `/where-we-are` page: card names, the one grid both audiences share, which data feeds each card, how the audience is decided before first paint, and what is deferred (public projection, live feed) |
| [Lifetime stats](guides/lifetime-stats.md) | DRAFT | "Nasha by the numbers" (L9): definitions for the detectors still to be built, the stored record's fields, `NashaApp tracking stats`, the endpoint's shape (the miles rule, cutoff and protections are in [GPS fix processing §7](architecture/gps-fix-processing.md#7-step-2-the-lifetime-stats)) |
| [Passage log](guides/passage-log.md) | DRAFT | Legs and Stays (D0, D1): the `segment` record, `NashaApp tracking process` and `--rebuild`, `GET /api/tracking/segments` shape, the Process button, tests (the splitter rules and thresholds are in [GPS fix processing §5](architecture/gps-fix-processing.md#5-step-1-the-passage-log-private)) |
| [Map component](guides/map-component.md) | DRAFT | The `TrackMap` interface (GeoJSON in, no library types out), the MapLibre implementation, the basemap URL contract, the track data (the segments API), accessibility and the privacy rules the map relies on |
| [Developer setup](guides/dev-setup.md) | DRAFT | Setting up a Mac from scratch, running NashaWeb, the site, NashaFn and the tests, and what CI checks |
| [Splitter analyzer](guides/splitter-analyzer.md) | DRAFT | Local-only tool to inspect the Leg and Stay splitter: how to start it on its own port and point it at the local database, the JSON routes (window, prefix replay, threshold overrides and diff), the trace events, why it cannot reach the site or Azure; the page itself is phase 2, not built |
| [Writing end-to-end specs](guides/e2e-specs.md) | DRAFT | Rules for Playwright specs (stub every API call, wait with `expect.poll`, no layout numbers, no timing assumptions), the shared helpers, the default stubs and `spec-impact.sh` |
| [Importing the old projects sheet](guides/import-projects.md) | DRAFT | `NashaApp import projects` and the `logbook` verbs (carry-over, migrate-statuses, reassign-person, verify): usage, dry run and `--apply`, idempotence, and the mapping from the sheet to projects and notes (one-off) |
| [Processing stuck or poisoned](runbooks/processing-stuck.md) | DRAFT | A run that never finishes, a message in the poison queue, the lock and the requested flag, and running the two steps by hand |
| [Deploying and publishing](runbooks/deploy.md) | DRAFT | Operating the Azure infrastructure: routine Bicep deploys with what-if, rebuilding from nothing (two-pass deploy, email verification, the bare domain), CI's OIDC identity, DNS ownership, rollback, Key Vault and Cosmos recovery, troubleshooting |
| [Managing the people of the site](runbooks/users.md) | DRAFT | `NashaApp users`: status, list, open-window and close-window (how a person is added), roles, remove, the experimental create; the Azure CLI login, safety rules |
| [Refreshing the basemap from the Azure portal](runbooks/basemap-refresh.md) | DRAFT | Copying a new Protomaps world build into the private `basemap` container with Cloud Shell and `az rest`, watching the copy, a regional alternative, and what to do when it fails |
| [Storing dates as epoch milliseconds](runbooks/migrate-dates.md) | DRAFT | `NashaApp logbook migrate-dates`: what it converts, dry run, apply at a quiet time, resumable, rollback, restoring an older backup and checks (decision #83) |
| [Removing orphan media files](runbooks/clean-orphans.md) | DRAFT | `NashaApp logbook clean-orphans`: what an orphan is, dry run and apply, the safety stops and the per-run cap, the audit entry, the line in `logbook verify` |
| [Diagnosing a failure from the logs](runbooks/diagnosing-failures.md) | DRAFT | The `X-Trace-Id` reference shown in errors, the `ApiOutcome`, upload-step and `ClientEvent` log lines, what the browser reports and never sends, and ready-to-paste KQL (by reference, all failures, upload failures by step, blob errors, validation refusals, page errors) |
| [Reading API timing](runbooks/api-timing.md) | DRAFT | `Server-Timing` header, the `ApiSlow`, `ApiColdStart` and `HostStart` log lines, Cosmos and Blob dependencies, and ready-to-paste KQL (slowest calls, p50/p95, cold starts, restarts, RU per call) |
| [Parallel work with agents](plan/parallel-work.md) | DRAFT | How each phase is split into streams for agents working in parallel, what stays in the main session, and the rules agents follow |
| [Execution plan](plan/plan.md) | DRAFT | Order of work: phases 0–6 with milestones, what counts as done, the Phase 0 task list, and the inputs needed from Navin by phase |
| [Trials](plan/trials.md) | DRAFT | Only the trials not yet closed: trial 1 (boat sign-in, prepared, never run) and the never-run leftovers; closed trials are removed |
| [Admin settings](guides/admin-settings.md) | DRAFT | The guide to the settings system (defaults: the reference below; design choices and categories included): the catalog and the wired-key rule, adding a setting, the per-area Cosmos documents, the per-setting ETag save, audit entries, `ISettingsReader` and the IOptionsMonitor source, privacy zones, the Entra read-only rows, `GET/PUT/DELETE /api/settings` and `NashaApp settings` (list, get, set, reset, export and import of the whole set as one file, docs), the privacy zone dialog, the boat time zone that follows the boat, the people list, the `/admin/` page |
| [Settings reference](guides/settings-reference.md) | DRAFT | **Generated** (`NashaApp settings docs`): every setting with its default, range, unit, wired or Coming soon, who may edit it, what reads it and its source; one anchor per key (`settings-reference.md#nasha-public-holdbacknm`). The only place a default is listed |
| [Audience labels](plan/audience-labels.md) | DRAFT | Every place the site names the visitor's audience or role, with a proposal for each, for Navin to fill in before the labels are removed |
| [Open items](plan/open-items.md) | DRAFT | The numbered list of what is still open and who each item waits on. Start every session here; anything not on the list is a tangent and goes on the list first. |
| [GPS tracking, working plan](plan/gps-tracking.md) | DRAFT | The working checklist for position tracking: sources, ingest and storage, detection, derived data, anchor watch, private and public display. Tick items as they are built; decisions proposed, decided and open are listed in §2 |

## Source material
- [Shannon's design concepts](design/concepts/50%20Nasha%20Exterior%20Graphics.pdf): **page 4 is the chosen design**. Pages 6 and 7 must never be used.
- [`design/`](design/): design assets. **Still needed:** Shannon's original vector files (requirement D4) and full-resolution photos (L5). They go in `docs/design/brand/` and `docs/design/photos/`.
