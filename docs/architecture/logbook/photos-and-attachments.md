# Photos and PDF attachments

> Feature: [Photos and PDF attachments](../../features.md#photos-and-pdf-attachments).
> Last updated: 2027-01-02 (Local files are in the SQLite file; earlier: the site and the assistant change a caption or a title with the one change route; the note request carries no attachments; every attachment, a link included, is added, read, retitled and removed through the same routes; the `links` field is gone). Earlier: 2027-01-01 (clean-orphans and verify also cover an inventory item's files). Earlier: 2027-01-01 (PDF rows and links are bordered cards, two to a row). Earlier: 2027-01-01 (section 4: an assistant upload may carry `capture` and the Money flag); earlier: 2027-01-01 (section 4: assistant uploads and downloads); earlier: 2026-12-20 (section 5: the strip is best effort). Privacy-relevant: have a reviewer read section 5 before any Public or Crew photo path is built. The attachment rules of the logbook API (moved from `architecture.md` section 8) and the browser pipeline. Cleaning up: [section 6](#6-operations).

Code: `Libs/NashaLib/Common/Media/` (stores, SAS and local stand-ins, shared with posts: [post-media, section 6](../content/post-media.md#6-the-move-shared-media-code-leaves-logbook)), `Libs/NashaApi/Logbook/LogbookApi.Media.cs` (the routes), `Webs/NashaSite/src/components/logbook/attach/` (the Attach control and `photo.ts`, `photo-exif.ts`).

## 1. The flow

1. The note is created first; attachments are added after it exists, one at a time, because each add rewrites the note's document (parallel adds would race and fail with 412). Every kind goes through the one add route, `POST .../attachments` (section 3); a link has no blob, so steps 2 to 6 are for a file only.
2. The API creates the attachment `Pending` and returns a short-lived **write-only user-delegation SAS** (Create and Write; lifetimes in `MediaOptions`) for one blob whose name the server chose (`<vessel>/<note>/<attachment>`).
3. The browser uploads straight to the blob (block upload, resumable, failed blocks retried; `@azure/storage-blob` for PDFs over one block).
4. `complete` checks that the blob exists, has the announced size and starts with the right magic number (JPEG, WebP, PDF), else deletes it and the attachment; only then is it `Ready`.
5. Reads are a short-lived read-only SAS (lifetime in `MediaOptions`) issued after the area and Money checks, `Cache-Control: private, no-store`, never a public address.
6. The signing key is an Entra-issued user-delegation key (account keys are off), which `svnasha-fn`'s Storage Blob Data Owner role already allows. Infrastructure: the private `media` container and the blob CORS rule only. There is no server image processing, no imaging library and no Event Grid trigger: HEIC and HEVC conversion happen in the browser.
7. Pending uploads older than a day are removed by `NashaApp logbook clean-pending` (dry run by default), not by a timer; media files that no note owns are found and removed by `NashaApp logbook clean-orphans`, run by the Owner. Data is deleted before files, because a note with missing files is worse than a file with no note.
8. Locally, `Nasha:Storage:Provider` picks memory or the SQLite file's blobs table, and NashaWeb's Local-only, signed `/api/local-media` route stands in for the SAS endpoints (guide: [dev-setup](../../guides/dev-setup.md#photos-and-pdfs-locally)).
9. The content security policy allows our own media container for uploads and previews (`connect-src` and `img-src`); see [site-plumbing](../site/site-plumbing.md#3-static-web-apps-config-and-the-content-security-policy).

## 2. The browser pipeline

- One **Attach** menu (Photo or camera, PDF or document, Link); the file picker uses `accept="image/*"` with no `capture` attribute so phones offer both camera and library. Crew never see it.
- Reads capture time and GPS with `exifr` first, decodes with the camera's rotation applied, scales to a 2048 px long edge, encodes JPEG stepping quality from 0.85 to 0.5 and then the long edge down to 1024 px until the photo is under the server's limit, and **always re-encodes** (the original bytes are never uploaded).
  - A photo the browser cannot decode is refused in plain words, never uploaded as it was.
- A note as shown: a photo grid below the text with a larger view, PDF rows with Open PDF and links, both as bordered cards two to a row when there is room (one on a phone; a PDF and a link never share a row), the photo grid unchanged, a YouTube card taking the full row while its player is open; photos, then PDFs, then links; the first 12 show and the rest fold behind Show all. Owner and Editor alone see the capture date, "Photo location is saved." and Money badges.
- Plain https addresses in a note's text become links when shown (https only, host plus a trimmed path, trailing punctuation outside, drawn as React nodes, never HTML); a pasted YouTube address stays a plain link.
- A note holds up to 1000 attachments (files and links together), with a size budget so the note document stays under Cosmos's 2 MB item limit; the values are owned by [logbook, limits](logbook.md#9-limits).

## 3. The rules for attachments

- **Note attachments** are photos, PDF documents (receipts, invoices, manuals) and links, all in one list with one set of routes. A file has a kind, file name, content type, size, status (`Pending` from the upload request until `complete` has checked the file, then `Ready`), `isMoney`, an optional `caption` and an optional `capture`.
  - **Photos** are `image/jpeg` or `image/webp` only, 1 byte up to the photo size limit below (the browser shrinks and re-encodes them first; note photos keep their EXIF on purpose, see section 5; there is no server image processing and originals are not kept).
  - **Documents** are `application/pdf` up to the attachment size limit.
  - Content types are matched case-insensitively and stored lower-case.
  - The server chooses the blob (`<vessel>/<note>/<attachment>`), never the caller.
  - `complete` reads the blob's size and first bytes: JPEG `FF D8 FF`, WebP `RIFF....WEBP`, PDF `%PDF-`; a mismatch deletes the blob and the attachment.
  - Only `Ready` files are readable and counted (`photoCount`, `documentCount`); a `Pending` one is listed with its status so the site can show it uploading.
  - A file is in the **Logbook** area, except receipts and invoices: `isMoney: true` puts an attachment in the **Money** area, and it's **left out of every response** (note lists, the project detail, read, complete and delete) for anyone who can't read Money; `notesTotal` still counts the note.
  - A request that sets `isMoney` from someone who can't edit the Money area is refused (400).
  - **Capture:** `capture` is `{ capturedAt (UTC), latitude (-90 to 90), longitude (-180 to 180) }`, both coordinates or neither, read by the browser before it strips the photo.
    - It is accepted only from Owner and Editors (anyone else who could upload would get a 400 on `capture`; today only they can upload at all) and **sent only to Owner and Editors**: `capture` is `null` in every response for Crew, whatever is stored, on the note list, the project detail, the note create and update, and the upload, complete and delete answers (`ToResponse(attachment, roles)` in `LogbookApi.cs` is the one place).
    - It is never logged and never put in an audit entry, which names only the field (`capture`), and validation messages never repeat the values.
  - `caption` (300 characters, one line) is Logbook data for everyone who can see the file.
  - **Links** share the same list: `NoteAttachmentKind` also has `Link` and `YouTube`, set by the server, never the client.
    - A link has `url` (https only, normalised by `Uri`), an optional `title` and, for YouTube, the 11-character `videoId`.
    - It has no blob, so `fileName` and `contentType` are `""`, `sizeBytes` is 0, `status` is `Ready` and `isMoney` is always false (a stored link with any of those otherwise fails `ValidateNote`).
    - Links are Logbook-area data like the note text, so anyone who can read the note gets them.
    - The rules are in `Libs/NashaLib/Logbook/Domain/NoteLinks.cs`: an address must start with `https://`, with no spaces, control characters, backslashes or user name and password, and `Uri` must parse it (so `http`, `javascript:`, `data:`, `file:` and the rest are refused).
    - The host `youtube.com`, `www.youtube.com`, `m.youtube.com` or `youtu.be` with a valid id (`/watch?v=`, `/embed/`, `/shorts/`, `/live/`, or `youtu.be/<id>`; `t=` and other parameters are ignored) makes it `YouTube`, any other address is `Link`.
    - **The server never fetches a link** (no previews, no SSRF).
    - **A link works like a file.** It is added with `POST .../attachments` (`UploadAttachmentRequest`): `kind` Link, `url` and an optional `title`, the server deciding Link or YouTube and the video id; any file field (`fileName`, `contentType`, `sizeBytes`, `isMoney`, `caption`, `capture`) sent with it is a 400, and `url` or `title` sent with a file is a 400. It is stored `Ready` at once with an id made once for its life, and the answer is the same record as for a file with `upload` null and the note's new etag.
    - **Read, change, remove.** `GET .../attachments/{id}` answers a link with its own address and a null `expiresAt` (a file: a short-lived address). `PUT .../attachments/{id}` (`UpdateAttachmentRequest`) changes a file's `caption` or a link's `title` (null leaves it, empty clears it; a link's address is never edited, as a file's bytes are not: remove it and add it again). `DELETE` removes either by id. **Changing the text** has one control on the site for all three kinds, an Edit button that opens a small dialog with one field ([site design, section 8](../site/site-design.md#8-logbook-pages)), and one assistant tool, `update_attachment` ([mcp-tools, section 9](../common/mcp-tools.md#9-the-write-tools-built)); both call this route, so the role rule, the 400 for the wrong field and the audit are the route's.
    - The same limit (counting files too), the same Editor and Owner rule (anyone who can't see the note gets 404) and the same audit apply: `note.attachment.add` once after the add, `.update` after a caption or title change, `.remove` after a delete. Errors name `url`, `title` and `attachments`.
    - **Updating a note never touches its attachments:** `ProjectNoteUpdateRequest` carries the text and the cost only, and a link keeps its id through every later save of the note.
  - **The note carries no attachments:** `ProjectNoteRequest` is the text, the cost and `filesFollow`; every file, photo and link is added with the attachment route after the note exists, and `filesFollow: true` lets a create with blank text through when attachments are to come.

## 4. Not built

Assistants add a file, a photo or a link with `create_attachment` (a link needs only `url` and an optional `title`; it is Ready at once and `complete_attachment_upload` is for files only); a photo or PDF skips the browser pipeline ([`create_attachment` and `complete_attachment_upload`](../common/mcp-tools.md#9-the-write-tools-built)): the server strips, shrinks and re-encodes nothing, and the assistant may send `capture` (when and where the photo was taken; kept for Editor and Owner only) and the Money flag (`isMoney`, required on every call, Money editors only for true), exactly as the route allows; the same server checks at complete apply. Was: no capture and no money flag. An assistant downloads a file through `get_attachment_download`, which gives the same short-lived read link as the site; a photo can still carry GPS data, so the tool says never to share it.

A gallery view, automatic thumbnails, expiry dates for documents, and audio or video.

## 5. Where the photo location lives (privacy)

- **The rule (changed 2026-12-16, Navin):** a **Public** photo must have its EXIF and GPS stripped before it is shown. Photos for any other audience are not stripped.
  - The browser re-encodes every photo before upload, so a stored file has no original bytes; where and when it was taken is kept only as the separate `capture` data, sent to Owner and Editors only, never logged and never in an audit entry.
- **Best effort (Navin, 2026-12-20):** the strip is the browser's re-encode and, for the `site` container, the Owner's manual step. The server does not check an uploaded photo for GPS or EXIF, and a photo that still carries it is accepted; there is no server-side refusal.
- **The one exception (Navin's explicit choice, 2026-12-10):** photos attached to logbook project notes keep their EXIF, GPS included, so every Logbook role (Owner, Editor, Crew, Lookout) can read the location from the file. Guests and the public still see nothing. The note-photo switch stays as it is.
- **Post photos:** the browser re-encodes every post photo at upload with the default `preparePhoto` (location and metadata dropped), whatever the audience, because the audience can change to public later; a test proves the post upload never uses the keep switch ([posts, section 8](../content/posts.md#8-privacy)).
- The Boat page and landing photos are site assets in the repository (see [site-design](../site/site-design.md#6-photos)), not uploads.

## 6. Operations

Removing orphan media files (`NashaApp logbook clean-orphans`). Code: `Libs/NashaLib/Logbook/Commands/CleanOrphansCommand.cs` (the verb), `OrphanScanner.cs` (the shared read-only scan), `IMediaStore.ListAsync` with its Blob, Local and InMemory implementations.

### What an orphan is

A private blob in the `media` container (`<vessel>/<noteId>/<fileId>`, [storage, section 3.2](../common/storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only), or `<vessel>/inventory/<itemId>/<fileId>` for an [inventory item](../inventory/inventory.md)) that no note or item owns.
Deleting a project or note removes its data first and its files second, so files are left behind:

- when the file delete fails (it is only logged);
- when the app is stopped in between (a deploy, the function timeout);
- or when the note list could not be read before the project went.

Nothing else finds them: `logbook clean-pending` handles only stale `Pending` uploads (on notes and on inventory items), and `logbook verify` reads documents, not blobs.

Two reasons, counted separately:

| Reason | Meaning |
|---|---|
| note gone | no note with that note id exists in the vessel's logbook |
| note has no such attachment | the note exists but no file attachment on it has that file id (a failed discard or complete) |
| item gone | no inventory item with that id exists (the blob is under `<vessel>/inventory/`) |
| item has no such attachment | the item exists but lists no file with that id |

**Always kept:**

- a blob under `<vessel>/posts/` (post photos): the scan skips that prefix and never counts it ([post-media](../content/post-media.md));
- a blob younger than `--min-age-hours` (`CleanOrphansCommand.DefaultMinAgeHours`, so a live upload is never raced);
- an attachment that is `Pending` and not yet stale (and a stale `Pending` one, which is `clean-pending`'s to remove);
- a `Ready` attachment;
- any name that is not a media blob name (never deleted).

### Running it

```bash
NashaApp logbook clean-orphans [--vessel nasha|sim] [--min-age-hours 24] [--apply] [--env local|test|prod]
```

1. **Dry run first** (the default; reads only). `--env prod` asks you to type `prod`.
   - The output lists the counts (scanned, orphans by reason, bytes, kept by reason) and the blob names of the orphans. A blob name is vessel, note id and file id only, never a user file name.
2. **Check the list**, then add `--apply`.
   Writing on `--env prod` needs the typed `prod` and your own Azure sign-in to match `NASHA_OWNER_OBJECT_ID`, the same as the other writing verbs.
   There is no `--yes`.
3. `--apply` deletes each orphan by exact name (never by prefix, never outside the `media` container), writes **one audit entry** for the run (`media.orphans.remove`, field `deleted:<count>`, no names or content) and prints `Applied: N orphan file(s) deleted, M failed`.
4. **Exit status:** non-zero when any delete failed or the scan stopped.
   A rerun finds only what is left.

### Safety stops (nothing is deleted)

- A project's note list cannot be read: the run stops.
- The logbook has **no notes at all** but the container holds note files: that looks like a failed read, so the run stops. An item's files are judged against the inventory store's list, which throws when it cannot be read (nothing is deleted).
- More than the per-run cap of orphans (`CleanOrphansCommand.MaxDeletionsPerRun`, the one place the cap is set): that many are deleted, the output says how many remain, and you run it again.
  A larger number is worth a look at the dry run first.

### In `logbook verify`

`logbook verify` runs the same scan read-only (24 hours) and prints one line: `[OK]` with the file count, `[INFO]` with the orphan counts and bytes and a pointer to this verb, `[SKIPPED]` with the reason when the scan stops, or `[PROBLEM]` when a stored document cannot be read (the only case that counts as a verify problem).
Orphans themselves do not count as verify problems and verify never deletes.

### When to run it

After a bulk delete, after a deploy that landed during deletes, or when verify shows an `[INFO]` line.
There is no timer: a timer can only delete, so a bad read would become a silent mass delete with nobody watching; the stops, the dry run and the cap need a person reading the report.
