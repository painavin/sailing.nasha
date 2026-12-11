# Open items

> Status: **DRAFT** (2026-12-11). The live list of what is still open, so a tangent never loses the main thread.

## How to use this list

- Every item has a **number that never changes**. A new thing gets the next number. It does not take the place of an item.
- When an item is done, it gets removed from this document.
- Each item says who it waits on: **Navin**, **an agent**, or **Claude** (main session).
- Starting a tangent: Anything that is not on this list is a tangent and gets added to the list. When that is finished, the item is deleted and we return to next item on the list. Write in chat "tangent: X, return to #N" when a new item is added to the list. When the tangent is merged or dropped, the reply ends with "Back on the list: next is #N".
- **Agent reports are triaged before the reply.** Each unresolved finding, follow-up, decision for Navin or oddity an agent lists becomes an item with a number and who it waits on, or is named as accepted. The reply says "added as #N" for each. A report that is not triaged is not finished.
- **Anything noticed while working** (a failing test, a stale doc line, a limit found in passing) goes on the list the same way.
- **Commit the list.** After changing the list, commit it with the next commit, and say so when it is sitting uncommitted.
- At the end of a session, update the status section of [docs/README.md](../README.md) from this list.

## Open

### 2. Before anything deploys

- After the push, rebuild the public record and the stats on production (the Process positions button, or `tracking public --apply` then `tracking stats --apply`). Until then the public page is empty and the stats keep the old figure. **Waits on:** the re-look fixes in #21, then Navin.
- After the next deploy, check that the rate limiter's client address is right: it takes the last `X-Forwarded-For` entry and assumes one proxy entry. See decision #95. **Waits on:** Claude.
- Confirm CI is green and look at the live site for the commits that are already on `origin/main`. **Waits on:** Claude.

### 3. Follow-up code and docs

- Hardcoded privacy limits (the zone margin, the jump cut, the caps): decide whether they become settings at all. **Waits on:** Navin.
- Decision #98: the delay is in minutes and 0 switches the public privacy rules off, which supersedes the 24-hour floor. **Waits on:** Claude.
- Wording in `.claude/CLAUDE.md` lines 48 and 49 ("exact places become public only after departure, with the agreed delay"; "privacy zones are always trimmed out") is false at delay 0. Proposed: add "A delay of 00:00 switches the public privacy rules off, a deliberate choice by the owner" and "while the rules are on". **Waits on:** Navin's approval.
- Requirements S2 to S6 and S8 disagree with the code (listed in the fix-processing doc, section 14). **Waits on:** Navin.

### 4. Azure (each step needs Navin's approval)

- DNS apex deploy: run the what-if again first. The earlier attempt hit Azure's queued operation.
- Check that the `raw` container exists.
- Verify the queue pieces: the poison queue alert and the function app settings.
- The production stats and basemap steps from earlier.

### 5. Only Navin can do these

- Close the sign-up window. It was meant to close around 2026-12-11. Claude never closes it.
- Register TOTP and require MFA on the admin account.
- Remove the temporary Edit permission rule for the deleted `PublicPassagesApi.cs` worktree path.

### 6. Design questions

- Place names: OSM, the NGA World Port Index or Natural Earth.
- D2 stay classification (nights at anchor, on moorings, in marinas).
- The GeoTimeZone package: not added. The boat time zone setting covers it for now.

### 7. Docs housekeeping

- Update the status section of [docs/README.md](../README.md) at the end of each session.

### 12. Lifetime stats from the private segments

- Proposal: count the stored Leg segments with only the delay cutoff, so the miles are true (zone stretches and held-back legs count) and the stats stop depending on the public record. Today they follow the published passages. **Waits on:** Navin.

### 13. Simplification candidates

- From the fix-processing doc, section 15: public builder re-slices raw fixes per Leg; the six-field stamp and the segment-set hash; three caches in a row; 14 builder rules and two zone trims; steps 2 and 3 separate with no stamp on the stats; duplicated helpers. Go through them once the doc is merged. **Waits on:** Navin.

### 14. Catalog and code oddities found while writing the reference

- Two settings for one idea: `Nasha:Tracking:Segments:BoatTimeZone` ("Time zone for nights") and `Nasha:Logbook:BoatTimeZone` ("Boat time zone").
- Two wired settings still have guessed defaults: `Nasha:Logbook:LatestNotes` and `Nasha:Site:PublicRateLimitPerMinute`.
- `Nasha:Alerts:Recipients` needs at least one item but defaults to none, so reading it unset throws.
- Four facts hold fixed text that could drift from the code.
- A comment in `SettingDefinition.cs` still gives the zone radius default.
- The label "Gap that ends a segment" is misleading: the splitter never ends a segment at a gap.
- `ProcessRunSource.Cli` is never used: the CLI verbs bypass `ProcessRunner`, so a hand run takes no lock.
- `GET /api/tracking/latest` has no Static Web Apps role rule. Only the server check protects it.
- The stats record has no stamp, so a change to the delay, hold-back or zones empties the public page at once but leaves the stats until the next run.

### 15. Decision log

- Decisions #42, #44 and #56 come closest to full supersession. Archive them, or leave them. **Waits on:** Navin.
- A "current rules" digest page was offered and not requested.
- The `docs/plan/gps-tracking.md` row "TTL between 30 and 90 days" is still a proposal. Mark it superseded by decision #82, or leave it.

### 16. Rules-off mode and the run service

- `ProcessRunner` skips the public step when no privacy zone is saved. At delay 0 zones are irrelevant, so the queued run and the Process button do not refresh the public record in rules-off mode unless a zone is saved. Only `tracking public --apply` does. Small code fix: skip only when the delay is above 0 and no zone is saved. **Waits on:** Navin's go, then an agent.

### 18. Settings still to wire

The owner's settings page lists every setting; those below still show "Coming soon" because nothing reads them yet ([settings reference](../guides/settings-reference.md), "Coming soon" status; how to wire one: [admin settings guide, adding a setting](../guides/admin-settings.md#3-adding-a-setting)).

- [ ] Wire the rest as their features are built (per-passage visibility, boat devices, public override).
- [ ] Wire the settings the site holds its own copy of: the photo and PDF limits, the photo long edge, the season text (cruising region and general plans), the boat name, the hailing port, the theme, the units and the default map view. They need a public endpoint (an anonymous read with a fixed list of keys, never `GET /api/settings`) or a front-end change.

### 20. Rename "fix" to "GPS fix" everywhere

- The agent's patch is ready: `/tmp/gps-fix-rename.patch` (113 files). It reports 2,655 GPS-fix noun uses renamed, 0 left outside the wire names, decision bodies and `.claude/CLAUDE.md`, and 4315 .NET tests, 937 site tests, 258 dist-tests and 253 e2e passed. The full `scripts/check.sh` with the gitleaks history scan did not run in its sandbox. **Waits on:** Navin's go to merge, then Claude (merge, my own checks).

### 22. Stored and wire names that still say "fix"

- Navin decided (2026-12-11): rename them too, with NO migration: a clean break, and the downloaded Garmin data is reimported (`NashaApp tracking import-garmin`, then `tracking process --rebuild`). The agent that did #20 is doing it as a second, incremental patch (`/tmp/gps-fix-wire-rename.patch`): the Cosmos document type and `sourceFixId`, the stored Segment `fixes`, the audit target, the SQLite table and index, `fixCount`, `GetLatestFix` and `LatestFixResponse`, `fixesRead` and the setting key `MinLegFixes`. A stored custom `MinLegFixes` value falls back to the default; old audit rows keep the old name; documents already stored in Azure under the old names stay unread until deleted (Navin decides). **Waits on:** an agent, then Navin (what to do about old-name documents in Azure), then Claude.

### 23. `.claude/CLAUDE.md` terminology rule

- Proposed sentence: "Say 'GPS fix' (code: `GpsFix`, `gpsFix`; files: `gps-fix`) for a position report, never bare 'fix', so it is never confused with a bug fix; stored and wire names that already say `fix` stay until a migration is approved." The `fixIdx` loop-variable example in CLAUDE.md line 65 should become `gpsFixIdx`. **Waits on:** Navin's approval.

### 24. Browser "cached fix" wording

- `docs/guides/admin-settings.md:171`, `browser-position.ts:11` and `browser-position.test.ts:28` say "cached fix" for the browser's geolocation answer. Left because it is the browser's own term. Change it, or leave it. **Waits on:** Navin.

### 21. Fixes from the independent re-look (report: /tmp/privacy-review-2.md)

- **Newest fix not always a reference (medium):** `FixReads.cs` lines 70 to 73. A glitch dated ahead that falls on today's UTC date makes the read start at today and miss the real newest fix of a stale feed; the comment says the opposite. Fix: read from the newest day strictly before today, add a same-day test. **Waits on:** an agent, after the rename (#20) is merged, since it renames this file (now `GpsFixReads.cs`).
- **Public texts false (medium):** `PrivacyCard.astro` and `privacy.astro` say a region, never a point. The map shows real GPS fixes to 4 decimals, and with the rules off the newest passage ends where the boat is. Reword to what is served. **Waits on:** an agent, and Navin's approval of the wording.
- **Old `DelayHours` silently lowered (low to medium):** a stored `DelayHours` above 24 falls back to 24:00 with no confirmation or audit entry. Ask Navin whether a custom delay was ever saved; if so, migrate hours times 60. **Waits on:** Navin.
- **A stamp with no `delayMinutes` reads as delay 0 (low):** make the stamp's parameters required. **Waits on:** an agent.
- **Doc row wrong (low):** `gps-fix-processing.md` (now `fix-processing.md`) says the public endpoint fails when the settings store cannot be read; it uses the last loaded settings. Also the F3 to F9 labels in section 11 reuse the old review's labels with different meanings. **Waits on:** an agent.
- **Test gaps (low to medium):** a delay of 1 to 59 minutes must keep the rules on (the mutation `DelayMinutes < 60` survives); the hold-back `<=` test is padded by `1e-12`; the rules-off filter for fixes dated ahead is never exercised. **Waits on:** an agent.
- **Decision #98** is the review's third finding and is already item 3.

## Closed

| # | Item | Closed |
|---|---|---|
| 1 | Public passages and stats read the stored segments | 2026-12-11 |
| | Privacy review, and the best-effort simplification of the zone rule and the stats miles (decision #94) | 2026-12-11 |
| | Privacy zone saved on the live site; the private env file and helper script deleted | 2026-12-11 |
| | Zone dialog with a map, and the start near the browser's location (header change approved, decision #97) | 2026-12-11 |
| | One shared rate limiter (decision #95) | 2026-12-11 |
| | Process positions button, Owner only (decision #96), and the People list at scale | 2026-12-11 |
| | Small fixes: the hold-back label, the `FastStoreDays` text, the basemap runbook, the "Latest fix" doc | 2026-12-11 |
| | "Segments last built through" stays as the end of the newest stored segment | 2026-12-11 |
| | Decisions #94 to #97 written | 2026-12-11 |
| | Delay change built and committed locally (`0cf58d6`) | 2026-12-11 |
