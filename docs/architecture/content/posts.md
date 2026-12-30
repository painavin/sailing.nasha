# Posts: the blog and the journal

> Feature: [Blog and journal](../../features.md#blog-and-journal).
> Last updated: 2026-12-30 (status: built; earlier: 2026-12-21 (the role order Public, Crew, Lookout, Editor, Owner; earlier: a guide may have a fixed name as its id; kind guide; PDFs in the media list; recipes have no extra fields or features; a print view is wanted). Built, in `main`: the schema (section 3) and the flow charts (section 6) were written before the code. Privacy-relevant: have a reviewer read sections 5, 7 and 8 before any post is served. There is no site rebuild for posts.

One record type, the **post**, with a `kind`: `blog`, `journal`, `recipe` and `guide`, and more kinds later. An Editor writes it in a signed-in page, saves it as a draft as often as they like, and **publishes** it for an **audience** they choose. There is **one copy** of a post: a published post is changed only by pressing **Publish** again, which saves and publishes in one step.

## 1. The design in short

- One record type, the **post**, with a `kind` (`blog`, `journal`, `recipe`, `guide`; more later) and no fields that belong to one kind.
- The example shows dates as ISO text for reading; the stored document holds them as epoch milliseconds, and enums as names (`Published`, `Public`), as everywhere in the repository ([post-storage](post-storage.md)). The API's JSON is ISO text.
- **One copy** of each post. It is a `Draft`, `Published` or `Unpublished`; a published post changes only when the Editor publishes again.
- The Editor chooses an **audience** (`public`, `crew`, `editor`, `owner`) for each post. Only Owner and Editor write.
- **Every post is read from the API and drawn in the browser**, public or not. There is no site rebuild. One call returns a page of complete posts.
- **Photos** go to the private `media` container and are shown through short-lived read links. The browser strips location and camera data when it uploads, for every post, because a post's audience can change to public later; the server does not check ([post media](post-media.md), [the rule](../logbook/photos-and-attachments.md#5-where-the-photo-location-lives-privacy)).
- **The editor is TipTap** with its standard extensions. The body is the editor's document as JSON **text that the server stores and returns without ever parsing it**. Photos and YouTube videos are nodes in that document. Readers draw it with TipTap's own `generateHTML`.
- **Five API routes** (section 5).

## 2. Words

- **Post:** one blog post, journal entry or recipe. It has **no title, summary or address of its own**: the browser works the title out of the text's first heading and the summary out of its first paragraph ([post editor, section 2](../site/post-editor.md#2-how-the-browser-works-out-the-title-and-the-summary)), and a post's page is found by its id. **Kind:** what sort of post it is.
  - `blog`: a longer text.
  - `journal`: a short note and photos.
  - `recipe`: a story or intro, then the ingredients, steps, servings and times as formatted text in the body.
- **State:** `Draft` (never published), `Published`, `Unpublished` (taken down, kept).
- **Audience:** who may read the post once it is published. A `Draft` or `Unpublished` post is only ever seen by Editor and Owner.
- **Media:** a photo uploaded to a post, tracked by the server. A video is a YouTube node in the text and has no record of its own.

## 3. The schema

### 3.1 Where each thing is stored

| Thing | Where | Notes |
|---|---|---|
| The post's text (the TipTap document as JSON text, opaque to the server), audience, cover | one document in the Cosmos `content` container, partition `/vesselId` ([storage, section 1](../common/storage.md#1-cosmos-db-svnasha-cosmos-database-nasha-1000-rus-shared-free-tier)) | The document id is `post:{postId}`; `type` is `post`. The `postId` is a ULID or a guide name ([section 3.6](#36-the-post-id-a-ulid-or-for-a-guide-a-name)). |
| Photos | the private `media` Blob container, blob name `<vesselId>/posts/<postId>/<mediaId>` ([storage, blob containers](../common/storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only)) | The server chooses the name, never the caller. Same SAS upload as note photos. |
| Videos | nowhere: a YouTube node in the text (TipTap's standard YouTube extension) | |
| The post's list of photos (file name, type, size, status) | inside the post document, owned by the server | The image node in the text holds the photo's id; a reader's page swaps in the short-lived read link for it. The alt text and caption are attributes of the node. |

### 3.2 The post document

```json
{
  "id": "post:01JF3K8Z4Q",
  "type": "post",
  "vesselId": "nasha",
  "postId": "01JF3K8Z4Q",
  "kind": "blog",
  "state": "Published",
  "body": "{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"The old pump.\"}]},{\"type\":\"image\",\"attrs\":{\"mediaId\":\"01JF3M...\",\"alt\":\"The old raw-water pump\"}}]}",
  "audience": "Public",
  "coverMediaId": "01JF3M...",
  "media": [
    {
      "mediaId": "01JF3M...",
      "status": "Ready",
      "fileName": "old-pump.jpg",
      "contentType": "image/jpeg",
      "sizeBytes": 412345,
      "width": 1600,
      "height": 1200
    }
  ],
  "createdAt": "2026-12-16T15:04:05Z", "createdBy": "<object id>",
  "updatedAt": "2026-12-16T15:20:00Z", "updatedBy": "<object id>",
  "publishedAt": "2026-12-16T15:12:00Z", "publishedBy": "<object id>"
}
```

- **`kind`** is a string checked against the list of kinds in code (section 3.4); an unknown kind is refused (400 on `kind`). The document has no other field that belongs to one kind.
- **One copy**: `body`, `audience` and `coverMediaId` sit on the document itself. `state` says whether readers can see it.
- **`media`** is the server's list of the photos uploaded to the post (section 3.3).
- **No ETag on the wire:** the last save wins (section 5.5).
- Times are UTC `DateTimeOffset`; the site shows them in the boat's time zone ([time and dates](../common/time-and-dates.md)).
- Who is the author: `createdBy`, the person's object id; the site shows their display name (author bios are not built).

### 3.3 The media item (photos only)

| Field | Rule |
|---|---|
| `status` | `Pending` from the upload request until `complete` has checked the file; then `Ready`. |
| `contentType` | `image/jpeg` or `image/webp`, or `application/pdf` (a PDF for the `file` block, [post media, section 7](post-media.md#7-pdfs-on-posts-2026-12-21)), checked by the file's first bytes, as in [photos and attachments, section 3](../logbook/photos-and-attachments.md#3-the-rules-for-attachments). |
| `fileName`, `sizeBytes`, `width`, `height` | Set by the server from the upload and the file. |

- **The image node holds `mediaId`** and TipTap's own `alt`, `title`, `width`, `height` and `textAlign`; the server does not look inside the body.
- **A video is a YouTube address on its own line** in the text; the renderer embeds it from `youtube-nocookie.com`, loaded when pressed. The server never fetches the address.
- **The client never sends the media list.** The server owns it. Photos nothing refers to any more stay in private storage until the post is deleted (their blobs go with it, by prefix).

### 3.4 Kinds, and adding one

The kinds are a list in `Libs/NashaLib/Content/`: `blog`, `journal`, `recipe`, `guide`. The kinds differ only in the page that draws them:

| Kind | Page on the site |
|---|---|
| `blog` | the post page |
| `journal` | the post page |
| `recipe` | the post page |
| `guide` | the sheet page of the [Captain's Locker](../site/locker.md) (`/locker/guide/?id=`); the Journal never lists it (`excludeKind`, [post API](post-api.md)) |

- **A post's media list holds photos and PDFs.** A PDF is uploaded through the same two routes as a photo ([post media](post-media.md)) and shown by the `file` block ([post blocks](post-blocks.md)); it is never the cover.

- **No field belongs to a kind**. A recipe's servings, times and ingredients are text in the body, written by the Editor, for example a `## Ingredients` heading and a list.
- **Adding a kind** is one name in the list and a page template only if it needs a look of its own. The stored document, the routes, the audience rules, the publish flow and the rebuild do not change.

### 3.5 The states

```mermaid
stateDiagram-v2
    [*] --> Draft: create
    Draft --> Draft: save (autosave)
    Draft --> Published: publish (saves first)
    Published --> Published: publish again (saves first, may change the audience)
    Published --> Unpublished: unpublish (readers lose it)
    Unpublished --> Published: publish
    Unpublished --> Unpublished: save
    Draft --> [*]: delete
    Unpublished --> [*]: delete
```

A `Published` post cannot be saved on its own (only Publish changes it) and cannot be deleted: unpublish it first, so a live page never disappears by one click.

### 3.6 The post id: a ULID, or for a guide a name

- **Every post has a ULID** made by the browser (26 upper-case Crockford base32 characters), except a post of kind `guide`, which may instead have a **guide name** chosen by a person: lower-case letters and digits with single hyphens between them (`^[a-z0-9]+(-[a-z0-9]+)*$`), 3 to 40 characters, for example `sailing-with-us`, `float-plan`, `emergency-information` (Navin, 2026-12-21). It makes `/locker/guide/?id=sailing-with-us` a link that never changes, for example from the Our Story page. Why: a guide is linked from other pages, and a ULID cannot be typed or remembered. Rejected: a slug field beside the id (a second key to keep in step); names for every kind (only guides are linked by hand).
- **A guide name can never look like a ULID.** A ULID is 26 upper-case characters and a name has no upper-case letter, so the two sets are disjoint (`PostRules.IsUlid`, `PostRules.IsGuideName`).
- **A name is allowed on a `guide` only.** The API refuses it for any other kind on the create and on every later save (`PostRules.CheckIdForKind`, a 400 keyed `postId`), so a named guide cannot be turned into a blog post.
- **The name is the key and is fixed.** There is no rename. A create over a name that is already taken is refused with a 409 and never overwrites, in every store ([post API, section 8.1](post-api.md#81-error-mapping)).
- **Nothing changes in who may read it.** A guessable name gives no access: a Draft, Unpublished or above-ceiling guide is a 404 for a caller who may not read it, exactly as for a ULID ([section 5.2](#52-reading-any-caller-the-answer-depends-on-who-asks)).
- **Where else the id is used** (all safe for the lower-case-and-hyphen form): the Cosmos document id `post:{postId}` (no `/ \ ? #`), the blob folder `<vesselId>/posts/<postId>/` (`MediaBlobNames` accepts a ULID or a guide name there; the photo id stays letters and digits), the paging cursor (an ordinal tie-break on the id, the same in every store), and the SQLite and in-memory stores (plain text keys). The visit paths and the Static Web Apps routes carry no id (it is in the query string).

## 4. Who may do what

**Roles** are the Entra app roles ([security](../common/security.md#1-roles-and-visibility-by-area-and-role)): the order is Public, Crew, Lookout, Editor, Owner and each includes the ones before it. There is no `lookout` audience: a Lookout reads what Crew reads.

### 4.1 Managing posts (the drafts, the editor, publishing)

| Action | Roles |
|---|---|
| List, read, create, save, upload photos, publish, unpublish, delete a post | **Editor, Owner** |
| Anything above | Crew, Lookout, Guest, anonymous: **403 or 401, and the post is not revealed** |

### 4.2 Reading published posts

The audience is the **lowest** role that may read the published post.

| Audience | Anonymous / Guest | Crew | Lookout | Editor | Owner |
|---|:-:|:-:|:-:|:-:|:-:|
| `public` | yes | yes | yes | yes | yes |
| `crew` | no | yes | yes | yes | yes |
| `editor` | no | no | no | yes | yes |
| `owner` | no | no | no | no | yes |

- A post the caller may not read is answered **404**, never 403, so its existence is not revealed.
- A **draft** or an unpublished post is in a reading answer only for Editor and Owner who ask with `state=` (section 5.2).
- Every post is read from the API: anonymous callers get `public` posts, signed-in callers get what their role reaches. The API sends the stored body text as it is and the browser draws it ([section 7](#7-the-body-and-safety)).

## 5. The API

Five routes (the contract is `Libs/NashaApi/Content/ContentContracts.cs`; the vessel is in the path, as for the logbook), each declaring its area; hosts stay thin ([architecture](../architecture.md)). Routes 2 to 5 check Editor or Owner; route 1 checks the audience against the caller's roles.

### 5.1 The five routes

| # | Route | Who | What it does |
|---|---|---|---|
| 1 | `GET /api/vessels/{vesselId}/journal?kind=&cursor=&limit=&postId=&state=` | any caller | **All reading** (section 5.2). |
| 2 | `PUT /api/vessels/{vesselId}/posts/{postId}` | Editor, Owner | **Create, save, publish and unpublish** (section 5.1.1). |
| 3 | `DELETE /api/vessels/{vesselId}/posts/{postId}` | Editor, Owner | Deletes a `Draft` or `Unpublished` post, its photos and their blobs. Refused (409) while `Published`. |
| 4 | `POST /api/vessels/{vesselId}/posts/{postId}/media` | Editor, Owner | Asks to upload a photo (name, type, size): adds a `Pending` media item and returns a write-only SAS for the server-chosen blob. |
| 5 | `POST /api/vessels/{vesselId}/posts/{postId}/media/{mediaId}/complete` | Editor, Owner | Checks the blob (exists, size, first bytes) and makes it `Ready`; otherwise deletes the blob and the item. |

Everything else (publish, unpublish, the editor's list, one post) is a case of these five.

#### 5.1.1 The `PUT`

- **The id is made by the browser** (a ULID, or a guide name typed by the person making a guide: [section 3.6](#36-the-post-id-a-ulid-or-for-a-guide-a-name)). The first save of a post says `Create: true` and makes it (201); every later save updates it (200). The vessel comes from the path and must be one the server knows, never from the body.
- **The body is the whole post:** `kind`, `body`, `audience`, `coverMediaId` and the wanted `state`. The media list is not sent.
- **The `state` in the body says what the Editor wants:**

| Post is now | Body says | Result |
|---|---|---|
| (new) or `Draft` | `Draft` | Saved (autosave). No publish checks. |
| `Draft`, `Unpublished` or `Published` | `Published` | **Publish:** the publish checks run (section 5.3). This is also how a published post is edited, and how its audience changes. |
| `Published` | `Unpublished` | Taken down; readers stop seeing it at once. |
| `Unpublished` | `Unpublished` or `Draft` | Saved. |
| `Published` | `Draft` | Refused (409): unpublish it first. |

- **`Create: true` in the body** marks the first save of a post the browser has just made; the id must not exist yet (else 409). Every later save is an update, and an update of an id that does not exist is a 404, so a deleted post cannot come back from a late autosave.
- A published post has **no autosave**: the editor sends a `PUT` with `Published` only when the Editor presses Publish.

### 5.2 Reading (any caller; the answer depends on who asks)

Every published post is read here, public or not. The answer carries the stored body text exactly as it was saved (the editor's JSON, never HTML); the browser draws it ([section 7](#7-the-body-and-safety)).

| Parameter | Meaning |
|---|---|
| `kind` | Only this kind. |
| `postId` | One post (the same complete post as an item of the list, for a direct link `/journal/post/?id=`). **Editor and Owner get it in any state; everyone else only a `Published` post their role may read. Anything else is a 404, never a 403.** |
| `cursor`, `limit` | Paging: `limit` default 10, at most 20. |
| `state` | **Editor and Owner only** (anyone else gets 403): `Draft`, `Unpublished` or `All`, to read posts that are not published, for the editor's list and for editing. Without it only `Published` posts are returned. |

- **One page of complete posts**, newest first (by `publishedAt`; by `updatedAt` for the unpublished). Each post carries **everything needed to draw it**: kind, audience, state, times, the whole body text, and its media list with a read link for every photo. The answer carries `nextCursor` (opaque; absent on the last page). Anonymous gets `public` only.
- **Public answers are cacheable** (`Cache-Control: public` with a short lifetime); an answer for a caller who is signed in is `private, no-store`, so a crew answer is never cached for anyone else.
- **One call draws a page.** A page of posts is never followed by more calls to fill in bodies or photos. With 200 public posts the site asks for the first 10 and, as the reader scrolls, asks again with `nextCursor` (lazy loading, not a page-number list, so a new post never shifts the pages). The island asks for the next page when the reader nears the end of the list.
- **Photos:** the browser loads each photo straight from the private `media` container with the read link (read-only, short-lived; anonymous callers get links only for photos of `public` posts). The expiry is rounded to the next half hour so the same photo has the same address within the window and the browser can cache it. The site's content security policy already allows the media container for images. No photo goes through the Functions app.

### 5.3 What publish checks

1. The caller is Editor or Owner, and the vessel is real (`nasha`).
2. The body text is not empty (a heading at the top is the editor's check, [post editor](../site/post-editor.md#2-how-the-browser-works-out-the-title-and-the-summary)).
3. The cover photo, when set, is a `Ready` photo in the post's media list.
4. The audience is one of the four.
5. The body is under the size limit. **The server never parses, validates or looks inside the body.**

An unknown or failing check is a `Result` failure with a field name; never a thrown exception.

### 5.4 Audit

Written to the audit log ([storage](../common/storage.md)): `post.publish` (a `PUT` that makes or keeps the post `Published`, with the audience, and the previous audience when it changed), `post.unpublish`, `post.delete`. Saves of a `Draft` are **not** audited (autosave would flood the log); the post's own `updatedBy` and `updatedAt` say who last saved.

### 5.5 Concurrency: the last save wins

There is one writer at a time in practice, so the API has **no ETag, no `If-Match` and no 412** (settings' ETag, which the page and the save computed two ways, is not repeated here). Two saves of the same post: the later one wins. The two cases that still need care are handled inside the server:

1. **Saving a post never touches the photo list and a photo upload never touches the text.** `IPostStore.UpdateAsync` reads the post, applies one change (the editor's fields, or one media item), and writes it with the database's own conditional write; if another write landed in between it re-reads and applies the change again (at most three tries, then `Error.Busy`, 409). So a save cannot undo an upload that finished a moment earlier.
2. **The editor sends its calls one at a time** (autosave, upload start, upload complete, publish) through one queue, newest save last, so an older autosave cannot arrive after a newer one.

What the tests must prove (written at the end): a save does not undo a photo added concurrently, and an upload does not undo a concurrent save; a save of an id that does not exist is 404; a create over an existing id is 409; the last of two saves wins.

### 5.6 What the photo upload reuses

Posts reuse the logbook's photo upload; they do not copy it.

| Reused as it is | Where |
|---|---|
| `IMediaStore` (upload and read links, blob info, first bytes, delete by name or prefix; Blob, Local and in-memory) and `MediaOptions` (link lifetimes, photo size limit) | `Libs/NashaLib/Common/Media/` (moved there from `Logbook/Media/`) |
| The browser pipeline: shrink and re-encode (`photo.ts`, `photo-codec.ts`), block upload with retry and resume (`media-upload.ts`, `media-transfer.ts`), `read-link.ts` | `Webs/NashaSite/src/components/logbook/attach/` |
| `preparePhoto` with its default `strip` mode | `photo.ts` |

- **Not reused:** the logbook media routes (blob names, the Money area, capture data, PDF and links belong to notes) and `AttachPanel.tsx` (the note's Attach menu). Posts have routes 4 and 5 and a photo button in the editor that inserts an image node.
- **Never used by posts:** `NOTE_PHOTO_METADATA = 'keep'`, the note-photo switch that keeps location. The existing test that fails when another file uses it stays.
- **The shared parts move out of Logbook.** The size and first-bytes checks of `LogbookApi.Media.cs`, `IMediaStore` and `MediaOptions` go to a neutral place (`Libs/NashaLib/Common/Media/`), so Content does not depend on Logbook. The same change updates every logbook caller; the logbook behaves exactly as before.

## 6. Flow charts

### 6.1 Writing, saving and publishing

```mermaid
sequenceDiagram
    autonumber
    actor Ed as Editor
    participant UI as Editor page (browser)
    participant API as NashaApi (Content)
    participant DB as Cosmos content
    participant BL as Blob media

    Ed->>UI: open the editor, write text, choose kind and audience
    loop autosave every few seconds (a published post has none)
        UI->>API: PUT the whole post with state Draft (Create true the first time)
        API->>API: role check (Editor or Owner)
        API->>DB: update the post (the store retries a concurrent write itself)
        API-->>UI: saved
    end
    Ed->>UI: add a photo
    UI->>UI: shrink and re-encode the photo in the browser (location and metadata dropped)
    UI->>API: request upload (name, type, size)
    API->>DB: media item Pending
    API-->>UI: write-only SAS for the server-chosen blob
    UI->>BL: upload the blocks
    UI->>API: complete
    API->>BL: size and first bytes right?
    API->>DB: media item Ready (or delete the blob and the item)
    Ed->>UI: press Publish
    UI->>API: PUT the whole post with state Published
    API->>API: validate (section 5.3)
    alt a check fails
        API-->>UI: 400 with the field name
    else all pass
        API->>DB: save the post, state = Published
        API->>DB: audit post.publish
        API-->>UI: Published: readers see it at once
    end
```

### 6.2 Reading: who gets which post

```mermaid
flowchart TD
    A["A reader opens the Journal or a post"] --> B["The page (one static shell, no post content) loads"]
    B --> C["The island calls GET /api/journal, with the sign-in when there is one"]
    C --> E["API: post in state Published? audience at or below the caller's role (anonymous counts as public only)?"]
    E -- "no to any" --> H["Left out of a list; 404 for one post: nothing about it is revealed"]
    E -- "yes" --> G["API answers the stored body text and the media list. Public: cacheable. Signed in: private, no-store"]
    G --> R["The island draws the body with TipTap's generateHTML; each photo uses a short-lived read link"]
```

### 6.3 A photo

```mermaid
flowchart TD
    A["Editor picks a photo"] --> B["Browser decodes it, shrinks it and re-encodes it as the existing Attach pipeline does: location and metadata are dropped"]
    B --> C{"Decoded?"}
    C -- no --> NoDecode["Refuse in plain words; nothing uploaded"]
    C -- yes --> D["API: media item Pending, SAS for posts/postId/mediaId"]
    D --> E["Browser uploads the blocks straight to storage"]
    E --> F["API complete: blob exists? size matches? first bytes JPEG or WebP?"]
    F -- "any no" --> G["Delete the blob and the item; tell the Editor why"]
    F -- "all yes" --> H["Media item Ready; the Editor puts it in the text"]
    H --> I["The editor inserts an image node holding the media id"]
    I --> J["Reader opens the post: the API checks the audience and hands out a short-lived read link per photo"]
```

### 6.4 What the editor page shows

```mermaid
flowchart LR
    L["List: all posts, state, audience, unpublished changes"] --> N["New post: kind, then the editor"]
    L --> O["Open a post"]
    O --> ED["Editor: one page of text with photos, audience, Save status"]
    ED -->|Publish| P["Confirm the audience, especially public"]
    P --> R["Published: link to the post"]
    ED -->|Unpublish| U["Taken down"]
```

## 7. The body and safety

- The body is the editor's document as JSON text. **The server stores and returns it as one string and never parses it**, so there is no server-side Markdown, JSON or HTML handling at all.
- Readers draw it with TipTap's own `generateHTML`, built from the same extension list as the editor. Only nodes and marks in that schema are drawn; anything else is dropped. Links are `https` only. The photo's image node holds a media id, and the reader's page swaps in the photo's short-lived read link from the media list that came in the same answer.
- The editor, not the server, offers only photos that finished uploading.
- Only Editor and Owner can write, so the body is trusted content; it is still drawn only through the schema.

## 8. Privacy

- **Nothing non-public reaches an anonymous caller.** The audience check runs on the server for every list, post and photo link; a post above the caller's role is a 404.
- **A public photo carries no location**: the browser's upload pipeline re-encodes and drops location and metadata before a post photo is stored, whatever the audience, because the audience can change to public later. There is no build step to do it.
- **A post is never public by accident:** a new post's audience starts at `owner`; choosing `public` shows a confirmation naming the audience.
- **Location in the text is the Editor's responsibility**, and the public delay applies to what a post says about where the boat is. The rule that holds a post until the boat has left a place needs the timer and is **not built** (section 10); until then, writing a place into a public post is a deliberate act.
- The editor page and every management route are Editor and Owner only, checked on the server.

## 9. Limits (this document owns them)

| Value | Limit |
|---|---|
| Body | 200,000 characters of the editor's JSON text. `StorageJson` keeps non-ASCII as UTF-8 (`UnsafeRelaxedJsonEscaping`), so the worst character is a control character at six bytes escaped: 200,000 of them is 1.2 MB, safely under Cosmos's 2 MB item (a unit test checks 1.5 MB) |
| Posts per page | 10 by default, 20 at most |
| Photos per post | 100 |
| Photo size | the same limit as note photos ([photos and attachments](../logbook/photos-and-attachments.md#3-the-rules-for-attachments)) |
| The whole post document | under Cosmos's 2 MB item limit (the body limit makes this safe) |
| Photo read link | up to 30 minutes (expiry rounded to the next half hour) |

## 10. Not built (this round)

A print view for a post. Timers (scheduled posts and **hold until departure**), email sign-up, categories, tags, series, author bios, search, an uploaded video, revision history, comments. Also not built: **search engine indexing and social link previews** for public posts (not wanted), and an RSS feed. Each is added by its own change, without changing the data; `kind` and the audience do not need to change for it.

## 11. Code

```text
Libs/NashaLib/Content/            post records, IPostStore, Cosmos and in-memory stores
Libs/NashaApi/Content/            the routes of section 5
Webs/NashaSite/src/               the editor page, the Journal index and post pages (one static shell, the content comes from the API), the TipTap editor and reader
```

## 12. Where the tests go

All tests live under `Tests/`, in the folder that mirrors the code, never beside it ([code layout](../../guides/code-layout.md)). Tests are written last, after the code compiles. Each test file cites this document and its section in its header's `Reference` block, never in a test name.

| Code | Tests |
|---|---|
| `Libs/NashaLib/Content/` (records, kinds) | `Tests/NashaLib.Tests/Content/` |
| the post stores (Cosmos, in-memory, local) | `Tests/NashaLib.Tests/Content/Storage/` with one shared `PostStoreContract.cs` that every store passes, as `MediaStoreContract.cs` does for media |
| `Libs/NashaApi/Content/` (the five routes) | `Tests/NashaLib.Tests/Content/`: `ContentApiFixture.cs`, `ContentApiFacts.cs` (one partial file per concern, as the logbook does: `.Concurrency.cs`, `.Publish.cs`, `.Reading.cs`, `.Media.cs`), and `ContentApiRoleFacts.cs` (a role outside the list cannot read or edit, per route) |
| the shared media code moved to `Libs/NashaLib/Common/Media/` | `Tests/NashaLib.Tests/Common/Media/`; the logbook media tests that cover moved code move with it, and the logbook's own stay in `Logbook/Media/` |
| `Webs/NashaSite/src/` (editor page, Journal index and post pages, the TipTap editor and reader, the post upload button) | `Tests/NashaSite.Tests/unit/`, mirroring the `src` path (`unit/components/journal/`, `unit/lib/`) |
| the pages and their API stubs | `Tests/NashaSite.Tests/e2e/` (`journal.spec.ts`, `journal-editor.spec.ts`), with every `/api/*` call stubbed |
| a rule every built page must follow | `Tests/NashaSite.Tests/dist-tests/` |
| the guard that no other file uses `NOTE_PHOTO_METADATA = 'keep'` | stays where it is |

The tests that must exist are listed in the sections that own them: the concurrency facts in [5.5](#55-concurrency-the-last-save-wins), and a role-outside-the-list fact for each of routes 2 to 5.
