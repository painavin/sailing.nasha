# Open items

> Status: **DRAFT** (2026-12-11). The live list of what is still open, so a tangent never loses the main thread.

## How to use this list

- Every item has a **number that never changes**. A new thing gets the next number. It does not take the place of an item.
- When an item is done, it gets removed from this document.
- Each item says who it waits on: **Navin**, **an agent**, or **Claude** (main session).
- Starting a tangent: Anything that is not on this list is a tangent and gets added to the list. When that is finished, the item is deleted and we return to next item on the list. Write in chat "tangent: X, return to #N" when a new item is added to the list. When the tangent is merged or dropped, the reply ends with "Back on the list: next is #N".
- **Agent reports are triaged before the reply.** Each unresolved finding, follow-up, decision for Navin or oddity an agent lists becomes an item with a number and who it waits on, or is named as accepted. The reply says "added as #N" for each. A report that is not triaged is not finished.
- **Anything noticed while working** (a failing test, a stale doc line, a limit found in passing) goes on the list the same way.
- **Closed table:** the `#` column holds only the item number (blank when the work had none); the words go in the `Item` column. One row per closed item, with the date in the last column.
- **Commit the list.** After changing the list, commit it with the next commit, and say so when it is sitting uncommitted.
- At the end of a session, update the status section of [docs/README.md](../README.md) from this list.

## Open

### 44. S5: hide a single passage from the public (from #38)

- First version built by an agent on the branch `agent/passage-visibility` (commit `8849db4`, worktree `.claude/worktrees/agent-passage-visibility`): an eye on every Leg card, Owner only; a separate hidden-passage document hidden by time span; decision #100. The independent privacy review (`/tmp/privacy-review-3.md`) said **safe after fixes** (#51). Navin decided (2026-12-11) to rework it: visibility becomes a field on the Leg (no separate store, no span overlap, no hash in the stamp); a rebuild carries the field over by Leg id and warns, with `--confirm` or the Process button's confirmation, about hidden passages whose id no longer exists. A new agent does the rework on the same branch. **Waits on:** the rework agent, an independent re-review, then Navin's go to merge into `main`. The override text half of S5 is not built.

### 40. Alarm recipients: the sender does not exist yet (from #14)

- `Nasha:Alerts:Recipients` is read by no production code yet; only tests read it. Reading it unset throws `InvalidOperationException` with a fixed message (default empty, `MinItems` 1), which is loud and by design; tests now cover unset, empty, one, several in order, an invalid item and a store failure. **Rule for the sender when it is built:** read through `GetAsync`, let that exception fail loudly, and raise its own alarm if nothing can be delivered. Two small leftovers: the message says "at least 1 entries" (grammar), and the store-failure message carries the store's own text, which has not been audited. **Waits on:** the alerts work; the two leftovers wait on Navin's go.

### 41. Hand runs: leftovers from the run lock (from #14)

- A hand step has no time budget: one that outlives the lease (5 minutes by default), most likely a `--rebuild` on a large log, can be taken over by a queued run. Documented as a known limit. Decide: leave it, or give the hand step a longer lease or a lease renewal.
- An applied hand `process` or `public` writes two audit entries: the processor's own (actor `segments` or `public-passages`) and the new one naming the person and `source:cli`. Decide: accept, or drop the new one.
- `Conflict` to `Busy` is mapped in two places (`ProcessApi` and `ProcessRunner.RunHandStepAsync`). Small cleanup.
- **Waits on:** Navin.

### 42. Small leftovers from the time zone merge and the Bicep test (from #14)

- The reference's "Used by" column names one consumer per key, so the merged boat time zone says only `LogbookApi`, not the splitter (`_consumers` holds one per key). Decide: allow a list, or leave.
- `AboutFactsMatchBicepFacts` compares only the first number in the shown text, so a changed unit ("20 GB" to "20 MB") is not caught. Accepted unless Navin wants it stricter.
- **Waits on:** Navin.

### 45. Leftovers from listing the constants (from #39)

- Not listed on purpose: the two NashaWeb basemap cache-control values (`TilesCacheControl`, `AssetCacheControl`, one day; the CLI cannot see the web host), exit codes, read chunk sizes, daylight-saving steps and the Cosmos batch limits.
- Drift risks: `PrivacyZones.MaxZones` and `PublicTrackingOptions.MaxPrivacyZones` are both 50 and nothing enforces that; `ProcessRequestHandler.MaxAttempts` (3) must equal `maxDequeueCount` in `Webs/NashaFn/host.json` and nothing enforces it. A test or one shared constant would fix each.
- Literals inside methods that matter and are not named constants: the 2 s delay in `AcsInviteMailer.cs:71`, `Take(24)` in `RequestTimer.cs:157`, the 90 s termination timeout in `Apps/NashaApp/Program.cs:35`, and the `toleranceM > 1_000_000` stop in `PublicPassagesBuilder.cs:301`. Naming them would make them listable.
- **Waits on:** Navin.

### 46. Settings export and import with the CLI (from #40)

- Built by an agent on the branch `agent/settings-export-import` (commit `a711ace`, worktree `.claude/worktrees/agent-settings-export-import`): `NashaApp settings export [--template]` and `settings import --file [--apply] [--confirm] [--replace]`, decision #101, deploy runbook step 5.6; 4422 .NET tests pass on the branch. Format: indented JSON, areas then sections then keys as in the settings reference. The independent review found one blocker (#52) and findings (#53); the fixes are on the branch (see those items). **Waits on:** a short second review of the privacy handling, then Navin's go to merge into `main`. Leftovers are #50.

### 47. Season timelapse on the landing page (S9, L8)

- Requirement S9 (headline feature): replay a season as an animated track on the map, shown on the landing page; also a single passage and every track ever sailed, with speed controls and a draggable timeline, journal entries and photos where they were taken, optional speed and wind overlays, a share link and a later MP4 export. The public and shared versions follow the privacy rules (delayed, zones trimmed, never the current anchorage, hidden passages left out). Built today: only the crew page's Play card, which replays the one picked passage (`PlayCard.tsx`, `playback.ts`, `use-player.ts`). Not built: the season replay, the landing-page one, the public timelapse, the server-simplified tracks per passage and season, sharing and export. Needs a design first (what the landing page shows, how a season is chosen, what the server precomputes). **Waits on:** Navin (scope and design), then an agent.

### 48. Hiding a passage blanks the whole public list for about five minutes (from #44)

- After a toggle the stored public record no longer matches its stamp, so `GET /api/public/passages` is empty until the queued run rebuilds it (about `Nasha:Tracking:Process:DelayMinutes`, 5 minutes by default). It hides everything for a while, not only the toggled passage. Options: accept; or filter the hidden spans at read time in `PublicPassagesApi` (immediate, and the record stays served); or run step 2 inside the toggle call. A passage hidden a moment ago can also stay visible for up to about 6 minutes in a visitor's cache (the 300 s HTTP cache plus the 60 s memory cache): documented. **Waits on:** Navin.

### 49. Leftovers from the passage visibility work (from #44)

- `publicVisible` means "not hidden by the Owner", not "published": the newest Leg or one inside the delay shows "Visible to the public. Hide it." although the public cannot see it yet. Decide the wording.
- A hidden span that matches no Leg (after a re-split) cannot be shown again from the UI and counts against the cap of 500.
- The Editor role has no e2e case (`SignInState` has no editor); it is covered in .NET only.
- The site has no DOM test library, so the click, stop-propagation and focus ring are covered by e2e only.
- **Waits on:** Navin.

### 50. Settings import leftovers (from #46)

- No alarm setting can be exported or imported yet: every `Nasha:Alerts:*` row is not wired, so the alarm rules of import (confirm needed, recipients never emptied, `--replace` keeps them) are tested only on a catalog where those rows are wired.
- The dry run and the apply are separate runs; the ETags protect only the window inside the apply. A true "dry run now, apply later" guarantee needs a plan token passed back like `--if-match`.
- The Sensitive flag hides numeric alarm thresholds in the diff (as `settings list` does) although the audit shows them; a zone's name appears in the audit (existing behaviour).
- A dry run exits 0 even when `--apply` would be refused for lack of `--confirm` (as `set` does); an unexpected apply failure is reported as `Busy` (no infrastructure kind).
- **Waits on:** Navin.

### 51. Fixes the privacy review asked for on passage hiding (from #44)

1. **Medium:** showing a Leg removes every hidden span that overlaps it (`HiddenPassages.cs:77`), so a Leg that was re-split can make a sibling Leg public at the next run while its card still says hidden (the page updates only the clicked card, `passage-visibility.ts:64`, `PassageCard.tsx:110`). Fix: on show keep the other overlapping Legs hidden by re-adding their spans, and reload the flags after every toggle.
2. **Medium-low:** hiding the open Leg saves only the span so far (`PassageVisibilityApi.cs:104`); if a later run moves that Leg's start past the saved end, it publishes after the delay. The docs' "never" (`gps-fix-processing.md` section 6.9, `public-passages.md:60`) is too strong. Options: refuse to hide an open Leg, or let the hidden span grow with its Leg. **Waits on:** Navin.
3. **Low-medium:** a malformed hidden entry fails open (`CosmosPassageVisibilityStore.cs:112`): an entry without `end` reads as year 1 and hides nothing, and start after end is accepted. Fix: required fields on `HiddenPassage` and a start-not-after-end check; an unreadable entry must fail closed.
4. Two mutations survived: dropping hidden Legs from the hold-back references (`PublicPassagesBuilder.cs:165`) and moving the Owner check after the body read in `SetPassageVisibility.cs:40` fail no test. Add tests; F1 to F3 need tests too.
5. The eye's wording "Visible to the public" is shown on Legs the rules still withhold; change the text (the review rates this slightly higher than I did). Also #49.
- **Waits on:** an agent for 1, 3, 4 and 5; Navin for 2.

### 52. Import `--replace` resets privacy settings the file never mentioned (from #46, blocker) - FIXED on the branch

- Was: `PlanAbsent` kept only the alarm rows, so a short file plus `--replace --confirm` removed every zone and lowered the delay and hold-back.
- Fixed on `agent/settings-export-import`: `SettingsTransfer.IsKeptByReplace` derives the kept set from the catalog (any setting with a confirmation rule, plus the Alerts and devices and Public and privacy areas); the dry run lists each as "kept" with a line saying why. Tests: zones, delay and hold-back with an unrelated-key file, a file naming the key, a key at its default, the delay at 0 under `--replace`. Docs: decision #101, admin settings section 11, deploy runbook 5.6. **Waits on:** the second review.

### 53. Non-blocking findings of the settings import review (from #46)

- Fixed on the branch: (1) a symlinked folder or dangling link into the repo (links are resolved before the repo check); (2) `exportedFrom` is read: a mismatch warns in the dry run and `--apply` needs `--confirm`; (3) apply writes tightening changes (`SettingsTransfer.IsTightening`) before the rest, with no lock against `ProcessRunner`; (4) prod export and the import dry run need the owner sign-in (`settings list` is unchanged: typed word only); a long-form entry with no `value` is an error, so `--replace` never resets it; the long file header is shortened.
- Still open (item 5, Navin: later): a short 0644 window on an existing export file, an unbounded read of special files such as `/dev/zero`, invitation emails not marked `Sensitive` (latent), no audit marker tying the keys to one import.
- Test gaps still open: a world-readable file, a huge or exponent number, an alarm key against the real catalog. **Waits on:** Navin (when to do item 5).

### 4. Azure (each step needs Navin's approval)

- Queue pieces: the poison queue alert and the function app queue settings exist; the queues themselves could not be listed from the sandbox (proxy 403). Proof is pressing Process positions again after a deploy. **Waits on:** Navin.
- Basemap: in production already (fonts 1,024 files, sprites 8, `tiles.pmtiles` 130.7 GiB plus a dated copy `tiles-20261209.pmtiles`, about $5 a month in storage). Not yet verified, per the refresh runbook: the `Nasha:Basemap:TilesFile` setting and the `current.json` fallback. **Waits on:** Navin (check the setting on the settings page; I can read the blobs).

### 5. Only Navin can do these

- Close the sign-up window. It was meant to close around 2026-12-11. Claude never closes it.
- Register TOTP and require MFA on the admin account.
- Remove the temporary Edit permission rule for the deleted `PublicPassagesApi.cs` worktree path.

### 6. Design questions

- Place names: OSM, the NGA World Port Index or Natural Earth.
- D2 stay classification (nights at anchor, on moorings, in marinas).
- S6 live feed: Crew and the Lookout see the exact, live position, including inside a privacy zone. Built as the last known GPS fix only; there is no live feed. Decide when the boat side can send live data.
- The GeoTimeZone package: not added. The boat time zone setting covers it for now.

### 13. Simplification candidates

- From the fix-processing doc, section 15: public builder re-slices raw fixes per Leg; the six-field stamp and the segment-set hash; three caches in a row; 14 builder rules and two zone trims; steps 2 and 3 separate with no stamp on the stats; duplicated helpers. Go through them once the doc is merged. **Waits on:** Navin.

### 15. Decision log

- Decisions #42, #44 and #56 come closest to full supersession. Archive them, or leave them. **Waits on:** Navin.
- A "current rules" digest page was offered and not requested.
- The `docs/plan/gps-tracking.md` row "TTL between 30 and 90 days" is still a proposal. Mark it superseded by decision #82, or leave it.

### 18. Settings still to wire

The owner's settings page lists every setting; those below still show "Coming soon" because nothing reads them yet ([settings reference](../guides/settings-reference.md), "Coming soon" status; how to wire one: [admin settings guide, adding a setting](../guides/admin-settings.md#3-adding-a-setting)).

- [ ] Wire the rest as their features are built (per-passage visibility, boat devices, public override).
- [ ] Wire the settings the site holds its own copy of: the photo and PDF limits, the photo long edge, the season text (cruising region and general plans), the boat name, the hailing port, the theme, the units and the default map view. They need a public endpoint (an anonymous read with a fixed list of keys, never `GET /api/settings`) or a front-end change.

### 33. Pre-push rule in CLAUDE.md

- Proposed sentence for "Build, Test and Change Management": "Before any push, run every CI check, not a hand-picked subset: for the site that is `pnpm check`, `lint`, `format:check` (fix with `pnpm exec prettier --write <file>`), `test`, `build`, `test:dist` and `api:types:check`, and for .NET `dotnet format Nasha.sln --verify-no-changes`. `scripts/check.sh --skip-e2e` runs all of these, so prefer it over typing the list." Also: `pnpm lint` needs `pnpm check` first on a fresh checkout (it generates the Astro types). **Waits on:** Navin's approval.

## Closed

| # | Item | Closed |
|---|---|---|
| 1 | Public passages and stats read the stored segments | 2026-12-11 |
|  | Privacy review, and the best-effort simplification of the zone rule and the stats miles (decision #94) | 2026-12-11 |
|  | Privacy zone saved on the live site; the private env file and helper script deleted | 2026-12-11 |
|  | Zone dialog with a map, and the start near the browser's location (header change approved, decision #97) | 2026-12-11 |
|  | One shared rate limiter (decision #95) | 2026-12-11 |
|  | Process positions button, Owner only (decision #96), and the People list at scale | 2026-12-11 |
|  | Small fixes: the hold-back label, the `FastStoreDays` text, the basemap runbook, the "Latest fix" doc | 2026-12-11 |
|  | "Segments last built through" stays as the end of the newest stored segment | 2026-12-11 |
|  | Decisions #94 to #97 written | 2026-12-11 |
|  | Delay change built and committed locally (`0cf58d6`) | 2026-12-11 |
| 8 to 11, 25, 28 | Closed before this table was kept; the titles were not recorded | 2026-12-11 |
| 20, 22 to 24 | GPS fix rename: names in code and docs, the stored and wire names (clean break, no migration), the reimport plan | 2026-12-11 |
| 21 | Independent re-look findings fixed and pushed | 2026-12-11 |
| 27 | Mermaid diagrams in all docs | 2026-12-11 |
| 12 | Lifetime stats read only the stored segments and are live (decision #98) | 2026-12-11 |
| 16 | Rules-off runs publish without a privacy zone (Process positions button and queue) | 2026-12-11 |
| 29 | Hold-back reference from the end of the newest segment | 2026-12-11 |
| 30 | An unreadable stamp logs its own fixed warning | 2026-12-11 |
| 31 | gitleaks ignores the public Azurite key in the built site output | 2026-12-11 |
| 32 | CI format check fixed (`7c8837c`) | 2026-12-11 |
| 34 | Docs link check in CI: dropped by Navin, not needed | 2026-12-11 |
| 35 | `scripts/check.sh` already runs `dotnet test` with `-m:1`; nothing to change | 2026-12-11 |
| 36 | Stats live-data amendment applied (decision #98) | 2026-12-11 |
| 37 | Explicit types instead of `var` in all C# (about 7,000 uses in 351 files); rule in `.claude/CLAUDE.md`; `.editorconfig` makes a new `var` a build error | 2026-12-11 |
| 3 | Privacy limits listed as fixed constants in the settings reference (47 listed, the rest are #39); `CLAUDE.md` privacy lines say the rules can be off; the requirements differences are #38 | 2026-12-11 |
| 14 | Boat time zone settings merged into one; the two guessed defaults confirmed (5 notes, 60 requests a minute); alarm recipients read tested (the sender is #40); applied hand runs take the run lock (leftovers #41); About facts checked against Bicep by a test; gap label and `latest` route rule done earlier | 2026-12-11 |
| 2 | Before anything deploys: Process positions pressed on production; the live stats show 1,134.9 nm from `stored-legs-2` and the public passages answer has 11 passages (the newest and withheld ones left out); CI green on `6c54262`; the rate limiter keys on the real client address (75 calls with forged `X-Forwarded-For` values drew a 429, so the forged first entries did not give separate limits) | 2026-12-11 |
| 43 | Lifetime Passages counter counts Legs (decision #99); `docs/plan/gps-tracking.md` row 88 still words a passage as a journey between two places, which decision #99 supersedes | 2026-12-11 |
| 38 | Requirements S2 to S4 and S8 updated to match the code (S2 to S4 in the earlier edit; S8 marks nights by kind and countries as pending); S5 is #44, the S6 live feed is in #6; the `CLAUDE.md` location line corrected | 2026-12-11 |
| 26 | Old-name GPS fixes and the reimport: local and Azure `telemetry` reimported from the Garmin file (6,120 GPS fixes from 2025 on), segments rebuilt (13 Legs, 13 Stays), Process positions pressed, live stats and public passages checked; rebuilds now remove segments in an old stored shape unread | 2026-12-11 |
| 39 | Borderline fixed constants added to the settings reference (47 new, 94 in all; new areas for logbook caps, timeouts and retries, audit log and command line only); leftovers are #45 | 2026-12-11 |
| 7 | Docs housekeeping: dropped as an item; updating the status section of `docs/README.md` stays a session-end rule in `CLAUDE.md` | 2026-12-11 |
| | DNS apex: what-if showed no real change (both hostnames Ready, apex A record present, token committed); no deploy and no redirect needed | 2026-12-11 |
| | `raw` container exists (storage list, and the import kept its raw file there) | 2026-12-11 |
| | Production stats (live and correct) and the basemap upload: the basemap is live from the portal world-copy runbook, so the local `basemap-upload.ps1` extract was not needed and the script is removed | 2026-12-11 |
