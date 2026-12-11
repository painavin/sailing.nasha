# Runbook: removing orphan media files (`logbook clean-orphans`)

> Status: **DRAFT** (2026-12-10). Why: [decision #72](../decisions/README.md). Code: `Libs/NashaLib/Logbook/Commands/CleanOrphansCommand.cs` (the verb), `OrphanScanner.cs` (the shared read-only scan), `IMediaStore.ListAsync` with its Blob, Local and InMemory implementations. Not run on production yet.

## 1. What an orphan is

A private blob in the `media` container (`<vessel>/<noteId>/<fileId>`, [architecture §3.2](../architecture/architecture.md#32-blob-storage-svnashastorage-keys-disabled-entra-only)) that no note owns.
Deleting a project or note removes its data first and its files second, so files are left behind:

- when the file delete fails (it is only logged);
- when the app is stopped in between (a deploy, the 60 s function timeout);
- or when the note list could not be read before the project went.

Nothing else finds them: `logbook clean-pending` handles only stale `Pending` uploads, and `logbook verify` reads documents, not blobs.

Two reasons, counted separately:

| Reason | Meaning |
|---|---|
| note gone | no note with that note id exists in the vessel's logbook |
| note has no such attachment | the note exists but no file attachment on it has that file id (a failed discard or complete) |

**Always kept:**

- a blob younger than `--min-age-hours` (default **24**, so a live upload is never raced);
- an attachment that is `Pending` and not yet stale (and a stale `Pending` one, which is `clean-pending`'s to remove);
- a `Ready` attachment;
- any name that is not a media blob name (never deleted).

## 2. Running it

```
NashaApp logbook clean-orphans [--vessel nasha|sim] [--min-age-hours 24] [--apply] [--env local|test|prod]
```

1. **Dry run first** (the default; reads only).
   `--env prod` asks you to type `prod`.
   The output lists the counts (scanned, orphans by reason, bytes, kept by reason) and the blob names of the orphans.
   A blob name is vessel, note id and file id only, never a user file name.
2. **Check the list**, then add `--apply`.
   Writing on `--env prod` needs the typed `prod` and your own Azure sign-in to match `NASHA_OWNER_OBJECT_ID`, the same as the other writing verbs.
   There is no `--yes`.
3. `--apply` deletes each orphan by exact name (never by prefix, never outside the `media` container), writes **one audit entry** for the run (`media.orphans.remove`, field `deleted:<count>`, no names or content) and prints `Applied: N orphan file(s) deleted, M failed`.
4. **Exit status:** non-zero when any delete failed or the scan stopped.
   A rerun finds only what is left.

## 3. Safety stops (nothing is deleted)

- A project's note list cannot be read: the run stops.
- The logbook has **no notes at all** but the container holds files: that looks like a failed read, so the run stops.
- More than **500** orphans (`CleanOrphansCommand.MaxDeletionsPerRun`): the first 500 are deleted, the output says how many remain, and you run it again.
  A larger number is worth a look at the dry run first.

## 4. In `logbook verify`

`logbook verify` runs the same scan read-only (24 hours) and prints one line: `[OK]` with the file count, `[INFO]` with the orphan counts and bytes and a pointer to this verb, or `[SKIPPED]` with the reason when the scan stops.
Orphans do not count as verify problems and verify never deletes.

## 5. When to run it

After a bulk delete, after a deploy that landed during deletes, or when verify shows an `[INFO]` line.
There is no timer: decision #72 says why.
