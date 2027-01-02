# Export and backups

> Feature: [Export and backups](../../features.md#export-and-backups).
> Last updated: 2027-01-02 (repeatable exports are not a requirement; Local files are rows of the SQLite file; earlier: links and the import command text corrected; spares are part of the logbook container and travel with it; docs review: the site's address `www.svnasha.com`, closed item numbers removed, links and statuses corrected). Earlier: 2026-12-25. The data export and import (sections 2 to 12) are built (export, verify, import with the settings, documents, files and people parts) and were designed and reviewed by Navin on 2026-12-25. Not yet run live: no run against real Cosmos or Blob (CI and the build's checks use fakes, memory and SQLite); that run is Navin's after the Bicep Reader role in section 13 is deployed. Also built: the Cosmos backup policy. Planned, not designed: printable documents and the off-Azure automatic copy.

Code today: `Libs/NashaLib/Export/` (the archive, the parts, the sources, the commands; layout in [section 12](#12-code-layout-and-tests)), `Infra/modules/cosmos.bicep` (backup), `Infra/modules/storage.bicep` (the audit container's immutability and the Owner's Reader role on the account).

## 1. Backups

- **Cosmos DB** uses the 7-day continuous backup tier (`backupPolicy` in `cosmos.bicep`): no backup-storage charge and self-service point-in-time restore. It cannot be reverted to periodic. A restore must be tested, not assumed.
- **Blob Storage** holds the media, the raw GPS fix payloads (write-once by code), the basemap files and the audit log. The audit container has a time-based immutability policy with protected append writes, left unlocked while the code is young (a locked policy cannot be shortened; locking it and its retention are Navin's call).
- **The export in sections 2 to 8 is the second copy**, one the Owner holds and can read without Azure. **The automatic off-Azure copy is not designed yet:** where it goes is Navin's choice, to be made later ([section 10](#10-planned-not-designed)). Until then the Owner runs the export by hand.

## 2. The design in short

- **Three CLI verbs, no routes and no site page:** `NashaApp export`, `NashaApp import` and `NashaApp verify`, all in the same shape: no part named means the whole archive, and a part named (`settings`, `documents`, `files`, `people`) means only that part (`NashaApp export settings`, `NashaApp import settings`). They run on the Owner's machine with the Owner's own Azure sign-in, so there is no host time limit and nothing new is reachable from the internet.
- **An export is a folder** (an archive) of three things: the **documents** of the vessel, one line of JSON each, as the stores keep them; the **files** (the original blobs); and a **manifest** with the counts and a SHA-256 of every part. Alongside them are **people formats** (pretty-printed JSON summaries, GPX tracks and journal Markdown) made from the same data for reading, never read back. **There are no CSV files anywhere** (Navin, 2026-12-25): JSON is the one data format.
- **The rule (Navin, 2026-12-25): the archive holds the data we create or receive, and never data we can download from the internet at any time.** The import restores the entire site content: every document of every container and every blob of `media` (the photos and PDFs of notes, posts and guides), `documents`, `raw` (what the GPS sources sent us, which cannot be fetched again) and `site` (the Owner's own photos) goes into the archive and comes back by the import, with its content type and metadata. Nothing of ours is left out because it is large. The public downloads are left out because they can be fetched again: the `basemap` container (the OpenStreetMap map files, the fonts and sprites, the GeoNames files), and anything else of that kind that is added later (the catalog lists it with its source).
- **Everything, always, with no flag that leaves anything out** (Navin, 2026-12-25): the export is for the Owner, so it takes the journal, the people list, the crew records, every position and every file we created or received, and the import puts all of it back. There is no sale or sharing mode, no "leave out the files", "leave out the positions" or "boat only"; a package for someone else is a separate feature ([section 10](#10-planned-not-designed)).
- **Import is the settings import's pattern:** a **dry run with a report unless `--apply`**, the whole archive checked first, a refusal of the whole import on one error, writes only what is in the archive, never deletes, never resets what is absent.
- **A restore is tested by importing into Local** (SQLite), or into the vessel `sim`, and never needs to touch the real boat's data. The same archive format moves a boat to a new site.
- **Not a snapshot.** The export reads live data page by page, so a record that changes during the run may be taken before or after its change; each document is whole. For a point in time, use Cosmos's own restore ([section 1](#1-backups)).
- **It must not starve the live site:** the export reads under the database's shared 1000 RU/s with a rate cap, and waits when Cosmos answers 429 ([section 9](#9-limits)).

## 3. Words

| Word | Meaning |
|---|---|
| Archive | The folder an export writes and an import reads. |
| Document | One Cosmos record (or its SQLite row), with `id`, `type` and `vesselId`. |
| Container | A Cosmos container or its Local equivalent. Declared in Bicep today: `logbook`, `content`, `readings`, `telemetry`. The storage document also names `vessels`, `boat`, `alarms` and `people`; they join the export the day Bicep declares them ([section 4.1](#41-coverage-nothing-is-left-out)). |
| File | A blob in `media`, `documents`, `raw` or `site`, kept as uploaded. |
| People format | A JSON summary, a GPX track or a Markdown post in `people/`, made from the documents, one way only. |

## 4. The archive

```text
nasha-export-nasha-20261225T101500Z/
  README.txt                       what this is and that it is sensitive
  manifest.json                    format, version, counts, SHA-256 of every part
  data/<container>.ndjson          one document per line, stable key order
  files/<container>/<blob name>    the original blobs
  files-index.json                 name, size, SHA-256, content type, metadata
  settings.json                    the settings export (validated form)
  people/                           JSON, GPX and Markdown, see section 6
```

**The manifest** (`format` `nasha-export`, `version` 1):

```json
{
  "format": "nasha-export",
  "version": 1,
  "vesselId": "nasha",
  "exportedFrom": "prod",
  "startedAt": "2026-12-25T10:15:00Z",
  "finishedAt": "2026-12-25T10:21:40Z",
  "containers": {
    "logbook": { "file": "data/logbook.ndjson", "count": 1210, "sha256": "…" },
    "telemetry": { "file": "data/telemetry.ndjson", "count": 41230, "sha256": "…" }
  },
  "files": { "count": 312, "bytes": 482113024, "index": "files-index.json", "sha256": "…" }
}
```

- **A document line** (built: `Libs/NashaLib/Export/Parts/DocumentsExporter.cs`) is the record exactly as stored with Cosmos's system properties (`_rid`, `_self`, `_etag`, `_ts`, `_attachments`) removed. The id, the `type`, the `vesselId` and the partition fields stay, so the store can put it back. A time-to-live (`ttl`) on a reading document is kept ([readings](../readings/readings.md#3-the-schema)).
- **Key order is fixed and dates stay as stored** (UTC epoch milliseconds, as the stores write them), so two exports of unchanged data are byte-identical today. **Repeatable exports are not a requirement** (Navin, 2027-01-02): a restore needs every document and file back, not matching hashes, and a future SQLite archive need not keep this property. Was: the fixed order and byte-identical exports were stated as a goal, so that a diff between archives is meaningful and a restore can be tested by comparing hashes. **The lines are in `id` order (ordinal)** whatever order the store answered in: the exporter writes the lines to `data/<container>.ndjson.tmp` as they arrive, keeps only each id and its offset in memory, then writes the final file in id order and deletes the temporary one. So an export from Cosmos and one from SQLite of the same data hash the same. `manifest.json` and `files-index.json` are written with the one serializer in `ArchiveJson.Options` (camelCase, ISO 8601, 2-space indentation, LF and a trailing newline).
- **Money, positions, emails and privacy zones are in the archive as they are.** The archive is sensitive ([section 8](#8-privacy-and-safety)).
- **The audit log is not in the archive** (Navin, 2026-12-25): it is never imported (it is append-only and written only by the site's own code), so an export of it would be a copy nothing can restore. The originals stay in Azure under their immutability policy. What this costs: if the Azure account were lost, so would the audit log; and the aliased audit copy that a sale hands over ([features, vessels and sale](../../features.md#vessels-and-sale)) is a separate piece of the sale package, designed with it ([section 10](#10-planned-not-designed)).
- **`settings.json`** is the output of the existing settings export, so a restore goes through the validated settings import and never writes settings documents raw. The settings documents (type `setting`, in `logbook`) are left out of `data/logbook.ndjson` and out of its census; the run counts them as left out so the counts still add up.
- **`README.txt`** is written first, so even an unfinished folder carries the warning that it is sensitive. An archive is written to `<name>-unfinished` and renamed to `<name>` only after `manifest.json` is written, so a folder with the final name is always a finished one.
- **What `data/` holds, by container** (the types are the stored `type` values; the exporter takes every document of the vessel, so a new type is included without a change):

| Container | Documents |
|---|---|
| `logbook` | projects, tasks and notes (the comments, with their links and attachment records), maintenance jobs, the people list, **the Segments (every Leg and Stay) with the Owner's own choices on them** (a hide, a Stay kind, a place name, a Leg title; they cannot be recomputed from the GPS fixes), the lifetime stats and the run record ([GPS fix processing, stored records](../tracking/gps-fix-processing.md#4-stored-records)), **the settings, the alert recipients and Pushover subscriptions and the visit lifetime totals** (they are documents in this container, [settings](../settings/settings.md)) |
| `telemetry` | the GPS fixes, one document each |
| `readings` | the series and their readings, hours and runs |
| `content` | blog and journal posts (with their media lists and links), guides |

- **Segments are exported as stored, not recomputed:** the built Legs and Stays are in `data/logbook.ndjson`, and `people/passages.json` lists them for reading. The raw GPS fixes are in `data/telemetry.ndjson` and the received payloads in `files/raw/`. After an import the Segments are as they were, with the Owner's choices; no Process is started. If a Reprocess is run later it refreshes what a run derives and keeps those choices, as it does today.

- **Not in the archive, because it is not site content:** the `app-package` container (the deployment package: `scripts/publish.sh` makes it again), the `azure-webjobs-hosts` and `azure-webjobs-secrets` containers (made by the Functions host, not by us, and not in the Bicep), the processing queues (transient), and what lives outside the stores: Entra accounts and roles ([security](../common/security.md#1-roles-and-visibility-by-area-and-role)), Key Vault secrets, the Azure resources and app settings (Bicep, [deploy](../../guides/deploy.md)) and DNS. Starting again from nothing is: deploy the Bicep, publish the code, restore the Entra roles, make the map files again by their runbook, then import the archive ([section 7](#7-flows) shows the import).
- **`basemap` is not in the archive:** it holds the public map data (OpenStreetMap, GeoNames) that is downloaded and turned into the map files, so it can be made again at any time ([basemap and places](../mapping/basemap-and-places.md), the basemap refresh guide). After a restore the Owner makes it again and uploads it by that runbook.

### 4.1 Coverage: nothing is left out

The goal (Navin, 2026-12-25): everything, including but not limited to the documents, PDFs, links, journal, GPS fixes, Segments, maintenance logs, projects and comments, is exported and imported. Two things make that a rule and not a hope: the unit is **every document and every blob, whatever its type**, and four checks fail the run when something would be missed.

| What | Where it is stored | In the archive |
|---|---|---|
| Journal, blog, guides, their photos, PDFs and links | `content` documents; files in `media` (`<vessel>/posts/<post id>/…`) | `data/content.ndjson`, `files/media/…` |
| Projects, tasks, comments (notes), their links, photos and PDFs | `logbook` documents; files in `media` (`<vessel>/<note>/<attachment>`) | `data/logbook.ndjson`, `files/media/…` |
| Maintenance jobs and meters | `logbook` jobs; `readings` series | `data/logbook.ndjson`, `data/readings.ndjson` |
| GPS fixes, raw payloads | `telemetry` documents; `raw` blobs | `data/telemetry.ndjson`, `files/raw/…` |
| Segments, stats, the run record | `logbook` documents | `data/logbook.ndjson` |
| Settings, alert recipients, visit totals, people list | `logbook` documents | `data/logbook.ndjson`, `settings.json` |
| Readings (counters, gauges, events) | `readings` documents | `data/readings.ndjson` |
| Photos for pages and the site's own pictures | `site` blobs | `files/site/…` |

**The four checks**

1. **A catalog tied to Bicep.** `Libs/NashaLib/Export/ExportCatalog.cs` lists every Cosmos container and every blob container with `included` or `excluded because <reason>` (only `app-package`, the two `azure-webjobs-*` containers the Functions host makes, the queues, `audit` and `basemap`, each with its reason; the Bicep test skips the `azure-webjobs-` names). A unit test reads `Infra/modules/cosmos.bicep` and `Infra/modules/storage.bicep` and **fails when Bicep declares a container the catalog does not list**, so a new container cannot ship without a decision.
2. **Discovery at run time** (`ExportCoverage.CheckContainersAsync`). The export lists the containers that really exist in the Cosmos database and in the storage account and compares them with the catalog. **A container that exists and is not in the catalog stops the export** with its name, because a quiet skip is how data is lost. A catalog container that is not there is printed as a warning, not an error. Listing the account's blob containers needs the Reader role on the account ([section 13](#13-azure-changes-to-confirm)). The check runs for the whole archive and for the `documents` and `files` parts, not for `settings`.
3. **Counts reconciled.** For each container and vessel the export counts the documents before and after the read and compares both with the lines written plus the settings documents left out: the total must lie between the two counts (a value right on either count is fine; one outside stops the run). A difference between the two counts is named in the report and in the manifest's `changedDuringExport` ("logbook: 1210 documents before the export, 1211 after, 1211 read"). Each blob is read once: its size must be the size listed (else it is named as changed), and its SHA-256 is computed while it is written. **Azure reports no SHA-256 for a blob**, so the check against the store is the SDK's own transfer checksum on every download (`StorageChecksumAlgorithm.Auto`), and the SHA-256 in `files-index.json` is the one computed here. After a container is copied it is listed again: a blob added, removed or resized meanwhile is named (an added one is not in this archive; a removed one is skipped and named).
4. **A census in the manifest and in `verify`.** The manifest lists the number of documents **by `type`** per container (for example `logbook`: `project` 92, `task` 410, `note` 380, `segment` 140, `spare` 60, …; the settings documents are not in it), and both `export` and `verify` print it. `verify` counts the types again from the file and refuses an archive whose census differs from the manifest. A type you expected and do not see is visible at a glance.
   Spares and inventory (type `spare`, [inventory](../inventory/inventory.md)) are documents of the `logbook` container, so they travel with it with no special case: dates are epoch milliseconds, a people map moves a spare's `stamp` people but not the `by` of its history entries (those show as no name), and `logbook verify` knows the type. Test: `Tests/NashaLib.Tests/Export/InventoryExportImportFacts.cs`.

**Proof of a restore.** `NashaApp import` ends with a **verify pass** (always): it reads the target back and checks that every document and file in the archive is there with the same content, and prints "0 differences". The restore test is then: export from prod, import into Local, export again from Local, and compare the two manifests (the documents and files must hash the same; only the timestamps and `exportedFrom` differ).

**What no export can hold:** secrets (Key Vault), Entra accounts and roles, and the Azure resources themselves ([above](#4-the-archive)).

## 5. The commands

```text
NashaApp export [<part>] [--out <path>] [--template] [--env local|prod]
NashaApp import [<part>] <path> [--apply] [--as-vessel <id>] [--person-map <file>] [--overwrite] [--env local|prod]
NashaApp import people-map <folder> [--out <file>] [--env local|prod]   (sections 5.1 and 5.2)
NashaApp verify <folder>
```

- **`import` is one command.** `import [<part>] <path>` is the archive, and `import people-map <folder>` is its second subcommand.
- **`<part>`** is one of `settings`, `documents`, `files` or `people` (`people` for export only). With no part, the verb works on the whole archive. With a part, `--out` and the `<path>` of an import are the part's own file or folder: `NashaApp export settings --out .nasha-data/settings/settings-prod.json`, `NashaApp import settings .nasha-data/settings/settings-prod.json --apply`. `--template` (settings only) writes the catalog defaults and reads no stored value.
- **export** writes a new folder under `<repo root>/.nasha-data/exports/` by default (git-ignored; `--out` may name any path). It refuses to write into a folder that exists and is not empty. The folder and every file in it are created for the Owner only (mode 0700 and 0600 on macOS and Linux).
  - On Local with the Memory storage provider (the default when no `Nasha__Storage__Provider` is set) the stores hold nothing between commands: `export` warns that the archive will be empty, and `import` warns that nothing is kept. Use SQLite for local data.
  - On Local with SQLite, the files of the archive (`media`, `raw`, `site`) are read from and written to the database's `blobs` table (`SqliteExportBlobs`, [storage](../common/storage.md#local-files-in-the-database)), so an import into Local writes rows, not files; the content type and metadata are columns.
  - On prod it needs the typed `prod` **and** the owner sign-in check, like the settings export, because the archive holds real positions, emails and privacy zones.
  - The export is of the real vessel `nasha`. The simulated vessel is test data and is not exported.
  - `--template` is for `export settings` only (another use is refused). `export documents`, `export files` and `export people` write the same layout as the whole archive with only that part and a manifest naming only it; `export settings` writes just the file (default `.nasha-data/settings/settings-<env>.json`) and no manifest. Every run, a part too, writes its `export.run` audit entry (the part, `exportedFrom`, a count per container, the files and bytes: names and numbers only).
- **verify** reads the folder only: re-hashes every part against the manifest, counts the lines and the types of every data file, checks every file's size and SHA-256 against `files-index.json`, and that no file under `files/` is missing from the index. It refuses a missing manifest, a `format` other than `nasha-export` and a `version` it does not read, prints the census, then "0 problems." or each problem. No network, no Azure. A restore test starts here. It checks the parts the manifest names, each with the exporter of the same part name.
- **import** is a **dry run unless `--apply`**. It checks the manifest and every hash first and refuses the whole archive if one part is wrong or its `version` is not one the tool reads. The report, per container and for files:
  - **new**: not in the target, would be created;
  - **same**: already there and identical, left alone;
  - **different**: already there with other content. Without `--overwrite` any different document makes the whole import refuse, so a restore never half-replaces a live record; with `--overwrite` the archive's version wins for those ids.
  - **never deleted**: a document or blob in the target that is not in the archive is not touched and not reported as an error.
- **`--as-vessel`** rewrites `vesselId` (and the partition value and the blob prefix) on the way in, so a copy of `nasha` can be imported as `sim` or into a new boat's id. Without it the archive's own `vesselId` is used.
- **On prod** import needs the typed `prod` and the owner sign-in check for the dry run **and** for `--apply`, and `--apply` onto vessel `nasha` also prints the counts and asks for a typed `yes`. The environment check is the settings import's: the manifest's `exportedFrom` against `--env` warns on a mismatch.
- **Settings** in `settings.json` (or `NashaApp import settings <file>` on its own) go through the settings import's own dry run, validation and "writes only the keys in the file" rule, in the same run, with the same `--apply`.
- **The audit log** is neither exported nor imported ([section 4](#4-the-archive)); it stays in Azure.
- **Both verbs write an audit entry** (`export.run`, `import.run`) with the counts, the vessel and the flags, never the content. The audit actor is the Owner's object id on prod and `local:<user>` elsewhere, as in the settings verbs.

**Built (import, `Libs/NashaLib/Export/Import/`, `Parts/DocumentsImporter.cs`, `Parts/FilesImporter.cs`, `Commands/ImportCommands.cs`):**

- **The verb.** `ImportCommands.AddTo` adds the archive import to the `import` command (`NashaCli` creates the command and calls it): `import [<part>] <path>` takes `settings`, `documents` or `files` (`people` is refused as export only), and `import people-map <folder>` is its second subcommand. Only the `settings` part takes a file; `documents` and `files` take the archive folder, because they check the manifest and its hashes first. An archive import always counts as writing for the production guard, so on prod the dry run needs the typed `prod` and the owner sign-in check too.
- **The run** (`ArchiveImportRunner`): reads `manifest.json` (`format`, `version`), checks every hash, every count, every file's size and SHA-256 (`ImportArchive`), refuses the whole archive on one problem, then plans every part, refuses if anything is different and `--overwrite` is not given, and only with `--apply` writes in `ArchivePartNames.ImportOrder` (documents, files, settings). A failure stops the run and says a re-run is safe.
- **Classifying** (`ImportClassifier`): a document is *same* when `ArchiveJson.ForExport` of the stored and the archived JSON are equal (key order and system properties do not count), *new* when the id is absent, otherwise *different*; a file is *same* when size and SHA-256 are equal. The report lists up to `ExportOptions.MaxListedDifferences` ids and counts the rest.
- **GPS fixes under `--overwrite`** are replaced by one upsert each (`IGpsFixContainer.UpsertAsync`, `CosmosGpsFixStore.ReplaceAsync`): the stored GPS fix is never missing in between. Only the GPS fixes that already exist (the differing ones) are passed; new ones are created first by the normal write.
- **What the reader refuses** (`ArchiveFiles.ReadManifestAsync`, `ImportArchive.CheckAsync`): a manifest path that is not exactly the one the exporter writes (`data/<container>.ndjson`, `files-index.json`, `settings.json`, `people/...` with no `..` segment), any symlink or reparse point in the folder, an empty files hash while a files index or `files/` folder exists (the same in `verify`), and a blob name with an empty, `.` or `..` segment (two dots inside a name, as in `a..b.jpg`, are fine; the exporter and the importer share `ArchiveFiles.UnsafeBlobName`).
- **A people map is checked before anything is written** (`PersonMapRules.Problems`): an old id listed twice, a new id that is itself moved away (a chain or a swap, which would otherwise merge people wrongly because entries are applied one after another) and a new id that is no person in the target or the archive are refused.
- **Targets** (`Import/Targets/`): one `IImportDocumentTarget` per container over the container's own storage seam, so Cosmos and SQLite share the code: `LogbookImportTarget` (`ILogbookDocuments`), `PostImportTarget` (`IPostDocuments`), `ReadingImportTarget` (`IReadingDocuments`) and `GpsFixImportTarget` (`IGpsFixStore`). `ImportTargetFactory` picks them (Cosmos off Local, SQLite or `MemoryImportTarget` on Local). A write is a read, then a create or an ETag-checked replace, in batches of `ExportOptions.WriteBatchSize`; a refused write stops the run. **GPS fixes are written once by ingest**; the import alone replaces one, through `IGpsFixReplacer` (implemented by the Cosmos, SQLite and memory stores, never used by ingest), so with `--overwrite` a GPS fix that differs from the archive is replaced and the dry-run report says so ("N GPS fix(es) differ and will be replaced"); without it the import refuses. With the Memory provider on Local the verb warns that everything is forgotten when it ends.
- **Blobs** go through `IExportBlobs` (resolved on first use, so `import settings` reaches no storage account); a file index entry for a blob container the catalog excludes (`basemap`, `audit`, `app-package`) refuses the archive, as does a data file of a container the catalog excludes.
- **`--as-vessel <id>`** takes a vessel id the site knows (`nasha` or `sim`: the audit entry needs a known vessel). It rewrites `vesselId`, the partition value, every `:`-separated part of an id that equals the old vessel (`segment:nasha:leg:...`, `tracking-run:nasha`, `lifetime-stats:nasha`) and the `<vessel>/` prefix of `media` blobs. **Person documents are not rewritten:** people are portal-wide and live in the Nasha partition.
- **Settings documents** (`type` `setting`) found in `data/logbook.ndjson` are left out and noted: the settings part restores them.
- **The audit entry** `import.run` is written once per run, after the apply or, when the run stops part-way, at the stop with `failed=true` and `stoppedIn=<part>` (names and counts only; the part that failed may have written some items), with the target vessel, the actor, the first 16 characters of the manifest's SHA-256 as the target id, and the changed fields `documents.written=N`, `files.written=N`, `overwrite`, `as-vessel`, `person-map`. A settings-only import writes the settings part's own entries and no `import.run`.
- **The typed `yes`** is asked for `--apply` on Prod onto vessel `nasha` (not for the settings part alone, which keeps its own rule), and refused when input is redirected. A dry run and an import into `sim` ask nothing. The prompt first prints the archive's `exportedFrom`, the count of new and different items and whether `--overwrite` is on; an archive whose `exportedFrom` is not `prod` gets a plain warning line in the prompt (no extra typing: one typed `yes`).
- **The verify pass** runs after the apply and calls `VerifyAppliedAsync` of each part: it reads every document and file back and prints `Verify: 0 differences.`, or lists what is missing or different and fails the run.

### 5.1 Importing into another site (a new tenant, vessel and domain)

The case (Navin, 2026-12-25): a second site, for example `svnabie.com`, with its own resource group and its own Entra tenant, and the data of the first site imported into it. The archive is the same; what differs is that **identities belong to the tenant**, so the import must not carry them over as if they were still valid.

- **What is tenant-bound:** a person is `person:{objectId}` and the object id is the Entra account's id **in the old tenant**. It is also stored in `assignedTo` and in every record's `createdBy` and `updatedBy`, in the alert recipients and in the Pushover subscriptions. None of those ids exists in the new tenant. Roles are Entra app roles, so they are not in the archive at all; the Owner assigns them again in the new tenant.
- **Step 1: import keeps the people as history.** The import writes the `person:{oldObjectId}` documents as they are, with their names, so every assignment and every "created by" still reads as a person ([people: kept by default](../people/people.md#5-sign-in-and-how-roles-reach-the-api)). They are **former people** until someone with that identity signs in; nobody can sign in as an old id. The import sends no alert to anyone; the alert recipients and Pushover subscriptions are imported as documents and listed in the report for the Owner to review (below).
- **Step 2: the people map.** When the same people sign in to the new site they get new object ids. `NashaApp import people-map <archive> --env <target>` reads the former people in the archive and the people who have signed in to the target, matches them **by the stored sign-in email** where both have one, and writes a **map file** (old id, new id, name, how it matched) for the Owner to read and correct. `NashaApp import <folder> --person-map <file> --apply` (or the existing `NashaApp logbook reassign-person` for one person) then moves `assignedTo` and, with the authors, `createdBy` and `updatedBy` to the new id and retires or merges the old `person:` document, using the same code as `reassign-person --merge`. A map entry with no new id leaves that person as a former person. The map is a file the Owner reviews; nothing merges by itself, as today ("nothing merges on sign-in").
- **Audit: the old log stays with the old site and is never merged into the new log.** The audit log is append-only and immutable by design ([storage](../common/storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only)): the new site's log holds what happened **in** the new site, written only by the new site's code. The import writes **one** entry in the new log, `import.run`, naming the source (`exportedFrom`, the vessel, the manifest hash, the counts) and nothing from the old entries. The old site's audit is still in the old site's storage account, so keep that account (or its `audit` container) for as long as the old history may be needed.
- **Importing into another site is `--as-vessel <id>` and `--person-map <file>`,** with the same everything-always import: the vessel id, the partition value and the blob prefix are rewritten, and the people are mapped as above. Nothing is skipped. The report lists what is tenant-bound and needs a look before the new site is armed: the alert recipients and Pushover subscriptions (they point at former people until they are mapped), the device registrations (registered against the old tenant's app, so the boat must be enrolled again) and every setting whose value is an address, a domain or an email. Importing sends no alert and acknowledges none.
- **Content links:** posts and notes may hold absolute links to the old domain (`https://www.svnasha.com/...`). The import does not rewrite them; relative links need nothing.
- **A boat that changes owner is a different feature:** what a buyer gets (no people, no personal content, the audit as an aliased copy) is the history package for a sale, designed on its own ([section 10](#10-planned-not-designed)); this export has no mode for it.

**Built:** `import people-map` (`PeopleMapCommand`, `PersonMapBuilder`) reads the `person` documents of the archive's `logbook` file and `IPeopleDirectory` of the target, matches by stored email (case-insensitive, trimmed) and writes the `nasha-person-map` file (`--out`, default `.nasha-data/exports/people-map.json`, mode 0600). A match is made only when exactly one current person here has the email and that id is not one of the archive's own people; two former people with one email both map to that one person; a person with no email, no match or an ambiguous match gets `NewId` null and stays a former person; a person who already has the same object id here needs no entry. `--person-map` (`PersonMapRules`) refuses a file of another format, version or archive vessel, then moves `assignedTo`, `createdBy` and `updatedBy` on projects, tasks and notes with `ReassignPersonRules` (the code of `reassign-person --merge`), and the same three fields on other documents (posts, readings); updated times never change. The old person document is not written when the map moves them, **unless they hold a Pushover key or an alert email** (as `reassign-person --merge` refuses to drop an alarm channel): that person is written as a former person and the report says so. `PersonMapRules.MapRecipients` moves a list of alert recipients without duplicates; the settings part calls it for `alert.recipients`. With `--person-map` the settings part also moves the ids in the `Nasha:Alerts:Recipients` list of `settings.json` (`SettingsImporter`, `PersonMapRules.MapRecipients`); the value is then checked by the settings rules like any other (a recipient who has not subscribed to alarms is refused).

### 5.2 Testing the mapping in Local

Local has no Entra tenant: `NashaWeb` signs in five fixed sample users (`owner`, `editor`, `crew`, `lookout`, `public`) whose object ids are `00000000-0000-4000-8000-00000000d001` to `…d005` ([dev setup](../../guides/dev-setup.md#nashaweb-built-site-and-api-in-one-process)). An import into Local therefore behaves like an import into another tenant, and it can be tested end to end:

- **What the import does there:** it writes the archive's `person:{oldObjectId}` documents and every record that names them, as in [section 5.1](#51-importing-into-another-site-a-new-tenant-vessel-and-domain). The old people are former people in Local. Nothing breaks and nobody can sign in as them.
- **The mapping needs people in Local with the right emails.** `import people-map` matches the archive's former people to the people who have **signed in to the target** (the `person:` documents, which a sign-in creates), by the stored email. The five sample users have fixed ids and fixed sample emails, so none would match. For the test, the Local-only dev sign-in gets two optional parameters: `/.auth/login/dev?user=crew&email=anna@example.org&name=Anna` signs in as a sample user's **role** with that email and with an object id derived from it (stable for the same email, so a second sign-in is the same person). The parameters exist only when `Nasha__Environment=Local`, like the rest of the dev sign-in, and never on `Test` or `Prod`.
- **The test, step by step:**
  1. Export from prod (or take a small archive from a Local export).
  2. `NashaApp import <folder> --as-vessel nasha --env local --apply` into an empty Local database.
  3. Sign in locally once per person with `email=` set to that person's stored email (the people map's output lists the emails to use).
  4. `NashaApp import people-map <folder> --env local --out .nasha-data/exports/people-map.json`: read the file; entries with no match are listed.
  5. `NashaApp import <folder> --person-map .nasha-data/exports/people-map.json --env local --apply`; then `NashaApp logbook people --env local` shows the former people merged into the new ones, and "Tasks for" shows their old tasks under the new accounts.
- **No directory call:** the map reads the target's people list, so Local and prod use the same code; nothing here needs Entra. A map file can also be written by hand with the sample users' fixed ids, which tests the rewriting without the matching.
- **Tests** (`Tests/NashaLib.Tests/Export/`): the map step on a fake people list (a match by email, two former people with one email, a person with no email, a new id already used by another former person); the rewrite of `assignedTo`, `createdBy`, `updatedBy`, the alert recipients and the subscriptions; a rewrite run twice changes nothing the second time; the dev sign-in parameters are refused outside Local.

**Built:** `Tests/NashaLib.Tests/Export/Import/` holds the tests of this part: the classifier and the archive reader (a changed byte, a missing file, a wrong count, an unknown version, an unsafe index path), the runner over memory targets and a fake blob store (dry run, apply, second run, different without and with `--overwrite`, never deleting, `--as-vessel`, excluded containers, a failure after the documents repaired by a re-run, the audit entry, the prod `yes`, the verify pass), the people map (matching and the rewrite, twice), the SQLite targets (an archive into each container and back, a different GPS fix refused) and the verbs' arguments. The dev sign-in parameters are stream `export-parts`'.

## 6. The people formats

Made by the export from the same documents; never read by the import. A JSON file is one pretty-printed array (2-space indentation, LF, a trailing newline) with plain field names a person can read, dates as ISO 8601 in UTC and, where a person would read the local time, the boat's zone name beside it.

| File | Holds |
|---|---|
| `people/logbook-projects.json` | each project: id, title, status, priority, category, kind, dates, budget and actual cost (as stored), assignee, with its tasks and notes inside it (a note's attachment names) |
| `people/maintenance-jobs.json` | the jobs: series id, status, due date, repeat rule, meter id, done reading |
| `people/readings-series.json` | each series: name, kind, unit, category, audience, latest value and time |
| `people/passages.json` | each Leg and Stay: start, end, distance, place and country |
| `people/tracks/<yyyy-MM-dd>-<leg id>.gpx` | one GPX track per Leg, made from its GPS fixes, with the time and the position of every GPS fix; no extensions |
| `people/gps-fixes.json` | every stored GPS fix: time, latitude, longitude, source |
| `people/people.json`, `people/journal/<post id>.md` | the people list and the journal as Markdown |

- **GPX stays for tracks:** it is the open format every chart plotter and map program reads, and a track has no other common format. It is the only non-JSON data format.
- **The GPX and the JSON files carry exact positions and the Owner's private data.** They are never filtered by the privacy zones or the public delay: those rules are for what visitors see, and this is the Owner's own copy. They must not be published ([section 8](#8-privacy-and-safety)).
- A journal post is written as Markdown from its TipTap body; a block the converter does not know is written as a plain-text placeholder naming its type, never dropped silently. The post's own JSON is in `data/content.ndjson` either way.
- **How it is built** (`Libs/NashaLib/Export/People/`, `PeopleExporter`): it reads the documents from the archive's own `data/<container>.ndjson` when the documents part has written them (one read of the store), and from the stores through `IExportDocumentSource` when `export people` runs alone. A stored document the readers refuse (a segment of another vessel, a bad date) stops the people part with an error naming it; nothing is skipped.
  - **Files:** `people/people.json` (id, name, email, roles, last seen, left at; no Pushover key), `logbook-projects.json` (every project of either kind, a project being deleted left out; `spent` is the sum of its notes' costs; `assignedToName` is looked up in `people.json`), `maintenance-jobs.json`, `readings-series.json` (the series, with the latest value), `passages.json` (every Leg and Stay in start order, with exact start and end positions, the stored time zones, distance in metres and nautical miles, the Stay kind, place and country, and the Owner's visible flag), `gps-fixes.json` (every stored GPS fix in time order, to the millisecond, with its `valid` flag), `journal/<post id>.md` (journal posts of any state, with one comment line naming the state and audience) and `tracks/<yyyy-MM-dd>-leg-<start ms>.gpx` (a Segment id holds colons, so the name uses the Leg's start).
  - **A GPX track** holds the valid GPS fixes from the Leg's start to its end, both included, each with `lat`, `lon` and `time`; a Leg with none is a track with an empty segment. GPX 1.1, no extensions.
  - **Run alone** (`export people`), the files go straight into the given folder (no `people/` folder) and there is no manifest. In an archive each file is in the manifest's `people` list with its SHA-256, and `verify` reports a missing file, a changed byte and a file in `people/` that the manifest does not name.

## 7. Flows

```mermaid
flowchart TD
    A[NashaApp export] --> B{Prod?}
    B -- yes --> C[Typed prod and owner sign-in check]
    B -- no --> D
    C --> D[Read each container of the vessel page by page under the rate cap]
    D --> E[Write data ndjson, hash while writing]
    E --> F[Stream each blob to files, check its SHA-256 and size]
    F --> H[Run the settings export into settings.json]
    H --> I[Write the people formats]
    I --> J[Write manifest.json last]
    J --> K[Audit entry export.run]
```

- **The manifest is written last,** so a folder with no manifest is an unfinished export and `verify` and `import` refuse it. A failure in any step stops the run, leaves the folder as it is (named `…-unfinished`), and says what failed; it never leaves a manifest that looks complete. As built (`ExportCommands.cs`): the container check runs first, then the folder `<name>-unfinished` is made (a leftover one stops the run: delete it), `README.txt` is written, the parts run in `ArchivePartNames.ExportOrder`, the manifest is written, every file and folder is set to 0600 and 0700 (whatever wrote it), the folder is renamed, and only then the `export.run` audit entry is written and the path printed. A part with no registered exporter stops the run.

```mermaid
flowchart TD
    A[NashaApp import folder] --> B[Verify manifest and every hash]
    B -- one part wrong --> X[Refuse the whole archive]
    B --> C[Read the target: documents and blobs by id and name]
    C --> D[Classify each as new, same or different]
    D --> E{Any different and no overwrite?}
    E -- yes --> X
    E -- no --> F[Settings: the settings import dry run]
    F --> G{Apply?}
    G -- no --> R[Print the report and stop]
    G -- yes --> H[Typed yes on prod vessel nasha]
    H --> I[Upsert documents by id, then upload blobs, then settings]
    I --> J[Audit entry import.run]
```

- **Import order:** documents first, then blobs, so a note never points at a file that is not there yet; a re-run after a failure is safe because every write is by id and a document that is already the same is skipped.

- **Built:** the order is `ArchivePartNames.ImportOrder`; each part's plan is printed before anything is written, the typed `yes` comes after the report, the `import.run` entry after the apply, and the verify pass last (the diagram's order, with the verify pass added).
- **Derived records** (`lifetime-stats`, `tracking-run`, the processing flags) are restored as they are; the next run of the processing step recomputes them from the restored GPS fixes. A restore never starts a Process by itself.

## 8. Privacy and safety

- **The archive is sensitive:** it holds exact positions and tracks, privacy zones, the people list with its email addresses, crew records, journal text and money. It is for the Owner only. The default folder is under the git-ignored `.nasha-data/`, the files are created with Owner-only permissions, `README.txt` says so, and **no archive is ever committed or uploaded to a public place** ([CLAUDE.md](../../../.claude/CLAUDE.md#privacy-and-security)). A check in `scripts/check.sh` fails if a file named `manifest.json` with `"format": "nasha-export"` is tracked by git.
- **No encryption is added by the tool** in this version: the archive is protected by the disk it is written to (FileVault) and by the destination's own encryption once an off-Azure copy exists. The tool does not hand-roll crypto.
- **Sensitive crew fields** (passport, medical) are not built yet. When they are, they are stored encrypted with a key in Key Vault, and the export carries the stored form, so the archive holds ciphertext that is useless without the key; the key is never exported.
- **The import runs under the Owner's identity and role checks of Azure,** not around them: it writes with the Owner's data roles and cannot do more than the Owner can. It never creates an Azure resource and never changes a role assignment.
- **Visibility is not restored by the import:** visibility is by area and role, checked on the server for every request, so a restored record follows the rules of the running site. An import into `sim` stays Private.
- **No alarm, alert recipient or privacy rule is changed** by an export or an import. The `alarms` container is exported and imported as data; an import never sends an alert and never acknowledges one. Settings that govern alarms and privacy zones follow the settings import's existing rule: written only if they are in the file.
- **Position data and the delay:** the public delay and the zones are applied when a visitor asks, from the stored records, so a restored record needs nothing re-applied. A delay of 00:00 is never set by an import unless the settings file says so.

## 9. Limits

This document owns the numbers.

| Limit | Value |
|---|---|
| Read rate | at most 25 percent of the 1000 RU/s (250, a constant in `ExportOptions`, no flag), paged at 100 documents per request; a 429 waits for the time Cosmos gives (1 second when it gives none) and reads the same page again, at most 20 waits in a row, then the run stops and says so (`CosmosExportDocumentSource`). The rate is kept by waiting after each request until its request charge is paid for at 250 RU/s, one pacer for all containers |
| Documents per container | no limit; the file is streamed, never held whole |
| A blob | no limit; streamed, never held whole |
| Archive size | none; the folder may be many gigabytes (the `raw` and `media` containers are the large parts) |
| Import write batch | 100 documents per request, in the order of the file |
| Folder mode | directories 0700, files 0600 |
| Export and import audit entries | 1 each per run |

## 10. Planned, not designed

- **The automatic off-Azure copy.** The features list wants a regular export to storage the Owner controls so the history never depends on one cloud account. Where it goes is Navin's choice (his Mac, a cloud bucket outside Azure) and is to be decided later; this export is built so that it can run unattended (no questions unless prod, exit code 0 or not, the folder path printed).
- **Printable documents:** a season logbook (PDF) and a history package for a sale (a PDF summary plus the attachments) for a buyer or surveyor. On a sale only the boat's records go, and the audit log goes only as a copy with every person's id replaced by an alias or a role (the sale rule in the features list): that copy is made by the history package, not by this export.
- **An Export button on the Admin page** that builds an archive and gives a short-lived download link (Navin chose the CLI only, 2026-12-25).

## 11. Settings export and import (built; refactored into the archive)

The verbs `NashaApp settings export` and `settings import` are built today as their own code path ([settings, export and import](../settings/settings.md#11-export-and-import): the file format, the dry run with a diff, the refusal of the whole file on one error, the rule that import writes only the keys in the file). **They become one part of this feature** (Navin, 2026-12-25), so there is one way to move data in and out, not two.

- **Two interfaces for every part.** `IArchiveExporter` (`ExportAsync`, `VerifyAsync`) and `IArchiveImporter` (`PlanAsync`, `ApplyAsync`, `VerifyAppliedAsync`) in `Libs/NashaLib/Export/Parts/` are the same steps for each part of an archive, split so the export and the import can be built apart. The parts are `documents`, `files`, `settings` and `people` (`people` is export only; names in `ArchivePartNames`). The export and the import loop over the registered parts in `ArchivePartNames.ExportOrder` and `ImportOrder`, so a thing that is not a part is not in the archive, and the catalog check ([section 4.1](#41-coverage-nothing-is-left-out)) names the parts.
- **`SettingsPart` is the existing `SettingsTransfer`, moved.** Its export (`ExportAsync`), the dry run (`PlanAsync`) and the apply (`ApplyAsync`) become the part's steps; its behaviour does not change: the same `nasha-settings` file, the same validation of the whole file first, the same diff, the same rule that only the keys in the file are written, the same environment check on `exportedFrom`, and the same audit actor. In an archive the file is `settings.json`.
- **What stays in the Settings area:** the file format and the catalog (`SettingsFile`, `SettingsCatalog`, `SettingValidator`): they describe the settings, not the transfer. The Export area calls them; Settings never calls Export.
- **The `NashaApp settings export` and `settings import` verbs are removed** (Navin, 2026-12-25): the commands are uniform, `NashaApp export settings` and `NashaApp import settings`, with the same options, output and file as the old verbs. `--template` moves to `export settings`. Every doc and script that names the old verbs is updated in the same change (the files are listed in [section 12](#12-code-layout-and-tests)).
- **Documents of settings are not dumped raw.** The settings documents in `logbook` are left out of `data/logbook.ndjson` and travel as `settings.json`, so a restore is always validated ([section 4](#4-the-archive)).
- **Docs after the refactor:** `settings.md` section 11 keeps the file format and points here for the verbs; this document owns the verbs and the layout.
- **Built** (`Libs/NashaLib/Export/Settings/`): `SettingsTransfer` (moved; it keeps the namespace `NashaLib.Settings`), `SettingsExporter` and `SettingsImporter` (the two part interfaces), `SettingsFilePaths` (the default path `<repo root>/.nasha-data/settings/settings-<env>.json` for `export settings` with no `--out`) and `OwnerOnlyFile` (mode 0600 from the first byte). With `OnlyPart` set, `Folder` is the file; otherwise the file is `settings.json` in the archive folder and its SHA-256 goes to the manifest. The plan's counts are changes (as "new"), unchanged (as "same") and never "different": a setting in the file always wins, key by key. A problem anywhere is printed and refuses the part with a validation error. `ApplyAsync` plans again so the ETags are current, and a partial write prints what was and was not written and returns the failure. The old verbs are removed: `settings export` and `settings import` answer as unknown commands.

## 12. Code layout and tests

```text
Libs/NashaLib/Export/ExportCatalog.cs     every container, included or excluded with its reason (tested against Bicep)
Libs/NashaLib/Export/Archive/        manifest, ndjson and file writers and readers, hashing (ArchiveFiles: the one manifest reader and file hash that export, verify and import share), the verify rules
Libs/NashaLib/Export/Parts/          IArchiveExporter and IArchiveImporter, the part names; the parts are DocumentsExporter and DocumentsImporter, FilesExporter and FilesImporter, SettingsExporter and SettingsImporter, PeopleExporter
Libs/NashaLib/Export/Sources/        IExportSource per store: Cosmos, SQLite, memory (documents of a container for a vessel, paged)
Libs/NashaLib/Export/Files/          IExportBlobs: list, stream, upload for media, documents, raw, site
Libs/NashaLib/Export/Import/         the classifier (new, same, different), the dry-run report, the apply order
Libs/NashaLib/Export/People/          the JSON summary and GPX writers and the journal Markdown converter
Libs/NashaLib/Export/Settings/       SettingsExporter, SettingsImporter and the moved SettingsTransfer, calling Settings' file format
Libs/NashaLib/Export/Commands/       ExportCommand, ImportCommand (with people-map), ArchiveVerifyCommand (CLI mapping only)
Libs/NashaLib/Settings/              SettingsFile, SettingsCatalog and the validator stay (SettingsTransfer moved to Export/Settings; the old `settings export` and `settings import` verbs are gone)
Apps/NashaApp/                       registers the verbs
```

- **Tests** (`Tests/NashaLib.Tests/Export/`):
  - the archive: a full round trip on the memory and SQLite sources (export, verify, import into an empty target, export again, the two archives byte-identical);
  - the manifest: a changed byte in a data file, a file or the manifest is refused by `verify` and by the import dry run; a missing manifest is refused; an unknown `version` is refused;
  - the classifier: new, same and different on documents and blobs; a different document refuses the import without `--overwrite` and wins with it; nothing in the target is ever deleted;
  - idempotence: an import run twice changes nothing the second time; a failure after the documents and before the blobs is repaired by a re-run;
  - `--as-vessel`: the `vesselId`, the partition value and the blob prefix are all rewritten;
  - the system properties are removed and nothing else is changed in a document;
  - the settings part: the existing settings transfer tests (`SettingsFileFacts` and the settings transfer cases of `SettingsCommandFacts`) move to `Tests/NashaLib.Tests/Export/Settings/` and pass unchanged; the same dry run, whole-file refusal, only-the-keys-in-the-file and environment-mismatch cases run through `SettingsPart` inside an archive and through `NashaApp export settings` and `import settings`; the old `settings export` and `settings import` verbs are refused as unknown commands; the settings documents are not in `data/logbook.ndjson`;
  - coverage: the catalog test against both Bicep files, a container found at run time and missing from the catalog stops the export, the counts before and after reconcile, a document written during the run is reported, the census by type is in the manifest;
  - the end-to-end proof (`ExportImportRoundTripFacts`, real services on Local SQLite): export, verify, import dry run, `--apply`, "0 differences", a second apply that changes nothing, and `import people-map` with `--person-map`;
  - the round trip: export, import into an empty target, export again, the manifests' document and file hashes equal; the import's verify pass reports 0 differences, and reports a changed byte;
  - the prod guards: typed `prod`, the owner sign-in check, the environment mismatch warning, the typed `yes` for `--apply` on `nasha`;
  - the rate cap and the 429 wait (a fake clock);
  - the people formats: each JSON file parses and holds every record, the GPX validated against the schema, an empty Leg;
  - the privacy: a test that the export never calls the public passages route or the zone trimming, and the check that tracked `manifest.json` files fail the check script.
- **Every place that names the old verbs is updated in the same change** (found by searching for `settings export` and `settings import`): `docs/README.md`, `docs/features.md`, `docs/architecture/settings/settings.md`, `docs/architecture/tracking/gps-fix-processing.md`, `docs/guides/deploy.md`, `docs/guides/settings-reference.md` (generated), `Libs/NashaLib/Settings/Domain/SettingsFile.cs` and `Libs/NashaLib/Common/NashaDataFolder.cs` (comments and the default path text), and `Tests/NashaLib.Tests/Settings/SettingsFileFacts.cs`.
- **Where the Cosmos paths are proved:** the Cosmos source and the batch writes are tested against fakes and query text like the other stores, and run once against real Cosmos by Navin after the Bicep role in section 13 is deployed (a restore test: export from prod, import into Local, start NashaWeb on the result).

## 13. Azure changes to confirm

- **Blob read access for the Owner (changed from the reviewed design, 2026-12-25).** The Owner has Storage Blob Data Contributor on the `audit`, `basemap` and `site` containers only ([deploy](../../guides/deploy.md)). The design said Storage Blob Data Reader on `media`, `raw`, `site` (and `documents`) as four container roles. **Bicep instead adds one Storage Blob Data Reader for the Owner on the storage account** (`ownerExportReaderRole` in `Infra/modules/storage.bicep`). Why: the run-time check of section 4.1 lists the account's containers to find one the catalog does not know, and listing containers is an account-level operation that a container-scoped role does not allow. What it reads: every blob in the account, so it newly covers `media`, `raw` and `app-package` (the `audit`, `basemap` and `site` containers the Owner already reads; `documents` is not declared). It cannot write, delete or change a role; no new resource and no key. Navin deploys it after a what-if and may refuse it, in which case the container check cannot list blob containers and the export stops with that error until a narrower choice is made.
- **Blob write access for the Owner on `media` and `raw` (2026-12-25, for the import).** Bicep adds Storage Blob Data Contributor for the Owner on the `media` and `raw` containers (`ownerMediaRole`, `ownerRawRole` in `Infra/modules/storage.bicep`), container scope like the existing `audit` assignment, because a prod import uploads files there and the Reader role cannot. No built-in role allows upload and overwrite without delete (Contributor is the narrowest); a custom role would be possible. The import **reads the permissions before the first document is written** (dry run and apply): `AzureBlobPermissionReader` calls the ARM "Permissions - List For Resource" API through the official `Azure.ResourceManager.Authorization` package (`GetAzurePermissionsForResources`) for each container it will write to and looks for the data action `Microsoft.Storage/storageAccounts/blobServices/containers/blobs/write` (wildcards and not-data-actions evaluated as Azure does). A missing permission stops the run and names the container; if the permissions cannot be read (401, 403 or 404 from ARM, the account not found) the import says so in one line and goes on (a re-run repairs a partial write). Local providers skip the check. **Cosmos is not pre-checked:** its data-plane roles (`sqlRoleAssignments`) are read through a separate package (`Azure.ResourceManager.CosmosDB`) and the Owner's Built-in Data Contributor role is the one `import projects` already uses. Navin confirms the Bicep after a `what-if`.
- **Cosmos:** the Owner already has Built-in Data Contributor on `/dbs/nasha`; nothing to add (reads are enough for the export, writes for the import).
