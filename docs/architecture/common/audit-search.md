# Audit search

> Feature: [Audit log](../../features.md#audit-log).
> Last updated: 2027-01-02 (entries imported from another site's archive: the `imported` mark, Local's `imported` column, the reindex reads `imported/`; earlier 2026-12-31 (new: the read side of the audit log, its index, the Owner route, the assistant tool and the reindex command). Built; not deployed. The Cosmos container exists only once Navin deploys the Bicep change and runs the reindex.

The audit log is the record of what happened, so it has to answer "when was X last changed" without anyone reading blobs by hand. This document owns how it is read back. How it is written is in [storage §2](storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only); who may read it is in [security](security.md).

## 1. What entries can answer

An entry holds the time, the actor, the vessel, the action, the target type and id, the **parent id** (new: the project a note, task or attachment belongs to) and the names of the changed fields, never values. The actor is the Entra object id, or a fixed label (`system`, `segments`, `boat`, `edit`), or for the CLI `owner:<object id>` in Prod and `local:<machine user>` in Local. It is never an email address. The alert entries carry a person's **display name** in the changed fields (`name: ...`), as the [alerts feature](../notify/alarm-delivery.md) promises; everything else carries no name.

The questions an Owner asks, and whether the entries answer them (checked against each call site of `AuditEntry`):

| Question | Answered by | Answerable |
|---|---|---|
| When was project X last modified? | `targetId=X`, `action=project.update`, newest first, one row | yes |
| Show me every time project X was modified, with its notes, tasks and attachments | `relatedTo=X` | yes for entries written from 2026-12-31; earlier note, task and attachment entries carry no project, so they match only by their own id |
| Who changed the public delay, and when? | `targetId=` the setting's key (`setting.update`, `setting.alarm.update`, `setting.intent`) | yes: the entry names the setting and that it changed, never the value, so not from what to what |
| When did a Stay's kind last change? | `action=tracking.stay.kind` | when, yes; which Stay, no: the entry's target is the vessel's segment list, by design (no id, time or value) |
| What was deleted this month? | `actionPrefix` for each kind (`project.delete`, `task.delete`, `note.delete`, `inventory.delete`, `post.delete`, `series.remove`, `note.attachment.remove`) with `from` and `to` | yes, one query per kind |
| When was the alert email set or cleared? | `action=alerts.email.set` or `alerts.email.cleared` | yes, the person by display name |
| Which assistant tool calls were made yesterday? | `action=mcp.tool-call`, `from`, `to` (`targetId` is the tool name) | yes: actor, role, scope and outcome, never an argument or a result |
| What did a Reprocess do, and when? | `action=tracking.process.reprocess` with `tracking.process.run` at the same time | yes: source and steps, never a position |
| What changed on day D? | `from` and `to` | yes |
| When was spare X used? | `targetId=X`, `action=inventory.use` | yes, by spare id (`list_spares` gives the name) |
| When was a post published? | `targetId=` the post id, `action=post.publish` | yes; saves of a Draft are not audited |
| Who did it? | `actor=` an object id | yes for a person; the name is in `list_people` |

What is not recorded today, and whether the feature promises it, is in [section 7](#7-not-recorded-today).

## 2. The read side

`Libs/NashaLib/Common/Audit/IAuditSearch.cs`: `IAuditSearch.SearchAsync(AuditQuery)` returns a `Result<AuditPage>`: the records (each with the entry id shared by its blob line and its index copy) newest first, and a `NextCursor` that is null on the last page.

- **Filter (`AuditQuery`):** `From` and `To` (inclusive, UTC), `Action` (exact) or `ActionPrefix` (such as `note.`; not both), `TargetType`, `TargetId`, `ParentId`, `RelatedTo` (the target **or** the parent is that id: a project with everything under it), `Actor`, `PageSize` and `Cursor`. Filters combine with AND. The vessel is always given (`nasha` on the route and in the tool).
- **Limits:** the default page is 50 entries, the most 200, a cursor at most 200 characters, a text filter at most 200 characters; the values are `AuditLimits` in `IAuditLog.cs` and appear in the [settings reference](../../guides/settings-reference.md). A bad filter or cursor is a Validation error naming the field, the same from every store (`AuditQuery.Validate`); a store failure throws.
- **Order and cursor:** by entry time, then entry id, both descending. The cursor is the time and entry id of the last entry of the page (base64url), so a new entry written between two pages never moves a page and nothing repeats.
- **Stores:** `InMemoryAuditLog` and `SqliteAuditLog` (Local; `audit_log` has indexes by time, target, parent and action and `parent_id` and `imported` columns: a local database file made before either column existed must be deleted; `imported` is JSON, NULL for the site's own entries) and `CosmosAuditIndex` (Test and Prod, [section 3](#3-the-index-in-azure)). Local searches the store the entries are written to, so there is no second copy there.
- **`ParentId`:** set by the note, task and attachment writers (`LogbookApi.Notes.cs`, `LogbookApi.Tasks.cs`, `LogbookApi.Media.cs`) and by the CLI's person reassign and pending clean-up. It is a property of `AuditEntry` written to the blob only when there is one, so older lines read back with none. It is not set for a project (the project's own id is its `TargetId`) or for anything without a parent.

## 3. The index in Azure

The blobs stay the record: write-once, tamper-evident, seven years ([storage §2](storage.md#the-audit-containers-retention)). The search reads a **copy** in the Cosmos `audit` container (`Infra/modules/cosmos.bicep`): partition key `/vesselId`, one document per entry, the document id is the entry id, so writing an entry twice is an upsert. Only the filter fields are indexed (`at`, `action`, `targetType`, `targetId`, `parentId`, `actor`) with the composite index (`at` descending, `id` descending) that the newest-first order needs. No time-to-live, no throughput of its own (it shares the database's).

- **Write order:** `BlobAuditLog` appends the blob first and then upserts the copy with the same entry id. A blob failure fails the request, as before. An **index failure does not**: the entry is recorded, and the failure is logged as an **error** (the action, the target type and id, and the exception; no values) and never swallowed silently. The copy is then missing until [the reindex](#4-the-reindex-command) is run.
- **Export and sale:** the container is in `ExportCatalog` as excluded (a copy, made again from the blobs), so the data export ignores it (the audit blobs themselves are exported by the archive's `audit` part, [SQLite archive section 9](../export/sqlite-archive.md#9-the-audit-part)); a sale still hands over only the alias-replaced export ([storage §2](storage.md#the-audit-containers-retention)).
- **Why not Cosmos as the record:** the [feature's Why](../../features.md#audit-log) stands. The index is a copy that can be deleted and made again with nothing lost.
- **Local files:** `Libs/NashaLib/Common/Audit/Cosmos/CosmosAuditIndex.cs` (the query text is fixed with parameters only; a thin `CosmosAuditContainer` wraps the SDK).

## 4. The reindex command

`NashaApp audit reindex [--apply] [--vessel nasha]`, in `Libs/NashaLib/Common/Audit/Reindex/`. It reads every audit blob of the vessel, **and every blob under `imported/<source>/<vessel>/`** (entries another site's archive brought in, [SQLite archive §9](../export/sqlite-archive.md#9-the-audit-part)), and upserts each entry into the index with its `imported` mark; the dry run counts own and imported entries separately; a line written twice by a retry counts once. It **never writes or deletes a blob** (the source type has only a read), never runs by itself (no route, tool, timer or button calls it), and is a dry run unless `--apply`, which on Prod needs `--env prod`, Navin's own sign-in and the typed confirmation like every writing verb. A line that is not a valid entry stops it, naming the blob and the line. In Local it says there is nothing to reindex.

It is safe to run again at any time, for example after an index failure was logged, and the first run fills the index (the container starts empty). Time: each upsert is one Cosmos write of about one kilobyte; 10,000 entries take a few minutes (one after another, at roughly 10 to 30 milliseconds each, inside the database's shared 1000 RU/s), which is an estimate and not a measurement.

## 5. The route and the tool

- **Route:** `GET /api/audit` (`AuditRoutes.Search`), NashaWeb `Apps/NashaWeb/Apis/Audit/AuditEndpoints.cs` and NashaFn `Webs/NashaFn/Apis/Http/Audit/SearchAudit.cs`, both thin over `Libs/NashaApi/Audit/AuditSearchApi.cs`. Owner only, **checked on the server before anything is read**; every other caller, signed in or not, gets a **404** (as the [visit numbers](visit-telemetry.md) do), even with a bad filter. Query parameters: `from`, `to` (ISO 8601; no offset means UTC), `action`, `actionPrefix`, `targetType`, `targetId`, `parentId`, `relatedTo`, `actor`, `pageSize`, `cursor`. Answer: `{ entries: [{ entryId, at, actor, action, targetType, targetId, parentId, changedFields }], nextCursor }`. A bad value is a 400 naming the field. The read is not audited (an assistant's call is, as `mcp.tool-call`). No Static Web Apps rule is added, because the server answers 404.
- **Tool:** `search_audit_log` ([mcp-tools](mcp-tools.md)), Owner only, hidden below Owner, read only, forwarding to `AuditSearchApi` as the caller with the same filters and cursor.
- **What is returned:** the entry as stored. The actor is an object id or a fixed label, never an email, so it is returned as it is; no name is looked up (the Owner has `list_people`). The changed fields are names, except that the alert entries carry a person's display name, which the Owner may see. Nothing else about a person is in an entry.

## 6. Tests

`Tests/NashaLib.Tests/Common/Audit/AuditSearchContractFacts.cs` (the same facts for the in-memory list and SQLite: newest first, each filter, related-to, time range, vessels apart, the cursor across pages with entries in the same millisecond, empty result, limits, bad cursor and filters), `CosmosAuditIndexFacts.cs` (document shape, fixed query text, parameters, a page cut from the container's answer; the container is a stand-in because the repo has no Cosmos emulator double), `BlobAuditLogFacts.cs` (index after blob with the same entry id, index failure does not fail the request and is logged as an error, a blob failure still throws and indexes nothing, the blob line unchanged by the index), `AuditReindexFacts.cs` (idempotent, dry run, duplicate lines, bad line, the command), `AuditSearchApiFacts.cs` (404 below Owner and anonymous, nothing read, 400s) and `Mcp/McpReadToolFacts.cs` and `McpToolGateFacts.cs` (the tool's role matrix and answers).

`AuditImportTargetFacts.cs` (the imported path and blocks, the mark beside `entryId`, a blob failure thrown, a search copy failure returned, the reindex reading `imported/`, the Local rows and the in-memory target) and `FakeAuditBlobs.cs` (the stand-in `audit` container they share), and [`Tests/NashaLib.Tests/Export/Audit/AuditPartFacts.cs`](../../../Tests/NashaLib.Tests/Export/Audit/AuditPartFacts.cs) for the export and import parts.

## 7. Not recorded today

The feature text promises "every edit, command, role change and every device certificate issued or revoked". Not written today, so a search cannot find them: creating and updating a post (only publish, take-down and delete are audited), creating and updating a person (only the alert-channel changes and the CLI's retire and merge), device certificates, boat commands, alarm acknowledgements and escalations, and role changes (Entra's own log holds those, seven days on the free tier). Whether to add each is Navin's decision; it is recorded in the feature's note, not decided here.

## 8. Imported entries

An entry that came from another site's archive carries an **`imported` mark** (`ImportMark`: the source name, the archive's id, the import time) beside `entryId` in its blob line, as an `imported` property of its Cosmos document and in Local's `imported` column. It is **not part of `AuditEntry`**, so no caller that writes a normal entry can set it. The search route and the tool **do not change**: an imported entry comes back like any other, with the old actor id, and the record the Owner sees carries the mark. The Owner-only rule is unchanged (a role below Owner still gets 404). Where the blobs live and how they are written is in [SQLite archive §9](../export/sqlite-archive.md#9-the-audit-part); the code is `Common/Audit/Blob/BlobAuditImportTarget.cs` and `Common/Audit/Sqlite/SqliteAuditImport.cs`. The blob behaviour under the immutability policy is not yet proved against Azure.
