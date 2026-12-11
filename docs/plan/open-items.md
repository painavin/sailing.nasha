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

- First version built by an agent on the branch `agent/passage-visibility` (commit `8849db4`, worktree `.claude/worktrees/agent-passage-visibility`): an eye on every Leg card, Owner only; a separate hidden-passage document hidden by time span; decision #100. The independent privacy review (`/tmp/privacy-review-3.md`) said **safe after fixes** (#51). Navin decided (2026-12-11) to rework it: visibility becomes a field on the Leg (no separate store, no span overlap, no hash in the stamp); a rebuild carries the field over by Leg id and warns, with `--confirm` or the Process button's confirmation, about hidden passages whose id no longer exists. The rework is done on the same branch (last commit `bcf4a42`; 4448 .NET tests, site and dist tests pass in its sandbox; e2e edits only read, I run `pnpm test:e2e`). #51 points 1, 2 are moot, 3 is replaced by fail-closed reads, 4 and 5 are fixed. **Waits on:** my e2e run, the independent privacy re-review (the live public path and the timelapse seam together), then Navin's go to merge into `main`. The public answer is now computed at request time (decision #103, last commit `f0deb60`, step 2, the stored record and the stamp are removed; .NET 4443 pass in its sandbox; e2e edit to `admin-settings.spec.ts` only read). Leftovers are #56 and #60 to #61; #54 and #55 were accepted (closed). A hide shows for visitors within the cache windows (about six minutes at most; only the host that took the toggle drops its memory copy at once). The override text half of S5 is not built.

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

### 47. Season timelapse card on the stats page (S9, L8)

- Built by an agent on `agent/season-timelapse` (last commit `8547c58`, worktree `.claude/worktrees/agent-a0f77990d6f71606f`, decision #102): the card replaces the teaser on the stats page with a year dropdown, the map, the Live panel and the Play bar; `GET /api/timelapse/years` and `GET /api/timelapse/years/{year}` (one consolidated track per year, a break between Legs, no stays); Anonymous and Guest read only the public source through one seam (`ITimelapsePublicLegs`), Lookout and above read stored Legs; no new privacy rules; a year of sample data is about 250 to 280 KB uncompressed (nothing thinned). The agent ran the full e2e suite (260 passed, 8 skipped); I still run it myself. L8 now says the stats page. Not built: single-passage replay, every track ever sailed, journal and photo markers, speed and wind overlays, share link, MP4 export.
- **Waits on:** the independent privacy review (it holds the role split and the seam), the seam swap to the live public source when `agent/passage-visibility` merges, my own e2e run and a look at the map through NashaWeb (the map itself was never rendered in the agent's tests), Navin's answers in #58, then Navin's go to merge.

### 48. Hiding a passage blanks the whole public list for about five minutes (from #44)

- After a toggle the stored public record no longer matches its stamp, so `GET /api/public/passages` is empty until the queued run rebuilds it (about `Nasha:Tracking:Process:DelayMinutes`, 5 minutes by default). It hides everything for a while, not only the toggled passage. Options: accept; or filter the hidden spans at read time in `PublicPassagesApi` (immediate, and the record stays served); or run step 2 inside the toggle call. A passage hidden a moment ago can also stay visible for up to about 6 minutes in a visitor's cache (the 300 s HTTP cache plus the 60 s memory cache): documented. **Waits on:** Navin.
- **Navin's answer 2026-12-11:** computing the public answer at request time instead of the stored record (decision to be added) removes this problem. The rework agent is building it on `agent/passage-visibility`; this item closes when that merges (done on the branch, decision #103).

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

### 53. Settings import: smaller findings still open (from #46)

- Fixed and merged: a symlinked folder or dangling link into the repo, the `exportedFrom` mismatch, write order (tightening first, numbers compared), the Owner sign-in on prod export and the import dry run, an audit error after the store write.
- Still open (Navin: later): a short 0644 window on an existing export file, an unbounded read of special files such as `/dev/zero`, invitation emails not marked `Sensitive` (latent), no audit marker tying the keys to one import. Test gaps: a world-readable file, a huge or exponent number, an alarm key against the real catalog. **Waits on:** Navin (when to do these).

### 56. Passage hiding: smaller leftovers (from #44)

- No test for a toggle racing a step 2 run (the parts are tested separately); a repeat toggle is audited again (the audit goes first, and carries no id); focus on the disabled eye while a toggle is pending (F9, also #49); the rebuild dry run reads old-shape documents tolerantly while the non-rebuild path still throws on them (as before). **Waits on:** Navin.

### 57. Settings import: leftovers of the fixes (from #53)

- The production guard tests run `ProductionGuard` with `action.WritesFor(parsed)`, not the whole verb pipeline, so "export on prod needs the Owner check" is not tested end to end. A long-form entry with no `value` now refuses the file in every mode (before, a plain import skipped it): a small behaviour change, recorded in decision #101. - Second review (`/tmp/settings-export-import-review-2.md`): verdict MERGE AFTER FIXES. One blocker, N1 (a lowered hold-back counted as tightening, so it could be written before an added zone): sent to the fix agent. Not blocking, for Navin: N3 an exception during the audit step after the store write is reported as "not written" (asked of the agent if cheap); N4 (`--confirm` is one flag, so confirming the environment warning also confirms every other pending loosening) and N5 (`--replace` still resets the settings that only indirectly shape the public side: `StatsSince`, `BoatTimeZone`, the leg and stay tuning, `PublicRateLimitPerMinute`) are ACCEPTED by Navin (2026-12-11); N2 untested symlink cases (link chains, a link target with `..` through another link), plausible only with a deliberate attack by the Owner; the checks before the guard in `BuildServices` and the startup validator were not examined (they are the same for every verb).
- N1 and N3 were fixed before the merge (commit `ee1bc98`, merged into `main` by fast-forward). **Waits on:** Navin (N2 and the guard test gap are low priority).

### 58. Season timelapse: choices for Navin (from #47)

1. The public sees times in UTC, the boat's zone is shown to Crew and above only (the agent's call, because the boat's zone hints at where she is). Confirm or change.
2. A Leg belongs to the year it started in, so one crossing New Year plays in the earlier year in full. Confirm.
3. The Live panel is reused for the replay with new text ("GPS fix at the played point", "Voyage replay"); the collapsed strip shows the time. Confirm the wording.
4. Switching year unmounts the voyage while the next year loads (a brief flash). Accept, or keep the old year until the new one arrives?
5. The default speed is the shared 100x; a year may want a faster default.
6. Until the live public source lands, a hide shows the public timelapse "No passages to replay yet." for a few minutes (same as #48; ends with it).
- **Waits on:** Navin.

### 59. Season timelapse: cleanups (from #47)

- Now unused: `src/lib/geo.ts` (`haversineKm`, `boundsOf`, `GeoBounds`), the `GeoPoint` type in `boat-data.ts`, the `regionMap` sample flag. `useTheme` and `useNarrow` exist three times (`WherePublic`, `WhereCrew`, `timelapse/use-environment.ts`). `tech-stack.md` still proposes deck.gl `TripsLayer`, the build uses MapLibre lines and a playhead. `docs/plan/plan.md`, `parallel-work.md` and `gps-tracking.md` still describe the timelapse on the landing page. `docs/guides/e2e-specs.md` should say that a stale preview server on port 4400 from another checkout can fool the e2e run (run it with `NASHA_E2E_SERVERLESS=1`). `pnpm lint` shows 8 errors in the agent's worktree on files it did not touch (`import.meta.env` types): check on `main`.
- **Waits on:** Navin (when to clean up).

### 60. Live public passages: cost of each uncached request (from #44)

- Each uncached request reads the Legs and the GPS fixes they span, then builds the answer. It is bounded by the 60 s memory cache per host instance, the rate limit and one read at a time, but a long history makes each computation heavier. A stored cleaned line per Leg would avoid it (gps-fix-processing section 15). A computation already running when a toggle clears the cache may store an older answer for up to one cache window (accepted, not tested). **Waits on:** Navin (only if a slow answer shows up).

### 61. Old `public-passages` document in production Cosmos (from #44)

- Nothing reads or writes it after decision #103. `logbook verify` still lists `public-passages` as a known type so an old document does not look unknown. Deleting it from Cosmos is an Azure data change: needs Navin's approval, with a look first. **Waits on:** Navin.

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
| 54 | Passage hiding: a crash during a rebuild loses the flags; Navin accepts the risk | 2026-12-11 |
| 55 | Passage hiding: a normal run that drops a hidden Leg only reports it; Navin accepts | 2026-12-11 |
| 46 | Settings export and import with the CLI, merged into `main` (decision #101); the blocker `--replace` resetting privacy settings (#52) and the review findings 1 to 4 and the Owner sign-in were fixed first | 2026-12-11 |
| 52 | Import `--replace` resets privacy settings the file never mentioned: fixed before the merge | 2026-12-11 |
