# Importing the old projects sheet

> Status: **DRAFT** (2026-12-11; one-off `import projects` plus the `logbook` verbs `carry-over-costs`, `migrate-statuses`, `verify`, `clean-pending`, `reassign-person`, `retire-person` and `people`, each with its own section). A one-off: delete this guide and the verb once the import has been run in production and checked.
> Part of project tracking (P1, P2; [architecture §8](../architecture/architecture.md#8-logbook-api-p1p3-decision-37)).
> Code: `Libs/NashaLib/Logbook/Commands/ImportProjectsCommand.cs` (the verb) and `Libs/NashaLib/Logbook/Domain/ProjectSheetImport.cs` (the pure mapping).

## Usage

```
NashaApp import projects <file.csv> [--apply] [--skip-flagged] [--all] [--ids] [--assign-owners] [--vessel nasha] [--env local|test|prod]
```

- **Dry run by default.** It prints:
  - a summary (rows, projects, notes, flagged);
  - counts by status and priority;
  - how each sheet name matched the people list;
  - a one-line-per-project table of every project in file order (created day in the boat's time zone, status, priority, note count, name cut to the terminal width, 100 columns when there is none);
  - and a block of flagged rows.

  It writes nothing and reads no store.
  Plain text only, so redirects stay clean.
- `--all` prints each project's notes under its line (date, then the body wrapped to the terminal width); `--ids` adds the project and note ids, hidden otherwise.
- `--apply` writes through `ILogbookStore` with the same `LogbookRules` as the API, and appends one audit entry per project touched (actor `import`, X4).
  If any row is flagged, `--apply` refuses; `--skip-flagged` leaves the flagged projects out and imports the rest.
- **Safe to run twice.** Project and note ids are SHA-256 hashes of the vessel, the normalised task name and the row's date, status and text, so a second `--apply` creates nothing new.
  An existing project is never changed; only its missing notes are added (audited as `project.update`).
- **`--assign-owners` backfills each project's owner (decision #49).** It imports nothing: for projects that already exist and have no `assignedTo`, it sets it from the sheet's Assigned column, matched by first name exactly as the summary line does (one match only; none and several are left alone and reported with the reason).
  Dry run first: it prints these counts:
  - how many projects would be assigned;
  - how many already have an owner;
  - how many aren't imported yet;
  - how many have no name in the sheet;
  - how many are unmatched (by name, with why).

  `--apply` writes each with the project's If-Match and appends one `project.update` audit entry (fields `assignedTo`, actor `import`) per project changed.
  It never overwrites an existing owner, so hand edits survive, never creates or changes anything else (the project's updated time is left as it was, so Recently updated doesn't reorder), and a second run finds nothing to do.
  Project ids and the task normalisation are unchanged.
  Flagged rows don't block it; flagged projects are simply not backfilled.
- `--env prod` asks you to type `prod` first (a dry run too).
  NashaApp signs in with the Azure CLI (`AzureCliCredential`, your own `az login`; one registration in `Apps/NashaApp/Program.cs` shared by the guard and the Cosmos and Blob clients), so `az` must be installed and signed in.
  Only **`--apply`** also checks the sign-in: after the prompt, the guard reads the `oid` of your token and compares it with `NASHA_OWNER_OBJECT_ID`; a missing variable, a different identity or an unreadable token refuses the run, and neither id is printed.
  Set it in your shell, never in the repo: `export NASHA_OWNER_OBJECT_ID=$(az ad signed-in-user show --query id -o tsv)`.
- Production import needs two data roles for your own sign-in: Cosmos DB Built-in Data Contributor on the `nasha` database, and Storage Blob Data Contributor on the `audit` container.
  Bicep grants both when `NASHA_OWNER_OBJECT_ID` is set at deploy time ([deploy runbook §3](../runbooks/deploy.md#3-inputs-that-never-go-in-git)).
- Slow steps print a progress line first (`Checking your Azure sign-in...`, `Reading the people list...`, then `Done.`).
  Getting the token and reading the people list each give up after 30 seconds with a message saying what to check (`az login`, the role assignments on the Cosmos account, the endpoints).
  Test and prod need `Nasha__Storage__CosmosEndpoint` and `Nasha__Storage__BlobEndpoint` in the environment (`StorageOptions`).
  Local uses an empty in-memory store, so a Local run is a dry run in effect, unless `Nasha__Storage__Provider=Sqlite`: then `--env local --apply` writes `.nasha-data/localdb/nasha.db`, which NashaWeb shows ([dev-setup §3](dev-setup.md#local-data-in-sqlite-decision-48)).
  `scripts/run-local.ps1 -Import <csv>` does the dry run, the question and the apply against that file for you ([dev-setup §3](dev-setup.md#nashaweb-built-site-and-api-in-one-process)).
- The file path may start with `~` or use `$VAR` / `${VAR}` (an unset variable is left as typed); it is made absolute from the current directory (`CliPaths`), and "File not found" names the expanded path.
- The CSV stays outside the repo and is never committed.

Sample (made-up data):

```
Dry run summary
  Rows      3
  Projects  2
  Notes     3
  Flagged   0

By status
  Complete  1
  Planned   1

By priority
  High    1
  Normal  1

Assigned in the sheet: Navin (no match), Shannon (no match)

Created     Status    Priority  Notes  Name
2025-11-18  Complete  High          2  Fix the hatch latch
2025-11-20  Planned   Normal        1  New faucet

2 projects, 3 notes

Flagged rows
No flagged rows.

Dry run: nothing was written. Add --apply to write.
```

Backfilling owners on projects that were imported earlier (dry run first, then the same command with `--apply`):

```bash
export NASHA_OWNER_OBJECT_ID=$(az ad signed-in-user show --query id -o tsv)
dotnet run --project Apps/NashaApp -- import projects ~/sheet.csv --assign-owners --env prod
dotnet run --project Apps/NashaApp -- import projects ~/sheet.csv --assign-owners --apply --env prod
```

```powershell
$env:NASHA_OWNER_OBJECT_ID = az ad signed-in-user show --query id -o tsv
dotnet run --project Apps/NashaApp -- import projects ~/sheet.csv --assign-owners --env prod
dotnet run --project Apps/NashaApp -- import projects ~/sheet.csv --assign-owners --apply --env prod
```

```
Dry run: owner backfill
  Would assign           1
  Already have an owner  0
  Not imported yet       0
  No name in the sheet   0
  Unmatched              1
  Unmatched: 'Shannon' on 1 project(s): ambiguous by first name among the recorded people.
Dry run: nothing was written. Add --apply to write.
```

## Mapping

The sheet's header is `Date,Task,Priority,Assigned,Status,Notes`, read with CsvHelper (quotes, doubled quotes and embedded newlines; a BOM is ignored).

| Sheet | Becomes |
|---|---|
| Each distinct Task (every run of whitespace, newlines and tabs included, becomes one space, then trimmed; compared case-insensitively) | One project, and the project id is hashed from that normalised name, so it must never change after the first `--apply`. Title is the normalised text as first written; category `Imported` (`LogbookOptions.ImportedCategory`, in the default categories) |
| Each row | One note on that project; the text is the Notes column, or `Status: <sheet status>` when it is empty |
| Date, e.g. `2025-Nov-18` | Noon in the boat's time zone (`LogbookOptions.BoatTimeZone`), stored as UTC: the note's date. Further rows of a project on the same date get +1 second each, in file order, so they list in file order |
| Earliest and latest row dates | Project `CreatedAt` and `UpdatedAt` |
| Status of the latest-dated row (a later row in the file wins a tie) | Project status, below |
| Priority of that same row | Project priority, below; the first note starts with `Priority in the sheet: P1` |
| Assigned | The first note gets `Assigned in the sheet: Shannon`. The summary also says whether each name matched one person in the people list, none, or several (see the notes below the table). The import itself sets no owner; `--assign-owners` (below) does that afterwards |
| (author) | Fixed actor `import`, shown as `Import` (`ImportActor`) |

Notes on the rows above:

- **Assigned:** the sheet name against the first word of the display name, split on space, dot, underscore, hyphen or plus, case-insensitive: `navin.pai` and `Navin Pai` both match Navin.

| Sheet status | Project status |
|---|---|
| Completed | Complete |
| In progress | Active |
| Scheduled, Investigate | Planned |
| Parts Ordered, Parts Available, Looking for Parts | Blocked, with the reason `Parts ordered`, `Parts available`, `Looking for parts` |

| Sheet priority | Project priority |
|---|---|
| P0, P1 | High |
| P2, P3 | Normal |
| P4 | Low |

**Flagged, never guessed:** an unknown status or priority on any row, a date that isn't `yyyy-MMM-dd`, a row with no task, or a project that fails `LogbookRules` (for example a note over the length limit).
A flagged row's whole project is left out.

## Carrying over the old actual costs (decision #52)

A project used to store an "actual cost".
It is now the sum of the notes' costs, so each old value becomes one note.
Run this **right after the deploy that introduces note costs**; until then a legacy cost is hidden (the site shows what the notes add up to).
Code: `Libs/NashaLib/Logbook/Commands/CarryOverCostsCommand.cs`.

```
NashaApp logbook carry-over-costs [--apply] [--vessel nasha] [--env local|test|prod]
```

- **Dry run by default.** It reads the raw stored projects (the typed model ignores the legacy field) and prints how many projects have a cost above zero and the amounts per currency (with a warning when a project's currency isn't USD, because the note's cost is in the project's currency), how many only carry the empty legacy property, and how many already have their note.
  No note text is printed.
- `--apply` adds, for each project with a cost, one note by the Import actor ("Cost carried over from the project's previous actual cost field.", cost = the old amount, recorded at the time of the run, UTC), with an id derived from the project id so a rerun cannot add it twice.
  It then rewrites the project without the legacy `actualCost` (If-Match), keeping the project's updated stamp so "Recently updated" doesn't reorder, and appends one audit entry per project (actor `import`; `cost` and `money`, or `money` for a project that is only cleaned).
  Projects whose stored cost is zero or null are cleaned without a note.
- **Safe to run twice**, and after an interruption: a note that exists is not added again and the project is still cleaned.
  A project without the legacy property is never touched.
- Locally it needs `Nasha__Storage__Provider=Sqlite` (the memory store has nothing to read); `--env prod` asks you to type `prod`, signs in with the Azure CLI and checks `NASHA_OWNER_OBJECT_ID` exactly like the import above.
- It is not in `scripts/run-local.ps1`.

```bash
# local SQLite file (dry run, then write)
export Nasha__Storage__Provider=Sqlite
dotnet run --project Apps/NashaApp -- logbook carry-over-costs --env local
dotnet run --project Apps/NashaApp -- logbook carry-over-costs --apply --env local

# production
export NASHA_OWNER_OBJECT_ID=$(az ad signed-in-user show --query id -o tsv)
dotnet run --project Apps/NashaApp -- logbook carry-over-costs --env prod
dotnet run --project Apps/NashaApp -- logbook carry-over-costs --apply --env prod
```

```powershell
$env:Nasha__Storage__Provider = 'Sqlite'
dotnet run --project Apps/NashaApp -- logbook carry-over-costs --env local
dotnet run --project Apps/NashaApp -- logbook carry-over-costs --apply --env local

$env:NASHA_OWNER_OBJECT_ID = az ad signed-in-user show --query id -o tsv
dotnet run --project Apps/NashaApp -- logbook carry-over-costs --env prod
dotnet run --project Apps/NashaApp -- logbook carry-over-costs --apply --env prod
```

Delete this section and the verb once it has been run in production.

## Retiring the Testing status and renaming InProgress to Active (decision #54)

Projects used to be stored as `InProgress` or `Testing`; both are now `Active`.
Production was migrated on 2026-12-09 and the compatibility window was removed (decision #54): the stores now refuse a stored `InProgress` or `Testing`, so run this on any **local database or restore** that predates the rename, **before** using it.
It works on the raw documents with its own two retired names.
Code: `Libs/NashaLib/Logbook/Commands/MigrateStatusesCommand.cs`.

```
NashaApp logbook migrate-statuses [--apply] [--vessel nasha] [--env local|test|prod]
```

- **Dry run by default.** It reads the raw stored projects and prints only counts: how many are stored as `InProgress`, how many as `Testing`, and how many are already `Active`.
  No titles.
- `--apply` rewrites each legacy project as `Active` (If-Match), keeps the project's updated stamp so "Recently updated" doesn't reorder, and appends one audit entry per project (actor `import`, changed field `status`).
  Notes, tasks and everything else are untouched.
- **Safe to run twice**: a project already `Active` is skipped, so a rerun changes nothing and its dry run shows zeros.
- Locally it needs `Nasha__Storage__Provider=Sqlite`; `--env prod` asks you to type `prod`, signs in with the Azure CLI and checks `NASHA_OWNER_OBJECT_ID` exactly like the import above.
- **Order:** dry run, then `--apply`; `logbook verify` check 1 then passes.
  Run it before `carry-over-costs` on an old copy, which reads projects through the typed store.

```bash
export Nasha__Storage__Provider=Sqlite
dotnet run --project Apps/NashaApp -- logbook migrate-statuses --env local
dotnet run --project Apps/NashaApp -- logbook migrate-statuses --apply --env local

export NASHA_OWNER_OBJECT_ID=$(az ad signed-in-user show --query id -o tsv)
dotnet run --project Apps/NashaApp -- logbook migrate-statuses --env prod
dotnet run --project Apps/NashaApp -- logbook migrate-statuses --apply --env prod
```

```powershell
$env:Nasha__Storage__Provider = 'Sqlite'
dotnet run --project Apps/NashaApp -- logbook migrate-statuses --env local
dotnet run --project Apps/NashaApp -- logbook migrate-statuses --apply --env local

$env:NASHA_OWNER_OBJECT_ID = az ad signed-in-user show --query id -o tsv
dotnet run --project Apps/NashaApp -- logbook migrate-statuses --env prod
dotnet run --project Apps/NashaApp -- logbook migrate-statuses --apply --env prod
```

```
Dry run summary
  InProgress: 4
  Testing: 1
  Already Active: 0
Dry run: nothing was written. Add --apply to write.
```

Delete this section and the verb once no old local database or restore can still hold the retired names.

## Checking the logbook (`logbook verify`)

A read-only report on the stored logbook documents.
It has no `--apply` and never writes (not even an audit entry); run it after the import, after the two migrations above, and whenever the data looks odd.
Code: `Libs/NashaLib/Logbook/Commands/VerifyCommand.cs` (the verb) and `Libs/NashaLib/Logbook/Domain/VerifyRules.cs` (the pure checks).

```
NashaApp logbook verify [--vessel nasha] [--env local|test|prod]
```

It reads every document in the vessel's partition (`LogbookQueryKind.All`) and prints one line per check, `[OK]` or `[PROBLEM]` with a count and up to 10 example document ids, then `All checks passed` (exit 0) or `N problems found` (exit 1).
Output is ids and counts only: never an email, display name, note text or title.
Person ids are object ids, so keep a pasted report out of the repo.

| # | Check (problem when...) |
|---|---|
| 1 | a project's status isn't one of Planned, Active, Blocked, Complete, Cancelled (the retired InProgress and Testing are counted separately) |
| 2 | a document's `vesselId` is missing or isn't the vessel's, or its type isn't project, task, note or person (the document counts by type are printed) |
| 3 | a project's or task's `assignedTo` has no `person:{oid}` document (informational counts of unowned projects and unassigned tasks) |
| 4 | a task or note's project doesn't exist |
| 5 | a project still has the legacy `actualCost`, has a budget but no currency, or a negative budget; a note's cost is negative or its project has no currency |
| 6 | an id appears twice, a document id doesn't match its record id, or an imported project or note id isn't a 32-character lowercase hex hash |
| 7 | a timestamp isn't UTC text that parses, `createdAt` is after `updatedAt`, or a Complete project has no `completedDate` |
| 8 | a person lacks `vesselId`, `objectId` or an email, or the document id isn't `person:{objectId}` (the email is only tested for presence) |

- Another vessel's owners are resolved against the people in the Nasha partition (decision #43).
- Locally it needs `Nasha__Storage__Provider=Sqlite` (the memory store lives in one process, so there is nothing to read).
  `--env prod` asks you to type `prod` and signs in with the Azure CLI, like the other verbs.
  Being read-only it skips the owner-identity check that `--apply` runs need.
- Limit: Cosmos documents with no `vesselId` at all sit in a different partition and can't be listed by this query; check 2 catches a wrong `vesselId` and a wrong type, not a missing partition key.
- A project that was imported as Complete has no `completedDate` (the importer doesn't set one), so check 7 counts it in an informational line (never a problem): the app reads the completion time as the last update (decision #74).

```bash
export Nasha__Storage__Provider=Sqlite
dotnet run --project Apps/NashaApp -- logbook verify --env local
dotnet run --project Apps/NashaApp -- logbook verify --env prod
```

## Cleaning unfinished uploads (`logbook clean-pending`)

Photos and PDFs on notes are uploaded straight to blob storage after the API creates the attachment as `Pending` (decision #58).
An upload that was asked for and never completed (a closed tab, a lost connection) stays `Pending` and may leave a blob behind.
This verb finds them and removes them; it is the only thing that does (no timer).
Code: `Libs/NashaLib/Logbook/Commands/CleanPendingCommand.cs`.

```
NashaApp logbook clean-pending [--apply] [--vessel nasha] [--env local|test|prod]
```

A **dry run unless `--apply`**: it lists, per note, how many Pending files are older than the stale age (`StalePendingHours`, [architecture §3.2](../architecture/architecture.md#32-blob-storage-svnashastorage-keys-disabled-entra-only)) and changes nothing.
With `--apply` it removes each such attachment from its note (an optimistic write, re-read and tried again up to three times) and then deletes its blob, writes one audit entry per note (`note.attachment.remove`, field `attachments`) and prints how many it removed.

A newer Pending upload (one still being finished), a `Ready` file and a link are never touched, and a rerun finds nothing.
On `--env prod` it needs the usual `prod` confirmation and the owner-identity check, because `--apply` writes.
Output is ids and counts only.

## Moving one person's work to another sign-in (`logbook reassign-person`)

The same human can have two sign-in identities (a code account and a Google account), which the logbook shows as two people (decision #62).
This verb moves the work from the old object id to the new one.
Code: `Libs/NashaLib/Logbook/Commands/ReassignPersonCommand.cs` (the verb) and `Libs/NashaLib/Logbook/Domain/ReassignPersonRules.cs` (the pure rules).

```
NashaApp logbook reassign-person --from <email|object id> --to <email|object id> [--include-authors] [--retire-from | --merge] [--vessel nasha] [--apply] [--env local|test|prod]
```

- **Finding people:** each side is an email or an object id, looked up in the `person:{oid}` documents.
  An email that matches no one or several people is an error (use the object id then); `--from` equal to `--to` is refused.
  The report shows the display name, the full email (your own terminal, [decision #64](../decisions/README.md)) and the first 8 characters of the id, e.g. `Navin, navin.code@example.invalid, id 1a2b3c4d...`.
  A `--from` object id with no person document is accepted (a rerun after `--retire-from`).
- **`--merge`, `--retire-from` and the alarms (N1):** both delete the old person, so both are **refused**, in the dry run and with `--apply` and before anything is scanned or written, while the old person is on the `Nasha:Alerts:Recipients` list or holds a Pushover key or an alert email; the message names which (never a key or an email). Nothing is moved automatically: change the list or their alert fields yourself (the Who is alerted card), then run it again. The check is repeated right before the delete; a person added to the list in between is kept and the run says so. The list lives in a different document from the person, so that last gap cannot be closed with an ETag: a change in the milliseconds between the re-check and the delete is not caught (a key or email change is, because it changes the person document the delete is conditional on).
- **Always moved:** `assignedTo` on every project and task of the vessel from the old id to the new.
  A different assignee is never touched, and neither are updated times.
  One audit entry per changed document (actor `import`, the field names only).
- **`--include-authors`:** also moves `stamp.createdBy` and `stamp.updatedBy` on projects, tasks and notes, so notes read as one author.
  `authorRole` stays as stored.
  Without it the dry run says how many stamps it left alone.
- **`--retire-from`:** after the reassign, deletes the old `person:{oid}` document (audit action `person.retire`), one vessel moved. Unlike `--merge` it does not move authorship on every vessel.
  It looks at every vessel first and refuses, before writing anything, if any `assignedTo` or stamp still names the old id (so use `--include-authors`, and rerun with `--vessel sim` if the simulator holds some).
- **Dry run by default; safe to run twice.** A rerun finds nothing to change.
  `--apply` is the only write and counts as writing for the production guard: `--env prod` asks you to type `prod` and checks your Azure sign-in against `NASHA_OWNER_OBJECT_ID`.
- **Report:** counts per field (`project.assignedTo`, `task.createdBy`, ...), never titles, note text or full ids.
  `logbook verify` check 3 flags an `assignedTo` whose person document is gone.

The order to follow in production (PowerShell), then remove the old account:

```powershell
$env:NASHA_OWNER_OBJECT_ID = az ad signed-in-user show --query id -o tsv
dotnet run --project Apps/NashaApp -- logbook reassign-person --from <old email> --to <new email> --include-authors --retire-from --env prod
dotnet run --project Apps/NashaApp -- logbook reassign-person --from <old email> --to <new email> --include-authors --retire-from --apply --env prod
dotnet run --project Apps/NashaApp -- logbook verify --env prod
dotnet run --project Apps/NashaApp -- users remove --email <old email> --no-retire
dotnet run --project Apps/NashaApp -- users remove --email <old email> --apply --no-retire
```

### Merging two sign-ins of one person (`--merge`, decision #76)

When the old account is **the same human** (not someone who left), `--merge` joins the two people instead of leaving a "former" twin:

```
NashaApp logbook reassign-person --from <old email|id> --to <keeper email|id> --merge [--apply] [--env local|test|prod]
```

- Moves `assignedTo` and `createdBy`/`updatedBy` (implies `--include-authors`) on **every** vessel, then deletes the old `person:{oid}` document.
  Not allowed with `--retire-from`; `--vessel` is ignored.
  Audit: one entry per changed document plus `person.merge` (old object id, field `document`; no names or emails).
- The delete happens only if a fresh read of every vessel shows no reference to the old id.
  An unreadable vessel or a late reference stops the run with a message naming the count, and the record stays; fix and rerun.
- Dry run by default (shows what moves and that the old record would be removed); `--apply` needs `prod` typed on `--env prod`.
  A rerun after success says the record is already gone and succeeds.
- **Stale sessions:** signing in records the person, so a browser still signed in as the old account re-creates the record on its next call.
  Sign out of it (or clear its cookies) before the run, or run `--merge --apply` again afterwards.
  A server-side guard is an option if this keeps happening.

Locally, try it on a copy of the database (`$env:Nasha__Storage__Provider = 'Sqlite'`, `$env:Nasha__Storage__SqlitePath = '<copy>'`, `--env local`).
Delete this section and the verb once the old account is gone and nobody else needs merging.

## Retiring a person (`logbook retire-person` and `logbook people`)

When crew leave, their name must stay on what they did, and they must stop being offered for new work (decision #63).
Nothing deletes a person's record (`person:{objectId}`), and `users remove` runs this step for you after deleting the Entra account (decision #66; `--no-retire` skips it), so run it by hand only for people already removed or removed with `--no-retire`.
Code: `Libs/NashaLib/Logbook/Commands/RetirePersonCommand.cs`, `LogbookPeopleCommand.cs`, `PersonReferences.cs`.

```
NashaApp logbook retire-person --person <email|object id> [--left-at <date>] [--erase] [--apply] [--vessel nasha] [--env local|test|prod]
NashaApp logbook people [--vessel nasha] [--env local|test|prod]
```

- **`retire-person`** is a **dry run unless `--apply`**.
  It finds the person by email or object id (an email two records share is refused: name the one you mean by object id, from `logbook people`), prints who it found and how many projects, tasks and notes of `--vessel` point at them, and says what it would change.
  `--apply` sets `LeftAt` (default now, `--left-at` a past date) and writes one `person.retire` audit entry (field names only).
  Nothing that points at the person is touched.
  A rerun finds them already former and writes nothing.
  On `--env prod` it needs the `prod` confirmation and the owner-identity check, because `--apply` writes.
- **`--erase`** is only for a person who has asked for their data to be removed.
  The dry run says it can't be undone.
  `--apply` then asks you to type `erase` and the first 8 characters of their id (never from redirected input, on any environment); the display name becomes "Former crew member" and the stored email is deleted, while the id, assignments, authorship and left date stay.
  Run it on someone already retired and it only erases.
  After an erase, name them by object id: the email is gone.
- **`people`** is read-only: one line per person with the first 8 characters of the id, display name, email, roles, last seen, current or "former since <date>", and the counts of projects, tasks and notes that point at them (in `--vessel`).
  Operator output shows emails in full but never a full object id, note text or a token; no API response, audit entry or log line carries an email.
- **Signing in again** clears "former" (the person is back).
  **A second sign-in method** is a different identity: join the histories with `logbook reassign-person`.

```
dotnet run --project Apps/NashaApp -- logbook people --env local
dotnet run --project Apps/NashaApp -- logbook retire-person --person sam@example.com --env local
dotnet run --project Apps/NashaApp -- logbook retire-person --person sam@example.com --apply --env local
```
