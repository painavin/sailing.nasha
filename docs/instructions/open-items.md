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
- Built on `agent/scripts-tidy` (commit `f71386de`, not staged): `entra.ps1` (sign-in, list-domains, create-connector-client), `email.ps1` (check, verify), `prod-checks.ps1` (audit-counts, future-gps-fixes, verify-logbook, reprocess-stays), `basemap.ps1` (geonames-pmtiles, geonames-upload); the 11 old scripts are deleted; each body was copied unchanged; no action has been run (parsed, and usage printed for no or an unknown action only). Docs changed: `deploy.md`, `basemap-refresh.md`, `mcp-connector.md`, `position-data.md`, a comment in `scripts/nasha-prod.ps1` and one `@description` text in `Infra/main.bicep` (no resource change). `rename-local-folder.ps1` fits no group and stays.
- Decisions for Navin: (1) `basemap.ps1 geonames-pmtiles` uploads by default with no confirmation, as the old script did: add a typed `yes`, or make skip-upload the default? (2) `reprocess-stays -Apply` asks for a typed `REPROCESS` and `geonames-upload` for the blob name, kept as before: change to `yes`? (3) `-WhatIf` now belongs to all of `basemap.ps1`.
- **Waits on:** Navin: the three decisions; a review agent for the production-touching scripts; then stage into `main`.

### 247. A waiting delayed run makes an immediate request wait too (Claude, 2026-12-31)

- The immediate and delayed run messages share one `Requested` flag. If a delayed message (from new GPS fixes) is already waiting, a Stay kind change or an end-of-Leg mark does not get its own immediate message and waits for the delayed one. Decide whether an immediate request should always queue its own message. Also `RequestAsync` now has four parameters (`vesselId`, `lateGpsFixes`, `ct`, `immediate`), which CLAUDE.md says should be an options class; a small change if wanted.
- **Waits on:** Navin: decision.

### 248. Tracking writes audit before refusing, and a second tracking write answers Busy (Claude, 2026-12-31)

- Found by the write-tools agent. `OwnerEndApi` and `StayKindApi` write their audit entry and take the run lock before the store refuses, so a refused `set_leg_end` on a Stay (or `set_stay_kind` on a Leg) leaves an audit line with no change. Also in its tests a `set_stay_kind` right after a `set_leg_end` (or the reverse) answered "Processing is running, try again" from the run lock; the test clock was frozen, so it may be an artefact, but it should be checked against a real clock. Decide whether the audit entry should be written only after a successful change, and check the Busy answer.
- **Waits on:** Navin: decision, then an agent.

### 261. Flaky spec: the New job dialog by keyboard, under one worker (Navin, 2027-01-01)

- `logbook-maintenance.spec.ts:488` "the New job dialog works by keyboard and returns focus to its opener" failed once in a run of the logbook group with `--workers=1` and passed 10 of 10 alone. Not investigated.
- Repro (2027-01-01, main session, serverless, one worker): 1 failure in 30 runs. The failing run timed out in a focus poll (`readFocus().inDialog` stayed false for 5 s) with the dialog visible, so focus did not move into the modal. Cause of that lag not found; the spec's own comment already says it "can lag under load".
- **Waits on:** agent: find why focus stays outside the open dialog, and fix it (the page if it is a real bug, the spec if not).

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
