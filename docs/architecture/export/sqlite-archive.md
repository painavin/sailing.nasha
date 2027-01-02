# The SQLite archive

> Feature: [Export and backups](../../features.md#export-and-backups), [Audit log](../../features.md#audit-log).
> Last updated: 2027-01-02 (the same-id rule of the people map says when an entry is still needed; the read-back leaves out the process run record, which a running site rewrites; earlier: the settings part leaves out the settings flagged "set by hand" and the dry run lists them; earlier: the import refuses a self-contradicting archive at plan time, checks every file's SHA-256 as it uploads and caps file size; the import creates a disabled account for every person before it writes; earlier the same day: all decisions answered by Navin: no checksums, no person alias, audit search deferred, the people formats dropped; new: the design of the one-file archive that replaces the archive folder of [export and backups](export-and-backups.md)). **Design only: nothing here is built.** The decisions are in [section 14](#14-decisions-for-navin). Until it is built, [export and backups](export-and-backups.md) describes what the code does.

The export becomes **one SQLite file** that holds everything the site creates or receives, and that can be imported into the same site, into Local, or into another site (a new tenant, vessel and domain, for example `svnabie.com`). This document owns the file's schema, its checksums, the import into another site, the audit part and the bulk people reassignment. What stays as it is (the parts, the classifier, the `--overwrite` rule, the prod guards, the rate cap) is in [export and backups](export-and-backups.md) and is named here only where it changes.

## 1. The design in short

- **One file, the archive file** (Navin, 2027-01-02). A standard SQLite database, read with Microsoft.Data.Sqlite, which the repository already uses ([tech-stack](../tech-stack.md), [Local files in the database](../common/storage.md#local-files-in-the-database)); no container format is invented. It holds the documents of every container, the files in chunks (a multi-GB file is never held in memory), the settings, the audit entries and the manifest. `sqlite3` opens it and a person can read it.
- **Same rule as today** (Navin, 2026-12-25): everything the site creates or receives and nothing that can be downloaded again. `basemap`, `app-package` and `azure-webjobs-*` stay out; the catalog ([ExportCatalog](export-and-backups.md#41-coverage-nothing-is-left-out)) and its Bicep test stay. **No flag leaves anything out.** The archive is the Owner's sensitive copy (mode 0600).
- **Repeatable or byte-identical exports are not a requirement** (Navin, 2027-01-02). Integrity is simple: a **manifest of counts** (and the census by type), SQLite's own `PRAGMA integrity_check`, and the way the file is written: to `<name>-unfinished`, in transactions, and renamed only when complete. No checksum of parts or of the file (Navin, 2027-01-02). `verify` checks the counts and the integrity check.
- **Restore into Local is the test**: export from prod (or a populated Local), import into an empty Local database, `verify`, and compare the counts and the census of the two ([section 8](#8-the-restore-test-into-local)).
- **The folder format is replaced, not kept beside the new one** (Navin, 2027-01-02; pre-production, no compatibility). When this is built every trace of the folder leaves the code, the tests and the docs ([section 12](#12-code-layout-and-tests)).
- **The CLI keeps its shape** ([section 6](#6-the-commands)). New: the `audit` part, a people map that the import builds itself, and `NashaApp logbook reassign-people`.
- **Open formats (Navin, 2027-01-02): the readable people formats are dropped** (the JSON summaries, the GPX tracks, the journal Markdown and the `export people` verb; the import never read them). **Was (2026-12-25): "export everything in open formats" and "GPX stays for tracks".** The rule is met by the archive itself: a SQLite file is an open format and holds the documents as plain JSON and the files as they were uploaded, so nothing needs the site to be read. A GPX or Markdown command can be built later from the archive if it is wanted. The people map of person ids ([section 7.2](#72-the-people-map-built-by-the-import)) is a different thing and stays.
- **The audit log is in the archive** (Navin, 2027-01-02) and is imported as **history**, never into the live day blobs ([section 9](#9-the-audit-part)). This reverses a recorded rule: **Was (2026-12-25): "the audit log is not in the archive"** ([export and backups §4](export-and-backups.md#4-the-archive)), because nothing could restore it. The new reason is the second site: its Owner wants the old site's history searchable.

## 2. Words

| Word | Meaning |
|---|---|
| Archive file | The one `.sqlite` file an export writes and an import reads. |
| Part | A section of the archive: `settings`, `documents`, `files`, `audit`. |
| Document row | One Cosmos record (or its Local row) in the `documents` table: its container, partition value, id, type and canonical JSON body. |
| File | A blob of `media`, `raw` or `site`, kept as uploaded, in chunks. |
| Chunk | One slice of a file, at most `ArchiveFormat.ChunkBytes`, one row of `file_chunks`. |
| Manifest | The one row of `manifest` that counts every part. Written last. |
| People map | Old person id to new person id, with the name and how it matched (by stored email). The `nasha-person-map` file format of today, unchanged. |
| Imported entry | An audit entry brought from another site, kept apart from the site's own and marked. |
| Source name | The short label of the site an archive came from (for example `svnasha-com`), used as the prefix of its imported audit blobs. |

## 3. Who may do what

Everything here is **Owner only**, on the Owner's machine with the Owner's own Azure sign-in. There is no route, no site page and no assistant tool for the archive; nothing new is reachable from the internet.

| Action | Who | Checks |
|---|---|---|
| `export`, `export audit` | Owner | typed `prod` and the owner sign-in check on prod; Storage Blob Data Reader on the account covers every container including `audit` ([section 10](#10-azure-and-bicep)); Cosmos Built-in Data Contributor on `/dbs/nasha` |
| `verify <file>` | anyone with the file | none: reads the file only, no network, no Azure |
| `import` (dry run and `--apply`) | Owner | typed `prod` and the owner sign-in check for the dry run **and** the apply; the typed `yes` for `--apply` onto the real vessel on prod; the write-permission pre-check, now including `audit` |
| `logbook reassign-people` | Owner | typed `prod`, the owner sign-in check and the typed confirmation for `--apply` on prod |
| Reading imported entries | Owner | `GET /api/audit` and `search_audit_log` stay Owner only, 404 for everyone else ([audit search §5](../common/audit-search.md#5-the-route-and-the-tool)); imported entries add no new reader |

A role outside the list cannot reach any of it: none of these is an endpoint, and the audit route's existing test (404 below Owner) gets a case for an imported entry.

## 4. The archive file

### 4.1 Schema

The file is created by `ArchiveSchema.Create` (one string, like `SqliteDatabase.Schema`). Settings of the file: `application_id` is a fixed number that says "SV Nasha archive", `user_version` is the format version (1), `journal_mode=DELETE` (a finished file is one file, never a `-wal` beside it), `foreign_keys=ON`, `synchronous=FULL` at the end. A file with another `application_id`, another `user_version` or **any object that is not in this list** (an extra table, a view, a trigger) is refused.

```sql
-- One row, written last. Its presence means the archive is complete.
CREATE TABLE manifest (
    id   INTEGER PRIMARY KEY CHECK (id = 1),
    json TEXT NOT NULL
);

-- Every document of every container. `vessel_id` is the partition value as
-- stored (person documents are in the Nasha partition whatever the vessel).
CREATE TABLE documents (
    container TEXT NOT NULL,
    vessel_id TEXT NOT NULL,
    id        TEXT NOT NULL,
    type      TEXT NOT NULL,
    body      TEXT NOT NULL,     -- canonical JSON, no Cosmos system properties
    PRIMARY KEY (container, vessel_id, id)
) WITHOUT ROWID;
CREATE INDEX documents_by_type ON documents (container, vessel_id, type);

-- The settings export (validated form), one row per setting, as `settings.json` is today.
CREATE TABLE settings (
    key   TEXT NOT NULL PRIMARY KEY,
    body  TEXT NOT NULL
) WITHOUT ROWID;

CREATE TABLE files (
    container    TEXT NOT NULL,
    name         TEXT NOT NULL,
    content_type TEXT NULL,
    metadata     TEXT NOT NULL,   -- JSON object, keys sorted
    size         INTEGER NOT NULL,
    sha256       TEXT NOT NULL,   -- of the file's bytes: how the import tells same from different
    PRIMARY KEY (container, name)
) WITHOUT ROWID;

-- Chunks are written first and the `files` row last, so a row in `files` is a
-- complete file; chunks with no `files` row are reported by `verify`.
CREATE TABLE file_chunks (
    container TEXT NOT NULL,
    name      TEXT NOT NULL,
    seq       INTEGER NOT NULL,
    data      BLOB NOT NULL,
    PRIMARY KEY (container, name, seq)
) WITHOUT ROWID;

-- The vessel's own audit entries, as written. Column names are Local's
-- `audit_log`; `seq` is left out (the archive has no append order to keep).
CREATE TABLE audit_entries (
    vessel_id      TEXT NOT NULL,
    entry_id       TEXT NOT NULL,
    at             INTEGER NOT NULL,   -- UTC epoch milliseconds
    actor          TEXT NOT NULL,
    action         TEXT NOT NULL,
    target_type    TEXT NOT NULL,
    target_id      TEXT NOT NULL,
    parent_id      TEXT NULL,
    changed_fields TEXT NOT NULL,      -- JSON array
    PRIMARY KEY (vessel_id, entry_id)
) WITHOUT ROWID;
```

**An example row of each** (ids are invented):

```text
manifest        1 | {"format":"nasha-archive","version":1,"vesselId":"nasha",...}
documents       logbook | nasha | task:9f3k2c:a71b | task | {"id":"task:9f3k2c:a71b","type":"task",
                "vesselId":"nasha","title":"Replace the port bilge pump","assignedTo":"6c1e...d001",...}
settings        Nasha:Tracking:Process:DelayMinutes | {"value":"5", ...}
files           media | nasha/n41b8d/a90c1e | image/jpeg | {"capture":"2026-11-02"} | 2481130 | 3b1f...e9
file_chunks     media | nasha/n41b8d/a90c1e | 0 | <524288 bytes>
audit_entries   nasha | 01JH...Q7 | 1796740200000 | 6c1e...d001 | project.update | project | p92 | NULL | ["title","status"]
```

- **A document body** is `ArchiveJson.ForExport` of the record: Cosmos's `_rid`, `_self`, `_etag`, `_ts`, `_attachments` removed, nothing else changed. Dates stay epoch milliseconds. The `settings` documents (type `setting`) are in the `settings` table and not in `documents`, as today ([export and backups §4](export-and-backups.md#4-the-archive)); the counts in the manifest say how many were left out of `documents`.
- **A file's bytes** are in `file_chunks`, `ArchiveFormat.ChunkBytes` at most per row. A write is one short transaction per 64 chunks, so a multi-GB file holds the SQLite write lock for moments and never sits in memory.
- **No Local or Cosmos leftovers:** no `etag`, no `updated_at`, no `project_id`, no `upload_id`, no `staged_at`, and **never the `secrets` table**. A test opens an archive made from a Local database that holds a secret and asserts that neither the name nor the value appears anywhere in the file's bytes.
- **Not compressed** by the archive: photos and PDFs are already compressed, raw payloads are gzip, and the JSON is small beside them. SQLite has no encryption in the standard package; the tool adds none (FileVault protects the disk, as in [export and backups §8](export-and-backups.md#8-privacy-and-safety)).

**The manifest** (`format` `nasha-archive`, `version` 1):

```json
{
  "format": "nasha-archive",
  "version": 1,
  "vesselId": "nasha",
  "exportedFrom": "prod",
  "archiveId": "0b5e6c2e-5d0f-4a3e-9a51-6f2d1d4c7a10",
  "startedAt": "2027-01-05T10:15:00Z",
  "finishedAt": "2027-01-05T10:21:40Z",
  "parts": {
    "documents": {
      "containers": {
        "logbook": { "count": 1210, "types": { "project": 92, "task": 410 } },
        "telemetry": { "count": 41230, "types": { "gpsfix": 41230 } }
      },
      "leftOut": { "setting": 64 }
    },
    "files": { "count": 312, "bytes": 482113024 },
    "settings": { "count": 64 },
    "audit": { "count": 18422, "first": "2026-06-01T00:00:00Z", "last": "2027-01-05T10:14:59Z" }
  },
  "changedDuringExport": []
}
```

`archiveId` is a random id made when the export starts; an imported audit entry carries it as its archive mark ([section 9.2](#92-where-imported-entries-live)). The per-container `types` census, the counts reconciled before and after the read, and the run-time container discovery are **the four coverage checks of [export and backups §4.1](export-and-backups.md#41-coverage-nothing-is-left-out), unchanged**; only the place they write to is new.

### 4.2 Integrity

- **Counts, not checksums** (Navin, 2027-01-02): the manifest holds the count of every container, of the files, the settings and the audit entries, and the census by type. `verify` counts the rows again and refuses a difference, refuses a missing manifest row (an unfinished export), and checks that every file's chunks add up to its `size` and that no chunk lacks a `files` row.
- **`PRAGMA integrity_check`** is run by `verify` and before the file is sealed, so a damaged copy is found.
- **A finished file is whole** because it is written to `<name>-unfinished` in SQLite transactions and renamed only after the manifest row is written; a file with the final name always has a manifest row.
- **Not built:** a checksum of each part, a checksum of the file, a sidecar file ([section 11](#11-not-built)).

### 4.3 How far Local's tables are shared

Navin's decision 3. **Column names and types are shared where the meaning is the same; the tables are not.**

| Local table | In the archive | Shared | Not shared, and why |
|---|---|---|---|
| `documents`, `post_documents`, `reading_documents`, `gps_fixes` (four tables, four shapes: `project_id`, `version`, `series_id`, `at`, `expires_at`, `day`, `time_ms`, `etag`) | one `documents` table with a `container` column | `vessel_id`, `id`, `type`, `body` | The extra columns are made by each store when it writes (an ETag, a Cosmos-like derived value, the GPS fix's day). Copying them would skip the stores' own rules and would leave the Cosmos target with nothing to copy. The import writes **through the store seams**, as today ([export and backups §5](export-and-backups.md#5-the-commands)), so one code path serves Local and Cosmos. |
| `blobs` + `blob_chunks` | `files` + `file_chunks` | `container`, `name`, `content_type`, `metadata`, `size`, the 512 KiB chunk | `upload_id`, `staged_at` and the swap of chunks exist so an overwrite mid-read never shows half a file; the archive is written once by one writer and is not final until renamed, so it keys chunks by file directly. A `sha256` column is added. |
| `audit_log` | `audit_entries` | every column but `seq` | `seq` is Local's append order. |
| `secrets` | nothing | none | Never in an archive. |

So the import into Local is **nearly a copy for files and audit** (the same chunk size, the same column names, a streamed `INSERT ... SELECT` is possible later) and a normal import through the stores for documents. A raw SQL copy of the documents is in [not built](#11-not-built).

### 4.4 The life of a run

```mermaid
stateDiagram-v2
    [*] --> Unfinished: export creates name.sqlite-unfinished
    Unfinished --> Unfinished: a part is written in transactions
    Unfinished --> Abandoned: a step fails, the file is left as it is and the run says what failed
    Unfinished --> Sealed: every part done, coverage checks pass, manifest row written
    Sealed --> Final: integrity check, file synced, closed and renamed to name.sqlite
    Final --> Audited: export.run entry written
    Audited --> Verified: NashaApp verify name.sqlite
    Verified --> Imported: NashaApp import name.sqlite
    Abandoned --> [*]
    Imported --> [*]
```

A file with the final name always has a manifest row; a file with no manifest row is refused by `verify` and by `import`. A leftover `-unfinished` file stops the next export (delete it), as the leftover folder does today.

## 5. What the new site needs that the archive cannot carry

The archive holds data. Everything below lives outside the stores, so the import cannot restore it; its report **prints this list** ([section 7.3](#73-what-the-report-lists)) so the Owner has it in front of them. This is a printed reminder, not a script (a second-site checklist script is not approved). Sources: [deploy §5](../../guides/deploy.md), [export and backups §5.1](export-and-backups.md#51-importing-into-another-site-a-new-tenant-vessel-and-domain).

| What | Why the archive cannot carry it | Where it is done |
|---|---|---|
| Azure infrastructure: resource group, storage, Cosmos, Key Vault, Function App, static web app, monitoring, alerts | Bicep, not data; Navin deploys after a `what-if` | [deploy §4 and §5](../../guides/deploy.md) |
| DNS and the domain (the new apex, `www`, email domain verification and records) | outside Azure resources of the site; the site's address is in links and settings | [deploy §5.3 to §5.4a and §7](../../guides/deploy.md#54a-the-sites-domain-svnashacom) |
| Entra tenant: the `svnasha-web` app registration and its redirect URIs, the sign-in user flow, the app roles, **every role assignment**, the sign-up window | identities belong to the tenant; roles are Entra app roles and are never in the stores ([security](../common/security.md)) | [people, rebuilding the sign-in tenant](../people/people.md#rebuilding-the-sign-in-tenant) |
| The Owner's data roles in the new tenant (`NASHA_OWNER_OBJECT_ID` differs per tenant) | role assignments, created by Bicep | [deploy §3 and §5.1](../../guides/deploy.md#3-inputs-that-never-go-in-git) |
| Key Vault secrets | never exported ([export and backups §8](export-and-backups.md#8-privacy-and-safety)) | [deploy §8.3](../../guides/deploy.md#83-key-vault-svnasha-kv) and the feature's own runbook |
| The AI assistant connector's tenant, audience and client ids (`NASHA_MCP_*`) | tenant-bound deploy inputs | [deploy §3](../../guides/deploy.md#3-inputs-that-never-go-in-git) |
| CI variables (`AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`) and the first publish | GitHub, not the stores | [deploy §5.5](../../guides/deploy.md#55-github-then-the-first-publish) |
| The basemap: the map files, fonts, sprites and GeoNames | public data, left out by rule; made again | [basemap refresh guide](../../guides/basemap-refresh.md) |
| The boat's device enrollment | device registrations are against the old tenant's app; the boat must enroll again | [boat check-in](../boat/boat-checkin.md) |
| **Alert recipients and Pushover subscriptions** | imported as documents but they point at the old person ids until mapped; **review them before the site is armed** | the report lists them; [alarm delivery](../notify/alarm-delivery.md) |
| Settings whose value depends on the new site (the alert recipients and the three map-file choices: flagged `SetByHand`) | not exported and never imported; set on the settings page | the dry run ends with "Set these by hand on the settings page: ..." ([settings section 11](../settings/settings.md#settings-set-by-hand-in-a-new-site)) |
| Settings whose value is an address, a domain or an email | imported as they were | the report lists each by key |
| Content links to the old domain (`https://www.svnasha.com/...` in posts and notes) | not rewritten by the import; relative links need nothing | the report counts documents holding the old domain |
| Roles and the wish to sign in: every person gets a **disabled** account with no role, so the Owner must enable (`users enable`) and give a role (`users assign`) to whoever should sign in | the import makes the accounts, not the roles ([section 7.2](#72-the-people-map-built-by-the-import)) | [people, leaving and the import](../people/people.md#3-leaving-returning-merging-and-the-import) |

## 6. The commands

```text
NashaApp export [<part>] [--out <file>] [--template] [--env local|prod]
NashaApp import [<part>] <file> [--apply] [--as-vessel <id>] [--person-map <file>] [--source-name <name>] [--overwrite] [--env local|prod]
NashaApp import people-map <file> [--out <file>] [--env local|prod]
NashaApp verify <file>
NashaApp logbook reassign-people <map-file> [--apply] [--env local|prod]
```

- **Parts:** `settings`, `documents`, `files`, `audit` (new). No part named means the whole archive. `export settings` still writes its own small JSON file (`--template` and the settings file format are unchanged, [settings §11](../settings/settings.md#11-export-and-import)) because it is the settings file a person edits, not an archive; inside the archive the same content is the `settings` table.
- **`export`** writes `<out>-unfinished`, renames it when complete, then writes the `export.run` audit entry. Default path: `<repo root>/.nasha-data/exports/nasha-export-<vessel>-<yyyyMMddTHHmmssZ>.sqlite` (git-ignored; `--out` may name any path). It refuses an existing file. Mode 0600 from the first byte, directory 0700. The vessel is `nasha`; the simulated vessel is not exported.
- **`verify`** ([flow in section 6.1](#61-flows)): no network, no Azure.
- **`import`** is a **dry run unless `--apply`**, with the same report (new, same, different, never deleted), the same refusal of the whole import on one error and the same `--overwrite` rule as [export and backups §5](export-and-backups.md#5-the-commands). New in the report: the people map ([section 7.2](#72-the-people-map-built-by-the-import)), the audit counts ([section 9](#9-the-audit-part)) and the list of [section 5](#5-what-the-new-site-needs-that-the-archive-cannot-carry) when it applies. `--apply` onto the real vessel on prod asks a typed `yes` after printing those counts; the prompt names the audit entries that will be written, because they cannot be removed for the retention ([section 9.5](#95-retention-and-what-cannot-be-undone)).
- **`--person-map <file>`** is an optional **override** of the map the import builds itself. **`--source-name`** names the source site for the audit prefix; its default is `<exportedFrom>-<vessel>` (for example `prod-nasha`) and the report prints it.
- **Both `export.run` and `import.run`** keep their meaning: names and counts only, the actor as today. `import.run` adds `audit.written`, `audit.skipped` and `audit.indexMissing`.
- **Import order:** documents, files, settings, **audit last**, because imported audit blobs cannot be deleted for the retention and everything that can fail should already have.

### 6.1 Flows

One chart per command, every failure branch drawn.

**Export**

```mermaid
flowchart TD
    A["NashaApp export"] --> B{"Prod?"}
    B -- "yes" --> C["Typed prod and owner sign-in check"]
    C -- "refused" --> Halt1["Stop: nothing written"]
    B -- "no" --> D
    C --> D["Discover containers and compare with the catalog"]
    D -- "unknown container" --> Halt2["Stop and name it"]
    D --> E{"Out file or its unfinished name exists?"}
    E -- "yes" --> Halt3["Stop: delete or pick another name"]
    E -- "no" --> F["Create name.sqlite-unfinished, mode 0600, schema"]
    F --> G["documents: page each container under the rate cap, insert"]
    G -- "429 over 20 waits or a read error" --> Halt4["Stop: file left unfinished, say what failed"]
    G --> H["files: stream each blob into chunks, hash while writing, check the listed size"]
    H -- "blob changed or read error" --> Halt4
    H --> I["settings: the settings export into the settings table"]
    I -- "a setting fails validation" --> Halt4
    I --> J["audit: stream the vessel's blobs, drop duplicate entry ids, insert"]
    J -- "a line is not a valid entry" --> Halt4
    J --> K["Reconcile counts before and after the read"]
    K -- "a count is outside the range" --> Halt4
    K --> L["Write the manifest row, integrity check, sync, close"]
    L --> M["Rename to name.sqlite"]
    M --> O["Audit entry export.run"]
    O -- "the entry fails" --> Halt5["Fail loudly: the archive exists, the entry does not"]
    O --> P["Print the path and the census"]
```

**Verify**

```mermaid
flowchart TD
    A["NashaApp verify file"] --> B{"Opens read-only with the right application id and version?"}
    B -- "no" --> Halt1["Refuse: not an archive or a version this tool does not read"]
    B --> C{"Only the expected tables and no view or trigger?"}
    C -- "no" --> Halt2["Refuse and name the extra object"]
    C --> D["PRAGMA integrity_check"]
    D -- "errors" --> Halt3["Refuse: the file is damaged"]
    D --> E{"Manifest row present?"}
    E -- "no" --> Halt4["Refuse: an unfinished export"]
    E --> F["Count every table again and the census by type"]
    F -- "a count differs from the manifest" --> Halt5["List the part and what differs, fail"]
    F --> G["Add up every file's chunks and compare with its size"]
    G -- "a mismatch, or chunks with no files row" --> Halt5
    G --> J["Print 0 problems and the census"]
```

**Import**

```mermaid
flowchart TD
    A["NashaApp import file"] --> B{"Prod?"}
    B -- "yes" --> C["Typed prod and owner sign-in check"]
    C -- "refused" --> Halt1["Stop"]
    B -- "no" --> D
    C --> D["Verify the file as above"]
    D -- "a problem" --> Halt2["Refuse the whole archive"]
    D --> E["Check write permissions on media, raw, site and audit"]
    E -- "one is missing" --> Halt3["Stop and name the container"]
    E --> F["List the tenant accounts, plan the accounts to create, build the people map"]
    F --> G["Classify documents, files and audit entries as new, same or different"]
    G --> H{"Any different and no overwrite?"}
    H -- "yes" --> Halt4["Refuse the whole import"]
    H --> I["Print the report: counts, the people map, the audit counts, the list of what the archive cannot carry"]
    I --> J{"Apply?"}
    J -- "no" --> R["Stop: a dry run writes nothing"]
    J --> K{"Prod and the real vessel?"}
    K -- "yes" --> L["Typed yes after the counts"]
    L -- "not yes, or input redirected" --> Halt5["Stop"]
    K --> M["Write documents in batches by id through the stores"]
    L --> M
    M -- "a write is refused" --> Halt6["Stop: name the part, a re-run is safe"]
    M --> N["Write files, then settings"]
    N -- "a failure" --> Halt6
    N --> O["Audit part: append the blob batch, then write the search copy with the same entry id"]
    O -- "a blob append fails" --> Halt6
    O -- "an index write fails" --> P["List it and go on"]
    O --> Q["Verify pass: read back documents (not the run record, which a running site rewrites), files and audit"]
    P --> Q
    Q -- "a difference" --> Halt7["Fail the run and list it"]
    Q --> S["Audit entry import.run"]
    S --> T{"Any search copy missing?"}
    T -- "yes" --> U["End with a failure status: run NashaApp audit reindex --apply"]
    T -- "no" --> V["Print Verify 0 differences"]
```

**`import people-map`**

```mermaid
flowchart TD
    A["NashaApp import people-map file"] --> B["Verify the file"]
    B -- "a problem" --> Halt1["Refuse"]
    B --> C["Read the archive's person documents and the target's people"]
    C -- "target unreachable" --> Halt2["Stop and say so"]
    C --> D["Match by stored email, only a single match counts"]
    D --> E["Write the nasha-person-map file, mode 0600"]
    E --> F["Print matched and unmatched"]
```

**`logbook reassign-people`**

```mermaid
flowchart TD
    A["NashaApp logbook reassign-people map-file"] --> B{"Prod?"}
    B -- "yes" --> C["Typed prod and owner sign-in check"]
    C -- "refused" --> Halt1["Stop"]
    B -- "no" --> D
    C --> D["Read the map file"]
    D -- "wrong format, version or unreadable" --> Halt2["Refuse"]
    D --> E["PersonMapRules.Problems: a duplicate old id, a chain, a new id that is no person"]
    E -- "any problem" --> Halt3["Refuse and list them, nothing changes"]
    E --> F["Plan: list every document that changes, per person"]
    F --> J{"Apply?"}
    J -- "no" --> R["Print the plan: a dry run writes nothing"]
    J --> K{"Prod?"}
    K -- "yes" --> L["Typed confirmation"]
    L -- "not confirmed" --> Halt4["Stop"]
    K --> M["Write the changed documents, old person records stay"]
    L --> M
    M -- "a write fails" --> Halt5["Stop and say a re-run is safe"]
    M --> O["One audit entry person.reassign for the run, counts only"]
    O --> P["Print counts and the stale-session reminder"]
```

**`audit reindex`** (changed, [section 9.4](#94-search-and-reindex)) reads `<vessel>/` and every `imported/<source>/<vessel>/` prefix; its flow is the existing one with one more list.

## 7. Importing into another site

The case (Navin, 2026-12-25): a second site, for example `svnabie.com`, with its own resource group, domain and Entra tenant. The archive is the same; **identities belong to the tenant**, so the import must not carry them over as if they were still valid. [Export and backups §5.1](export-and-backups.md#51-importing-into-another-site-a-new-tenant-vessel-and-domain) is the starting point. Kept: the rules that nothing merges by itself and that alert recipients and Pushover subscriptions are imported and listed for review, content links not rewritten, a sale being a different feature. Replaced: the people map is no longer a separate step the Owner must run and feed back.

### 7.1 People and the vessel

- The import writes every `person:{oldObjectId}` document with its name, so every "assigned to" and "created by" still reads as a person (an imported audit entry names the old id). A mapped person's old document is marked disabled (`disabledAt` at the import time); nobody can sign in as an old id. The import sends no alert and acknowledges none.
- **`--as-vessel <id>`** rewrites `vesselId`, the partition value, every `:`-separated part of an id equal to the old vessel and the `<vessel>/` prefix of `media` blobs, as today. The id must be one the site knows ([`Vessels`](../../../Libs/NashaLib/Common/Domain/Vessels.cs): `nasha` and `sim`), so a second site keeps its real vessel as `nasha`; a new vessel id is a code change (row 2 of the decisions). With `--as-vessel` other than the archive's vessel the audit part is skipped and the report says so ([section 9.3](#93-the-import)).

### 7.2 The people map, built by the import

Navin's decision 5 (2027-01-02); changed the same day: **the import makes sure an account exists for everyone** ([people, section 3](../people/people.md#3-leaving-returning-merging-and-the-import)). **Was:** the people had to sign in to the target first, and whoever had not stayed a former person.

1. **Accounts first, before any write.** `NashaApp import` (on production only; Local has no tenant) reads the archive's `person` documents and the target tenant's accounts through `IImportAccounts` (`EntraImportAccounts` over the `users` verbs' own Graph session: the Owner's Azure CLI sign-in, `NASHA_ENTRA_TENANT_ID`). Each person is matched **by the stored email** (case-insensitive, trimmed) to the account carrying it:
   - exactly one account: the map entry takes its object id; nothing is created;
   - none: the import will create a **disabled** account with no invitation and no role (the shape of [`users create`](../people/people.md#users-create-experimental)), named as in the archive;
   - two or more: the import stops, naming the person;
   - **no stored email: no account can be made; the dry run lists the person and the import stops**, with nothing written;
   - the same object id already in the tenant, and no other account carries that email: no entry is needed (a restore into the same site). When another account carries the email (an earlier import left the old id here as an imported record), the person is matched to that account as above.
2. **The dry-run report** prints the tenant name, the counts (matched, to create, already here), one line per person to create (name, short old id, email, on the Owner's own terminal) and any problem. `--apply` is a tenant write: after the usual production confirmation it prints the tenant name and the number of disabled accounts to create and needs a typed `yes`; redirected input is refused. It never deletes an account. A failure half-way audits the count created so far and stops; running again matches those accounts by email.
3. **The map** is built from those accounts (old id to new object id), not from who has signed in. `--person-map <file>` overrides it (an Owner-corrected file from `import people-map`) and then **no account is created**. The checks of `PersonMapRules.Problems` run on either (a duplicate old id, a chain or swap) and refuse the import.
4. **What a mapped person does:** their `assignedTo`, `createdBy` and `updatedBy` (and the `stamp` of readings and posts) move to the new id in the documents as they are imported, by the code of `reassign-person --merge`; updated times never change. The person gets a **`person:{newId}` document** (name, email and alarm fields from the archive, **no roles**, `disabledAt` while the account is disabled), and the old `person:` document is written as it is with `disabledAt` set, so names stay readable wherever an old id is left. A person document that already exists is never replaced (the target owns it, so a signed-in person is untouched). The alert recipients list moves the same way (`MapRecipients`).
5. **Audit:** the import's one audit entry carries `accounts.created=<n>`, a count only, never an email.
6. **`import people-map <file>` stays** (row 7 of the decisions): it writes the same map to a file (`nasha-person-map`, mode 0600, default `.nasha-data/exports/people-map.json`) for the Owner to read and correct before `--person-map`; it matches by the people who have signed in (`IPeopleDirectory`) and creates nothing.

**A second import run** (Navin asked this to be stated and made safe). Today the classifier compares the **prepared** archive document (after the map) with the stored one. So a second run with the **same** map says "same" for every mapped document. It breaks in two cases: the map changed between the runs (a person signed in later, or the Owner corrected a match), or `reassign-people` ran in between. The stored documents then carry new ids the prepared ones do not, the classifier says "different", and without `--overwrite` the whole import refuses. That is safe but useless: the right answer is not to overwrite. **The design:**

- The three person fields (`assignedTo`, `createdBy`, `updatedBy`, also inside a `stamp`) are **owned by the target once a document exists there**. The classifier **ignores them** when it compares an existing document, and `--overwrite` keeps the target's values of those fields when it replaces the rest. A document that differs only in them is **same**.
- The report counts the already-imported documents that still name a person the **current** map can now match ("412 documents still name 3 people the map can now match") and says: run `NashaApp logbook reassign-people <map-file>`; the import itself does not rewrite them. One rule for one job: the import brings data in, `reassign-people` moves people.
- A document edited at the target after the import still counts as different on its other fields and follows the existing rule (refused without `--overwrite`).
- Tests: import twice with the same map (second run all same); import, change the map, import again (no refusal, the report names the people `reassign-people` could now move); import, `reassign-people`, import again (same); `--overwrite` keeps the target's person fields.

### 7.3 What the report lists

After the map, the dry run of an import **always** prints the [section 5](#5-what-the-new-site-needs-that-the-archive-cannot-carry) list (no test of the tenant: a restore into the same site just ignores what it already has), with three data-driven lines filled in from the archive: the alert recipients and Pushover subscriptions and who they point at, the settings whose value is an address, a domain or an email (by key), and the number of documents that hold the old domain's absolute links.

### 7.4 `NashaApp logbook reassign-people <map-file>`

Navin's decision 7 (2027-01-02). The bulk form of `reassign-person --merge` ([people](../people/people.md#3-leaving-returning-merging-and-the-import), [logbook maintenance guide](../../guides/logbook-maintenance.md)), for the time **after** the import: a wrong email match needs fixing, or a person's account changed.

- **Input:** the same reviewed map file (`nasha-person-map`), from `import people-map` or from the import's report. **A dry run unless `--apply`**, first listing what changes: per person, how many documents and of which types.
- **Checks before anything is written:** `PersonMapRules.Problems` (a duplicate old id, a chain, a new id that is no person at this site); a map of another format or version is refused; an entry with no new id is skipped and listed.
- **What it does:** for each entry with a new id, moves `assignedTo`, `createdBy` and `updatedBy` on every vessel, as `reassign-person --merge` does, **but keeps the old person record** as it is: names stay readable and nothing is deleted, so it has no alarm-channel exception. (`reassign-person --merge` is not changed; it still deletes the old record.) It shares `ReassignPersonRules` and `PersonMapRules.Apply` with the import; it does not duplicate them.
- **`--apply` and prod:** typed `prod`, the owner sign-in check and the typed confirmation, like `reassign-person`. ONE `person.reassign` audit entry per run, with counts only.
- **Safe to run twice:** a second run finds nothing to move. It **creates no Entra accounts** and changes no role.
- **Audit entries already written are never changed** (they are immutable): their actors stay the old ids, which the kept person records still name.

### 7.5 What the import refuses before it writes

All of these stop the run at plan time (or, for the file bytes, before the blob is committed), with a Result error and nothing more written.

- **A document row that contradicts itself or the manifest:** the row's `vessel_id` is not the manifest's vessel, the body is not a JSON object, or the body's `id`, `type` or (outside person documents) `vesselId` differs from the row's (`DocumentsImporter.RowProblem`).
- **A file's bytes that do not match the archive's record.** `FilesImporter` reads the chunks through `VerifyingStream`, which counts the bytes and hashes them (SHA-256) as they pass and **throws on the last read** if the size or hash differs, so the upload never commits and a wrong blob is never left live. The counts-not-checksums rule of [section 4.2](#42-integrity) is about `verify`; the file hash is the one checksum the import uses, because the bytes are about to become public or private content.
- **A file outside its limits:** a size above **1 GiB** (`ExportOptions.MaxImportFileBytes`), a content type that is not `type/subtype`, more than 64 metadata entries, a metadata key that is not an identifier, or a metadata value with control characters or over 1024 characters.
- **A malformed person body** in the archive (the people map is built from them), and **a target blob that cannot be read** while classifying files: both end the run with a message instead of an unhandled error.
- **The audit of the simulator vessel** (`sim`): never imported. **`--source-name`** refuses bidi and other format characters, control characters, separators, `.`/`..`, and a name longer than 64 characters (`AuditImportNames`).
- **`--as-vessel sim` into prod** still asks the typed `yes`: the confirmation is asked for every write to prod except the settings part on its own.
- **`import people-map --out`** creates the file mode 0600 from its first byte and refuses a file or a symbolic link that exists; `export --out` refuses a symbolic link.

**Consequences that are kept, not fixed** (decided 2027-01-02, and listed in the dry-run review in [export and backups](export-and-backups.md#5-the-commands)):

- **A re-import of the same site's audit** writes each entry's search copy with the archive's entry id, so it **overwrites the native search document** of an entry that has the same id; `audit reindex --apply` writes the search copies again from the blobs.
- **An old person who is not in the map** keeps their roles, Pushover key and alert email as documents: they are imported as they were, and the account the import creates is disabled, so they get no sign-in and no alert (`CanBeAlerted` is false for a disabled account). Review the recipients before arming.
- The `person.*` audit entries that an import writes carry the fixed actor `import`; the person who ran the import is in the `import.run` entry.

## 8. The restore test into Local

1. `NashaApp export --env prod` (or `export` from a populated Local) writes `nasha-export-…sqlite`; `verify <file>` prints its counts and census.
2. Start from an **empty Local database** (delete `.nasha-data/localdb/nasha.db`; the SQLite provider, `Nasha__Storage__Provider=Sqlite`).
3. `NashaApp import <file> --env local` (dry run: read the report, the people map will be empty because nobody signed in), then `--apply`. Documents go through the Local stores; files go to the `blobs` and `blob_chunks` rows; audit entries go to `audit_log` marked imported.
4. Sign in locally once per person with `email=` ([export and backups §5.2](export-and-backups.md#52-testing-the-mapping-in-local)), run `import people-map`, read it, run `logbook reassign-people <map>` with `--apply`.
5. `NashaApp export --env local` again and `verify <file2>`: **the counts and the census by type equal the source's** (documents per container and type, files, settings, audit entries; the imported mark is not a count). The automated test goes further and compares every document body, file and audit entry of the two archives, with and without a people map (with a map, only the person fields differ).
6. Start NashaWeb on the result and look.

The Cosmos and Blob paths are proved by fakes and query text in CI and run once for real by Navin after the build (as the folder export's is today, [export and backups §12](export-and-backups.md#12-code-layout-and-tests)).

## 9. The audit part

Navin's decision 6 (2027-01-02).

### 9.1 What is exported

The vessel's entries **as written**: every line of `<vessel>/…jsonl` in the `audit` blob container, a line written twice by a retry counted once, each as a row of `audit_entries`. **The `sim` vessel is left out** (test data), person ids are kept (the archive is the Owner's copy, not a sale package; the alias-replaced copy is the history package, [export and backups §10](export-and-backups.md#10-planned-not-designed)). Entries that this site itself imported from another site (the `imported/` prefix) are **not** re-exported (row 13 of the decisions): they are that site's history, in that site's archive. On Local the source is `audit_log` filtered to the vessel and to own entries. The blob source is the one `BlobAuditSource` already is (read only, no write), so the export never writes to `audit`.

### 9.2 Where imported entries live

- **Blob:** a separate area of the same `audit` container, **`imported/<source>/<vessel>/yyyy/MM/dd.jsonl`** (and `dd.1.jsonl` and so on when a day is full, as `BlobAuditLog` does, up to `MaxPartsPerDay`), by the entry's own day. Append blobs under **the container's existing immutability policy**, with protected append writes, so imported history is as unchangeable as the log itself. Never a day blob of the site's own log: the new site's log is written only by the new site's code.
- **Line:** the entry exactly as it was (`entryId` first, then the entry) plus one extra property beside `entryId`, **`imported`**: `{ "source": "prod-nasha", "archive": "<the manifest's archiveId>", "at": "<import time>" }`. Row 10 of the decisions: it is **in the line's envelope, not in `AuditEntry`**, so no caller that writes a normal entry can set it. The original `entryId`, `vesselId` and `actor` are kept untouched.
- **Search copy (Cosmos `audit`):** the same entry id as the document id, with an `imported` property. **Local `audit_log`:** an `imported` column (JSON, NULL for the site's own), added to the schema (a Local file made before the column exists must be deleted, as for `parent_id`).
- `AuditRecord` gets an optional `Imported` (an `ImportMark` record); `BlobAuditSource`, `CosmosAuditIndex` and `SqliteAuditLog` read and write it. An entry with no mark is the site's own.

### 9.3 The import

1. **Dry run:** counts by vessel (the archive's entries, those already in the target by entry id, those to write), the first and last time, the source name and prefix. Included in `import.run`'s counts.
2. **Skip what is there:** the entry ids already under `imported/<source>/<vessel>/` are read (streamed, held as a set in memory) and an archive entry whose id is in it is skipped, so a re-run appends only what is missing. On Local the rows are `INSERT OR IGNORE` on the unique `entry_id`.
3. **Write, like a normal write:** entries are grouped by day, appended to that day's blob in **blocks of at most `ArchiveFormat.AuditBlockLines` lines** (the blob first), and then each entry's **search copy is upserted with the same entry id**. An append that fails stops the run (fail loudly, a re-run skips what landed). **An index failure does not stop it**: the entry id is listed (up to the listed-differences limit, the rest counted), an error is logged as `BlobAuditLog` does, and the run **ends with a failure status** saying "N search copies were not written, run `NashaApp audit reindex --apply`".
4. **Throttled** like the other import writes: the index upserts are paced to `ExportOptions.MaxRequestUnitsPerSecond` by the same pacer; blob appends are one request per block.
5. **The dry run and the `import.run` entry carry the counts** (`audit.read`, `audit.written`, `audit.skipped`, `audit.indexMissing`), never a value.
6. **Owner only**, and last in the order. `--as-vessel` to another vessel: skipped with a line in the report (the entries keep the vessel they were written under, so remapping them would be a lie; decision 14).
7. **Never** written into a day blob of the site's own log, never edited, never deleted; the write-permission pre-check includes `audit`.

### 9.4 Search and reindex

- **`audit reindex`** reads the vessel's own blobs **and** every `imported/<source>/<vessel>/` blob (`BlobAuditSource` lists `imported/` and keeps the names whose vessel segment matches), upserting each entry with its `imported` mark; dedup by entry id is as today. The dry-run counts show own and imported separately.
- **The search route and the tool do not change** (row 12 of the decisions: deferred). An imported entry is returned like any other, with the old actor id, and the Owner sees its `imported` mark in the entry's record. A filter on the mark and a resolved `actorName` are in [not built](#11-not-built).

### 9.5 Retention and what cannot be undone

**Retention of imported blobs is a fresh retention from their creation** (the policy is `immutabilityPeriodSinceCreationInDays`, so it applies by itself: [storage §2, the audit container's retention](../common/storage.md#the-audit-containers-retention), 2,555 days from each blob's creation). So an imported entry stays unchangeable for the full period from the day it was imported, not from the day it was written at the source. **A mistaken import cannot be deleted** while the policy runs (an unlocked policy can be removed by the Owner, and then the blobs deleted, which is a deliberate act in the portal, not a feature of this tool). That is why the dry run counts, the typed `yes` names the audit entries, and the part is last.

## 10. Azure and Bicep

- **Export of `audit`:** the Owner's Storage Blob Data Reader on the account (`ownerExportReaderRole`, [storage.bicep](../../../Infra/modules/storage.bicep)) already covers every container, `audit` included, and the Cosmos role covers nothing needed (the `audit` Cosmos container is a copy and not read by the export). **No Bicep change.**
- **Import of `audit`:** the Owner already has Storage Blob Data Contributor on the `audit` container (`ownerAuditRole`; its comment says "the import only appends audit entries"), and Cosmos Built-in Data Contributor on `/dbs/nasha` covers the index copies. Creating a new append blob and appending to it is allowed under a time-based policy with protected append writes; changing or deleting is not. **No Bicep change**, to be confirmed on a first real run.
- The import's write-permission pre-check (`AzureBlobPermissionReader`) gains `audit` in the list of containers it checks.
- **What I could not check from the repository:** that the Azure-side behaviour under the immutability policy matches the documentation for creating `imported/...` append blobs; Navin's first prod dry run on a small archive proves it, and a **test storage account is the safe place** for it, not prod.

## 11. Not built

- A raw SQL copy of the documents into Local (the import goes through the stores). If a big import into Local proves slow, a fast path for `files` and `audit` (the tables already share names) is the first thing to add.
- Checksums of parts or of the whole file, and a sidecar file (Navin, 2027-01-02: counts and SQLite's integrity check are enough); encryption or signing of the archive (FileVault only), compression, incremental or time-ranged exports, merging two archives.
- Re-exporting imported audit entries; a sale package's alias-replaced audit copy (the history package).
- The automatic off-Azure copy and printable documents ([export and backups §10](export-and-backups.md#10-planned-not-designed)).
- A second-site checklist script (not approved); the report prints the list only.
- Rewriting absolute links to the old domain.
- In the audit search: a filter on the imported mark and a resolved `actorName` for imported entries (deferred; the route and the tool do not change). A person alias document for old ids (not needed: old person records are kept).
- Any people format (JSON summaries, GPX, Markdown) and any tenant test for the report.

## 12. Code layout and tests

**Limits** (this document owns the numbers; the existing ones of [export and backups §9](export-and-backups.md#9-limits) stay):

| Limit | Value |
|---|---|
| Chunk of a file | 512 KiB (`ArchiveFormat.ChunkBytes`; Local's own is [storage](../common/storage.md#local-files-in-the-database)) |
| Commit during a file | every 64 chunks (32 MiB) |
| A file | no limit; streamed, never held whole (SQLite's own file limit is far above any archive) |
| Audit append block | at most 1,000 lines or 4 MiB (`ArchiveFormat.AuditBlockLines`), so an imported day holds far more than 50,000 entries before a new part |
| Entry ids held to skip a re-run | all ids of one source prefix; about 100 bytes each, so a million entries is about 100 MB |
| Audit index writes | paced to `ExportOptions.MaxRequestUnitsPerSecond` with the other import writes; an estimate of one upsert per 10 to 30 ms, so 100,000 entries take roughly 20 to 50 minutes (not measured) |
| Archive file mode | 0600; its folder 0700 |

**Code** (`Libs/NashaLib/Export/`): `Archive/` becomes `ArchiveFile.cs` (open, create, schema check), `ArchiveSchema.cs`, `ArchiveWriter` / `ArchiveReader` (documents, file chunks, audit, settings), the manifest records, `ArchiveVerifier.cs` (counts, census, chunk sizes, integrity check); `Parts/` keep `IArchiveExporter` and `IArchiveImporter` with a file in the context instead of a folder, and add `AuditExporter` and `AuditImporter`; `Import/` keeps the classifier (with the person-field rule), `PersonMapBuilder`, `PersonMapRules`; `Common/Audit/` gains `ImportMark`, the `imported` column and field, the `imported/` listing in `BlobAuditSource`, `AuditImportTarget` (blob, Cosmos, SQLite); `Logbook/Commands/ReassignPeopleCommand.cs`. **The people formats are erased in the same change:** `Libs/NashaLib/Export/People/` (`PeopleExporter.cs`, `GpxWriter.cs`, `JournalMarkdown.cs`, `PeopleFiles.cs`); the tests `Tests/NashaLib.Tests/Export/People/` (`PeopleExporterFacts.cs`, `JournalMarkdownFacts.cs`) and every people case in the export, verify and CLI tests; `ArchivePartNames.People` and its `ExportOrder` entry; `ArchiveFormat.PeopleFolder`; the `people` entries of the manifest and of `verify`; the `export people` verb and its registration in `ExportCommands`; the people-format sections and rows in [export and backups](export-and-backups.md) (the design line in section 2, the word in section 3, the `people/` line of the folder layout, section 6, the flow and the tests bullet); the Export and backups entry of [features](../../features.md) (the "What" line's open-format and GPX text, the Why line's GPX sentence, the Code list's `PeopleExporter.cs` and the status text); the README status and table-of-contents text that names them; any mention in [people](../people/people.md), [dev setup](../../guides/dev-setup.md) or the guides found by searching for `people format`, `GPX`, `export people` and `people/`. Also removed with the folder: `ArchiveFiles` folder rules (symlink, path-safety and `files/` layout checks, `OwnerOnlyFile` for folders), `ndjson` writers and readers, `README.txt`, `files-index.json`, the `people/` folder in the manifest, the `ExportOrder` entry for people, `scripts/check.sh`'s tracked-`manifest.json` check (replaced by one that fails on a tracked `*.sqlite` or `*.db` file) and its `.gitignore` line for exports. The file-path rules become: a blob name with an empty, `.` or `..` segment is still refused (it is still a blob name); the rest had to do with folders.

**Docs that change when it is built:** [export and backups](export-and-backups.md) (replaced: sections 2, 4, 5, 6, 7, 12 rewritten, this document linked or merged in), [storage](../common/storage.md) (the audit container: the `imported/` area; "not in the database" list; the audit export line in the retention section), [audit search](../common/audit-search.md) (the mark and reindex reading `imported/`, the export line in section 3; the route and tool text are unchanged), [features](../../features.md) (Export and backups, and a dated note with a **Was:** line under Audit log: "Was (2026-12-25): the audit log is not in the archive"), [people](../people/people.md) (the bulk command), [logbook maintenance guide](../../guides/logbook-maintenance.md) (`reassign-people`), [dev setup](../../guides/dev-setup.md) (the Local restore test), [deploy](../../guides/deploy.md) (§5.6 names the archive; a line pointing at section 5 above), `docs/README.md` (status and the table of contents) and `ExportCatalog` (the `audit` blob entry stops being "never exported": it is included through the `audit` part, while `basemap`, `app-package`, `azure-webjobs-*` and the queues stay excluded, the Cosmos `audit` copy stays excluded, and the Bicep test stays).

**Where the tests go** (`Tests/NashaLib.Tests/Export/`, the folder-format ones are rewritten or deleted in the same change; each test's header cites this document):

- `Archive/ArchiveFileFacts.cs`: schema created exactly; a foreign `application_id`, another `user_version`, an extra table, view or trigger refused; no `secrets` anywhere in the bytes.
- `Archive/ArchiveVerifyFacts.cs`: a changed count, a missing chunk and a missing manifest row (an unfinished export) are found by `verify`; a damaged file (`integrity_check`) is refused.
- `ExportArchiveFacts.cs`, `ExportImportRoundTripFacts.cs` (real services on Local SQLite): export, verify, import dry run and `--apply`, verify pass "0 differences", second apply changes nothing, export again, counts and census equal and every document, file and audit entry equal.
- A multi-megabyte file round trip that asserts the process never holds the file whole (chunks read one at a time).
- Coverage checks, the catalog test against both Bicep files, counts before and after, the census: moved to the file, same assertions.
- `Import/PersonMapFacts.cs`: the map built by the import (a match by email, two archive people with one email, no email, ambiguous, not signed in); `--person-map` overriding it; the second-run cases of [section 7.2](#72-the-people-map-built-by-the-import).
- `Import/ImportAccountFacts.cs`: the accounts step on a fake tenant (a dry run creates nothing, apply creates disabled accounts and audits the count, an existing account is matched, a person with no email stops the import, two accounts with one email stop it, a declined or redirected confirmation creates nothing, a failure half-way is audited, a second run creates nothing, Local never touches the tenant).
- `Logbook/Commands/ReassignPeopleFacts.cs`: dry run lists, map problems refuse, `--apply`, prod confirmation, the old person records kept (an alarm-channel person too), twice is a no-op.
- `Common/Audit/AuditImportFacts.cs`: the blob written before the search copy with the same entry id; an index failure is listed, logged as an error and ends in a failure status; a re-run skips; the mark in the blob line, the Cosmos document and the SQLite column; nothing written to a day blob; `sim` left out of the export; `--as-vessel` skips the part; `audit reindex` reads the `imported/` prefix; an imported entry comes back from the search with its mark and old actor id; a role below Owner still gets a 404.
- The prod guards, the typed `yes`, the rate cap and the 429 wait, the write-permission pre-check naming `audit`: unchanged cases on the new code.

## 13. Effort and order

**Written first by the main session: the shared contract** (small; interfaces, records, table definitions and constants only, no logic). With it the three streams touch different files.

| Contract file | Holds |
|---|---|
| `Libs/NashaLib/Export/Archive/ArchiveSchema.cs` | the SQL of [section 4.1](#41-schema) as one string, and `Create` |
| `Libs/NashaLib/Export/Archive/ArchiveFormat.cs` | `ApplicationId`, `Version`, `FileExtension`, `UnfinishedSuffix`, `ChunkBytes`, `AuditBlockLines`, `ImportedPrefix` (`imported/`) |
| `Libs/NashaLib/Export/Archive/ArchiveManifest.cs` | the manifest records of [section 4.1](#41-schema): `archiveId`, format, version, vessel, `exportedFrom`, times, counts per part, the census by type, `changedDuringExport` |
| `Libs/NashaLib/Export/Archive/IArchiveWriter.cs`, `IArchiveReader.cs` | create and open; add documents, a file (name, type, metadata, stream), settings, audit entries; write the manifest; read each back in key order; counts; open a file as a stream; `IntegrityCheck` |
| `Libs/NashaLib/Export/Parts/IArchiveExporter.cs`, `IArchiveImporter.cs`, `ArchivePartNames.cs` | the context carries an `IArchiveWriter` or `IArchiveReader` instead of a folder; `Audit` part name; order: documents, files, settings, audit |
| `Libs/NashaLib/Common/Audit/ImportMark.cs`, `IAuditLog.cs` | `ImportMark(Source, Archive, At)`, `AuditRecord.Imported`, `AuditActions.PersonReassign` |
| `Libs/NashaLib/Common/Audit/IAuditImportTarget.cs` | `ExistingEntryIds(source, vessel)`, `AppendBatch(source, records)`, `IndexAsync(record)` |
| `Libs/NashaLib/Export/Commands/` option records | `ExportCommandOptions`, `ImportCommandOptions` (adds `SourceName`), `VerifyCommandOptions` (file only), `ReassignPeopleOptions` (map file, `Apply`, environment) |
| `PersonMap.cs` | unchanged (the `nasha-person-map` format) |

**Streams, and the files each owns** (an owner is the only stream that edits the file; a stream that needs a change in another's file asks in its report and the integration agent makes it):

| Stream | Owns | Work |
|---|---|---|
| A: the archive file | `Libs/NashaLib/Export/Archive/*` (implementations, verifier), `Parts/DocumentsExporter.cs`, `DocumentsImporter.cs`, `FilesExporter.cs`, `FilesImporter.cs`, `Settings/*`, `Sources/*`, `Files/*`, `Import/ArchiveImportRunner.cs`, `ImportArchive.cs`, `ImportClassifier.cs` (the person-field rule), `ImportDocumentPreparer.cs`, `Targets/*`, `Commands/ExportCommands.cs`, `ImportCommands.cs`, `ArchiveVerifyCommands.cs`, `ExportCatalog.cs`, `scripts/check.sh`, `.gitignore`, every test under `Tests/NashaLib.Tests/Export/` not named below; **deletes** `Export/People/*` and its tests and every trace of the folder format and the people formats; **regenerates** `docs/guides/settings-reference.md` (and any other generated file) | writer, reader, verify, documents, files and settings parts to and from the file, the CLI, the folder removal |
| B: audit | `Parts/AuditExporter.cs`, `AuditImporter.cs` (new), `Common/Audit/*` (`BlobAuditLog`, `CosmosAuditIndex`, `SqliteAuditLog`, `Reindex/*`, the new target implementations), `Tests/NashaLib.Tests/Common/Audit/*`, `Tests/NashaLib.Tests/Export/Audit/*` | the audit part, the mark in all three stores, `BlobAuditSource` reading `imported/`, the import target for blob, Cosmos and SQLite |
| C: people | `Logbook/Commands/ReassignPeopleCommand.cs` (new), `Export/Import/PersonMapBuilder.cs`, `PersonMapRules.cs`, a new `Export/Import/PersonMapReport.cs` (the table in the dry-run report), `Tests/NashaLib.Tests/Logbook/Commands/ReassignPeopleFacts.cs`, `Tests/NashaLib.Tests/Export/Import/PersonMapFacts.cs` | the map built from the target's people, its report, `logbook reassign-people` |

**Shared files that get one-line additions** (each stream adds its own line; the integration agent resolves any conflict): `Libs/NashaLib/Export/ExportServices.cs` (registration of the stream's services), `Libs/NashaLib/Common/Storage/Sqlite/SqliteDatabase.cs` (B: the `imported` column of `audit_log`), `Libs/NashaLib/Export/Files/BlobWritePermissions.cs` (B: `audit` in the containers checked; A owns the file), the Logbook verb registration (C: the `reassign-people` verb), `Libs/NashaLib/Common/Audit/IAuditLog.cs` (`AuditActions`: contract). **Generated files** are regenerated by stream A only, once, at the end of its work; the integration agent regenerates again after the merge and commits the result.

**Three agents in parallel** (A is the longest; B and C about half its size), then **one integration agent** (merges into a new branch, wires the audit part and the people-map report into A's runner, regenerates, runs `scripts/check.sh`), then **one review agent** for the safety and privacy code (the audit import's behaviour under the immutability policy, the Owner-only checks, the archive's untrusted-input rules, the person-field rule). **Docs by the one doc agent**, as in [parallel work](../../instructions/parallel-work.md). Navin's own steps after the build: deploy nothing (no Bicep change), run a prod dry run against a **test account first**, then the restore test of [section 8](#8-the-restore-test-into-local).

## 14. Decisions for Navin

**All decided (Navin, 2027-01-02):** every default of the first draft was accepted, with the changes noted in the rows for 3, 4, 9, 12, 18 and 19, and row 6 dropped. Decided earlier and not reopened: one SQLite file; everything always, no flag; no repeatable-export requirement; the restore into Local as the test; `--as-vessel` and people for another site; the import builds the people map itself; the audit part and its imported area; `reassign-people`; the folder format replaced; the CLI's shape.

| # | Proposal | Status | Final answer |
|---|---|---|---|
| 1 | Shared shapes: share column names and types where the meaning is the same, one `documents` table with a `container` column, import documents through the store seams, never carry `secrets`, ETags, `upload_id` or Cosmos system properties | Decided | As proposed. |
| 2 | The second site keeps the vessel id `nasha`; `--as-vessel` takes only `nasha` and `sim` | Decided | As proposed. A new vessel id is a code change, not part of this. |
| 3 | A whole-file checksum in a sidecar `<file>.sha256` | Decided | **Dropped.** `verify` uses SQLite's `PRAGMA integrity_check` and the manifest counts. |
| 4 | A content checksum per part by an ordered read-back | Decided | **Dropped.** The manifest keeps counts only. A finished file is whole because it is written to `<name>-unfinished` in transactions and renamed. |
| 5 | File name `nasha-export-<vessel>-<stamp>.sqlite`, `application_id` and `user_version` set, `journal_mode=DELETE`, `check.sh` fails on a tracked `*.sqlite` or `*.db` | Decided | As proposed. |
| 6 | People formats | Decided | **Dropped completely.** Nothing is built, stored or kept. |
| 7 | `import people-map <file>` stays as the way to write the map for review | Decided | As proposed. |
| 8 | Person fields are owned by the target once a document exists (classifier ignores them, `--overwrite` keeps them, the report points at `reassign-people`) | Decided | As proposed. |
| 9 | Person alias documents | Decided | **Dropped.** Old person records are kept as they are (the import writes them, `reassign-people` does not delete them), so names stay readable. `reassign-person --merge` is not changed. |
| 10 | The imported mark in the line's envelope beside `entryId`, a field in the Cosmos copy, a column in Local | Decided | As proposed; the mark's `archive` is the manifest's `archiveId`. |
| 11 | Imported blobs under `imported/<source>/<vessel>/yyyy/MM/dd.jsonl`, `--source-name` defaulting to `<exportedFrom>-<vessel>` | Decided | As proposed. |
| 12 | Audit search: `imported` filter and `actorName` | Decided | **Deferred.** The route and the tool do not change; imported entries show the mark and the old actor id. Listed under not built. |
| 13 | Export the vessel's own entries only, never `sim`, not the `imported/` area | Decided | As proposed. |
| 14 | The audit part is skipped with `--as-vessel` to another vessel | Decided | As proposed. |
| 15 | An audit index failure does not stop the import; it ends in a failure status naming the count and `audit reindex --apply` | Decided | As proposed. |
| 16 | Audit is imported last and named in the typed `yes` | Decided | As proposed. |
| 17 | No Bicep change; the pre-check gains `audit`; first run on a test account | Decided | As proposed. |
| 18 | `reassign-people` on every vessel; old person records deleted except alarm-channel people | Decided | **Changed.** It keeps every old person record, so it has no alarm-channel exception. |
| 19 | `sourceTenantId` in the manifest and a tenant test for the report | Decided | **Dropped.** An import always prints the list of [section 5](#5-what-the-new-site-needs-that-the-archive-cannot-carry). |
| 20 | Nothing of the folder is kept | Decided | As proposed. |
