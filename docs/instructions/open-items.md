# Open items

> Last updated: 2027-01-02. The live list of what is still open, so a tangent never loses the main thread.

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

### 234. An explicit switch for the public privacy rules, not "delay 0" (Navin, 2026-12-31)

- Today a delay of 00:00 also switches off the hold-back and the zones, so one number means two things, and the rules-off mode touches `PublicPassagesBuilder.Build`, `PublicPassageSource` and `PublicPassagesApi` (`privacyRulesOff`). Replace it with a separate on/off setting for the public privacy rules (Owner only, with the confirmation the delay has today), so the delay means only a delay. The Owner's current choice (delay 0, rules off) must carry over unchanged; the setting, its confirmation and every doc line about "delay 0" change together ([gps-fix-privacy.md](../architecture/tracking/gps-fix-privacy.md) section 8 and 17).
- **Waits on:** Navin: the go-ahead and the setting's name.

### 237. Say what `GapHours` does (Navin, 2026-12-31)

- `GapHours` is used by the cleaner (a gate not compared across a gap) and by the splitter (the gap speed rule), and the settings catalog text still says a gap "ends a segment", which it never does. Fix the label and the doc lines; no behaviour changes. The generated settings reference is regenerated, not edited by hand.
- **Waits on:** Navin: the go-ahead.

### 263. A project edit can get 412 after someone else's note or task write (Navin, 2027-01-01)

- Found by the #260 agent: the project edit and delete routes need `If-Match`, and a bump changes the project's ETag. Someone (or an assistant) writing a note while you have the project form open now makes your save fail with 412. The site reloads after its own writes, so ordinary use is unaffected. A fix would be on the site (reload on 412, or refresh the project's ETag after a note or task write), not on the server.
- **Waits on:** Navin: watch whether it bites; if it does, an agent changes the site.

### 279. The Playwright tests cost too much to run, locally and on CI (Navin, 2027-01-02)

- The full `pnpm test:e2e` (32 spec files, one Edge project, one CI job of 8 to 10 minutes) is expensive on Navin's machine and in the pipeline. First step: measure where the time goes (slowest specs and tests, setup and build time, CI step times) without changing code. The options, cheapest first: cache the CI build, shard the CI job, move browser-free checks to vitest, merge specs that repeat the same setup, cut duplicate axe runs, drop the CI retry. Navin picks after the measurement.
- Measured (agent, 2027-01-02): CI e2e job median 427 s, of which tests 383 s on 2 workers (586 tests) and about 45 s setup, build included (21 s, not cached); locally 72 s on 8 workers. Waits: 8 fixed `waitForTimeout` calls and a real 20 s abort, about 46 s of test time (9%). Axe: about 9% of test time. No retries or flakes in 10 runs. Options by value: raise CI workers from 2 to 4 (trial), path filters, `page.clock` for the fixed waits, sharding, cache the build.
- Navin approved the low-risk ones (build cache, path filter, `page.clock` for the fixed waits); the 4-worker trial, sharding and the rest are not approved.
- Built on `agent/e2e-cost-measure` (3 commits, not staged): the e2e build cache, the path filter (compares with the last green main commit), and `page.clock` for the fixed waits (`our-story` 41.6 to 6.4 s, `logbook-timeouts` 27.9 to 1.6 s; the full suite 71.7 to 65.5 s locally, 608 passed, 0 flaky). The two workflow changes were only read and parsed, never run. To try on CI: a docs-only push (tests skipped, job green, publish runs), a backend-only push, a push touching `Webs/NashaSite/src` (first a cache miss), a failing e2e push then a docs-only push (tests must still run), and a manual run. Watch: the four `logbook.spec.ts` "nothing happened" checks now rest on two animation frames; the cache key in `ci.yml` must grow with anything new that feeds the site build.
- First CI run (2027-01-02): the e2e job failed at `dorny/paths-filter`: this repository's commit ids are SHA-256 (64 characters) and the action accepts only 40-character SHAs as a base ("not a branch, tag or commit SHA"), so the publish jobs were skipped. Fixed in the working tree by deciding with plain `git diff --name-only` in the Decide step (tested locally on four cases); to commit and push, then run the scenarios again. The cache and the 4 workers have not run yet.
- (Was:) The CI worker change (2 to 4, a public repository's runner has 4 vCPUs) is not built: the agent's edit was refused by its own permission check.
- **Waits on:** Navin: stage the branch, then the worker change.

### 281. Local with the Memory provider has no site files (Navin, 2027-01-02)

- Found by the #280 agent: site files (`/site-files`) now live only in the SQLite database. With `Nasha:Storage:Provider` Memory (the Local default) there are none; before, a hand-copied `.nasha-data/site-files` folder worked in any Local mode. Site photos in local work now need the Sqlite provider plus an import.
- **Waits on:** Navin: accept it, or have the Memory provider serve site files from memory.

### 282. Orphan upload chunks are swept only on a later delete (Navin, 2027-01-02)

- Found by the #280 agent: a crash during an upload can leave `blob_chunks` rows that nothing points at; they are removed (after an hour) only when some later delete runs, never at startup. Harmless in Local but untidy; a sweep at startup would close it.
- **Waits on:** Navin: go-ahead (small; main session or the #280 agent).

### 283. A raw payload written locally is stored as `application/gzip` (Navin, 2027-01-02)

- Found by the #280 agent: a raw payload imported from Azure keeps its own content type, one written in Local is stored as `application/gzip`, so an export compared across the two could show a content-type difference.
- **Waits on:** Navin: watch item, or have the agent make the two alike.

### 284. A bulk command to move former people to their new ids (Navin, 2027-01-02)

- Today the people map is applied during an import (`--person-map`), or one person at a time with `NashaApp logbook reassign-person`. Add `NashaApp logbook reassign-people <map-file>`: the same reviewed map file, a dry run first that lists what changes, the map checks of `PersonMapRules` (a duplicate old id, a chain, a new id that is no person), `--apply` and the typed confirmation on prod, the code of `reassign-person --merge`. It lets people sign in to the new site weeks after the import, and fixes a wrong email match later; it creates no Entra accounts. Not verified: what a second import does with documents that were already remapped.
- **Waits on:** item 287 (built as part of it).

### 285. The import builds the people map itself (Navin, 2027-01-02)

- `NashaApp import` would build the people map in memory from the target's directory (the people who have signed in), show it in the dry-run report, and use it on `--apply`: only an unambiguous single email match is used, everyone else stays a former person; `--person-map <file>` stays as an optional override. People must have signed in to the new site before the import. Today `import people-map` writes a file to review and `--person-map` passes it back.
- **Waits on:** item 287 (built as part of it).

### 286. Export and import the audit log (Navin, 2027-01-02)

- Today the audit log is in neither the archive nor the import, so losing the Azure account loses it. Add an `audit` part: export the vessel's entries (read-only, exactly as written, the `sim` vessel left out, person ids kept); import them as history, never into the live day blobs: into a separate area of the same `audit` container (a prefix naming the source site, under the same immutability policy), each entry marked imported with its source, the archive hash and the import time, the original `entryId` kept (so a re-run skips what is there), vessel and actor ids kept (names shown through the people map at read time). The import writes the blob first and then the search copy with the same entry id (as a normal write does; an index failure is listed and repaired with `audit reindex`, which must also read the imported prefix), throttled like the other import writes; the dry run and the `import.run` entry carry the counts; Owner only. Local's SQLite `audit_log` takes the rows. Repeatable exports are not required (Navin, 2027-01-02). A design document comes first (the archive rule "the audit log is not in the archive", 2026-12-25, changes: dated note with a "Was:" line). Open points for the design: the marker's name and place, how the audit search shows imported entries, whether the Reader role on the storage account covers the `audit` container, retention of imported blobs (restarts at their creation).
- **Waits on:** item 287 (built as part of it).

### 287. The export is one SQLite file that imports into another site (Navin, 2027-01-02)

- Replace the archive folder with one SQLite file holding everything the archive holds today: the documents, the files (as rows, written and read in chunks), the settings, the manifest (format, version, vessel, counts, content checksums), and the audit entries (#286); people formats as the design decides. Repeatable exports are not required. It imports into another site (`--as-vessel`, the people map) and is tested by importing into Local (SQLite), where Local's own `documents`, `blobs` and `blob_chunks` tables (#280) suggest sharing table shapes. Includes #284 (`reassign-people`), #285 (the import builds the people map itself) and #286 (audit export and import). The folder format is replaced, not kept beside it (pre-production, no compatibility), unless the design shows a reason.
- The agent writes the design document first and pauses for Navin's review; nothing is built before his go.
- Decided by Navin (2027-01-02): the people formats (JSON summaries, GPX tracks, journal Markdown, the `export people` part) are dropped completely, every trace removed in the same build; the restore never used them. Was: GPX stays for tracks, an export in open formats (2026-12-25); the SQLite file is itself an open format.
- The design is written: [sqlite-archive.md](../architecture/export/sqlite-archive.md) on `agent/sqlite-archive` (not in main), with 20 decisions for Navin in its section 15. Leftovers from the design, to handle when it is built: the creation of new append blobs under the `audit` container's immutability policy is unverified (a trial on a test storage account before prod); a `check.sh` rule against a tracked `*.sqlite` or `*.db` file replaces the `manifest.json` check; Local's `audit_log` gains an `imported` column (older Local databases must be deleted); the docs that say the audit log is not exported change (`export-and-backups.md` sections 4 and 5, the `ExportCatalog` reason for `audit`, the "No export code yet" line in `storage.md`); a re-run skipping imported entries holds one source's entry ids in memory (about 100 MB per million entries); importing 100,000 audit entries is estimated at 20 to 50 minutes under the existing write cap (not measured).
- Navin accepted all the design's defaults (2027-01-02) with these changes: no whole-file checksum and no per-part content checksums (counts and SQLite's integrity check only), no person alias documents (a merge keeps the old person record as a former person), no audit search filter or name lookup yet, no `sourceTenantId` (the other-site list is always printed), and the people formats dropped. The design agent applies them; then the main session writes the shared contract and agents build in parallel streams.
- Contract written in main (uncommitted; compiles) and four build agents launched: `agent/sqlite-archive-file` (A1, the file), `agent/sqlite-archive-parts` (A2, parts, runner, CLI, erasing the folder and people formats), `agent/sqlite-archive-audit` (B) and `agent/sqlite-archive-people` (C). Then one integration agent, one review agent and the doc pass.
- Stream C (`agent/sqlite-archive-people`) is built and reported. For the integration agent: confirm the second-run rules of section 7.2 in A2's classifier (ignore person fields on existing documents, `--overwrite` keeps the target's); repair `PersonMapFacts.cs`, which still uses the folder types (`ImportRig`, `ImportCommandFacts`) that A2 deletes; `export-and-backups.md` section 5.1 and `features.md` (`reassign-people`) need the doc pass; `reassign-people` appends its audit entry even after a partial failure so what was moved is on record (kept).
- Stream A1 (`agent/sqlite-archive-file`) is built and reported: 37 archive tests pass; it added `ArchiveVerification` (the contract has no result type for verify: A2's verify command uses it); the seal rename uses `File.Move` without overwrite (a race on the final name leaves the finished file at the `-unfinished` name, the Conflict error names it); `ArchiveJson`'s comment about byte-identical manifests is stale (A2 removes it with the folder format). The design document's three doc-lint failures are fixed on `agent/sqlite-archive` (`7f7e385a`); the integration agent uses that copy.
- Stream B (`agent/sqlite-archive-audit`) is built and reported: the mark in the blob line, the Cosmos document and Local's `imported` column; `BlobAuditImportTarget` (blob then Cosmos search copy) and a SQLite target; `AuditExporter` and `AuditImporter`; `audit reindex` reads `imported/`; the audit search route and tool are unchanged. Build, format and style checks clean, whole NashaLib suite 8139 passed (its 3 failures were the design document's, now fixed). For the integration agent: the runner must call `AuditExporter`/`AuditImporter` itself (`TargetVesselId`, `Pace` from the pacer, a failing `report.Status` becomes the run's failure, `report.Counts` go into the `import.run` entry); `BlobWritePermissions` (A2) must include `audit`; `SourceName` has no default or validation yet (the targets reject `.`, `..`, slashes and control characters); pass the typed logger; `IndexAsync` failures use `Error.Busy` (no "unavailable" kind). Unverified Azure behaviour for the test-account trial: append blocks and `CreateIfNotExists` under the immutability policy for `imported/...`, rolling to `dd.1.jsonl`, a 4 MiB block, a retried block landing twice, listing `imported/` at scale, the assumed 10 request units per Cosmos upsert, and the fresh retention. Watch: `ExistingEntryIdsAsync` downloads and parses every imported blob of the source on each run (slow for years of history), and `audit reindex` now lists the whole `imported/` area.
- Stream A2 (`agent/sqlite-archive-parts`) is built and reported: 68 files (3670 added, 5375 deleted); export, import and verify read and write the one file through `IArchiveFiles`; the folder format and the people formats are erased; `check.sh` refuses a tracked `*.sqlite` or `*.db`; the classifier ignores `assignedTo`, `createdBy` and `updatedBy` once a document exists at the target; build, format, style and analyzer checks clean, NashaLib 8070 passed (its 3 failures were the design document's, now fixed). The round-trip facts run only over an in-memory fake until A1 is merged. For the integration agent: register `IArchiveFiles` (`ExportServices.cs`, `Apps/NashaApp/Program.cs`); A2's `ArchiveCensus` and A1's `ArchiveVerifier` both verify (keep one); wire the audit exporter and importer (the `HOOK(integration)` comments in `ExportCommand.RunPartsAsync` and `ArchiveImportRunner`), the typed-yes prompt naming audit entries, and the import building the people map itself (stream C); add `audit` to `BlobWritePermissions`; settings rows use the settings-file entry JSON (`FromRows` reads only `value`); the contract type is `ArchiveFileFormat` where the design text says `ArchiveFormat`; A2 edited `PersonMapFacts.cs` (stream C's) and `ImportCommands.cs` (a contract file), so expect conflicts. Docs still to change: `people.md`, `logbook-maintenance.md`, `storage.md` (the `imported/` area), `audit-search.md`, `deploy.md` section 5.6, a features "Was:" note under Audit log, the `reassign-people` pointer in `export-and-backups.md`.
- Integration is built and reported (`agent/sqlite-archive-integration`, 4 commits on main, not staged): one verifier (`ArchiveVerifier`), the audit part and people map wired into the import runner, real-file proofs (export, dry run, apply, second apply, re-export, `reassign-people`), docs done. Build, CSharpier, style and analyzers clean; NashaLib 8181 passed, 47 skipped, 0 failed; `check.sh --skip-e2e` passed. Not run: Playwright, and everything against real Azure (append blobs under immutability, Cosmos write cost, the prod prompt). Findings are #292 to #294.
- **Waits on:** Navin's word for the review agent; then `scripts/check.sh` (Navin), a trial on a test storage account (an Azure change he must confirm), and staging of the integration branch.

### 289. A mapped person shows twice in the people list (Navin, 2027-01-02)

- Found by the #287 design: the import and `reassign-people` now keep every old person record (no alias documents, no delete), so a person who has been mapped to a new id appears twice in the people list until the Owner retires the old record by hand (`logbook reassign-person --retire-from`). Written in section 7.2 of the design; nobody has decided whether that is acceptable.
- **Waits on:** Navin: accept it, or have the people list hide a former person whose id is mapped.

### 290. Imported audit entries show old actor ids, with no names (Navin, 2027-01-02)

- Deferred by Navin from #287: the audit search route and tool do not change, so an imported entry shows the imported mark and the old actor id, not the person's name, and there is no `imported` filter. Names can be added later (the old person records are kept).
- **Waits on:** Navin: ask for the filter and the name lookup when wanted.

### 291. Should `reassign-people` also move the alert recipients? (Navin, 2027-01-02)

- Found by stream C of #287: `reassign-people` moves `assignedTo`, `createdBy` and `updatedBy` (as the design says) but not the alert recipients list. The import moves that list with `MapRecipients`. After a person signs in to the new site later, the recipients list keeps the old ids until the Owner edits it. Moving who receives alerts is safety-relevant (a change of recipients is only ever made when Navin explicitly asks).
- **Waits on:** Navin: keep it as it is (the Owner edits the list), or ask for the move.

### 292. A person with the same id at the target still needs a map entry after an import (Navin, 2027-01-02)

- Found by the integration agent: design 7.2 says a person whose object id already exists at the target needs no map entry. After a first import to another site every old id exists there as an imported record, so a later sign-in (or `import people-map`) would never match. The agent changed `PersonMapBuilder.Build` so the same-id skip applies only when nobody else at the target has that email; a restore into the same site is unchanged (test added). Design 7.2 and section 8 still say the old rule.
- **Waits on:** Navin: approve the rule change; then the design text is fixed in the doc pass.

### 293. The import report lacks three data-driven lines of design 7.3 (Navin, 2027-01-02)

- Only the static reminder list is built. Missing: the alert recipients and who they point at; the settings whose value is an address, a domain or an email (by key); the count of documents holding old-domain absolute links. The existing notes cover only the alert-channel holders and former people.
- **Waits on:** Navin: have an agent add them, or accept the static list.

### 294. Audit import on Azure is slow and its checks are thin (Navin, 2027-01-02)

- Found by the integration agent: (1) writes are paced at about 40 ms per entry on Azure (10 request units each at 250 RU/s), so 100,000 entries take over an hour; batching the search-copy writes would cut it. (2) The verify pass after an apply is a dry run and cannot see a missing search copy; only the run's red status and `audit reindex --apply` catch it. (3) The export reads the blob list once per run and the import parses every imported blob of the source each run; untried at scale. (4) `sqlite-archive.md` still says "being built" in its status.
- **Waits on:** Navin: accept for now (one-off restore), or ask for batching and a search-copy check.

### 295. Never forget anyone: accounts are disabled, never deleted, and the import creates missing accounts (Navin, 2027-01-02)

- Navin's idea: every person who ever signed in keeps an Entra account for good; leaving means the account is disabled, never deleted. The "former person" concept goes (`LeftAt`, `retire-person`, "(former)" on the site, the former checks on `assignedTo`); `users remove` becomes "disable"; before an import writes anything, it creates a disabled account (no invitation) in the target tenant for every archive person who has none, by stored email, and then builds the old-id to new-id map (the map stays: new accounts have new ids). Nobody has been deleted from Entra so far (2 or 3 people, a new site), so no backfill is needed.
- Open points: `retire-person --erase` (the privacy erasure) would be dropped, which needs Navin's explicit yes; a person with no stored email cannot get an account, so the dry run lists them and stops; the import step writes to the target tenant (dry run first, `--apply`, Navin's confirmation each time); alert recipients and the assignee picker must skip disabled people (read Entra's `accountEnabled` or copy it into the person document); how to create a disabled account with no invitation must be checked against the tenant's user type; it would make #289 and #292 mostly moot and changes #291's wording. A plan is written first; it follows the #287 build.
- Decided (Navin, 2027-01-02): erasure is dropped; `users remove` becomes `users disable` and `users enable`. Built on `agent/never-forget` (commit `1d9db5b4`): `DisabledAt` on the person document replaces `LeftAt` (a mirror of Entra's state, set by `users disable`, cleared by `users enable` or a sign-in); `retire-person`, erasure and every "former" label and field are gone (the fallback name is now "Unknown member"); the import creates disabled, uninvited accounts after a typed `yes` (production only, count only in the audit entry); build, format, style, analyzers, NashaLib 8178 passed, vitest 1604 passed; not run: Playwright, `check.sh`, and anything real. Findings are #296 and #297.
- **Waits on:** Navin: the archive review first; then the commit to main (done when Navin says so).

### 296. Trial: can a code-made disabled account be enabled and signed in to? (Navin, 2027-01-02)

- The real Graph calls of #295 are unproven (create disabled and uninvited; PATCH `accountEnabled`). A code account made by `users create` was not found by the sign-in flow on 2026-12-09, so a re-enabled, import-created account may still fail to sign in, and a person who comes back through the sign-up window may clash with their disabled account (people.md says: always use `users enable`). The trial is in people.md under "Trial: disabled accounts with no invitation": create a disabled account for a spare address, `users enable` it and sign in, disable and sign in again (must be refused), sign up through the window with the same email. It changes a tenant, so it needs Navin's confirmation, on a test tenant, not the real one.
- **Waits on:** Navin: confirm the trial and which tenant.

### 297. Disabling in the Entra admin center does not reach the logbook (Navin, 2027-01-02)

- Found by the #295 agent: `DisabledAt` is a mirror, written by `users disable`. A person disabled only in the admin center stays offered in the assignee picker and stays an alert recipient until `users disable` runs. `users list` shows Entra's own state in an `Account` column so the drift is visible. An automatic sync (for example on `users list`) is not built.
- **Waits on:** Navin: accept (always use `users disable`), or ask for a sync.

### 302. Smaller findings from the archive review (Navin, 2027-01-02)

- Same-site audit re-import overwrites the site's own search documents with imported-marked ones (same entry id; `audit reindex` repairs it; the docs say a same-site restore ignores what it has).
- `import people-map --out` writes names and emails and only then sets mode 0600, and follows an existing file or symlink; `export --out` onto a symlink throws instead of returning a result.
- `AuditImporter` accepts an archive whose manifest vessel is `sim`.
- `--as-vessel sim` into prod skips the typed `yes`, but person documents still go to the `nasha` partition.
- Unmapped old people keep their roles, Pushover keys and alert emails, so an imported recipient list can alert people from the new site (the dry run notes it; the docs do not mark it as a review step).
- `ArchivePeople.ReadAsync` falls back to the document id with the `person:` prefix; `UsersSession.cs` comment says only `users disable` asks for the typed email; malformed archive bodies throw `JsonException` or `InvalidCast` instead of a refused result (before any write); `person.*` audit entries carry the fixed actor "import"; `--source-name` allows bidi characters and has no length cap; a blob download failure mid-plan throws.
- Fixed in main (2027-01-02): every point except two, skipped on purpose and written into the docs: the same-site audit re-import (repair with `audit reindex --apply`) and unmapped old people keeping roles and channels (a dry-run review step). Still open: the `person.*` audit entries carry the fixed actor "import", not the Owner (matches the other one-off verbs).
- **Waits on:** Navin: keep the three as documented, or ask for a change.

### 303. The inventory page keeps growing as it loads more (Navin, 2027-01-02)

- The inventory list loads lazily, but the page itself grows without end as more rows arrive. It should follow the projects list: the list can grow, the page does not (the list scrolls inside its own area). An agent fixes it on `agent/inventory-scroll`; the e2e specs and unit tests move with it.
- Built on `agent/inventory-scroll` (57279973, not staged): the table sits in a labelled, keyboard-focusable box (`max-height: min(70dvh, 40rem)`), the next part loads when the box is scrolled (the pattern of the Stats visits card), sticky column headings from 760 px, phone cards unchanged; `pnpm check`, `lint`, `format:check` and `test` (1605) pass; the two new e2e tests and the changed scroll test were only read, not run. Its progress file ended up in the commit (drop it when staging).
- **Waits on:** Navin: look at it on a branch server, then say stage.

### 304. The Projects list also grows the page (Navin, 2027-01-02)

- Found by the #303 agent: the Projects list does not bound the page either (`LogbookHome` renders the table and the load-more control straight into the page); the precedent for a bounded list is the Stats visits card. Navin took the Projects list to be the model. The same box would give Projects the same behaviour as the fixed Inventory page; it also touches the other lists that use "Load more" (logbook, search, journal).
- **Waits on:** Navin: bound Projects too, or leave it.

### 306. Leftovers from the settings set by hand (Navin, 2027-01-02)

- Candidates the #305 agent did not flag, for Navin to confirm: `Nasha:Alerts:PushoverSubscriptionUrl` (the address of this site's Pushover alarm app; site-specific only if the new site uses a different app; carried today); `Nasha:Basemap:GeoNamesPublic`, `GeoNamesPrivate`, `SeamapPublic`, `SeamapPrivate` (display switches that work only once the file is chosen; harmless, carried); `Nasha:Public:PrivacyZones` (coordinates only; carried). Not wired, so neither exported nor imported today, but to be flagged when wired: `Nasha:Alerts:Devices`, `Nasha:People:Invitations`, `Nasha:General:ContactForwardTo` (the catalog test does not catch these yet).
- `PersonMapRules.MapRecipients` and its test in `PersonMapFacts` are unused now (recipients are never imported): delete them, or keep.
- No test runs `ArchiveImportRunner` end to end and checks the "set by hand" line there (it is covered through `SettingsImporter`).
- **Waits on:** Navin: confirm the candidates, and say whether to delete the unused code.

### 307. The import's final verify fails on the tracking run document (Navin, 2027-01-02)

- Found on the first real apply into Local (`scripts/nasha-local.ps1 import <file> --apply`, prod export): everything was written (6637 documents, 198 files, 15 settings, 3167 audit entries), then verify reported `logbook/tracking-run:nasha is different in the target` and the run exited 1. The target's copy was re-run a few milliseconds after the write (new `startedAt`/`finishedAt`, and a `tracking-run:sim` run at the same instant), so something in the same run touched the runtime-state document between the write and the verify. Found: the local NashaWeb (running on the same database) re-ran the process for both vessels during the apply. A process run document is runtime state, not content: the import should leave it out of the comparison (or not let it be rewritten), or the "different" will appear on every real restore.
- Fixed in the working tree: the read-back skips the run record; test `The_verify_pass_ignores_the_run_record_a_live_site_rewrites`; design line updated.
- **Waits on:** Navin: commit (and re-run the apply to see "Verify: 0 differences").

### 308. Inventory Load more flickers and stays at 50 of 110 (Navin, 2027-01-02)

- Seen by Navin on the Local site after the prod import (110 spares): the line says "50 of 110 shown" and the Load more button flickers, without loading more. Cause found: NashaWeb's list route (`InventoryEndpoints.cs`) dropped `cursor` and `limit`, so every "next part" was the first 50 again (NashaFn was right; only Local was affected). Fixed in the working tree with a host test; the OpenAPI snapshot and `schema.d.ts` regenerated.
- **Waits on:** Navin: restart the local server, look at Inventory, then commit.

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
