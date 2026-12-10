# Runbook: storing dates as epoch milliseconds (`logbook migrate-dates`)

> Status: **DRAFT** (2026-12-10). Why: [decision #81](../decisions/README.md). Code: `Libs/NashaLib/Commands/MigrateDatesCommand.cs` (the verb and `DateMigrationRules`), `Libs/NashaLib/Storage/StoredInstant.cs` and `StorageJson.cs` (how a date is written and read). Tried on a copy of the local SQLite file; **not run on production**.

## 1. What it does

Every date in a stored document becomes UTC epoch milliseconds (an integer). New writes already do this once the code is deployed; the verb rewrites the documents written before. It walks each document's JSON at any depth (stamps, attachment `capture.capturedAt`, `lastSeen`, fields added later) and converts a string only when it is **exactly** the old fixed format `yyyy-MM-ddTHH:mm:ss.fffffffZ`. Identifiers and free text (`id`, `title`, `text`, `name`, `email`, `description`, `fileName`, the `...By` fields and a few more, listed in `DateMigrationRules`) are never touched, and neither is any other text that merely looks like a date. The API, the generated client and the site are unchanged: they still send and receive ISO.

## 2. Order of work

1. **Deploy the code that reads both forms first** (it also writes the new form). Until every instance runs it, an old instance can still write ISO text; a rerun picks those up.
2. Run `NashaApp logbook verify --env prod` and keep the output.
3. **Dry run:** `NashaApp logbook migrate-dates --env prod` (typed `prod`). It changes nothing and prints, per vessel, how many documents it would convert, then the counts per document type and per field path (`stamp.updatedAt`, `recordedAt`, `attachments[].capture.capturedAt`, ...). Read the field list: a field you do not expect to be a date is a reason to stop.
4. **Apply at a quiet time:** `NashaApp logbook migrate-dates --apply --env prod` (typed `prod` and your own Azure sign-in, like the other writing verbs). While it runs, a list ordered by a date (a project's notes, newest first) can briefly sort wrongly, because Cosmos sorts numbers before strings; it is right again as soon as the run ends.
5. Run `logbook verify --env prod` again: check 7 (timestamps) must still pass, and the document counts must match step 2.
6. Run the dry run once more: it must say `0 document(s) would convert`.

## 3. Safety

- **Idempotent and resumable.** A document with no ISO date left is skipped, so a rerun changes only what is left. If the run stops part way (a store error), the documents already rewritten stay rewritten, the audit entry still records them, and the next run finishes the rest. A document edited by someone else during the run is reported (`changed or vanished meanwhile`, exit status non-zero) and a rerun converts it.
- **Each document is replaced with its own ETag** through the normal replace path, so nothing overwrites a concurrent edit, and the stamp's values are not changed (only their form).
- **Audit:** one entry per vessel per run, action `logbook.dates.migrate`, fields `documents:<n>` and `values:<n>`, no content.
- **Precision:** ticks below one millisecond are dropped when a date is rewritten (the old text carried 7 digits). Nothing in the app depended on them ([decision #81](../decisions/README.md)).
- **The audit blobs are not rewritten** (they are write-once). Readers accept both forms for good.

## 4. Rolling back

There is no `--to-iso` verb: a stored number cannot be told from a date by looking at it (costs, coordinates and sizes are numbers too), so a safe reverse would need a hand-kept list of date field names. Because every reader accepts both forms, the **new code keeps working with a half-converted or fully converted store**, so a problem is fixed forward. Going back to code from before decision #81 would fail reading a converted document, so if that is ever needed, restore the documents from a Cosmos backup or write a name-based reverse run first; ask before doing either.

## 5. Checking the result

`logbook verify` check 7 reads both forms and reports a date that is not a number or UTC ISO text, or `createdAt` after `updatedAt`. In the Cosmos Data Explorer a converted document shows `"updatedAt": 1796740200000`.
