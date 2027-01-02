# Post photos: routes 4 and 5, the browser helper and the move of the shared media code

> Feature: [Blog and journal](../../features.md#blog-and-journal).
> Last updated: 2026-12-30 (status: built; earlier: 2026-12-21 (a post also takes a PDF, section 7) (the editor is TipTap; the helper returns the media id for an image node). Built, in `main` (second round: last write wins, no ETag; the first round's choices 1 and 2 are void). Privacy-relevant: have a reviewer read sections 2, 5 and 6 (who may upload, what the browser strips, what the server checks). The parent design is [posts](posts.md) sections 3.3, 5.1, 5.5 and 5.6; the logbook flow this reuses is [photos and attachments](../logbook/photos-and-attachments.md).

Three pieces of work, in this order:

1. **The move** (section 6): the media code both areas need leaves `Logbook/` for `Libs/NashaLib/Common/Media/`. The logbook behaves exactly as before.
2. **Routes 4 and 5** (sections 3 and 4): ask to upload a photo, then check the file and mark it `Ready`. Code: `Libs/NashaApi/Content/ContentApi.Media.cs`. The request and response records are already written in `ContentContracts.cs` (`PostMediaUploadRequest`, `PostMediaUploadResponse`, `PostMediaCompleteResponse`) and are not changed.
3. **The browser helper** (section 5): `Webs/NashaSite/src/lib/post-media.ts`, `uploadPostPhoto(...)`, over the existing logbook pipeline.

## 1. What is decided and what is assumed

| # | Rule | Source |
|---|---|---|
| 1 | The server chooses the blob name (`<vesselId>/posts/<postId>/<mediaId>`, made by `PostBlobNames.For`) and the `mediaId` (a version 7 GUID without hyphens, like every logbook id). The caller never names a blob. | posts 3.1 |
| 2 | Photos are `image/jpeg` or `image/webp` (a post also takes a PDF: section 7), judged by the **first bytes** (JPEG `FF D8 FF`, WebP `RIFF....WEBP`), at most the photo limit of `MediaOptions` (value owned by [storage, section 2](../common/storage.md)). | posts 3.3 |
| 3 | **No EXIF check on the server.** The browser re-encodes and drops location and metadata before upload (posts D6 is settled; nothing is added here). | posts 5.6, 8 |
| 4 | Editor and Owner only, checked on the server on both routes, through `RoleGuard` like the logbook media routes. | posts 4.1 |
| 5 | **No ETag, no `If-Match`, no 412** (last write wins). Each route is **one `IPostStore.UpdateAsync` change** on the post, so a text save and an upload never undo each other. | posts 5.5 |
| 6 | An upload is allowed against a post in any state, `Published` included. | assignment |
| 7 | At most 100 photos per post (Pending and Ready together); the 101st request is a 400 on `media`. | posts 9 |
| 8 | **Not audited.** Section 5.4 of posts lists only publish, unpublish and delete; an upload is like an autosave. | posts 5.4 |
| 9 | The post's `UpdatedAt` and `UpdatedBy` are **not** touched by an upload (as for a note: adding a photo is not editing the text). | logbook `WithAttachments` |
| 10 | The blob name comes from the contract's `PostBlobNames.For(vesselId, postId, mediaId)`, with no second definition. | contract |

**The area is `Area.Content` (Navin confirmed choice 3: Editor read and edit).** posts.md says only "Editor, Owner". Both routes call `roleGuard.RequireRole(principal, AreaRules.EditRole(Area.Content))` after the vessel check (`Vessels.IsKnown`, then `Vessels.ReadRole`), exactly the pair `LogbookApi.Authorize` makes with `Area.Logbook`. post-api owns the area and the audit actions and adds `Area.Content` to `Libs/NashaLib/Common/Domain/Areas.cs`; until it merges, my branch carries a one-line **temporary member** that the main session **drops at merge**.

## 2. Concurrency: last write wins, no ETag

Navin decided ([posts 5.5](posts.md#55-concurrency-the-last-save-wins)): one writer in practice, so no ETag, no `If-Match` and no 412 on any route. For these two routes that means:

- **Route 4 is one `UpdateAsync` change** that adds the `Pending` item to the media list. **Route 5 is one `UpdateAsync` change** that marks the item `Ready`, or removes it. A change touches only the media list, and a text save (route 2) never touches the media list. The store re-reads and re-applies a change if another write lands in between (at most three tries), then answers `PostStoreErrors.Busy()` (409, "try again"). So a save and an upload that overlap never undo each other.
- **A change is pure**: it may run up to three times, so it does no I/O. Everything with I/O (the blob checks, signing, deleting a blob) happens **before or after** the `UpdateAsync` call, never inside the change.
- **The editor still sends its calls one at a time** (autosave, upload start, upload complete, publish), so an older autosave cannot arrive after a newer one. The responses carry no ETag, so there is nothing for the page to replace.
- Errors these routes can give: 400 (validation), 403 or 401, 404, 409 (`Busy`). Never 412.

## 3. Route 4: `POST vessels/{vesselId}/posts/{postId}/media`

```mermaid
flowchart TD
    A["POST media with PostMediaUploadRequest (fileName, contentType, sizeBytes)"] --> B{"Vessel known and caller Editor or Owner?"}
    B -- "no" --> Bx1["404 unknown vessel, or 403 not allowed (nothing about the post is revealed)"]
    B -- "yes" --> C{"Body present?"}
    C -- "no" --> Cx1["400 naming the field"]
    C -- "yes" --> D{"fileName ok, type jpeg or webp, size from 1 byte to the photo limit?"}
    D -- "no" --> D1["400 with the field name: fileName, contentType or sizeBytes"]
    D -- "yes" --> G["mediaId = new GUID v7. Build the PostMedia (Pending, file name, type, size)"]
    G --> H["IPostStore.UpdateAsync(vessel, post, change). The change: fewer than 100 photos, then add the item. Nothing else on the post changes"]
    H -- "post missing" --> H2["404"]
    H -- "change failed: 100 photos" --> Fx1["400 on media"]
    H -- "writes kept colliding" --> H1["409 Busy: try again"]
    H -- "ok" --> I["IMediaStore.GrantUploadAsync(PostBlobNames.For(vessel, post, mediaId)): write-only link for one blob"]
    I --> J["200 PostMediaUploadResponse: Media (Pending, Url null) and Upload (PUT, headers, blockUpload, blockSize)"]
```

- The check in `D` is the same size and type check the logbook makes, now one shared function (`MediaFiles`, section 6). The messages say "photo".
- The link is issued **after** the post is stored, so a failure to sign leaves a harmless Pending item, never a link for an item the post does not know.
- The count check is inside the change, so two overlapping uploads cannot both take the 100th place.
- Upload grant fields are the logbook's `UploadGrantResponse`: method `PUT`, `x-ms-blob-type: BlockBlob`, `x-ms-blob-content-type`, `blockUpload` and the block size from `MediaOptions`.
- **An expired link is asked for again, not renewed.** There is no renew route for posts. If the 30-minute link ran out before the upload finished, the browser sends route 4 again and gets a **new** `mediaId`, a new Pending item and a new link. The abandoned Pending item and its blob (if any) are removed when the post is **published or deleted**, because nothing refers to them ([posts 3.3](posts.md#33-the-media-item-photos-only)). That clean-up belongs to post-api's publish and delete code; this stream only documents the dependency. A draft that is never published keeps its abandoned Pending items until it is deleted (leftover 1).

## 4. Route 5: `POST vessels/{vesselId}/posts/{postId}/media/{mediaId}/complete`

```mermaid
flowchart TD
    A["POST complete, after the browser's upload"] --> B{"Vessel known and caller Editor or Owner?"}
    B -- "no" --> Bx1["404 or 403"]
    B -- "yes" --> C["IPostStore.GetAsync, find mediaId in the post's media list"]
    C -- "post or item missing" --> Cx1["404"]
    C -- "item is Ready already" --> Cx2["200: complete repeated, nothing written. Media Ready with a read link"]
    C -- "item is Pending" --> D["IMediaStore.GetInfoAsync(blob)"]
    D -- "no blob yet" --> D1["400 on media: the file has not been uploaded yet. The item stays Pending, nothing deleted"]
    D -- "blob found" --> E{"Size equals the announced size? ReadHeadAsync: first bytes match the declared type?"}
    E -- "no" --> F["UpdateAsync: change removes the item. Only after it succeeds: IMediaStore.DeleteAsync(blob)"]
    F -- "writes kept colliding" --> G1
    F --> Fx1["400: the file is not the size announced, or is not a genuine JPEG or WebP photo. The item and the blob are gone"]
    E -- "yes" --> G["UpdateAsync: change marks the item Ready (an item already gone is 404)"]
    G -- "writes kept colliding" --> G1["409 Busy: the item stays Pending (and a bad blob stays) so complete can be called again"]
    G -- "ok" --> H["GrantReadAsync for the editor's preview"]
    H --> I["200 PostMediaCompleteResponse: Media Ready with Url"]
```

- **Bad file:** the item is removed through `UpdateAsync` **first**, and the blob is deleted only **after** that call has returned success. The reason is the rule below. If the removal answers 409, nothing is deleted and the item stays Pending: a repeat of `complete` checks the file again and removes it then. The bad file sits meanwhile in the private container only, never readable (the item is not Ready).
- **A change has no side effects** (rule from the posts store): the function passed to `UpdateAsync` can run up to three times, so inside it there are no blob deletes, no audit entries and no outgoing calls. It only returns the changed post.
- `Width` and `Height` stay empty: the server does no image processing, and the contract's upload request carries no dimensions (leftover 2).
- The read link in `H` is an ordinary one-photo read link (lifetime in `MediaOptions`), only so the editor can show the photo it just added. Reading published posts uses the rounded, cacheable links of [posts 5.2](posts.md#52-reading-any-caller-the-answer-depends-on-who-asks), which need `ExpiresAt` and `CacheControl` on `MediaReadRequest` (section 6.2).
- A repeated `complete` is safe: the second answer is a plain 200 with no write.

### 4.1 Where the code sits

- `ContentApi.Media.cs` is a `partial` of `ContentApi` (post-api owns `ContentApi.cs`). It adds `RequestPhotoUploadAsync` and `CompletePhotoUploadAsync`, each taking a small command record (`PostPhotoUploadCommand`, `PostPhotoCompleteCommand`) defined in the same file. It needs from the other partial: `IPostStore posts`, `IMediaStore media`, `IOptionsMonitor<MediaOptions> mediaOptions` and `RoleGuard roleGuard` as primary-constructor parameters, with those names. Because that file is not in this branch, my branch carries a stub `ContentApi.cs` holding only the class declaration with those parameters; the main session drops it at merge and post-api's constructor must keep these four.
- The one registration line (mapping the two routes in the hosts) belongs to post-api's host files and is **not** written here; it is given in my report as a TODO.
- There are no log messages yet: the logging dependency belongs to post-api's constructor. When it adds an `ILogger`, the steps log ids, counts and sizes only, never a file name or link.
- The 100-photo limit is a private constant in this partial (posts section 9 owns the value). The post's `mediaId`s are 32 hex characters like the logbook's, so the blob-name check accepts them.

## 5. The browser helper: `uploadPostPhoto`

`Webs/NashaSite/src/lib/post-media.ts` is a small module (no React). It reuses, without copying:

| Piece | From | Used for |
|---|---|---|
| `preparePhoto(file, browserCodec)` with its **default `strip` mode** | `photo.ts`, `photo-codec.ts` | decode, shrink, re-encode, drop location and metadata |
| `Transfer`, `browserTransfer`, `UploadGrant`, `TransferError` | `media-upload.ts`, `media-transfer.ts` | the one write to the grant's link |
| `failureText` | `media-upload.ts` | plain-word text for an API refusal |

- **It never imports `NOTE_PHOTO_METADATA` and never passes `metadata: 'keep'`.** The existing guard test (a file other than the Attach code using `'keep'`) stays and must stay green.
- **One at a time.** The helper uploads **one photo per call**. For several chosen photos the caller (the editor, post-ui) calls it in a loop with `await`; `uploadPostPhotos(files, postId, ...)` is exported as that loop so the order is tested in one place (the editor sends its calls one at a time through one queue; there is no ETag to carry).
- **The API is injected** (`PostMediaApi`: `requestUpload(postId, body)` and `completeUpload(postId, mediaId)`) so the module is plain and tested without a network; the real one is built over the same fetch wrapper the logbook uses. Until post-api regenerates `schema.d.ts`, the helper types the bodies with a **small local interface mirroring `ContentContracts.cs`** (replaced by the generated types after merge).
- A photo is always **one write** (the existing pipeline sends a photo in a single PUT whatever the size), so there are no blocks to stage and "Try again" simply starts the call again.

```mermaid
flowchart TD
    A["uploadPostPhoto(file, postId): one photo"] --> B["preparePhoto with the default strip mode"]
    B -- "cannot decode" --> Bx1["Result: refused in plain words (PhotoError), nothing sent"]
    B -- "ok: JPEG blob, location and metadata dropped" --> C["POST route 4 with fileName, contentType and sizeBytes"]
    C -- "400 (type, size, 100 photos)" --> Cx1["Result: failure text"]
    C -- "409 busy" --> Cx2["Result: try again, in words"]
    C -- "200: mediaId and grant" --> D["transfer.put(grant, blob)"]
    D -- "403 link expired or refused" --> E{"Asked again already?"}
    E -- "no" --> Cx3["POST route 4 again (a NEW mediaId and link)"]
    Cx3 --> D
    E -- "yes" --> E1["Result: failure text"]
    D -- "network error or other status" --> D1["Result: failure text. The Pending item stays until the post is deleted (nothing is removed at publish)"]
    D -- "uploaded" --> F["POST route 5"]
    F -- "400 file rejected (server deleted blob and item)" --> Fx1["Result: rejected, reason in words"]
    F -- "409 busy" --> Fx2["Result: try again. The item is still Pending, so complete can be called again"]
    F -- "200: Ready and url" --> G["Result ok: mediaId, read link, file name and size"]
```

- **What the helper returns:** the `mediaId` (and the file name, size and read link) of a photo that is `Ready`. The editor puts the id into an **image node** (`attrs.mediaId`); the helper never writes into the body. The editor offers only `Ready` photos.
- Failure texts for the API come from `failureText`; the helper adds texts only for the post-specific cases (rejected file, 100 photos).
- Client events use the existing `reportClientEvent` (`upload.failed`, steps `request`, `put`, `complete`), with coarse facts only, never a file name or link.

## 6. The move: shared media code leaves Logbook

Content must not depend on Logbook, and the logbook must not change behaviour. The code that both need moves to `Libs/NashaLib/Common/Media/`; what is only about notes stays.

### 6.1 Namespace

The moved types keep their names and take the namespace **`NashaLib.Common`**, the one `Common/Storage/` already uses. A check of every file that mentions a moved type shows **all 24 already have `using NashaLib.Common;`**, so the namespace change needs **no new `using` lines and no edits in those files for the namespace alone**; at most an old `using NashaLib.Logbook;` becomes unused in a file (the build says which, and warnings are errors). The alternative (keep `NashaLib.Logbook`) costs nothing now but makes Content depend on Logbook, which is the thing 5.6 of posts says not to do.

### 6.2 What moves

| Type or member | From (`Libs/NashaLib/Logbook/`) | To (`Libs/NashaLib/Common/Media/`) | Notes |
|---|---|---|---|
| `IMediaStore`, `ILocalMediaEndpoint`, `MediaGrant`, `MediaBlobInfo`, `MediaBlobEntry`, `LocalMediaFile` | `Media/IMediaStore.cs` | `IMediaStore.cs` | Unchanged. |
| `BlobMediaStore` | `Media/Blob/` | `Blob/` | Uses `MediaBlobNames.IsValid` and `MediaFiles.ContentDisposition`. |
| `LocalMediaStoreBase`, `SqliteMediaStore` | `Media/Local/` | `Local/` | Same two replacements; `CheckPrefix` accepts both prefix shapes. |
| `InMemoryMediaStore` | `Media/InMemory/` | `InMemory/` | Unchanged. |
| `MediaOptions`, `MediaOptionsValidator` | `Media/MediaOptions.cs` | `MediaOptions.cs` | Section name `Nasha:Media` unchanged. |
| `MediaLimits` (record) | `Domain/NoteMedia.cs` | `MediaLimits.cs` | Also receives the **constants** below. |
| Constants `DefaultMaxPhotoBytes`, `MinMaxPhotoBytes`, `CeilingMaxPhotoBytes`, `DefaultMaxPdfMiB`, `MinMaxPdfMiB`, `CeilingMaxPdfMiB`, `DefaultPhotoLongEdgePx`, `MinPhotoLongEdgePx`, `CeilingPhotoLongEdgePx`, `MaxAttachmentBytes` | `LogbookLimits` in `Domain/Projects.cs` | `MediaLimits` (same names) | They are the range ends of `MediaOptions`, so Common cannot read them from Logbook. Their values and `[FixedLimit]` attribute do not change; the owning doc is still [storage, section 2](../common/storage.md). |
| `JpegType`, `WebpType`, `PdfType`, `HeadBytes`, `SignatureMatches`, `ContentDisposition`, the photo type check and the photo size check | static members of `NoteMedia` | new static class `MediaFiles` | The **size and first-bytes (magic number) checks** `LogbookApi.Media.cs` runs. `NoteMedia.ContentTypeProblem` and `SizeProblem` call `MediaFiles` for photos and keep the note's PDF rules. |
| `MediaReadRequest` (record) | `Media/IMediaStore.cs` | `IMediaStore.cs` | Gains two **optional** init properties for post-api's read links: `ExpiresAt` (a fixed expiry, so links can be rounded to the half hour) and `CacheControl` (the `Cache-Control` the link makes the response carry). The three stores honour them. Unset, a link behaves as today (`ReadUrlLifetime`, `Cache-Control: private, no-store`), so every existing caller is unchanged. |
| Blob-name shape check (`IsValidBlobName`) | `NoteMedia` | new static class `MediaBlobNames` (`IsValid` only) | Accepts **both** shapes: `<vessel>/<32 hex>/<32 hex>` (a note's file) and `<vessel>/posts/<id>/<id>` (a post's photo, the shape the contract's `PostBlobNames.For` makes; each `<id>` is 8 to 64 ASCII letters and digits, so a name can never leave its folder). The post-shape maker stays the contract's `PostBlobNames`, not redefined here. |

Stays in Logbook: `NoteMedia.BlobName`, `NotePrefix`, `TryParseBlobName`, `ValidateUpload`, `FileProblem`, the capture rules, `EstimatedBytes`, the PDF rules, and everything in `LogbookApi.Media.cs` (its routes, Money area, capture data). `TryParseBlobName` keeps rejecting the post shape, so `logbook clean-orphans` counts a post photo as "unrecognised" and **never deletes it** (checked again when the code is written, with a test).

### 6.3 Callers to update (the checklist)

Found by searching `Libs`, `Apps`, `Webs` and `Tests` for the moved names (`IMediaStore`, `MediaOptions`, `MediaGrant`, `MediaLimits`, the stores, `ILocalMediaEndpoint`, `NoteMedia.<moved member>`, `LogbookLimits.<moved constant>`). `Webs/` has none.

| Area | Files (30) | Edit |
|---|---|---|
| Moved itself | the 6 files under `Libs/NashaLib/Logbook/Media/` | `git mv`, new namespace |
| Logbook API | `Libs/NashaApi/Logbook/LogbookApi.cs`, `LogbookApi.Dashboard.cs`, `LogbookApi.Media.cs`, `LogbookContracts.cs` | `NoteMedia.SignatureMatches`, `HeadBytes` and the type checks become `MediaFiles.`; `MediaLimitsNow` reads the same `MediaOptions` |
| Logbook lib | `Libs/NashaLib/Logbook/Commands/CleanOrphansCommand.cs`, `CleanPendingCommand.cs`, `OrphanScanner.cs`; `Logbook/Domain/LogbookRules.cs`, `NoteMedia.cs`, `Projects.cs` | `LogbookLimits` constants removed from `Projects.cs`; `NoteMedia` calls `MediaFiles`; the rest recompile |
| Registration | `Libs/NashaLib/Common/NashaLibServices.cs`, `Common/Storage/NashaStorageServices.cs` | namespace only (same `Common`) |
| Settings | `Libs/NashaLib/Settings/Domain/SettingsCatalog.cs` | the 10 `LogbookLimits.*` range constants become `MediaLimits.*` |
| NashaWeb | `Apps/NashaWeb/Apis/Logbook/LocalMediaEndpoints.cs` | `NoteMedia.IsValidBlobName` becomes `MediaBlobNames.IsValid`; `LogbookLimits.MaxAttachmentBytes` becomes `MediaLimits.MaxAttachmentBytes` |
| Tests that move | `Tests/NashaLib.Tests/Logbook/Media/MediaStoreContract.cs`, `BlobMediaStoreFacts.cs`, `MediaStorageServicesFacts.cs`, and the signature, size and blob-name facts of `NoteMediaFacts.cs` | to `Tests/NashaLib.Tests/Common/Media/` (the contract, the Blob and wiring facts, a new `MediaFilesFacts.cs`, `MediaBlobNamesFacts.cs`) |
| Tests that stay | `Logbook/Media/LogbookMediaFacts.cs`, the rest of `NoteMediaFacts.cs`; `Logbook/LogbookApiFixture.cs`, `LogbookNoteTextOptionalFacts.cs`, `LogbookRulesFacts.cs`; `Logbook/Commands/CleanOrphansFacts.cs`, `CleanPendingFacts.cs`; `Settings/SettingsCatalogFacts.cs`, `SettingsProcess.cs`, `SettingsWiringFacts.cs`; `Hosts/LocalMediaHostFacts.cs`; `Diagnostics/DiagnosticsLogFacts.cs` | updated member names only |
| Docs | `docs/architecture/logbook/photos-and-attachments.md` (its Code line and section 1), `docs/architecture/common/storage.md` (the media rows), `docs/architecture/content/posts.md` section 5.6 (the "Where" column), `docs/README.md` | paths and names |

The real count of edited files is reported at the end of the work.

### 6.4 Proof that the logbook is unchanged

Before the move the logbook media tests are run and the counts recorded. After it, the moved tests and the logbook media, orphan, pending, settings and host tests run again with the same counts (moved tests under their new folder), plus `dotnet build -m:1` of the whole solution. No test is weakened to make it pass.

## 7. Safety and privacy checklist

- Role check on **both routes on the server**, before any read of the post; a role outside Editor and Owner (Crew, Lookout, Guest, anonymous) gets 403 or 401 and learns nothing about the post. A test per route.
- The server chooses the blob name; the caller's `fileName` is stored for display only and never reaches a path (the Local store's name check makes sure).
- Write-only, one-blob upload link; the read link is read-only and one blob.
- First bytes judged on the server (a renamed file never becomes a photo); **no server EXIF check** by decision, because the browser strips and the audience can change to public later (posts section 8).
- A post photo is never served from these routes except the editor's preview link on `complete`; public reading is route 1.

## 8. Where the tests go (written last)

| Code | Tests |
|---|---|
| `Libs/NashaApi/Content/ContentApi.Media.cs` | `Tests/NashaLib.Tests/Content/ContentApiFacts.Media.cs` (happy path, each 400, 404, repeated complete, bad size, bad first bytes, blob missing, the 101st photo, and the concurrency facts of posts 5.5: a media change and a text save landing together never undo each other, a media change that meets a concurrent write still succeeds, and `Busy` is a 409) and a role fact per route in `ContentApiRoleFacts.cs` (with post-api's file; mine added as a separate partial if theirs is missing) |
| Moved code | `Tests/NashaLib.Tests/Common/Media/` (contract for the three stores, both blob-name shapes, signatures, sizes, options validator) |
| `Webs/NashaSite/src/lib/post-media.ts` | `Tests/NashaSite.Tests/unit/lib/post-media.test.ts` (one at a time and in order, expired link asked again once, rejected file, decode failure, 409, never `keep`); the existing `'keep'` guard stays green |

No e2e spec is touched: no page, route label or visible text changes in this stream (post-ui owns the editor).

## 9. Navin: comments

| # | Choice | Answer |
|---|---|---|
| 1, 2 | If-Match on routes 4 and 5, and a rejected file's ETag. | **Void**: last write wins, no ETag anywhere (section 2). |
| 3 | The area is `Area.Content`, Editor read and edit. | **Kept** (Navin). |

To drop at merge: my temporary `Area.Content` member in `Libs/NashaLib/Common/Domain/Areas.cs` and my stub `Libs/NashaApi/Content/ContentApi.cs` (post-api owns both).

Leftovers for the main session's list: **leftover 1** abandoned Pending photos (and photos no image node refers to any more) stay until the post is deleted (the contract's `PostMedia` has no request time, so no clean-pending command can age them); **leftover 2** `Width` and `Height` are never set (no dimensions in the upload request).

## 10. Code changes this requires

| File | Change |
|---|---|
| `Webs/NashaSite/src/lib/post-media.ts` | None to the upload flow. Check the header and the comments for any mention of Markdown or `media:`; the result type already carries the id, file name, size and url the editor needs. |
| `Webs/NashaSite/src/components/journal/editor/use-editor.ts` | Where the Markdown image text `![alt](media:ID)` is built, replace it with a TipTap image-node insert holding `mediaId` only. |
| `Libs/NashaApi/Content/ContentApi.Media.cs` | None (the routes and the 100-photo limit are unchanged). |
| `Tests/NashaSite.Tests/unit/lib/post-media.test.ts` | None expected. |

## 7. PDFs on posts (2026-12-21)

Routes 4 and 5 also take a PDF, for the `file` block of a guide ([locker](../site/locker.md), [post blocks](post-blocks.md)). Nothing else changes: the same two routes, the same Pending then Ready flow, the same blob name and the same audience rules for the read link.

- **Type and size:** `application/pdf`, from 1 byte to `MediaOptions.MaxPdfMiB` (value owned by [storage, section 2](../common/storage.md)); a photo keeps the photo limit. `MediaFiles.PostMediaTypeProblem` and `PostMediaSizeProblem` do both checks.
- **First bytes:** `%PDF-` (`MediaFiles.SignatureMatches`); a photo announced as a PDF, or a PDF as a photo, is refused at route 5 and its blob and item removed.
- **Not cleaned:** the server and the browser send a PDF as it is (it can carry embedded photos with location, author names or hidden text), so the editor says so beside "A PDF" in the Add menu. A PDF is never the cover of a post.
- **Count:** a PDF counts toward the limit of 100 files in a post's media list.
- **Scans:** `logbook clean-orphans` and `logbook verify` skip the post prefix, so a PDF is never touched by them.
- **Browser:** `uploadPostPdf` in `lib/post-media.ts` checks the size and the first bytes, then sends the file through the same request, write and complete steps; the editor's Add menu entry "A PDF" calls it and inserts the `file` block.
