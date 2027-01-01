# Open items

> Last updated: 2026-12-31. The live list of what is still open, so a tangent never loses the main thread.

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

### 231. Audit log you can search: an index, an Owner route and an assistant tool (Navin, 2026-12-31)

- Today the audit log is write only: one immutable append blob per vessel per UTC day, no index and no read side, so "when was project X last changed" or "show me every time it was modified" means reading blobs by hand. Wanted: (1) a coverage review: a list of realistic questions, each checked against what an entry records today, writers fixed where an entry lacks context (for example a note or task entry recording its project), and the missing actions (post create and update, person create and update, device certificates, commands, alarm responses) proposed to Navin, not added; (2) a rebuildable Cosmos `audit` container as the index (the blobs stay the record), written after the blob append, with a rebuild command; (3) an Owner-only search route (404 below Owner); (4) the Owner-only read tool `search_audit_log`. Navin deploys the Bicep change after a preview.
- **Built** on branch `agent/audit-search`, staged in `main` (2026-12-31, not committed). The command is `NashaApp audit reindex` (the word "rebuild" is forbidden in code by a test). Design in [audit-search](../architecture/common/audit-search.md). **Navin runs, in order:** `scripts/deploy-infra.ps1` preview (expect one Create: the `audit` container) then deploy; push to `main`; `NashaApp audit reindex --env prod` (dry run), then `--apply`; check the Cosmos path after the first `--apply` (it has never run against a real container); delete any old local SQLite file once (no `parent_id` column). Entries written before this change cannot answer "everything under project X".
- **Waits on:** Navin: the deploy and reindex steps.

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

### 238. Audit log: which missing actions to add, and the promise wording (Claude, 2026-12-31)

- The feature promises every edit, command, role change and device certificate, but not written today: post create and update (only publish, take-down and delete are), person create and update, alarm acknowledgements and escalations, device certificates and boat commands (not built yet). Role changes are in Entra's own log, kept 7 days on the free tier. The agent recommends adding post and person entries (field names only) and alarm acknowledgements, writing the certificate and command entries when those are built, and changing the wording to: "an audit log of every edit the site stores, every command sent to the boat and every device certificate issued or revoked; role changes are in Entra's own log" (already in the features note for acceptance).
- **Waits on:** Navin: decision, then an agent.

### 239. Audit log: should a Stay kind entry carry the Stay's id? (Claude, 2026-12-31)

- The entry's target is `segments:nasha` on purpose (no id, time or value), so "when did this Stay's kind change" answers when but not which Stay. Adding the id is a privacy choice.
- **Waits on:** Navin: decision.

### 240. Audit log: one filter for "what was deleted" (Claude, 2026-12-31)

- There is no single delete filter; "what was deleted this month" is six queries. Option: an action suffix or a `delete` flag on the search.
- **Waits on:** Navin: decision.

### 241. Tidy Tests/Scripts: group the scripts by category and delete the ones no longer needed (Navin, 2026-12-31)

- `Tests/Scripts` held 24 files, many of them finished one-offs; the 11 finished one-offs were deleted on 2026-12-31 (`trial1-get-token-and-call.sh` and `seamap-extract.ps1` stay: docs still use them). Still wanted: one script per category that takes an action argument (for example `entra.ps1 sign-in|list-domains|create-connector-client`), read-only or preview by default, typed `yes` before a change; Every doc, guide and comment that names a moved or deleted script is updated in the same change (`docs/guides/deploy.md`, `basemap-refresh.md`, `people.md`, `mcp-connector.md` and others; search for each file name first). Proposed grouping: `entra.ps1` (sign-in, list-domains, create-connector-client), `email.ps1` (check, verify), `prod-checks.ps1` (audit-counts, future-gps-fixes, verify-logbook, reprocess-stays), `basemap.ps1` (geonames-pmtiles, geonames-upload).
- **Waits on:** Navin: the go-ahead on the grouping, then an agent.

### 242. Claude Code cannot sign in to the connector: the browser lands on the site's 404 page (Navin, 2026-12-31)

- `claude mcp add --transport http --client-id <svnasha-mcp-client> ... https://www.svnasha.com/api/mcp` fails: first with a 405 on dynamic client registration, then (after the localhost redirect was added to the client) with the site's 404 page in the browser. Suspected cause: Claude Code does not use the `resource_metadata` address in our 401 (`/api/mcp/resource-metadata`, which works) or cannot read the Entra authorization server's metadata, so it falls back to `https://www.svnasha.com/authorize` and `/register`, which do not exist. The standard addresses `/.well-known/oauth-protected-resource/api/mcp` and `/.well-known/oauth-authorization-server` on `www.svnasha.com` are also 404. Checked 2026-12-31: Entra's own metadata is fine (the path-inserted RFC 8414 address `https://svnasha.ciamlogin.com/.well-known/oauth-authorization-server/<tenant>/oauth21/2026-08` answers 200 with an authorization endpoint, S256 and no registration endpoint), so the gap is on our host. Fix: serve the protected-resource metadata at the standard address `/.well-known/oauth-protected-resource/api/mcp` (and `/.well-known/oauth-protected-resource`) on `www.svnasha.com`, the same document as `/api/mcp/resource-metadata`; add `/.well-known/oauth-authorization-server` only if that is not enough. Also consider answering a `GET /api/mcp` with the same 401 instead of 405.
- **Built** on `agent/connector-well-known` (2 commits, not staged): the standard well-known addresses on both hosts, an SWA rewrite rule, and a 401 for a tokenless GET or DELETE on `/api/mcp`. The SWA rewrite could not be verified locally: after the site and Functions deploy, `curl https://www.svnasha.com/.well-known/oauth-protected-resource/api/mcp` must return the JSON, then retry `claude mcp add`. The new vitest was not run.
- **Waits on:** Navin: stage into `main`, deploy, try.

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
