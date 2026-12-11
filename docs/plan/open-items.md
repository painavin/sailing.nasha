# Open items

> Status: **DRAFT** (2026-12-11). The live list of what is still open, so a tangent never loses the main thread.

## How to use this list

- Every item has a **number that never changes**. A new thing gets the next number. It does not take the place of an item.
- When an item is done, it gets removed from this document.
- Each item says who it waits on: **Navin**, **an agent**, or **Claude** (main session).
- Starting a tangent: Anything that is not on this list is a tangent and gets added to the list. When that is finished, the item is deleted and we return to next item on the list. Write in chat "tangent: X, return to #N" when a new item is added to the list. When the tangent is merged or dropped, the reply ends with "Back on the list: next is #N".
- At the end of a session, update the status section of [docs/README.md](../README.md) from this list.

## Open

### 2. Before anything deploys

- Independent re-look at the simplification and the delay change, before the first production run. **Waits on:** Claude (launch it).
- After the push, rebuild the public record and the stats on production (the Process positions button, or `tracking public --apply` then `tracking stats --apply`). Until then the public page is empty and the stats keep the old figure. **Waits on:** the re-look, then Navin.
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

### 10. Five local commits, not pushed

- Committed locally: `0cf58d6` (delay change), `add6105` (settings reference), `88579bc` (decision index), `23bf10c` (fix-processing doc), `876339b` (open items and the plan fold). One more fix is uncommitted: a broken link in `docs/guides/admin-settings.md` that fails a test, so CI would fail without it. **Waits on:** Navin to say commit the fix and push.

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
