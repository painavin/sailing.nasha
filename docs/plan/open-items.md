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

### 38. Requirements S2 to S6 and S8 disagree with the code (from #3)

Navin decides requirements; the differences (also in [GPS fix processing, section 14](../architecture/gps-fix-processing.md#requirements-that-disagree-with-the-code)). Proposed edits to `docs/product/requirements.md`:

| ID | The requirement says | The code does | Proposed change |
|---|---|---|---|
| S2 | regions only, never a point, hysteresis | real GPS fixes of past passages, after the delay | match decision #94: past passages as lines, after a delay, never the current position |
| S3 | exact track public only after departure, default 24 h | delay in minutes, 0 switches the rules off, by Leg age and distance from the boat | state the minutes setting and the rules-off switch (decision #98) |
| S4 | tracks trimmed before a zone, never public | built, with a margin; ignored at delay 0 | add "unless the rules are off" |
| S5 | hide or release a passage at any time | not built | mark as planned |
| S6 | Crew and Lookout see exact positions | matches | none |
| S8 | stays by kind, countries, one map of every track | only miles are measured | mark nights and countries as pending |

**Waits on:** Navin's go to draft the edit.

### 39. Fixed constants not yet listed (from #3)

The settings reference now lists 47 constants. A scan found these borderline ones, not added. Say which to add (each is one attribute on the constant); the rest stay out.

- **Visitor or security facing:** `TilesCacheControl` and `AssetCacheControl` (NashaWeb basemap, 1 day; the scan would need widening to NashaWeb), `NashaPrincipal.MaxEncodedLength` (8 KiB) and `MaxRoles` (16).
- **Logbook text and size caps:** title 200, description 4000, task notes 4000, note text 4000, blocked reason 500, task name 200, caption 300, file name 255, link URL 2048, link title 120, `MaxAttachmentsDocumentBytes` 1,800,000, `AttachmentOverheadBytes` 512 (`Projects.cs`).
- **Timeouts and retries:** `AuditAppendTimeout` 30 s, `MutationAttempts` 8, Cosmos `RequestTimeout` 10 s and its retry limits, `MaxThrottleRetries` 6, `MaxParallelPartitions` 8, `MaxWriteAttempts` 3 (5 for settings), `FinishTimeout` 60 s, `SignInTimeout` 30 s, Graph retries.
- **Audit caps:** `MaxPartsPerDay` 100, `MaxTargetIdLength` 200, `MaxChangedFields` 50, `MaxFieldNameLength` 100; settings regex timeout 200 ms.
- **CLI only:** `MaxDeletionsPerRun` 500, purge and clean retries, `MaxFileBytes` 64 KiB.
- **Odd:** `MaxPrivacyZones` (`PublicTrackingOptions`) and `PrivacyZones.MaxZones` are both 50 and could drift; `ProcessRequestHandler.MaxAttempts` 3 must equal `maxDequeueCount` in `Webs/NashaFn/host.json` and nothing enforces it.
- **Waits on:** Navin.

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

### 43. Lifetime "Passages" counter reads 0 (tangent from #26)

- The counter is `pending`: it was left unbuilt when its definition ("a journey between two places with no night in between") was written, before Legs and Stays existed. With decision #91 a Stay needs a midnight, so each Leg is such a journey, and the where-we-are page already shows each Leg as a passage (13). The plan's vocabulary defines a Passage as a whole journey made of Segments, which would be coarser. Proposed: count the Legs (open one included, from `Nasha:Stats:Since`), the same as where-we-are, with source `stored-legs-2`. About ten lines plus tests and docs. **Waits on:** Navin (which definition, then go).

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

### 26. Old-name GPS fixes already stored, and the reimport

- **Plan approved by Navin (2026-12-11).** Verified read-only: production Cosmos has the containers `logbook` and `telemetry` (`telemetry` is defined in `Infra/modules/cosmos.bicep` with a MultiHash key on `/vesselId` and `/day`, and holds only GPS fixes). Steps, in this order, because the import must run on the deployed new code (the old code writes the old names):
  1. Push, and wait for CI to deploy the API.
  2. Delete the `telemetry` container (`az cosmosdb sql container delete`), after showing the exact command.
  3. Recreate it from Bicep: what-if first, then deploy only the Cosmos module (the whole template hit the stuck DNS apex step before), after Navin approves the what-if. Or recreate with `az cosmosdb sql container create` using the same key and indexing policy as the Bicep, which would drift from it; Bicep is preferred.
  4. `NashaApp tracking import-garmin --apply --env prod` (Navin's own sign-in and typed `prod` confirmation).
  5. `tracking process --rebuild --env prod`, then the public passages and stats steps (the Process positions button).
  6. Delete the local `.local/nasha.db` and reimport it too.
- **Azure so far (2026-12-11):** `telemetry` deleted and recreated from Bicep; 6,120 GPS fixes imported. The process step failed because production still holds segment documents in the old shape, which cannot be read. Fixed in code (an applied rebuild removes every stored segment unread); it needs a push and deploy, then the script again with `-SkipDelete` (the import repeats safely: already-stored GPS fixes are left as they are).
- **Local lesson:** the Local environment defaults to the in-memory store, so a separate import and process lose the data; the script sets `Nasha__Storage__Provider=Sqlite` for Local and fails if the process step reads 0 GPS fixes. The first local run wrote 6,120 GPS fixes into memory.
- **Azure run, 2026-12-11 (done by Navin):** `telemetry` deleted and recreated from Bicep (what-if showed only the create); 6,120 GPS fixes imported; the rebuild wrote 13 Legs and 13 Stays (39 gaps), the same as the local reimport. **Left:** press Process positions on the settings page (public passages and stats), then check the live site; then delete the local reimport log files you do not need. **Waits on:** Navin.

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
