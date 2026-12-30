# Open items

> Last updated: 2026-12-30. The live list of what is still open, so a tangent never loses the main thread.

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


### 190. Boat check-in ingest wired to Readings (Navin, 2026-12-21)

- There is no `/api/boat/checkin` handler yet (only the token validator and a trial echo endpoint). When it is built it must call `ReadingsFeed.ApplyAsync`, `ApplyPointsAsync` and `ApplyRunsAsync` and return `GetRecordedPathsAsync` with `recordedPathsVersion`. The device gateway on the boat is built against that contract.
- **Waits on:** Navin: the word to design it.

### 201. Entra and tenant leftovers (from #199, 2026-12-30)

- Delete the hotmail tenant: `Tests/Scripts/delete-hotmail-tenant.ps1 -Clean`, paste the output.
- Confirm the old assistant setup is gone: `Tests/Scripts/remove-assistant-consent-setup.ps1` (preview; `-Apply` if it still lists the "Claude" agent identity, its grants or stale pre-authorized entries).
- Find which `svnasha-microsoft-signin` app is live (navinpai tenant `0e991a22-…` or svnasha tenant `ae63b12a-…`; External Identities, All identity providers, Microsoft shows the client id) before touching either.
- Navin's shell still holds `NASHA_*` deploy variables; the docs' `NASHA_ENTRA_DOMAIN_TXT` wording about verifying `sailingnasha.com` in the old tenant is stale.
- **Waits on:** Navin (the scripts); Claude (the stale doc wording, once the live app is known).

### 205. Documents disagree with the code and each other (docs review, 2026-12-30)

- All 18 findings are fixed and committed in `8ff7b1ef`; the docs name `www.svnasha.com` as the site (see #206).
- Left open: `docs/guides/settings-reference.md:130` still cites "open item #123" (generated from `SettingsCatalog.cs`: needs a catalog change and a regenerate); two `media:ID` example strings are not links.
- Navin (2026-12-30): all 14 read tools are deployed and tested; `mcp-tools.md` status line to say so.
- **Waits on:** Navin: the live connector client id for `docs/guides/deploy.md` (the placeholder points at `Tests/Scripts/create-connector-client.ps1`). Claude: update the `mcp-tools.md` status line.

### 206. Make www.svnasha.com the canonical address in code (Navin, 2026-12-30)

- Committed and pushed in `86fa115f`; CI green. Playwright e2e was not run on the branch (two specs edited: `e2e/locker.spec.ts:246`, `e2e/account-pushover.spec.ts:28`).
- Left: a `Nasha:Site:PublicUrl` setting in the deployed app would override the new default (none in the repo); review the live site on both domains.
- **Waits on:** Navin: check the deployed `Nasha:Site:PublicUrl` and the live site.

### 207. Cross-site fallback names only the canonical or request host (from #206, 2026-12-30)

- `CrossSiteCheck` trusts `Sec-Fetch-Site: same-origin` first, so both domains work in modern browsers. Only a request without that header falls back to comparing `Origin` with `SiteOptions.PublicUrl` or the request host; after #206 a header-less request from `sailingnasha.com` is refused (a test now says so), as `svnasha.com` already was.
- **Waits on:** Navin: accept as is, or have the fallback accept a second host from a setting.

### 208. Email sender and the site's own domain settings move to svnasha.com (Navin, 2026-12-30)

- Done and deployed (stages a to d): `svnasha.com` verified, sender `alert@svnasha.com`, old email domain deleted, alarm email settings set by Bicep.
- Left: (1) the Entra redirect and logout URIs are registered by hand: compare the Authentication page of `svnasha-web` with the full list in `people.md` (login and logout callbacks on both domains, both hosts each) and add what is missing; the front-channel logout URL is `https://www.svnasha.com/.auth/logout/entra/callback`. (2) `NASHA_ENTRA_DOMAIN_TXT` is unresolved (also in #201).
- **Waits on:** Navin: the URI comparison.

### 216. Axe check for the job dialog in both themes (from #215, 2026-12-30)

- No spec runs axe on the New job dialog; the new folds and buttons are checked by reading the CSS only. Needs the e2e harness.
- **Waits on:** Claude (an agent), with #215 staged.

### 217. Whole-repo `pnpm lint` failing in a worktree (from #215, 2026-12-30)

- Errors on unresolved `*.css`, image and `import.meta.env` types in `TrackMap.tsx`, `register-pmtiles.ts`, `content/site.ts`; probably the worktree's missing generated types, not checked on `main`.
- **Waits on:** Claude: run `pnpm lint` on `main` and report.

### 218. Spares and inventory (Navin, 2026-12-30)

- New feature, built with the feature-builder process. Source: `/Users/navinpai/Downloads/nasha-expiry-and-inventory-spec.md` section 2. Design reviewed by Navin ([inventory](../architecture/inventory/inventory.md)); its three choices were accepted as proposed. Step 3 done: the contract compiles (`Libs/NashaLib/Inventory/Domain/Spare.cs`, `Storage/IInventoryStore.cs`, `Libs/NashaApi/Inventory/InventoryContracts.cs`; `dotnet build -m:1` 0 warnings), the settings reference is regenerated (10 `SpareLimits` constants), the file list is `.nasha-data/inventory-contract-files.txt`. Uncommitted.
- Three agents launched (store, API, site). Site and API documents are written and paused: [site](../../.claude/worktrees/agent-a678a3256d0c21534/docs/architecture/inventory/inventory-site.md) (branch `agent/inventory-site`, commit f9dbcdc2, 8 choices) and [API](../../.claude/worktrees/agent-ac40e5d7aa1246101/docs/architecture/inventory/inventory-api.md) (`agent/inventory-api`, e9e5a639, 8 choices). The store document is written and paused too: [store](../../.claude/worktrees/agent-a9fb05101f0b7c12b/docs/architecture/inventory/inventory-store.md) (`agent/inventory-store`, 00dce08c; it needs three one-line additions in files it does not own: a `LogbookQueryKind.Spares` query in `LogbookDocuments.cs`, `CosmosLogbookContainer` and `SqliteLogbookDocuments`, and `spare` in `VerifyRules._knownTypes`; and a decision to leave spares out of the people retire/reassign count). Leftover: the API agent wrote no progress file and sent no per-step lines.
- Navin accepted all 21 choices and said go (2026-12-30): the three agents are building. The store agent adds the `Spares` query and `spare` to the known types; spares stay out of the people retire/reassign count.
- Navin's addition (2026-12-30): import and export must be proven to work for spares. The store agent adds a round-trip test (export, import into an empty store, every field identical, counts by type, `logbook verify` clean), checks the people map and any type lists, and adds a line to `export-and-backups.md`. The integration step reruns it.
- Store agent done (branch `agent/inventory-store`, 07f359f5; NashaLib tests 7558 passed, 0 failed). Export and import proven by a round-trip test: identical, `spare` counted, `logbook verify` clean, overwrite behaves like other documents; a line is added to `export-and-backups.md`. One change from the accepted design: dates are stored as UTC epoch milliseconds, not ISO strings, because `logbook verify` check 7 flags ISO dates (the project's rule); API answers are unchanged. Under a people-map import a spare's `stamp` is remapped but `changes[].by` is not, so old history shows no name (as the design allows).
- Site agent done (`agent/inventory-site`, 2484df32): page, To buy panel, add/edit dialog, 17 new unit tests (1548 pass), build and lint clean; `e2e/inventory.spec.ts` written but never run. Leftovers for the integration agent: (1) add `/logbook/inventory/` to `Libs/NashaLib/Common/Visits/VisitPaths.cs` and its tests (the dist test "visit allow-list covers every built page" fails until then); (2) swap `inventory-types.ts` for the generated types and confirm create, PUT and use return a `SpareResponse`; (3) the page reads `canEdit` from logbook settings (one extra GET): confirm it matches the Editor and Owner rule; (4) run the e2e spec.
- API agent done (`agent/inventory-api`, 0b230bfc): rules, `InventoryApi`, five NashaWeb and NashaFn routes, four audit actions, OpenAPI and types regenerated; build 0 warnings; its own 172 tests pass. 173 existing tests fail until the store branch is merged (no `IInventoryStore` registration): the integration agent merges the store first and reruns. Role refusals are all 404 (the logbook's own 401/403 mapping is not used). Decision for Navin: the audit records only field names (`onHand`, `toBuy`), not the amount, because `AuditEntry` never holds values; the amounts stay in the spare's last 10 changes; the design text was corrected. Also changed existing tests: `LogbookFnTriggerFacts`, `LogbookHostFacts`, `RunLockArchitectureFacts`. Status text in `features.md` and `README.md` to update at the end.
- Navin answered (2026-12-30): audit records field names only; store dates as epoch milliseconds; start the integration agent. Integration agent launched (`agent/inventory-integration`, merging into `demo/inventory`, demo server on 7186).
- Integration done (2026-12-30): `demo/inventory` holds store, API and site (last merge `b699cb5c`, follow-up `8e4b728d`); demo server on 7186 (pid 13178, started by the integration agent; stop with that pid only). Build 0 warnings; NashaLib 7645 passed, 0 failed; site tsc, lint, format, build, 1548 unit and 558 dist tests pass. NOT run: `e2e/inventory.spec.ts` (14 tests; no Playwright browser in the sandbox) and the full `scripts/check.sh` and `pnpm test:e2e`: Navin runs them. Leftovers: (a) `inventory-types.ts` is a thin alias over generated types; the generator writes numbers as `number | string` (worth fixing for every area); (b) check whether create returns 200 where the docs say 201; (c) Navin looks at the page in both themes and on a phone (axe only exists in the unrun spec). Next: review agent (role code), then Navin's decision on staging into main; the three agent worktrees and branches stay until Navin says done.
- Header shift fixed on `demo/inventory` (`5ab5eb77`): Inventory's header now keeps the same height as Projects (a hidden stand-in for the "Tasks for" switch); measured against Projects on desktop and phone, Maintenance and dark theme not measured. Spec `inventory.spec.ts` header checks not read against the new markup.
- Staged into `main` (2026-12-30, Navin's word; not committed): squash of `demo/inventory` (5ab5eb77), 54 files; demo server on 7186 stopped; `dotnet build -m:1` 0 warnings. The review agent is still reading the `demo/inventory` worktree; the four agent worktrees and branches stay until Navin says done.
- Review done (2026-12-30; no safety or privacy blocker; all five routes checked in both hosts, 404 on every refusal, vessel isolation, audit, no leaks into other queries; 155 inventory tests pass). Findings to fix: (1) `SpareRules.CheckDelta` uses `Math.Abs`, so a Crew `use` with `delta = -2147483648` throws and returns 500: compare without `Math.Abs` and test `int.MinValue` and `int.MaxValue`; (2) **Navin decides**: the Lookout can change counts through `use` (design and tests say so) but `security.md` says the Lookout has "no logbook writes": either the Lookout becomes read-only on `use`, or `security.md` and `inventory.md` record the exception (and security.md's Logbook row lists inventory either way); (3) NashaWeb binds the request body before the role check on the inventory routes, so malformed JSON from a caller without a role gets 400/415 instead of 404, and the NashaWeb host has no tests for the five routes: add an `InventoryRoutes` access matcher before binding and a host test matrix (404, no-store); (4) docs: `features.md` says "Code: none yet", `inventory.md` section 7 repeats the tab paragraph; (5) low: a retried `use` applies twice (no idempotency key; acceptable, say so in the doc); an edit of a spare whose category was removed from settings is refused until a current category is picked; two long strings in `SpareRules.cs` and long Functions header lines.
- Navin decided (2026-12-30): no exceptions to the role hierarchy. Inventory follows the Logbook rule: Crew and Lookout read only; Editor and Owner do every write, including `use` (count, To buy, Bought). Fix round launched on `demo/inventory` (integration agent): role change, `CheckDelta` overflow, NashaWeb access check before binding plus host tests, docs (security.md Logbook row lists inventory), long lines; then Claude applies the delta to the staged work in `main`.
- Fix round done on `demo/inventory` (`7ca0ba6a`): `use` needs the edit role in both hosts; Crew and Lookout read only and get a read-only Details dialog; `CheckDelta` overflow fixed; NashaWeb checks the role before binding with a new host test matrix (cap count 20 to 25); docs and `security.md` Logbook row updated; long lines wrapped. NashaLib 7664 passed, 0 failed; site 1550 unit and 558 dist tests pass. NOT run: `e2e/inventory.spec.ts` (Crew case rewritten, only type-checked), full `pnpm test:e2e`, `scripts/check.sh`. Leftovers: Crew and Lookout can no longer flag To buy (by Navin's rule); the phone layout of the Details dialog is unchecked in a browser. Navin asked to stage everything into `main` and start a demo server once `list_spares` (#220) is also done.
- Staged into `main` (2026-12-30, not committed): the fix round (`7ca0ba6a`) and `list_spares` (`5c9f7fb6`, `49a513ad`, without its progress file) on top of the first squash; 63 files. `dotnet build -m:1` 0 warnings; 325 inventory, MCP and logbook-host tests pass; site built. Demo server from `main` on 7186, pid 20832, four spares seeded (started by Claude; stop by that pid). `list_spares` is the twentieth read tool: NashaLib 7647 passed in its own branch. NOT run: e2e specs, `scripts/check.sh`.
- Committed `792d065c` (2026-12-30). Navin's full e2e run: 538 passed, 2 failed: `inventory.spec.ts:214` (`getByLabel('Item')` also matches the 'All items' region and table) and `logbook-maintenance.spec.ts:449` 'fits a phone' (page wider than the viewport; cause unknown: inventory CSS, renewals or earlier). Integration agent fixing both on `agent/inventory-e2e-fixes` from `main`; Claude applies the diff. Not pushed.
- e2e fixes (2026-12-30), amended into the commit: `getByLabel('Item', { exact: true })`; the 'fits a phone' failure was the Logbook tab switch (four parts, 380 px in 350 px) made by the inventory work, fixed by hiding the 'Logbook' legend visually at 520 px and below (still read by screen readers); measured in a real browser at 390 px, but neither spec was re-run (no browser for the agent), so Navin reruns `pnpm test:e2e`. Leftover: at 320 px the switch is still about 20 px too wide.
- **Waits on:** Navin (check the demo, commit and push after the full check, say when the worktrees and branches can go: `agent/inventory-store`, `-api`, `-site`, `-integration`, `demo/inventory`, `agent/mcp-list-spares` and their worktrees); then Claude: the integration agent, a review agent, and a demo server for Navin.

### 219. Azure spend above expectation (Navin, 2026-12-30)

- Read-only check of the cycle 2026-12-17 to 2027-01-16: $14.63 to date, about $31 to $33 forecast (Claude's estimate; the forecast call was rate-limited). About $1.0 to $1.2 a day, no spike. Main causes: two Standard-tier Static Web Apps at about $9 a month each (SV Nasha's, which Bicep needs for the /api link, and "Paisa", a different project in `rg-sub-free`); Log Analytics ingestion about $1.67 in `svnasha-log` plus $0.85 in the trading workspace; Functions run time $1.34; blob storage $1.25; the poison-queue log-search alert $0.63 (5-minute interval). Cosmos is free tier. No orphaned disks or IPs; no credit applied.
- Options for Navin, none done: downgrade or remove the Paisa SWA (about $9 a month); retire the trading workspace and App Insights; lower `svnasha-log` ingestion or its daily cap; check old blob data; add a budget alert by Bicep.
- **Waits on:** Navin (which, if any, to do; each Azure change by script and `what-if`, never by Claude).

### 220. Assistant connector tool for inventory (Navin, 2026-12-30)

- Navin asked whether the connector got tools for renewals and inventory. Renewals: covered with no new tool, because a renewal is a Maintenance job (`list_projects`, `get_project`, `logbook_dashboard` with `kind` read it, including the renewal flag and next renewals). Inventory: no tool exists. Proposal: one read tool `list_spares` that forwards to `InventoryApi` list (same view and search arguments, Crew and above, the API still decides), no writes; update `mcp-tools.md` (count nineteen to twenty, role table, code layout) and add a gate test.
- Navin said yes (2026-12-30): build `list_spares`, and leave `public_passages` unchanged. Agent launched from `demo/inventory`.
- **Waits on:** the agent; then Navin (commit with the inventory work, deploy).

## Future todo

Ideas that are not wanted now, one line each. Move one back to Open (with its details) when Navin asks for it.

| # | Idea |
|---|---|
| 84 | Record each pause inside a Leg (start, end, place), so a lunch stop can be shown |
| 100 | Detect a Stay's kind (anchor, mooring, marina) automatically; Navin sets it by hand today |
| 101 | Let the Owner change a Stay's kind (and hide it) from a phone |
| 119 | A separate store for what the Owner chooses, so a Reprocess needs no carry-over |
| 120 | Let the Owner edit a Stay's place by hand |
| 144 | GPS tracking work not built yet is listed in the feature entries (`features.md`, `position-data.md` section 10, `gps-fix-processing.md` section 14); two things wait on Navin: the MapShare password secret in Key Vault and the wording of the public location override text and the AIS reminder |
| 157 | Documentation polish: the leftovers of the closed documentation items |
| 168 | Reprocess and review leftovers: `ProcessApi.FailureText` wording, a stored `Stopped` summary on the card, the CLI not printing the pinned end, the unmeasured `CountUpToAsync` query, the `Nasha:Data:` Export and Reset lock guard, a hide slipping past the lock, the dry pass's memory, `AlertFixture.cs` header, a `Local/ui` step in `scripts/check.sh`, a stale comment in `VisitSinks.cs` and a line in `basemap-and-places.md` |
| 169 | Reprocess duration against the 10-minute host timeout: the first production Reprocess (2026-12-20, 26 segments, one chunk) took about 1 s of work (read 520 ms, split 26 ms, lookups 210 ms, write 102 ms), 72 lease renewals and a longest gap of 156 ms of the 60000 ms lease; add a resume point only if a run nears the limit as the history grows |
| 170 | Alarm unknown-send leftovers (was #167): cancel by tag on a real emergency receipt has only been run against a fake Pushover; the site card's two failure texts ("It may have rung; it was cancelled by tag.", "It may be ringing; cancel failed.") have no e2e or unit case (`test-alarm.spec.ts` line 216); a failed cancel by tag is not retried by a timer (accepted); when the alarm sources are built: tag each send per person per run, run a step's actions in order, poll every receipt, feed a trusted monotonic clock, add the Owner-friendly unset-recipients text ([alarms.md](../architecture/notify/alarms.md)) |
| 171 | Public files and the Our story carousel, leftovers (was #160): the token is not renewed for photos loaded later; `BASEMAP_PRECONNECT_ORIGIN` pre-connects for the basemap only; nothing is announced to screen readers while the carousel turns (Swiper turns it off during autoplay, by design); separate rate-limit buckets per visitor behind the proxy are unit-tested (last public `X-Forwarded-For` entry) but not proven live |
| 172 | Blog and journal posts, leftovers (was #158): run `LiveCosmosPostStoreContractFacts` once a test Cosmos account exists (it refuses `svnasha-cosmos`; set `NASHA_COSMOS_TEST_ENDPOINT`); run `pnpm audit` again when `svgo` moves to `css-what` 8.1.0 or later (3 moderate findings, build time only; Astro 7.5.2 and `svgo` 4.1.0 do not yet; Navin decided to wait, no override) |
| 175 | Locker sections: a Section dropdown in the post editor (shown for the kind Guide), an optional `section` field on a guide, an ordered list of section names in Settings (for example Core tools, Checklists and guides, Skills videos, Case studies), a heading per section on `/locker/`, cards A to Z inside a section, guides with no or an unknown section under "More" ([locker](../architecture/site/locker.md)) |
| 187 | Add a DOM test library (jsdom or `@tiptap/html`) so the editor and reader blocks can be tested for what they draw; the unit tests run in `node` with no DOM today |
| 193 | Maintenance polish (was #188): a "last done" date on each row and tile counts per series on a series list (today they are the kind's totals); the Add reading dialog on the Maintenance page offering counters only (today it offers every series); 404 instead of 401 or 403 for roles on the new job calls (the code and doc agree on the logbook's current rule) |
| 196 | Export and import leftovers: the people part holds everything in memory, import is not rate-limited, `import people-map` could print who a map retires, and eight nits (people-map file mode, the `check.sh` archive check misses `-unfinished` and `--out` in the repo, blob upload without a condition, blob "same" ignores content type, problem-list off-by-one and duplicate ids, Local export skips `.tmp` blobs, `export.run` target is free text, three doc wording points); a live Cosmos and Blob run is the proof | 
| 202 | Connector rate limit (Functions host concurrency settings; per-caller needs API Management) and audit volume if read calls grow |
| 203 | Try the connector with a signed-in account that has no role (`whoami` shows no roles; lists show Public only) |
| 204 | Connect Claude Code to the Nasha connector: add a `http://localhost` redirect URI to `svnasha-mcp-client` (`Tests/Scripts/create-connector-client.ps1`), then `claude mcp add --transport http nasha https://www.svnasha.com/api/mcp` and sign in through `/mcp` (unverified that Entra accepts any localhost port) |
| 210 | Rename the Bicep parameters and modules still called `extra...` (`extraDomainName`, `extraApexValidationToken`, `registerExtraApex`, `extraApexTxt`) now that `svnasha.com` is the main domain |
| 211 | The `scripts/deploy-infra.ps1` alert-email prompt should say it is the Azure alert receiver (action group `svnasha-alerts`), and refuse an address on `svnasha.com` or `sailingnasha.com` (no mailbox there; one was typed by mistake on 2026-12-30) |
| 212 | The email move is deployed: a normal deploy is `scripts/deploy-infra.ps1` with no `-EmailStage`. Stages a to c now fail (they re-add the deleted `sailingnasha.com` email domain: DomainValidationError on 2026-12-30). Fix `docs/guides/deploy.md`, then remove `-EmailStage` and `Tests/Scripts/remove-legacy-email-domain.ps1` once #208 closes |
