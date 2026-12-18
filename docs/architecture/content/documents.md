# Documents library: manuals and records

> Feature: [Documents library](../../features.md#documents-library).
> Last updated: 2026-12-16. DRAFT FOR REVIEW: nothing here is built. The shared contract is written after Navin's review.

## 1. The design in short

- A **document** is a record (a title and an audience) with **one PDF**. Nothing else: no kind, no expiry date, no links to projects or equipment, no tags.
- **One list at `/documents/`** for everyone who may see any document. Each document has an **audience**: Crew, Editor or Owner. People see only the documents their role may read; a document they may not read does not exist for them (404, never 403).
- **Editor and Owner add, rename, change the audience of, and delete documents.** An Editor cannot set or see the Owner audience (the same ceiling rule as posts).
- The record is a document in the existing Cosmos **`content` container** (`type` `document`, partition `/vesselId`), so **no new container and no Bicep deploy**. The PDF is a blob in the private `media` container under `<vesselId>/documents/<documentId>/<mediaId>`.
- **One call returns the whole list** (every document the caller may read, with a short-lived read link for each Ready file): there is no paging and no search route. The page filters by title in the browser as you type. A vessel holds at most 300 documents (section 9).
- **Five routes**, the same shape as posts: one `GET` list, one `PUT` (create, rename, change audience), one `DELETE`, and the two upload routes (ask for an upload link, complete).
- **Last write wins.** The same store method as posts retries a change when a concurrent write lands. No ETag, no `If-Match`, no 412.
- **The PDF is uploaded straight from the browser to blob storage** through the pipeline the logbook and the posts already use; the server checks the file after the upload. **Open** shows the PDF in a new tab with the browser's own viewer (a link to the read link). There is no preview in the page.
- **Not built:** replacing the file of a document (delete it and add it again), several files in one document, kinds, expiry and reminders, links to projects or equipment, folders, versions, sharing outside the crew.

## 2. Words

| Word | Meaning |
|---|---|
| Document | The record: a title, an audience and one PDF. |
| Audience | Who may read it: `Crew` (Crew, Editor and Owner), `Editor` (Editor and Owner), `Owner` (the Owner only). |
| File status | `Pending` (the upload was asked for) or `Ready` (the server checked the PDF). A file that fails the check is deleted and the record keeps no file. |
| Read link | A short-lived signed address of the blob, made by the server for each Ready file in every list answer. Never stored. |

Roles are the Entra app roles (Owner includes Editor; Editor includes Crew and Lookout). A Lookout and an anonymous caller read nothing here.

## 3. The schema

One Cosmos document per record in the `content` container, partition key `/vesselId`, document id `document:{documentId}`, `type` `document`. The shape is the `Document` record's own JSON written with the storage JSON options (camelCase, dates as UTC epoch milliseconds, enums as names, as the posts are).

```json
{
  "id": "document:01MA0KGR7VMGZ4QXBMKXEY9F2Z",
  "type": "document",
  "documentId": "01MA0KGR7VMGZ4QXBMKXEY9F2Z",
  "vesselId": "nasha",
  "title": "Lagoon 42 owner's manual",
  "audience": "Crew",
  "file": {
    "mediaId": "01a28137c0de4b2e8f1d2a3b4c5d6e7f",
    "fileName": "lagoon-42-owners-manual.pdf",
    "contentType": "application/pdf",
    "sizeBytes": 18734211,
    "status": "Ready"
  },
  "createdAt": 1797379200000,
  "createdBy": "<person id>",
  "updatedAt": 1797379200000,
  "updatedBy": "<person id>"
}
```

- `file` is absent until the upload is asked for. A record with no file, or a `Pending` one, is shown in the list for Editor and Owner only (it is "uploading" or "no file"); the crew list never shows it.
- The wire form of the audience in the API is the number (`Crew` 1, `Editor` 2, `Owner` 3, the same numbers as the posts' audience so one rule handles both), as the posts' enums are.
- The document id is a 26-character ULID **made by the browser** (as for posts), so a retried first save cannot make two records.
- No version field: last write wins.

```mermaid
stateDiagram-v2
    [*] --> NoFile: PUT with Create true
    NoFile --> Pending: upload asked for
    Pending --> Ready: complete, the PDF checks out
    Pending --> NoFile: complete, the PDF is refused (blob deleted)
    Ready --> [*]: DELETE (record and blob)
    NoFile --> [*]: DELETE
    Pending --> [*]: DELETE
```

## 4. Who may do what

| Action | Crew | Editor | Owner | Lookout and anonymous |
|---|:-:|:-:|:-:|:-:|
| List documents | Crew-audience ones | Crew and Editor ones | all | 401 or 403 |
| Open a document's PDF | Crew-audience ones | Crew and Editor ones | all | no |
| Create, rename, change the audience | no (403) | Crew and Editor audiences | all | no |
| Delete | no (403) | documents of the Crew and Editor audiences | all | no |
| Upload the PDF | no (403) | as for create | all | no |

- Checked on the server for every request through `RoleGuard`; hiding a button is never the control.
- A document the caller may not read is a **404** (the same answer as a missing id), on every route that takes a document id.
- An Editor who asks to set the Owner audience gets a 400 on `audience`; an Editor's request about a document of the Owner audience is a 404.
- The existing area rules change: `Area.Documents` becomes readable by Crew (the list is open to the crew and the **audience** decides what they see) and editable by Editor; **`Area.CrewDocuments` is removed** (its job is the Crew audience). The `/documents/crew` route rules go; `/documents*` allows crew, editor and owner and stays `no-store`. [Security, section 2](../common/security.md) is updated in the same change.

## 5. The API

All routes are under `vessels/{vesselId}/` and checked by `RoleGuard`. Request and response records are in `Libs/NashaApi/Content/DocumentContracts.cs` (written by the main session after this review).

| # | Route | Who | What |
|---|---|---|---|
| 1 | `GET documents` | Crew, Editor, Owner | Every document the caller may read, newest first, each with `file.url` when the file is Ready. No query. |
| 2 | `PUT documents/{documentId}` | Editor, Owner | Body `{ title, audience, create }`: `create` true makes the record (409 if the id exists); false changes the title and audience of an existing record (404 if missing). |
| 3 | `DELETE documents/{documentId}` | Editor, Owner | Deletes the record, then its blob. 204. |
| 4 | `POST documents/{documentId}/file` | Editor, Owner | Body `{ fileName, contentType, sizeBytes }`: the server checks name, type and size, adds the file as `Pending`, and returns an upload link (a signed blob address) and the media id. A document that already has a file answers 409. |
| 5 | `POST documents/{documentId}/file/{mediaId}/complete` | Editor, Owner | The server reads the first bytes of the blob (`%PDF-`) and its size, then marks the file `Ready`; a refused file is deleted and the record keeps no file (400). |

- **Answers are `private, no-store`.** A document list is never cacheable; `/api/*` is already `no-store` in `staticwebapp.config.json`, and the API sets the header itself.
- **The title** is 1 to 150 characters after trimming; the server stores it as given. Titles are not required to be unique.
- **Concurrency:** the same `UpdateAsync(change)` as the posts store: the change function is pure (it may run up to three times, so it does no I/O), a lost race is retried, and after three tries the answer is 409. The editor sends its calls one at a time.
- **Audit** (the audit log, by the same writer as the posts): `document.add` (when the file becomes Ready, not on the record), `document.audience` (an audience change; the previous and new value, no title), `document.delete`. Renaming and the upload start are not audited.
- **Rate limits:** writes use the same per-person write limit as the logbook; the list uses the signed-in read limit.

### 5.1 Flow: add a document

```mermaid
sequenceDiagram
    participant Browser
    participant Api as API
    participant Store as Cosmos content
    participant Blob as Blob media
    Browser->>Browser: make the id (ULID), choose the PDF, type the title and audience
    Browser->>Api: PUT documents/{id} (create true, title, audience)
    Api->>Api: role check, ceiling check on the audience
    Api->>Store: create (409 if it exists)
    Api-->>Browser: 201 the record, no file
    Browser->>Api: POST documents/{id}/file (name, type, size)
    Api->>Api: check the PDF name, type and size
    Api->>Store: UpdateAsync: add the file as Pending
    Api-->>Browser: 200 upload link and media id
    Browser->>Blob: PUT the PDF with the link, progress shown
    Browser->>Api: POST documents/{id}/file/{mediaId}/complete
    Api->>Blob: read the first bytes and the size
    alt a PDF
        Api->>Store: UpdateAsync: file Ready
        Api-->>Browser: 200 the record with the read link
    else not a PDF or too big
        Api->>Blob: delete the blob
        Api->>Store: UpdateAsync: remove the file
        Api-->>Browser: 400 with the reason
    end
```

### 5.2 Flow: read the list and open one

```mermaid
flowchart TD
    Start["Browser: GET documents"] --> Role{"Signed in with Crew, Editor or Owner?"}
    Role -- "no" --> Refuse["401 if signed out, 403 if signed in without the role"]
    Role -- "yes" --> Read["Store: every document of the vessel (type document)"]
    Read --> Filter["Keep the ones the caller's role may read (CanRead on the audience)"]
    Filter --> Files["A record with no Ready file is kept for Editor and Owner only"]
    Files --> Links["Make a short-lived read link for each Ready file"]
    Links --> Answer["200 private, no-store: the list, newest first"]
    Answer --> Page["Page: filter by title in the browser"]
    Page --> Open["Open: a new tab with the read link, the browser's own PDF viewer"]
    Open --> Expired{"Link expired?"}
    Expired -- "yes" --> Reload["Page asks the list again and opens the new link"]
```

## 6. Privacy and safety

- Documents hold personal paperwork and surveys, so **nothing about a document is in a built page, a repository file, a CI artifact or a cacheable answer**. The page is an empty shell filled from the API after sign-in.
- **The audience is checked on the server** on every route, with a 404 for what the caller may not read. The list answer is built per caller.
- **The blob stays private.** The browser gets only a short-lived read link (the same lifetime rule as post photos; the value is owned by [post-media](post-media.md)) and the file name is not part of the blob name (`<vesselId>/documents/<documentId>/<mediaId>`).
- **The server never trusts the browser's file type**: the first bytes must be `%PDF-` and the size within the PDF limit of `MediaOptions` (owned by [storage, section 2](../common/storage.md)), checked in route 5.
- **The scans that list blobs skip the new prefix**, as for posts: `logbook clean-orphans` and `logbook verify` must not delete a document's blob; `NoteMedia.TryParseBlobName` refuses the document shape and a test says so.
- **No location data** is handled here, and PDFs are not altered: a document may carry any metadata its author put in; none of them is public.
- **The title is shown as text** (React escapes it); there is no Markdown or HTML in a document.

## 7. Limits

| Value | Limit |
|---|---|
| Title | 1 to 150 characters after trimming |
| Documents per vessel | 300 |
| PDF size | the PDF limit of `MediaOptions`, [storage, section 2](../common/storage.md) |
| Files per document | 1 |
| Read link life | as the post photos' ([post-media](post-media.md)) |

## 8. Code layout

```text
Libs/NashaLib/Content/Document.cs                 Document, DocumentFile, DocumentAudience, DocumentAccess.CanRead
Libs/NashaLib/Content/IDocumentStore.cs           Get, List, Create, UpdateAsync(change), Delete
Libs/NashaLib/Content/DocumentBlobNames.cs        <vesselId>/documents/<documentId>/<mediaId>
Libs/NashaLib/Content/Storage/Documents/          Cosmos (content container, type document), SQLite and in-memory stores
Libs/NashaApi/Content/DocumentContracts.cs        routes and request and response records
Libs/NashaApi/Content/ContentApi.Documents.cs     routes 1 to 3 and the upload routes
Apps/NashaWeb/Apis/Content/, Webs/NashaFn/...     the host mapping (new files)
Libs/NashaLib/Common/Domain/Areas.cs              Documents readable by Crew; CrewDocuments removed
Webs/NashaSite/src/pages/documents/index.astro    the page shell
Webs/NashaSite/src/components/documents/          the list, the add form, the row actions
Webs/NashaSite/src/lib/document-upload.ts         the browser helper over the existing upload pipeline
```

The upload routes follow the post photo routes (`ContentApi.Media.cs`) and reuse `Libs/NashaLib/Common/Media/`; if the PDF checks differ from what is there, they are added in `Common/Media/` for both.

## 9. Where the tests go

- `Tests/NashaLib.Tests/Content/Documents/`: the store contract (in-memory and SQLite; the Cosmos one only with the live-test variable), the rules (`CanRead` per role and audience), the routes (role matrix, 404 for the unreadable, the Editor ceiling, last write wins under a retry, route 4 and 5 failure branches), the blob name and the orphan-scan skip.
- `Tests/NashaLib.Tests/Common/AreaRulesFacts.cs`: the changed area rules.
- `Tests/NashaSite.Tests/unit/components/documents/` and `unit/lib/`: the list filter, the add form, the helper.
- `Tests/NashaSite.Tests/e2e/documents.spec.ts` (every `/api/*` call stubbed) and the dist-test that the built `/documents/` page holds no document data.
- Test headers cite this document and its section; test names never do.

## 10. Streams and order of work

| Stream | Owns | Needs |
|---|---|---|
| Store | `Libs/NashaLib/Content/Storage/Documents/**`, registration in `ContentServices.cs` | the contract |
| API | `ContentApi.Documents.cs`, upload routes, host mapping, the area change, SWA route rules, the audit actions, OpenAPI and the generated types (the only stream that regenerates them) | the contract |
| Site | `pages/documents/**`, `components/documents/**`, `lib/document-upload.ts`, the site tests | the contract and the generated types at integration |

Order: this document, Navin's review, **the shared contract (main session)**, the three streams each writing a short document first and pausing (as for posts), then the build with tests last, then an integration agent, then a review agent for the visibility code, then the full checks and a demo server for Navin.

## 11. Navin: comments

| # | Choice | My proposal | Navin: comments |
|---|---|---|---|
| 1 | One list with no paging and no search route; the page filters by title in the browser; at most 300 documents per vessel | Yes: a boat has tens of manuals; one call is simplest and the list answer stays small | |
| 2 | Newest first, and no other sort | Yes; the title filter finds the rest | |
| 3 | The file cannot be replaced: delete the document and add it again | Yes: replacing needs a second blob, a swap and a cleanup for little gain | |
| 4 | An Editor cannot see or set the Owner audience | Yes, as for posts | |
| 5 | `Area.CrewDocuments` is removed and `Area.Documents` becomes readable by Crew, with the audience deciding | Yes: one list and one rule | |
| 6 | Records live in the existing `content` container with `type` `document` (no new container, no Bicep deploy) | Yes | |
| 7 | Audit `document.add`, `document.audience` and `document.delete` only | Yes | |
| 8 | PDF only (checked by its first bytes) | Yes; a photographed page is a PDF scan | |
