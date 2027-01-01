# Open items

> Last updated: 2027-01-01. The live list of what is still open, so a tangent never loses the main thread.

## How to use this list

- Every item has a **number that never changes**. A new thing gets the next number. It does not take the place of an item.
- When an item is done, it moves to [closed-items.md](closed-items.md) (one row, with the date) and is removed from this document.
- Each item says who it waits on: **Navin**, **an agent**, or **Claude** (main session).
- Starting a tangent: Anything that is not on this list is a tangent and gets added to the list. When that is finished, the item is deleted and we return to next item on the list. Write in chat "tangent: X, return to #N" when a new item is added to the list. When the tangent is merged or dropped, the reply ends with "Back on the list: next is #N".
- **Agent reports are triaged before the reply.** Each unresolved finding, follow-up, decision for Navin or oddity an agent lists becomes an item with a number and who it waits on, or is named as accepted. The reply says "added as #N" for each. A report that is not triaged is not finished.
- **Anything noticed while working** (a failing test, a stale doc line, a limit found in passing) goes on the list the same way.
- **Future todo:** an idea that is not wanted now goes in the Future todo table (after the Open section, at the end of the file) with its number and **one line**. The details are not kept in this file: write them when the idea moves back to Open (Navin asks for it).
- **Closed items** live in [closed-items.md](closed-items.md): the `#` column holds only the item number (blank when the work had none); the words go in the `Item` column. One row per closed item, newest first, with the date in the last column.
- **Keep the Open section sorted by item number, lowest first** . When adding or closing an item, put it in its numeric place.
- **Commit the list.** After changing the list, commit it with the next commit, and say so when it is sitting uncommitted.
- At the end of a session, update the status section of [docs/README.md](../README.md) from this list.

## Open

### 232. The Owner's end-of-Leg mark and the Reprocess loss confirmation (Claude, 2026-12-31)

- The mark that ends a Leg is not counted in a Reprocess's "Owner choices lost" confirmation, and a Leg that changes its start loses the mark silently. Decide whether the confirmation should count the mark and whether a Leg that moves its start should keep or warn.
- **Waits on:** Navin: decision.

### 234. An explicit switch for the public privacy rules, not "delay 0" (Navin, 2026-12-31)

- Today a delay of 00:00 also switches off the hold-back and the zones, so one number means two things, and the rules-off mode touches `PublicPassagesBuilder.Build`, `PublicPassageSource` and `PublicPassagesApi` (`privacyRulesOff`). Replace it with a separate on/off setting for the public privacy rules (Owner only, with the confirmation the delay has today), so the delay means only a delay. The Owner's current choice (delay 0, rules off) must carry over unchanged; the setting, its confirmation and every doc line about "delay 0" change together ([gps-fix-privacy.md](../architecture/tracking/gps-fix-privacy.md) section 8 and 17).
- **Waits on:** Navin: the go-ahead and the setting's name.

### 235. Fewer caches in a row on the public passages route (Navin, 2026-12-31)

- `SettingsReader.CacheLifetime`, `PublicPassagesApi.CacheLifetime` and `PublicPassagesApi.CacheControl` stack, so a setting change or a hide takes the sum of the windows to reach a visitor. Drop the middle one (the computation is the cost it would save), keep the protection the anonymous route needs, and write the resulting delay in [gps-fix-serving.md](../architecture/tracking/gps-fix-serving.md) section 11 and 15.
- **Waits on:** Navin: the go-ahead.

### 236. One simplification helper and one rounding helper (Navin, 2026-12-31)

- The same simplification tolerance loop, rounding and `ToSeconds` helper are written twice (`PublicPassagesBuilder` and `PublicPassagesApi`/`TrackingApi`: `MaxGpsFixes`, `MaxPoints`, `MaxPointsPerPassage`, `StartToleranceM`). One helper for each; the numbers themselves stay ([gps-fix-serving.md](../architecture/tracking/gps-fix-serving.md) section 15). Public output must not change (`PublicPassagesNoChangeFacts`).
- **Waits on:** Navin: the go-ahead.

### 237. Say what `GapHours` does (Navin, 2026-12-31)

- `GapHours` is used by the cleaner (a gate not compared across a gap) and by the splitter (the gap speed rule), and the settings catalog text still says a gap "ends a segment", which it never does. Fix the label and the doc lines; no behaviour changes. The generated settings reference is regenerated, not edited by hand.
- **Waits on:** Navin: the go-ahead.

### 241. Tidy Tests/Scripts: group the scripts by category and delete the ones no longer needed (Navin, 2026-12-31)

- `Tests/Scripts` held 24 files, many of them finished one-offs; the 11 finished one-offs were deleted on 2026-12-31 (`trial1-get-token-and-call.sh` and `seamap-extract.ps1` stay: docs still use them). Still wanted: one script per category that takes an action argument (for example `entra.ps1 sign-in|list-domains|create-connector-client`), read-only or preview by default, typed `yes` before a change; Every doc, guide and comment that names a moved or deleted script is updated in the same change (`docs/guides/deploy.md`, `basemap-refresh.md`, `people.md`, `mcp-connector.md` and others; search for each file name first). Proposed grouping: `entra.ps1` (sign-in, list-domains, create-connector-client), `email.ps1` (check, verify), `prod-checks.ps1` (audit-counts, future-gps-fixes, verify-logbook, reprocess-stays), `basemap.ps1` (geonames-pmtiles, geonames-upload).
- **Waits on:** Navin: the go-ahead on the grouping, then an agent.

### 243. Ending the newest Leg on production stores the mark but makes no Stay (Navin, 2026-12-31)

- On production, Navin pressed "End this Leg here" on the newest Leg (`segment:nasha:leg:1751724900000`, 2025-07-05 14:15 to 2025-07-06 18:21 UTC, 812 GPS fixes, the last GPS fix of the log). The audit log shows `tracking.leg.end` at 2027-01-01 01:14:13 UTC and a queued `tracking.process.run` eight seconds later (fields `source:queue`, `lifetimeStats` only). Afterwards the segment list shows the Leg with `endedByOwner: true` but still `open: true`, and no Stay after it. Expected (#229): the run closes the Leg and adds a hidden, open Laid up Stay starting at the Leg's last GPS fix. Suspects: the queued run does nothing when there is no new GPS fix (an earlier exit before the code that lowers the floor for a marked open Leg in `PassageLogProcessor`), or the splitter finds no GPS fix after the cut when the mark sits on the last GPS fix. The #229 tests used synthetic logs, not this shape (a Leg ending at the last GPS fix of the log, 18 months old).
- **Fixed** on `agent/leg-end-no-stay` (commit 2a6de8c9, not staged). Cause: the route queued a stats-only run (`RequestNowAsync` sets only `StatsPending`), so the passage log step never ran. The route now asks for the positions step too (`RequestPositionsNowAsync`). Production does not heal by itself: after the deploy press Process positions on the Process card, or Reopen then End this Leg here again.
- **Waits on:** Navin: stage into `main`, deploy, press Process positions.

### 244. Assistant write tools, exposure 1 to 3 (Navin, 2026-12-31)

- Build the write tools of levels 1 to 3 in the plan in [mcp-tools.md](../architecture/common/mcp-tools.md) section 8: `create_note`, `create_task`, `create_spare`, `create_project`, `create_reading`, `update_task`, `update_note`, `update_spare`, `update_spare_stock`, `set_process_failure_acknowledged`, `update_project`, `update_reading_series`, `update_latest_reading`, `set_stay_kind`, `set_leg_end`. Each is one thin tool that forwards to the one existing API call as the caller, exactly as the read tools do (role check, limits, audit and refusals stay the API's); no new API and no logic in the tool. Levels 4 to 6 stay in the plan.
- **Built** on `agent/mcp-write-tools` (commit df1a43a9, not staged): 15 thin tools, each forwarding to the API method its route calls as the caller, no idempotency key (Navin's decision), `ifMatch` passed through on the three updates, `audience` left off `update_reading_series` (see #249). Needs a deploy and a try in Claude before rows 1 to 15 leave the plan.
- **Waits on:** Navin: stage into `main`, deploy, try.

### 246. One run step list: a queued run always does both steps (Navin, 2026-12-31)

- Replaces the #243 follow-up. Today a queued run may do only the passage log step, only the lifetime stats step, or both (`ProcessSteps`, `ProcessRunner.LeaseFor`, the two flags `PositionsPending` and `StatsPending`, `RequestNowAsync` and `RequestPositionsNowAsync`), and a request that names the wrong steps fails silently (the end-of-Leg route did). Make every queued run do both steps, with one "a run is owed" flag and one way to request a run; the hand steps of the CLI (`tracking process`, `tracking stats --apply`) keep running one step on purpose. The processors stay separate classes. Checks: a run with nothing new stays cheap, and a failure in the passage log step must not lose the stats recount (the run stays owed).
- **Done** on `agent/leg-end-no-stay` (commit a941289c, on top of the #243 commit 2a6de8c9; not staged). One request method `RequestAsync(vesselId, lateGpsFixes, ct, immediate)`, one `Owed` flag on the run record (an old record with either old flag reads as owed), queued runs always do both steps, an early exit when nothing is newer than the floor.
- **Waits on:** Navin: stage the branch into `main` (it carries #243 too), deploy, press Process positions.

### 247. A waiting delayed run makes an immediate request wait too (Claude, 2026-12-31)

- The immediate and delayed run messages share one `Requested` flag. If a delayed message (from new GPS fixes) is already waiting, a Stay kind change or an end-of-Leg mark does not get its own immediate message and waits for the delayed one. Decide whether an immediate request should always queue its own message. Also `RequestAsync` now has four parameters (`vesselId`, `lateGpsFixes`, `ct`, `immediate`), which CLAUDE.md says should be an options class; a small change if wanted.
- **Waits on:** Navin: decision.

### 248. Tracking writes audit before refusing, and a second tracking write answers Busy (Claude, 2026-12-31)

- Found by the write-tools agent. `OwnerEndApi` and `StayKindApi` write their audit entry and take the run lock before the store refuses, so a refused `set_leg_end` on a Stay (or `set_stay_kind` on a Leg) leaves an audit line with no change. Also in its tests a `set_stay_kind` right after a `set_leg_end` (or the reverse) answered "Processing is running, try again" from the run lock; the test clock was frozen, so it may be an artefact, but it should be checked against a real clock. Decide whether the audit entry should be written only after a successful change, and check the Busy answer.
- **Waits on:** Navin: decision, then an agent.

### 249. `update_reading_series` leaves `audience` out (Claude, 2026-12-31)

- The tool was built without `audience` because of the first draft's rule against Public; Navin (2027-01-01) replaced that rule with "a tool passes the whole API request", and the docs say so. The argument still has to be added (with #255, same agent).
- **Waits on:** agent (new one), then Navin: commit.

### 255. Assistant tools hide nothing the role allows (Navin, 2027-01-01)

- Navin's rule: a tool passes the API's whole request and returns its whole answer for the role. Three tools were stricter: `create_attachment_upload` left `isMoney` and `capture` off, so 19 invoice PDFs uploaded by an assistant (4 on the tables note, 15 on the dishwasher note) went into the Logbook area, readable by everyone who can read the logbook; `update_reading_series` has no `audience` (#249); `list_settings` strips Sensitive values (Navin: show all ten). With the agent: fix these, and audit every other tool against its API and lift any limit found.
- No route changes a stored attachment's Money flag, so the 19 files have to be deleted on the site and uploaded again once the fix is deployed.
- **Waits on:** agent, then Navin: stage, commit, deploy, delete and re-upload the 19 invoices.

### 257. Links on a note are bordered cards, two to a row (Navin, 2027-01-01)

- Built in the main session (uncommitted): links look like the PDF rows (bordered card), two to a row, one on a phone (up to 30 rem wide); a YouTube card takes the full row while its player is open. `logbook.css` and one line in `photos-and-attachments.md`. The logbook specs pass, 117 of 117.
- **Waits on:** Navin: look at it on the local server (`scripts/run-local.ps1`; the sandbox cannot bind a port), then commit.

### 259. CI fails on one e2e spec: Back asks for the saved number of projects (Navin, 2027-01-01)

- CI for the last push failed on one spec: `logbook.spec.ts` "Back asks for the saved number of projects in one request" (msedge, both tries: expected 30 rows, got 5); 554 others passed. It fails 5 of 6 runs locally with `--repeat-each=6`, so it is flaky and not CI-specific; CI was green one push earlier, and that push changed only CSS and docs. Cause not found yet: the page is back at `?tile=complete` in passing runs, and the failing run shows the default Active list.
- Cause (agent): a spec race. The project page is static HTML that hydrates after first paint; the spec clicked "All projects" as soon as the heading showed, which takes the plain `/logbook/` link and draws the default list. Fixed in the spec only (it waits for the link's href to carry `?tile=complete`); 20 of 20 on repeat. Two other specs in that file have the same window but pass either way.
- **Waits on:** Navin: stage `agent/fix-back-restore-flake` into main and commit.

### 260. Writing a note or a task does not move a project up "recently updated" (Navin, 2027-01-01)

- Navin saw that when an assistant writes through a tool, the project does not show in the recently updated list. From the code (not yet confirmed on a running site): the list and the Updated column sort by the project record's own `Stamp.UpdatedAt` (`ProjectSections.cs`, `LogbookApi.Dashboard.cs:342`), and creating or editing a note (`LogbookApi.Notes.cs`) or a task (`LogbookApi.Tasks.cs`) changes only the note's or task's own stamp. So it is the same from the site, not only from an assistant.
- Navin chose (2027-01-01): option 1. Writing or editing a note or a task bumps the project's updated time. A finished upload, a deleted note and a separate activity time are not part of it.
- Built (agent, commit `6d8ab350` on `agent/project-bump-on-write`): `BumpProjectAsync` after a note or task create or edit; `UpdatedAt` only, never backwards; a failed bump logs a warning and the write still succeeds; no audit entry; deletes and finished uploads do not bump. Full `Tests/NashaLib.Tests` 7812 passed, 0 failed, 47 skipped; build 0 warnings, 0 errors.
- **Waits on:** Navin: stage `agent/project-bump-on-write` into main and commit; decisions in #262 and #263.

### 261. Flaky spec: the New job dialog by keyboard, under one worker (Navin, 2027-01-01)

- `logbook-maintenance.spec.ts:488` "the New job dialog works by keyboard and returns focus to its opener" failed once in a run of the logbook group with `--workers=1` and passed 10 of 10 alone. Not investigated.
- **Waits on:** agent (after #259 is staged): find the cause and fix it.

### 262. A Complete project with no completed date now moves its completion date when a note is written (Navin, 2027-01-01)

- Found by the #260 agent: `LogbookRules.CompletedAt` falls back to `UpdatedAt` when `completedDate` is empty, so a note on such an old Complete project now changes its completion time. Projects normally carry `completedDate`; documented in `logbook.md`.
- Checked on production (read only, 2027-01-01): 60 Complete projects, and 2 have no `completedDate`: "Drawer handle fix" (updated 2026-12-22) and "Remove tape residue from starboard step" (updated 2026-12-13). Those two would show a new completion date after a note or task is written.
- Navin (2027-01-01): mark them incomplete, and marking a project Complete takes that day as its completed date when none is given. Done on production through `update_project`: both are now **Active** (Navin did not name a status; move them to Planned or Cancelled on the site if you prefer). The rule is built (agent, commit `108b3ae0` on `agent/project-bump-on-write`, after `6d8ab350`): `LogbookRules.WithDefaultCompletedDate` fills the server's time when a project is saved Complete with no completed date, on create and update, jobs included; an explicit date is kept. Full `Tests/NashaLib.Tests` 7819 passed, 0 failed, 47 skipped; build 0 warnings, 0 errors. The agent's suggested one-off script for the old projects is not needed: only these two had no date.
- **Waits on:** Navin: stage `agent/project-bump-on-write` (both commits) into main and commit.

### 263. A project edit can get 412 after someone else's note or task write (Navin, 2027-01-01)

- Found by the #260 agent: the project edit and delete routes need `If-Match`, and a bump changes the project's ETag. Someone (or an assistant) writing a note while you have the project form open now makes your save fail with 412. The site reloads after its own writes, so ordinary use is unaffected. A fix would be on the site (reload on 412, or refresh the project's ETag after a note or task write), not on the server.
- **Waits on:** Navin: watch whether it bites; if it does, an agent changes the site.

## Future todo

Ideas that are not wanted now, one line each. Move one back to Open (with its details) when Navin asks for it.

| # | Idea |
|---|---|
| 84 | Record each pause inside a Leg (start, end, place), so a lunch stop can be shown |
| 119 | A separate store for what the Owner chooses, so a Reprocess needs no carry-over |
| 120 | Let the Owner edit a Stay's place by hand |
| 175 | Locker sections: a Section dropdown in the post editor (shown for the kind Guide), an optional `section` field on a guide, an ordered list of section names in Settings (for example Core tools, Checklists and guides, Skills videos, Case studies), a heading per section on `/locker/`, cards A to Z inside a section, guides with no or an unknown section under "More" ([locker](../architecture/site/locker.md)) |
| 190 | Boat check-in ingest wired to Readings: build `/api/boat/checkin` (only the token validator and a trial echo exist) so it calls `ReadingsFeed.ApplyAsync`, `ApplyPointsAsync` and `ApplyRunsAsync` and returns `GetRecordedPathsAsync` with `recordedPathsVersion`; the boat gateway is built against that contract |
| 202 | Connector rate limit (Functions host concurrency settings; per-caller needs API Management) and audit volume if read calls grow |
| 256 | Project-owned attachments: a file is stored with the project and notes link to it, so several notes can share one file and deleting a note keeps it; design first; add project files (routes, UI, tools) beside the note attachments, migrate the existing files with an assistant (download, upload to the project, link, verify), then delete the originals and remove the note upload route and tool (Navin, 2027-01-01) |
| 258 | Tools in Inventory: a kind on each item (Spare or Tool; existing items stay Spares) with a Spare/Tool choice in the form (a Tool hides Minimum and Critical), an All / Spares / Tools filter, Low stock and To buy ignore tools, the kind on `create_spare` and `update_spare`; links (URL and title) on an item; cost of tools still to decide (no cost in Inventory, a Money-area price and date that never adds to a project's spent, or a link to a purchase note); photos and PDFs on items later, in a shared `<vessel>/inventory/attachments` store with #256 (Navin, 2027-01-01) |
