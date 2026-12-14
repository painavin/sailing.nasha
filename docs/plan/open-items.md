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
- **Keep the Open section sorted by item number, lowest first** (the Closed table stays in the order items were closed). When adding or closing an item, put it in its numeric place.
- **Commit the list.** After changing the list, commit it with the next commit, and say so when it is sitting uncommitted.
- At the end of a session, update the status section of [docs/README.md](../README.md) from this list.

## Open


### 70. Where we are: the region name comes from the last public GPS fix (from #44, S5)

- Navin's decision 2026-12-11: no setting to hide the public location or override its text (the two settings are dropped from the catalog, done 2026-12-12; S5's override half is amended when this is built). The "Somewhere in Florida" heading must come from the last GPS fix that is available to the public, with the privacy policy applied (after the delay, zones trimmed, hold-back), and the API returns the region name for that point. Today the heading, the "This season" card and the landing page read a fixed text in `Webs/NashaSite/src/content/site.ts` (`cruisingRegion`, "Florida"; general plans too, #18).
- Order: this waits for the place-names answers in #90; then an agent builds the API (the region of the last public GPS fix, from the same public source so it can never name a place the public cannot see) and the page, followed by an independent review. **Waits on:** #90, then Navin's go.

### 73. The browser reads the photo and PDF limits and the photo long edge from the settings (from #18)

- The server half (the two byte limits read from `Nasha:Media:MaxPhotoBytes` and `Nasha:Media:MaxPdfMiB`) is merged into `main` (`agent/media-limits`, 2026-12-11). The browser still uses its own copies: `PHOTO.maxBytes` and `PHOTO.longEdges` in `attach/photo.ts` and `PDF_MAX_BYTES` in `attach/attach.ts`.
- To do: put the limits on a signed-in response (the logbook dashboard already carries `BoatTimeZone`), regenerate the API client and the OpenAPI snapshot, read them in the attach code, make `Nasha:Media:PhotoLongEdgePx` the top rung of the shrink ladder (it has no server half), and update the e2e specs that stub that response.
- Leftovers from `agent/media-limits`: the comments at `attach/photo.ts:23` (names `LogbookLimits.MaxPhotoBytes`, which no longer exists) and `attach/attach.ts:14`, and the "50 MiB PDF" prose at `architecture.md:205` and `:207` and `site-design.md:556`, change with this item.
- Until this is done a saved photo or PDF limit changes only what the server accepts, not what the browser shrinks to, so keep `Nasha:Media:PhotoLongEdgePx` "Coming soon". **Waits on:** Navin (go for an agent).

### 76. `e2e/logbook.spec.ts:548` is a load flake (from #40 and #75, Playwright runs)

- Failed once in several full Playwright runs, passes alone (the entry was lost when the list was rewritten; the facts are from the agents' reports). A load flake is fixed, not retried. **Waits on:** Navin (a fix; with #80).

### 77. Alarm review: what is still open before a real alarm is wired (from the independent reviews of the alarm commit, 2026-12-12)

- Fixed and folded into the alarm commit (`80e3c78`): the `--merge` and `--retire-from` refusals, naming not-rung and email-only people, an abort that cancels every receipt, the token checked with Pushover first with the audit first, the thrown-store-failure abort, the audit that survives a failed close, the retried cancel. The final review: safety "safe with fixes", privacy and security "safe to rely on".
- **Fix before any real alarm uses this path (safety):**
  - **N1:** a send whose outcome is unknown can ring a phone nothing tracks (the POST retry after a timeout can leave two messages; every attempt timing out after Pushover accepted one reads "Not rung"; a client cancel mid-send leaves a phone ringing with no receipt). Fix: cancel by the message tag `test-{id}` (Pushover `receipts/cancel_by_tag`) in the abort and when a send ends Unavailable, and word those cases "may have rung". Not built (no `cancel_by_tag` in the code).
  - **`EscalationMachine.OnTimeout`** ignores a timeout while `SentAt` is null, so a lost send event stalls the escalation (`EscalationMachine.cs:149-152`).
  - Both need xUnit tests for the missed, late and duplicate cases (safety rule).
- **Check with a real send:** `PushoverClient.cs:277-280` treats `user: "invalid"` as a dead key and clears it for good; Pushover may say that for a valid key with no active devices.
- **Accepted, low (about 15 notes in the review):** sends run one at a time (about 250 s for five people against the roughly 230 s limit); a pending cancel blocks a new test for about 10 minutes; display names stay in audit entries and the last five stored test alarms after `--erase`; the signed-out return URL carries `pushover_user_key` until the page strips it; wording nits in the audit and the mailer.
- **Waits on:** Navin (go: an agent brief for N1 and `OnTimeout`).

### 78. A title and notes on a passage or stay that survive a rebuild (Navin, 2026-12-12)

- Wanted: the Owner can give a Leg or Stay a title and notes, kept in the database. Proposed design (not decided): a separate `passage-annotation` document in the `logbook` container (id `annotation:{vessel}:{startMs}`; anchor kind, start and end; title up to 120 characters; notes up to 4,000; `titlePublic` default false; who and when; ETag), attached to the Segment of the same kind whose span overlaps the anchor the most, so a rebuild needs no carry-over; an annotation with no match is listed to the Owner, never deleted. Notes never public; a title public only when the Owner publishes it (it could name a place, so the Owner gets a plain warning). Owner and Editor edit through one route (role before body, size cap, audit with field names only). Navin asked whether an annotation id on the Segment, carried over like `publicVisible`, would do instead; see the answer in the thread, to be decided. Also open: whether `--erase` covers notes, and place names (#6) filling the title. **Waits on:** Navin (design choice), then a brief.

### 80. `e2e/season-card.spec.ts:89` is a load flake (from #75, stay integration)

- Failed once in three full Playwright runs, passes alone: it reads localStorage right after the text disappears, so it races the write. A load flake is fixed, not retried. **Waits on:** Navin (a fix; with #76).

### 82. Stay access and integrity review: findings (from review 2 of 3 of 719f48a, 2026-12-12)

- Verdict **safe with fixes**, no blocker: no role gets what only the Owner should, the Owner check runs before the body on both hosts and in the Static Web Apps rules, and a rebuild or run cannot flip a hidden Stay or Leg to public.
- **SHOULD FIX:** (1) `StayKindApi.cs:73-84`: if the kind is saved and `RequestNowAsync` then throws, the Owner gets a 500, and a retry finds the kind unchanged and never queues the recount, so the counters stay stale until the next GPS fix; call it also when nothing changed, or return "saved, recount not queued". (2) the "about two minutes" claim for a recount is optimistic when a run from GPS fixes is already waiting out its delay (`ProcessRequests.cs:94-97`); say it as a known limit in `gps-fix-processing.md:207`.
- Notes: a hide made between a rebuild's read and its purge is lost, and the item becomes public (fix by taking the run lock in both routes or re-reading before the purge); the NashaWeb visibility route lacks `MarkNoStore` (local only); a stored kind written as `"3"` is read as Marina normally but as unreadable by a rebuild (loud); the kind audit is written before the existence and no-op checks (field name only). Not run: nothing was built or tested; no Functions-host test found for `SetStayKind`'s body cap.
- The two should-fix items are built on `agent/incremental-passage-log` (the kind route queues the recount on every successful call, a retry is tested; the doc says the recount is longer while a GPS-fix run waits). **Waits on:** #89 (merge).

### 84. Record pauses inside a Leg (future idea, Navin, 2026-12-12)

- Today a stop that is not a Stay (it lasts under 30 minutes, or it spans no local midnight in the boat's zone) is a pause inside its Leg and gets no entry; the Leg keeps only a total of stopped seconds. Idea: record each pause (start, end, place) so a lunch stop at anchor between A and B can be shown, maybe with a kind (lunch, fuel, swim). Open questions: another Segment kind or a list on the Leg; whether the Owner can hide one (the eye); the privacy rules for a public pause (the same filter as a Stay, with the zone and hold-back); the word "pause" is already used for the plain stop in the glossary; a splitter rules-version change and a rebuild. Not started and not decided. **Waits on:** Navin (when, and the design).

### 90. Trial 7 left: GeoNames, name rules and the four answers (from the Trial 7 report, 2026-12-12)

- **Result in [trials.md](trials.md#trial-7-place-names-from-our-own-map-tiles):** our tiles name towns well (a town within 20 km of all 39 local points) but marinas for only 4 of 39, no island or cay within 300 m, and have no anchorage kind; 15 of 39 get only a region; the tiles give no country (a country is one label point, #88). Recommended: tiles plus GeoNames; fallback region only. The production run is done (about 1,085 range reads and 12.7 MiB for a 39-point pass).
- **GeoNames coverage** (cays, anchorages, marinas, CC BY 4.0 with attribution) is not measured: a short follow-up Trial 8 before choosing a source. **Waits on:** Navin (go).
- **Name rules not decided:** the marina radius (300 m used), the town radius (5 km used), the kind priority, the language (`name`, then `name:en`); a world-file lookup may cost 4 or more cold reads.
- **The four answers are still needed before the build** (what to name first, how fine the public name is, no online lookups, the name stored on the segment). **Waits on:** Navin.
- **Decided 2026-12-13 (Navin): GeoNames replaces Natural Earth.** The index is built by library code, started in Azure by a queue message (no tool run by hand), tested locally first. **Phase 1 (agent `agent/geonames-index`, built 2026-12-13, then cut down on 2026-12-14 to ONE commit `0113aee`, 16 files +400 -14: the Basemap move into `Mapping/Basemap`, the GeoNames kind table, row rules and distance with tests, a reduced guide and decision #130; the cell-file index, manifest and `places index` verbs were removed (old tip `76b9f73` in the reflog); not staged; brief `.nasha-data/docs/brief-geonames-index.md`; full run on the world file: 13.5 M rows in 18.8 s, about 450 MB, 1.8 GB scratch, 23,456 cell files, 1.6 GB):** first commit moves `Libs/NashaLib/Basemap` to `Mapping/Basemap`; then `Mapping/GeoNames`: a builder (every GeoNames row kept, kinds are labels with Other, 1 degree cell files plus a manifest, bounded memory with scratch spooling), a reader (`Cell`, `Near`), and `places index build|info|cell|near` verbs in NashaApp. **Phase 2:** queue message, function, blob source and sink, queue bicep (Azure change: what-if and approval). **Phase 3:** the splitter takes country and name from the index (kind priority and radius per kind decided then), Natural Earth removed. The four answers above are still needed before phase 3.
- **Country from GeoNames PMTiles (Navin, 2026-12-14):** the country of a segment is the country of the nearest GeoNames place within 3 km, else within 12 nautical miles, else null; only the code is needed now (names later); Natural Earth removed. Agent `agent/geonames-countries` launched 2026-12-14 from `agent/geonames-index` (brief `.nasha-data/docs/brief-geonames-countries.md`); needs an independent location-privacy review before deploy; after deploy the `geonames-<yyyymmdd>.pmtiles` blob must be in the `basemap` container (runbook 3d) and a Rebuild fills the countries.
- **Cleaned up 2026-12-12 (Navin):** the branch `agent/place-names-trial` (last commit `40aa3b7`) and its worktree and `Trials/PlaceNames/` are deleted, so a Trial 8 starts a new trial project. Still on this machine: `~/.nasha-data/place-names-trial/` (names, coordinates, `local-copy.db`, `results-*.csv`, the Natural Earth files) and the scripts `place-names-trial.ps1` and `place-names-peek-local.ps1`, which no longer run (their trial root is gone).

### 99. CI end-to-end flakes (2026-12-12)

- Fixed and pushed (`4a11dfa`): the phone Play ribbon spec scrolls the lazily started `client:visible` Stats timelapse into view (`scrollIslandIntoView` in `e2e/support.ts`; rule in `docs/guides/e2e-specs.md`).
- **Still open (a flake to fix, with #76 and #80):** `e2e/logbook.spec.ts:548` ("Back from a project reloads as far as the list had got and focuses its row") failed in CI runs 49041572257 and 49056086619 and passed on retry.
- Optional: nothing enforces the `scrollIslandIntoView` rule for new phone-width specs.
- **Second flake found 2026-12-13 (Navin's `check.sh`):** `e2e/logbook.spec.ts:713` ("Back asks for the saved number of projects in one request"). Not caused by the search box: run 15 times on the commit before it, 2 failed; on the search commit, 4 of 15. Two modes: (1) the list request has not been made yet when the spec counts it (0 instead of 1), (2) only 5 rows are shown instead of the saved 30 (the saved count is not restored in time). Mode 2 looks like a real race in the list restore, not only a spec race. Needs an agent (the list-restore code in `LogbookHome.tsx` and the spec); I tried a spec-only wait and it did not remove mode 2, so I reverted it.

### 100. Stay kind detector (future improvement, Navin, 2026-12-12)

- Detecting a Stay's kind (anchor, mooring, marina) automatically is not needed now: Navin sets it by hand from the browser. The code is `StayKindDetector` ([StayKindDetector.cs](../../Libs/NashaLib/Tracking/Domain/StayKindDetector.cs)). Revisit when the hand edit becomes a chore. **Waits on:** nobody (a later idea).

### 101. Edit a Stay on a phone (Navin, 2026-12-12)

- On a phone the Where we are list is replaced by the passage drop-down, so the Owner's controls on the list rows (the eye and the Stay kind button) are missing. Wanted: the Owner can change a Stay's kind (and hide it, if that is cheap) from a phone. Needs a design first (where the control lives with no list: on the selected Stay, in a bottom sheet?), then an agent and an e2e spec at phone width. **Waits on:** Navin (the design). Also fix while there: the visibility tooltip says "this passage" for a Stay, the eye's and kind's failure messages sit inside the card, and `SeasonTimelapse.tsx:104-108` repeats `WhereView`'s badge strings (from #75).

### 102. A leak test for the internal zone and country fields (from #89)

- The public leak tests match exact property names in `NashaApi` and `Public*` types only, so a new field named `Tz` or `Region` would pass. Add a test that serialises a public answer from segments carrying a made-up zone and country and asserts that neither appears, and pin the exact property sets of `PublicStay` and `PublicPassageSet`. Small; an agent or the main session. **Waits on:** Navin (go).

### 103. Camera upload from a phone is broken (Navin, 2026-12-12)

- Uploading a photo with the phone's camera does not work. Needs a look first: which page (logbook project, task or note media, or the ship's log), which phone and browser, what happens (no camera option, the upload fails, the photo is rejected), and the browser console and the API response. Then an agent with a phone-width e2e spec. **Waits on:** Navin (the details), then a brief.

### 104. One private working folder: `.nasha-data/` in the project (Navin, 2026-12-13)

- Built on branch `agent/nasha-data-folder` (last commit `b6a9eea`, on top of the already committed `f54940e`; 28 files, +208 -843 against main; decisions #121, #122 and #123), **not merged**. `.nasha-data/` at the repo root is the one private folder (`localdb/` replaces `.local/`; the basemap, countries and settings export defaults move in). Ran: build 0 warnings, format clean, 5,309 .NET tests passed (40 skipped); no site change, so no site checks or Playwright.
- **Navin's simplifications, done in this branch:** the settings export "inside the repository" guard is removed (#122); `--confirm` (settings set, reset and import, `tracking process --rebuild`), `--replace` (settings import) and `--yes` (the typed `yes` of the users commands) are removed (#123); `--apply` alone confirms and each dry run prints what would be lost or loosened. The production guard, the typed `prod` prompt, the Rebuild button's own confirmation and the HTTP settings confirmation are unchanged.
- **Navin's answers 2026-12-13:** (a) an import of a file exported from another environment goes ahead with `--apply` after its warning: kept as built; (b) `users remove` keeps its typed exact-email prompt. **Still open:** (c) an independent review of `SettingsTransfer.ApplyAsync` (it now always saves with `Confirm = true`, so an alarm or privacy loosening depends on the dry run being read): wanted, or accepted? (d) the merge word.
- **Main session, after the merge:** move `~/.nasha-data/*` and `.local/*` into `<repo>/.nasha-data/` (database into `localdb/`) and fix the `$HOME/.nasha-data` paths in the scripts there. Leftover wording on past records: `docs/plan/gps-tracking.md` lines 105 and 301 and `docs/plan/trials.md` lines 405 to 425 still name `~/.nasha-data/...`; `docs/runbooks/clean-orphans.md` still says "There is no `--yes`" (harmless).


### 107. Two small alarm fixes (from #83, Navin, 2026-12-13)

- (a) When `Nasha:Alerts:Recipients` is unset, the test alarm answers a validation message instead of a 500 (`TestAlarmService.cs:154`, `InvalidOperationException` today); the alarm path still fails loudly, only the Owner's test gets a plain message. (b) An imported settings file must not set `Recipients` ids for people who have not subscribed: apply the same "has subscribed" check the site uses. Both need xUnit tests (a recipients list unset, a recipient id with no subscription in an import). Safety-adjacent (alarm recipients): touches who can be alerted, so review before deploy. **Waits on:** Navin (go for an agent brief).

### 108. Rebuild must not be one pass inside the 60 second limit (Navin, 2026-12-13)

- **The problem:** a Rebuild is a single pass that cannot be cancelled once it has purged the stored segments (the Owner's hidden flags and Stay kinds are held in memory until they are written back). `functionTimeout` in `Webs/NashaFn/host.json` is 60 seconds, so a Rebuild that outgrows it is cut off in the middle of the rewrite, and a failed Rebuild is aborted, never retried (decision #125). Today it takes seconds to a minute on a small history, so it is close to the limit and gets worse as the history grows. Process positions already works in chunks and requeues itself; Rebuild does not.
- **Options to decide (Navin asked to fix it):** (a) raise `functionTimeout` (Flex Consumption allows any value, the docs say 30 minutes by default and no maximum, 60 minutes of scale-in grace, HTTP cut at 230 s; one value for the whole app, so check first whether the isolated worker can set a timeout per function) and the `RunBudgetSeconds` range with it; (b) make a Rebuild chunked and resumable: write the rebuilt segments to a staging area or keep the purge until the last chunk, with the Owner choices carried in the run record, so a stop between chunks leaves the old data intact and the next message carries on; (c) both.
- **Waits on:** Navin (option), then an agent. Decision entry needed (it supersedes the "cannot stop part way" paragraph in `docs/architecture/gps-fix-processing.md` section 3.5). Tests: a Rebuild that stops part way and resumes gives the same segments as one pass; the Owner choices survive.
- **Not forgotten:** the splitter gap fix (`RulesVersion` "6") also needs a Rebuild to reach stored data, so the production Rebuild you owe waits on this only if you prefer not to run it before.
- **Step (a) built (2026-12-13), branch `agent/function-timeout`, not merged:** `functionTimeout` 10 minutes (app-wide: the isolated worker has no per-function timeout), `RunBudgetSeconds` range 15 to 540 and default 240, `RunLeaseMinutes` default 12 with a startup check that the lease outlasts the budget plus the stop margin, decision #128. 12 files, +76 -19; full .NET tests 5,421 passed. **Still open:** (b) the Rebuild is still one pass and cannot stop or resume after its purge, so a Rebuild past 10 minutes fails with the data already purged; the docs found no sentence that a queue message's visibility is renewed while a run goes on, so a run past 10 minutes could be delivered twice (the 12 minute lease and the ETag lock protect against it). Check the saved Process settings on the settings page: a value saved in production overrides the new defaults.

### 110. Analyzer page leftovers (from #109, agent report, 2026-12-13)

- The map does not mark the departure GPS fix as the end of an extended Stay; it is text in the rows only. Add a marker if wanted.
- `pnpm check` and `pnpm build` in `Apps/NashaWeb/Local/ui` need `Webs/NashaSite/node_modules` to exist (the `@site` alias reaches `openapi-fetch`); a fresh worktree fails until the site is installed. Add a line to `docs/guides/splitter-analyzer.md`. **Waits on:** Navin (which of the two, if either).

### 111. GeoNames index: leftovers from phase 1 (from #90, agent report, 2026-12-13)

- **Index format (Navin, 2026-12-14): PMTiles, not cell files.** A zoom 11 PMTiles built with tippecanoe from `allCountries.zip` (13,485,011 places, 507,041 tiles, 417 MB, largest tile 145 KB gzipped) is the candidate; runbook section 3d and `.nasha-data/geonames-pmtiles.ps1` (download, convert, upload) are the by-hand route. Still to do: a trial comparing it with the basemap `bvi-fll.pmtiles` on the 13 Stays (`.nasha-data/stay-features.ps1`), a C# reader (and a writer for the queue build) with an MVT decoder: check whether maintained .NET packages exist first. **Waits on:** Navin (the trial result, then a brief).
- Phase 2 (queue message, function, blob source and sink, queue bicep) and phase 3 (the splitter switch, Natural Earth removed) each need a brief. **Waits on:** Navin (go).
- The full run needs about 1.8 GB of scratch space: check the temp disk of a Flex Consumption instance before phase 2; if too small, spool gzip or binary (about half) or use a scratch container.
- Should `places index near` default `--index` to the newest `geonames-*` folder? Today `--index` is required. **Waits on:** Navin.
- Any page that shows a GeoNames name must show the CC BY 4.0 credit from the manifest.
- The index builder keeps no settings key (paths are constants and verb options); no `IOptions` section was added.

### 112. Country from GeoNames PMTiles: leftovers (from #90, agent report, 2026-12-14)

- Built on branch `agent/geonames-countries` (commits `0113aee` and `9659631`, decision #131, 47 files +1,979 -510 including the geonames-index content; an agent is merging main to settle conflicts). Natural Earth is removed; `IPositionCountries` is now async and the processor, not the splitter, fills the country. Real-file check on made-up points: country right for all nine (VI, VG, US, BS, AI, FJ, null in open ocean), 21 range reads and 136 KB in total, 14 ms cold.
- **Independent location-privacy review before deploy** (a stored coarse-location field). **Waits on:** Navin (arrange the reviewer).
- `SegmentBuiltEvent` (`SplitTrace.cs`) still carries `StartCountry` and `EndCountry`, now always null; removing them touches the analyzer types in `Apps/NashaWeb/Local/ui/src/types.ts` and its tests. **Waits on:** Navin (go).
- A failed read warns once per process and later lookups retry, so a transient blob error stores a null country for that segment until a Rebuild. Accepted? **Waits on:** Navin.
- Not exercised: `BlobRangeSource` (no Azure). Confirm the Function app identity has Storage Blob Data Reader on `basemap`. The `geonames-<yyyymmdd>.pmtiles` blob must be uploaded first (runbook 3d); a Rebuild then fills the countries; Countries visited reads 0 until then.
- Place names on segments stay out of scope (a new stored field and the CC BY credit).

### 113. Settings: the two map file settings, warm-up and the unit text under the number (Navin, 2026-12-14)

- "Basemap file in use" lists only `maptiles-<yyyymmdd>.pmtiles`, a new "GeoNames file in use" lists only `geonames-<yyyymmdd>.pmtiles` (both from the `basemap` container, no fallback: `current.json` and the `tiles.pmtiles` default in Azure are removed); the "Refresh basemap" setting is removed; the host-start warm-up stays for both files; the unit text moves under the number in every settings control. With no valid choice the map shows a plain "not set up" note and the country lookup answers nothing; the Owner's row shows a warning. Navin has already renamed the blobs.
- **Built, waiting for Navin's inspection:** branch `agent/geonames-countries`, commit `a103a3e` (one commit, parts A and B together; decision #132). Server at http://localhost:7185. Ran: build 0 warnings, format clean, 5,482 .NET tests passed, site check, lint, format, `pnpm test` (1,127), build, dist-tests (338), api types check; **not run:** Playwright and `pnpm test:e2e`, `scripts/check.sh`, anything in Azure. Not staged.

### 114. Settings map files: leftovers (from #113, agent report, 2026-12-14)

- The Rebuild confirm sentence for an empty or missing GeoNames choice is not built: the agent did not find where the settings page writes the Rebuild confirmation text. **Waits on:** Navin (where the Rebuild confirmation lives, or a go to search).
- "No map files in the basemap container yet. Copy one in first (runbook: basemap refresh)." is plain text: the page has no runbook link for such notes yet. Make it a real link.
- The map's failure note now reads "The map is not set up yet." for every token failure (the old "could not be set up" state), so there is no "try again" wording.
- `pnpm test:e2e` in full is needed before any push (no e2e spec was edited; none was run).
- `SegmentBuiltEvent` still carries `StartCountry` and `EndCountry`, always null (see #112).
- Navin: after deploy pick the map file and the GeoNames file in Settings; the Function app identity needs list and read on `basemap`.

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
| 48 | Hiding a passage blanked the whole public list for about five minutes: gone, the public passages are computed at request time (decision #103) | 2026-12-11 |
| 64 | Hiding a passage does not hide the places where it starts and ends: Navin decided to say so in the eye's text and the docs; no trimming of other Legs, the Owner can hide more passages | 2026-12-11 |
| 49 | Passage visibility leftovers: the eye wording is done, the span leftover is gone with the spans, the Editor role has an e2e case; the focus on the disabled eye and the missing DOM test library moved to #56 | 2026-12-11 |
| 51 | Fixes the first privacy review asked for on passage hiding: 1 and 2 moot (no spans), 3 replaced by fail-closed reads, 4 and 5 fixed; the cache windows are #65 and the toggle racing a computation is #60 and #65 | 2026-12-11 |
| 57 | Settings import fixes: N1 and N3 fixed and merged, N4 and N5 accepted by Navin, the guard test gap and symlink chains moved to #53 | 2026-12-11 |
| 58 | Season timelapse choices: public times in the visitor's zone and years grouped by UTC, loading state on a year switch, 100x default kept, year of a Leg is its start, Live panel wording confirmed | 2026-12-11 |
| 47 | Season timelapse card on the stats page (decision #102): built, reviewed, merged into `main`, and looked at by Navin; the rest of S9 (single-passage replay, every track ever, journal and photo markers, overlays, share link, MP4) is listed as not built in the requirements | 2026-12-11 |
| 62 | A hidden Leg that splits, merges or moves is hidden by overlap (normal run and rebuild): fixed, reviewed (privacy review 5) and merged | 2026-12-11 |
| 63 | A settings change clears the public answer and the rules-off answer is `no-store`: fixed, reviewed and merged | 2026-12-11 |
| 68 | Stats page: a gap between the season timelapse card and On board today (an Astro island wrapper has `display: contents`, so `space-y-14` lost the margin; the page now uses `flex flex-col gap-14`); merged, Navin's look pending | 2026-12-11 |
| 67 | Where we are: the eye on the From/To row (smaller, rounded rectangle), a second click deselects a Leg and the map shows all passages; merged, Navin's look pending; deselecting on the public page has no e2e of its own, and a click on empty map still goes back to the newest passage | 2026-12-11 |
| 44 | S5 hide a single passage from the public: built (decision #100, a field on the Leg), the public passages computed at request time (decision #103), two independent privacy reviews (SAFE TO DEPLOY), merged, deployed by CI, checked live, and Navin's live hide-and-show test done (the Leg next to a hidden newest Leg stays withheld by the hold-back rule, by design); the rules-off `no-store` header is covered by tests only and was not tried on production; the override text half of S5 is #70 | 2026-12-11 |
| 69 | Season timelapse: Play follows the boat and zooms in, Pause zooms out, Follow is a toggle (`FOLLOW_ZOOM`); merged, Navin's look pending; the actual zoom level and centring have no test assertion | 2026-12-11 |
| 13 | Simplification candidates (gps-fix-processing section 15): Navin closed it with no code change; the branch with the helper refactor and the cache drop was discarded unmerged | 2026-12-11 |
| 72 | General plans editable in admin and read from the settings (decision #104): `GET /api/public/site`, the client cache, an empty save and default, independent review SAFE TO DEPLOY; merged; Navin's look at the card on a running NashaWeb pending; NashaWeb has no exception handler (only the local host, left as it is unless Navin asks) | 2026-12-11 |
|  | Stays (#75, built): kind for each Stay, the eye, public Stays through the Leg rules, live night counters, one shared Where we are view for crew and public, the kind menu; folded into one local commit (719f48a), full checks green (5093 .NET, 1085 unit, 320 built-page, 357 Playwright); deploy and confirmations stay under #75 | 2026-12-12 |
|  | Alarm flow (#40, part): verified live by Navin: Key Vault role deployed, Pushover application token and subscription address set, subscribed, test alarm sent and acknowledged | 2026-12-12 |
|  | Alarm review (#77, part): findings fixed and folded into the alarm commit (80e3c78, local): merge and retire refusals, not-rung people, abort and cancel, token check and audit order, thrown-failure abort, audit after a failed close | 2026-12-12 |
| | Docs merged: alarm-delivery and alert-people into one document in the style of gps-fix-processing; gps-fix-processing audited against the stay work | 2026-12-12 |
|  | Basemap in production: `Nasha:Basemap:TilesFile` is the dated file (2026-12-11 export), `current.json` absent so the fallback is unused, tiles and the dated copy are the same size, 1,024 fonts present, 92 of 94 token calls in 7 days succeeded (#4, basemap part) | 2026-12-12 |
| 40 | Alarms: Pushover module, secret stores, Key Vault role, test alarm, subscribe flow, Who is alerted and Test alarm cards; reviewed, pushed and verified live by Navin; leftovers are #83 and #77 | 2026-12-12 |
|  | Stay deploy: #79 fixed and pushed (068c700), production rebuilt 2026-12-12 (13 Legs, 13 Stays, 26 created, 26 removed), lifetime stats recounted (1134.9 nm, 13 passages, nights 0 anchor, 0 mooring, 15 marina), public answer 13 passages and 12 Stays; the deploy runbook now lists the production setup values | 2026-12-12 |
| 4 | Azure queue and basemap verified: after Navin changed Stay kinds on the live site (2026-12-12, 17:25 to 17:28 UTC) Application Insights shows 10 `SetStayKind` calls (all 200) and 9 `ProcessRequestsFunction` runs, all successful, 0.5 to 1.7 s each, no exceptions in the last hour (the queue coalesces back-to-back requests); the queue consumer works; the poison queue itself could not be listed from the sandbox (proxy 403), the alert is quiet; basemap closed earlier | 2026-12-12 |
|  | Stay privacy review (#81, safe with fixes, no blocker): the Stays at the ends of a hidden Leg stay as the Owner leaves them (the Owner alone decides what is hidden); Navin accepted the 60 s stats cache for every counter and the night counters counting the open, hidden and zoned Stays; both written into decision #108 as an amendment | 2026-12-12 |
| 5 | Only Navin can do these: sign-up window already OFF (three people, no strangers); TOTP and MFA on the admin account not needed; the leftover Edit permission rule for the deleted worktree path is Navin's to delete from `.claude/settings.local.json` line 8 (Claude never edits permissions) | 2026-12-12 |
| 86, 87 | Incremental passage log runs and the stored time zone of a segment: built, merged and pushed; the leftovers are in #89 | 2026-12-12 |
| 91 | A checkpoint in the open segment for a 30 to 45 day passage: built (simplified), merged and pushed; the real RU cost is a check in #89 | 2026-12-12 |
| 92 | Nights on passage counter: built, pushed, shown on Home and Stats as "Underway" | 2026-12-12 |
| 94 | Incremental differs from a Rebuild near a stop or start: accepted as a known limit and the margin code removed (decision #118; the limit is in #89) | 2026-12-12 |
| 97 | Days sailed counter: built (decision #119), pushed, shown on Home and Stats as "Sailed" | 2026-12-12 |
| 6 | Design questions: the country source decided (Natural Earth 10 m polygons with the 22.2 km rule; file in `basemap`; build and counter are #88); place names are #90; stay classification dropped (the kind is set by hand, later idea #100); GeoTimeZone decided and built; the S6 live feed has no item (nothing is built, decide when the boat side can send live data) | 2026-12-12 |
| 15 | Decision log: the "TTL between 30 and 90 days" row in `gps-tracking.md` now says the planned TTL is 90 days (decision #118); archiving decisions #42, #44 and #56 and a "current rules" digest page dropped (not needed) | 2026-12-12 |
| 33 | Pre-push rule sentence for `CLAUDE.md`: dropped; `scripts/check.sh` already runs every CI check and `CLAUDE.md` already says to run it before handing over and the full `pnpm test:e2e` before a push | 2026-12-12 |
| 41 | Hand runs, leftovers from the run lock: the CLI loop under the same budget, one audit entry per hand run and `Conflict` mapped to `Busy` in one place (`ProcessRunner.cs:119-124`) are built and pushed (`df76f06`) | 2026-12-12 |
| 45 | Leftovers from listing the constants: closed as accepted (the unlisted constants are on purpose; the two zone limits and the two attempt counts are tied by tests; four unnamed literals left as they are) | 2026-12-12 |
| 50 | Settings import leftovers: closed as accepted edge cases of a command Navin runs himself (alarm rows are not exportable until the alarm settings are wired, which is #18; a dry run is not a plan token; the Sensitive flag and the exit codes as they are) | 2026-12-12 |
| 42 | Time zone merge and Bicep test leftovers: closed as accepted (the "Used by" column keeps one consumer per key; `AboutFactsMatchBicepFacts` compares only the first number) | 2026-12-12 |
| 53 | Settings import, smaller findings: closed as accepted (a short 0644 window on an export file, reading a special file, invitation emails not Sensitive, the listed test gaps) | 2026-12-12 |
| 95 | Navin's review of the pushed simplification: closed by Navin (no findings; the simplification, the 90-day TTL rule and the dropped recent-data rebuild are decisions #118 and #119) | 2026-12-12 |
| 85 | A Stay kind change runs only the stats step: built, merged and pushed (`StatsPending` in `ProcessRunner.cs`, tests in `ProcessModesFacts.cs`) | 2026-12-12 |
| 98 | Counters on Home and Stats: eight tiles pushed (`9349909`, `e2a785f`), CI green; closed by Navin (his look and the unit question settled) | 2026-12-12 |
| 93 | Mobile Where we are and Stats: the Play ribbon and the passage drop-down are live; Navin looked and approved; the Owner controls on a phone are #101 | 2026-12-12 |
| 89 | After the incremental passage log: closed by Navin; the Rebuild and the two deploy checks moved to #88, the leak test is #102, `SegmentLookup` stays as it is, the independent review of the pushed simplification was not run (accepted), and the low leftovers (a kill between an upsert and the hidden flags, a stored fallback zone, Windows zone ids, the toggle routes not taking the run lock) are accepted | 2026-12-12 |
| 88 | Country on every segment and the Countries visited counter: built (decision #120), pushed (`033642e`), CI green; closed by Navin as done (the Rebuild, the Azure read check, the zone cold start and RU measurement, the live-count question and the location-privacy review were his to do or accept) | 2026-12-12 |
| 61 | The old `public-passages` document in production Cosmos: closed by Navin; it stays, nothing reads or writes it, and `logbook verify` still knows the type | 2026-12-12 |
| 74 | Public privacy docs match the code: the three "Coming soon" rows `RegionSize`, `OverrideEnabled` and `OverrideText` dropped from the settings catalog and the generated settings reference (settings tests 282 passed), the privacy page now says the delay and the hidden places can be switched off; the rest were notes | 2026-12-12 |
| 60 | Live public passages, the cost of each uncached request: closed by Navin as accepted (bounded by the 60 s cache, the rate limit and one read at a time; no slow answer seen). Reopen if one shows up, most likely on a 30 to 45 day passage, when a stored cleaned line per Leg would fix it | 2026-12-12 |
| 75 | Stays: deployed and rebuilt in production; the stricter readings 1 to 6 and 8 (decision #107) confirmed by Navin by closing; reading 7 and the old-database recount are gone with the version guard (decision #118); the small wording leftovers moved to #101 | 2026-12-12 |
| 65 | Privacy review 4, smaller findings: F4, F6 and F7 fixed earlier; the rest closed by Navin as accepted low findings (a hide made during a rebuild can be lost; uncached requests re-read the GPS fixes, see #60; the edge may cache an error 5 minutes; the dead `RuleVersion` leftover). No decision numbers are left in the built pages (checked 2026-12-12, no HTML comment and nothing in `dist/`) | 2026-12-12 |
| 66 | Privacy review 5, low findings: closed by Navin as accepted (each needs hand-edited or old-shape data, or a window of seconds: a bad point in a stored line, a malformed hidden span, a visible Leg between an upsert and the forced hide, hiding an open Leg covers its span at the click, a 5 minute older answer in a browser, a HEAD 404) | 2026-12-12 |
| 18 | Settings still to wire: closed by Navin; a setting is added and wired when its feature is built, and the settings reference page lists every one still marked Coming soon (55 on 2026-12-13). No open item replaces it | 2026-12-13 |
| 56 | Passage hiding, smaller leftovers: closed by Navin as accepted (a repeat toggle is audited again; focus stays on the disabled eye while a toggle is pending; the Rebuild dry run reads old-shape documents tolerantly; a hidden-by-overlap Leg is reported in the run result and the audit field only; the site has no DOM test library, so the eye's click and focus ring are covered by e2e only) | 2026-12-13 |
| 59 | Season timelapse cleanups: the duplicated `useTheme` and `useNarrow` merged into `map/use-environment.ts` (`7779d70`, committed, not yet pushed, no tests run: CI is the first check), the tech-stack timelapse row and the e2e guide port 4400 note fixed; the rest closed by Navin as accepted (the unused `geo.ts` helpers and `regionMap` sample flag, the playhead reset key, the older plan and README status wording) | 2026-12-13 |
| 83 | Alarms, leftovers after #40: closed by Navin as accepted. The information email is dropped for now (the ACS settings are not in Bicep; the code stays); the unbuilt features (the delivery-failed email fallback, the weekly test timer and its alert, quiet hours, wiring `EscalationMachine` to real alarm sources) come with the boat side, with the blocking review findings in #77; the seven small decisions and five small notes are accepted; two small fixes moved to #107 | 2026-12-13 |
| 96 | Logbook search (P7): the site box is built and committed (`916411c`): in the All projects header, searches within the selected tile (all projects when none is selected), Clear and Escape, 429 and 403 messages, the 500 cut-off note; category not searchable and `matchedIn` stays PascalCase. Closed by Navin. Later ideas: a server `status` parameter to avoid extra list calls for big views; Back from a search result returns to the normal list; the real RU charge after deploy; ship's log and documents are not searched | 2026-12-13 |
| 106 | The splitter analyzer (local development only): trace hooks, prefix replay, threshold overrides, loopback routes and the page (input, map, status, output; decided-at, saved GPS fixes with spelled-out labels, Unknown as a live state, 0-based indexes, light and dark), merged and pushed with the gap fix, the shared boundary (decision #126) and the removal of the rules version (decision #127). Closed by Navin. Follow-up: #109 (the page adapts to overlapping indexes) | 2026-12-13 |
| 105 | The Process and Rebuild buttons queue the work (decisions #124 and #125, committed `89cd8a7`): 202 at once, a press sends its own message, a failed Rebuild is aborted and shown on the card until acknowledged. Navin's answers: a Rebuild stopped by the time budget is aborted too; the acknowledge route writes no audit entry; a failure that cannot be written to the run record (lock lost) still logs the alert line and the card shows nothing. Test gaps left: the "stop after 3 minutes" path has only the `watchStep` unit test; no phone-width spec for the card text | 2026-12-13 |
| 109 | The analyzer page adapts to segments that overlap by one GPS fix (decision #126) and to a Stay end that runs to the departure GPS fix (decision #129): a shared GPS fix shows in both rows and counts once, an extended Stay end is told from a shared GPS fix by index, the checkpoint belongs to the Leg, the map draws both boundary rings, the live run and the sort order are fixed. UI-only commit `417e466` (13 files, +486 -24), staged in main. Closed by Navin. Follow-up: #110. The Rebuild note for lifetime stats (miles grow slightly) is not written | 2026-12-13 |
| 71 | Where we are: the Follow button stays a one-shot ease to the last GPS fix, with no continuous Follow and no pan-to-stop (the timelapse keeps its own continuous Follow). Navin: it behaves correctly. Closed by Navin | 2026-12-13 |
