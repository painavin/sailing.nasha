# Post storage

> Feature: [Blog and journal](../../features.md#blog-and-journal).
> Last updated: 2026-12-30 (docs review: the site's address `www.svnasha.com`, closed item numbers removed, links and statuses corrected). Earlier: 2026-12-16 (no title, summary or slug field; the body is TipTap's JSON kept as one opaque text). Built (tests in Tests/NashaLib.Tests/Content/Storage/); the live Cosmos run is not written. How a post is stored, listed and changed: the contract is `IPostStore` ([posts, section 3 and 5.5](posts.md#55-concurrency-the-last-save-wins)); the routes, the slug and the publish checks are [post-api](post-api.md). Privacy-relevant: the audience filter of section 4 runs inside the query, so a reviewer should read sections 3 and 4.

## 1. What is built

| Piece | File (under `Libs/NashaLib/Content/`) | Used by |
|---|---|---|
| `IPostStore`, `Post`, `PostStoreErrors`, `PostBlobNames` | already written (the shared contract; not changed here) | the API |
| `CosmosPostStore` (all the store logic) | `Storage/Cosmos/CosmosPostStore.cs` | Test and Prod, and Local with `Sqlite` |
| `IPostDocuments` (the few raw operations the store needs: read with its internal version, create, conditional replace, delete, query) | `Storage/PostDocuments.cs` | `CosmosPostStore` |
| `CosmosPostContainer` (`IPostDocuments` over the Cosmos SDK stream API) | `Storage/Cosmos/CosmosPostContainer.cs` | Test and Prod |
| `SqlitePostDocuments` (`IPostDocuments` over the local SQLite file) | `Storage/Sqlite/SqlitePostDocuments.cs` | Local with `Nasha:Storage:Provider` = `Sqlite` |
| `InMemoryPostStore` | `Storage/InMemory/InMemoryPostStore.cs` | Local default, and tests |
| `PostDocumentMapping` (post to JSON and back, document id, the `sortAt` field) | `Storage/PostDocumentMapping.cs` | both Cosmos and SQLite |
| `PostCursor` (build and read the page cursor) | `Storage/PostCursor.cs` | all three stores, and the API to refuse a bad cursor |
| `PostListing` (filter, order and page a list of posts in memory) | `Storage/PostListing.cs` | `InMemoryPostStore` and `SqlitePostDocuments` |
| `ContentServices.AddNashaContent` (the registration and the provider choice) | `ContentServices.cs` | `AddNashaApi` (one line) |

This mirrors the logbook: one store class over a small raw seam (`ILogbookDocuments` there, `IPostDocuments` here), so the Cosmos store and the SQLite stand-in run the same logic and only the raw operations differ ([storage README](../../../Libs/NashaLib/Common/Storage/README.md)). `ILogbookDocuments` is not reused: it is internal to the Logbook folder and its queries are the logbook's, and Content must not depend on Logbook.

## 2. The Cosmos document

One document per post in the `content` container, partition key `/vesselId`, document id `post:{postId}`, `type` `post` ([storage, section 1](../common/storage.md#1-cosmos-db-svnasha-cosmos-database-nasha-1000-rus-shared-free-tier)). The post document is the `Post` record's own JSON, written by System.Text.Json with the logbook's options (`StorageJson`: camelCase, dates as UTC epoch milliseconds) and **enums as names**.

```json
{
  "id": "post:01JF3K8Z4QXR7T2M9V5WB6NHPD",
  "type": "post",
  "postId": "01JF3K8Z4QXR7T2M9V5WB6NHPD",
  "vesselId": "nasha",
  "kind": "blog",
  "state": "Published",
  "body": "{\"type\":\"doc\",\"content\":[{\"type\":\"image\",\"attrs\":{\"mediaId\":\"01JF3M8A1B2C3D4E5F6G7H8J9K\",\"alt\":\"The old pump\"}}]}",
  "audience": "Public",
  "coverMediaId": "01JF3M8A1B2C3D4E5F6G7H8J9K",
  "media": [
    {
      "mediaId": "01JF3M8A1B2C3D4E5F6G7H8J9K",
      "status": "Ready",
      "fileName": "old-pump.jpg",
      "contentType": "image/jpeg",
      "sizeBytes": 412345,
      "width": 1600,
      "height": 1200
    }
  ],
  "createdAt": 1797174245000,
  "createdBy": "7d1c2e9a-0000-0000-0000-000000000000",
  "updatedAt": 1797175200000,
  "updatedBy": "7d1c2e9a-0000-0000-0000-000000000000",
  "publishedAt": 1797174720000,
  "publishedBy": "7d1c2e9a-0000-0000-0000-000000000000",
  "sortAt": 1797174720000,
  "_etag": "\"00000000-0000-0000-8c1f-5a3e2b9d01da\""
}
```

- **Envelope:** `id`, `type` and `postId` (the record's id under its own name, as the logbook does); everything else is the record's field. A record field that collides with the envelope is a bug and throws.
- **`sortAt` is the one field the store adds.** It is `publishedAt` for a `Published` post and `updatedAt` for any other, written on every create and replace, and dropped when the document is read back. It exists because Cosmos can order only by a stored property, and the list order of [posts, section 5.2](posts.md#52-reading-any-caller-the-answer-depends-on-who-asks) changes with the state. A `Published` post with no `publishedAt` is refused (a bug in the caller).
- **`media`** is the list, inside the document ([posts, section 3.3](posts.md#33-the-media-item-photos-only)); a write replaces the document whole, and `UpdateAsync` (section 5.2) is what keeps a save from undoing an upload.
- **Dates are epoch milliseconds, not the ISO text of the example in [posts, section 3.2](posts.md#32-the-post-document).** Every stored date in this repository is milliseconds (`StorageJson` refuses text), so a date is never read two ways. The API's JSON is a separate thing and stays ISO.
- `_etag`, `_rid`, `_ts` and the other `_` properties are Cosmos's; they are read and never written, and the mapping skips them.
- **A valid id** is 1 to 100 characters with no `/ \ ? #`, no `:` and no spaces or control characters (Cosmos refuses the first four, `:` is the envelope's separator). A browser ULID passes. Any other id is a Validation error from the store, and the API refuses it first.
- The whole document stays under Cosmos's 2 MB item limit; the body limit of [posts, section 9](posts.md#9-limits-this-document-owns-them) (200,000 characters) keeps it well under that. The `body` is opaque text to the store, as to the API. Checked 2026-12-16: `StorageJson` uses relaxed escaping, so non-ASCII stays UTF-8 (at most 3 bytes a character), a quote costs 2 bytes and the worst character, a control character, 6 bytes: 200,000 of them are 1.2 MB. `PostDocumentFacts` proves it for four worst characters (under 1.5 MB). The store adds no size check of its own.

## 3. Last write wins, and the internal version

There is **no ETag, no `If-Match` and no 412** anywhere in the API or in `IPostStore` ([posts, section 5.5](posts.md#55-concurrency-the-last-save-wins)): the later of two saves wins. `StoredPost` is gone; the store returns `Post`.

The store still needs one thing inside: a save must never undo a photo upload that finished a moment earlier (and the reverse). So `UpdateAsync` is read, change, **conditional write**, and the version it uses never leaves the store.

| Store | The internal version | Changes |
|---|---|---|
| Cosmos | the document's own `_etag`, sent back as `IfMatchEtag` on the write | on every write, by Cosmos |
| SQLite (local) | a new random value in the row | on every write |
| In memory | none: read, change and write happen under one lock, so there is no race to detect | |

- It lives only between `IPostDocuments` (`StoredDocument(Body, Version)`) and `CosmosPostStore`. It is never put on a `Post`, never returned by the store, never sent by the API.
- A write is one conditional call (Cosmos `IfMatchEtag`, SQLite `UPDATE ... WHERE version = @read`, memory under one lock). There is no read-compare-write in our code.
- A create is the SDK's create call (409 if the id exists, `INSERT ... ON CONFLICT DO NOTHING` in SQLite), so it never overwrites.

## 4. Listing

### 4.1 What the query asks

`PostQuery` ([`IPostStore.cs`](../../../Libs/NashaLib/Content/IPostStore.cs)) is turned into one query, in this order:

| Part | Rule |
|---|---|
| Vessel | the partition key, never a filter in the text |
| Type | `c.type = 'post'` (the container will hold pages and series later) |
| Kind | `c.kind = @kind`, only when given |
| States | for each state asked for: a `Published` post only when `c.audience` is **in the names at or below the ceiling** (`Public`, `Crew`, `Editor`, `Owner`, cut at `Ceiling`); a `Draft` or `Unpublished` post whenever its state is asked for |
| Post id | `c.postId = @postId` when `PostQuery.PostId` is given (the editor opening one post). **A query with a `PostId` ignores `States` and `Ceiling`**: it returns that post in any state and audience, so the API sets it for Editor and Owner only and checks the role first. |
| Cursor | `c.sortAt < @t OR (c.sortAt = @t AND c.postId < @p)` |
| Order | `ORDER BY c.sortAt DESC, c.postId DESC`, newest first, ties by `postId` |
| Size | `TOP limit + 1` (the extra one only tells whether there is a next page) |

- **The audience filter is in the query**, not applied after paging, so a page is never short because posts above the caller were dropped and a post above the ceiling never leaves the database. It uses a list of audience **names** because the stored value is the enum's name (a name compares as text, not by its number).
- **The ceiling never applies to `Draft` or `Unpublished`.** Whether the caller may ask for those states is the API's check (Editor and Owner); the store returns what it is asked for.
- An empty `States` list, a `Limit` below 1, or a cursor that does not read is a bug in the caller: the store throws `ArgumentException` (the API refuses a bad cursor first with `PostCursor.TryRead`, a 400 on `cursor`).
- Every value is a parameter and the clauses are fixed text chosen by the query's shape, so nothing a caller sends can change the query (as in `CosmosLogbookContainer`).
- The in-memory and SQLite stores read the vessel's posts and run `PostListing`, which has the same filter, order and cursor rules; the shared contract test (section 9) runs the same cases against all three, so the three cannot drift.

### 4.2 The cursor

An opaque text the API passes through unchanged. It holds where the last post of the page sorted: its `sortAt` and its `postId`.

```text
base64url( {"v":1,"t":1797174720000,"p":"01JF3K8Z4QXR7T2M9V5WB6NHPD"} )
```

- `v` is the format version (an unknown one is refused, so the format can change), `t` is the `sortAt` in milliseconds, `p` the `postId`.
- It is a **keyset**, not an offset: the next page is "everything that sorts after this post". So a post created, published or deleted meanwhile moves nothing: the new post is at the top, and a reader who scrolls down never sees a page shift or a post twice because of it.
- It is **not signed**. It carries nothing the caller has not already read, and a forged one can only move the starting point: the ceiling and the states are in the query every time, so it cannot reach a post the caller may not read.
- It is not tied to the query. A cursor used with another kind or state list is still a valid position in the same order.

```mermaid
flowchart TD
    A["ListAsync with a query, After may be empty"] --> B{"After given?"}
    B -- "no" --> C["No position filter: start at the newest"]
    B -- "yes" --> D["PostCursor.TryRead: base64url, JSON, version 1, t and p present"]
    D -- "not readable" --> E["ArgumentException - a bug, the API checked it first and answered 400 on cursor"]
    D -- "readable" --> F["Position filter: sortAt below t, or sortAt equal t and postId below p"]
    C --> G["Run the query: type, kind, states and audience names, order by sortAt then postId, both descending, top limit plus 1"]
    F --> G
    G --> H{"More than limit rows?"}
    H -- "no" --> I["Items = all rows, NextCursor = null"]
    H -- "yes" --> J["Items = the first limit rows, NextCursor = PostCursor.Build of the last item's sortAt and postId"]
    I --> K["PostPage"]
    J --> K
```

### 4.3 A post that changes state between two pages

The cursor remembers a position in the order, not a post, so each case is settled by where the post sorts now.

```mermaid
flowchart TD
    A["Reader has page 1 and its cursor, then a post changes before asking for page 2"] --> B{"What happened to it?"}
    B -- "A new post is published or created" --> C["Sorts above the cursor: not on page 2. It shows at the top of the next first page, nothing shifts"]
    B -- "An unseen post is unpublished or deleted" --> D["It no longer matches: page 2 simply lacks it"]
    B -- "A post of page 1 is saved again and now sorts below the cursor" --> E["It can appear a second time on page 2: the site keeps the first one, by postId"]
    B -- "An unseen post moves above the cursor, for example published again with a new publishedAt" --> F["Skipped by this scroll, it is at the top of the next first page"]
    B -- "A post's audience rises above the caller's ceiling" --> G["Left out of page 2 by the query: never shown"]
```

- Publishing a post sets its `publishedAt` (the API's rule), so a published-again post moves to the top: the only way a post jumps across the cursor is to the top, where a new first page picks it up.
- The one visible effect is the repeat in the third row. It is cheap to handle (the page of the site de-duplicates by `postId`) and the alternative, a snapshot of the list, costs a stored snapshot for a rare case. **Navin: comment 1.**
- A cursor never expires: it is only a position.

## 5. Writes

### 5.1 Create

```mermaid
flowchart TD
    A["CreateAsync with a Post"] --> B["Check the id is valid: PostDocumentMapping.IsValidId"]
    B -- "invalid" --> Bad["Result: Validation error, nothing written"]
    B -- "valid" --> C["Map to the document: envelope, enums as names, sortAt"]
    C --> D["Cosmos: CreateItemStream in the vessel partition"]
    D --> E{"Status"}
    E -- "201 created" --> F["Result: the Post as stored"]
    E -- "409 the id exists" --> G["Result: PostStoreErrors.AlreadyExists - the stored post is not touched"]
    E -- "anything else" --> H["Throw: CosmosException - fail loudly, never swallowed"]
```

### 5.2 Update: read, change, conditional write, retry

`UpdateAsync(vesselId, postId, change)` is how every save, publish and photo change happens. `change` is the caller's function from the post as stored to the post to store (the editor's fields, or one media item added or marked `Ready`).

```mermaid
flowchart TD
    A["UpdateAsync: tries = 0"] --> B["Read the document and its internal version"]
    B --> C{"Found?"}
    C -- "no" --> Gone["Result: NotFound"]
    C -- "yes" --> D["Apply change to the stored post"]
    D --> E{"change returned a failure?"}
    E -- "yes" --> E1["Return that failure as it is - nothing is written"]
    E -- "no" --> F["Map to the document, sortAt from state and times"]
    F --> G["ONE conditional write: replace only if the stored version is the one just read"]
    G --> H{"Status"}
    H -- "200" --> I["Result: Ok, the new Post"]
    H -- "412 another write landed in between" --> J{"tries = 3?"}
    J -- "yes" --> K["Result: PostStoreErrors.Busy - the API answers 409, the editor tries again"]
    J -- "no" --> L["tries + 1, read again so change sees the newer post"]
    L --> B
    H -- "404 deleted meanwhile" --> Gone
    H -- "anything else" --> M["Throw: fail loudly"]
```

```mermaid
sequenceDiagram
    autonumber
    participant UP as Upload complete (route 5)
    participant SV as Save (route 2)
    participant S as CosmosPostStore
    participant C as Cosmos content container

    SV->>S: UpdateAsync(change = the editor's fields)
    UP->>S: UpdateAsync(change = media item Ready)
    S->>C: read (version v1) for the save
    S->>C: read (version v1) for the upload
    S->>C: replace if version v1 (the upload's) - 200, version v2
    S->>C: replace if version v1 (the save's) - 412, nothing written
    S->>C: read again (version v2, with the new photo)
    S->>C: replace if version v2 (the save's, change applied to v2) - 200
    Note over S,C: the save keeps the photo and the upload keeps the text; the order does not matter
```

- A failure returned by `change` (for example the publish checks) is returned unchanged and **nothing is written**; the store never turns it into an exception.
- `change` may run up to three times, so it must have no effect outside the post it is given (the API's functions only build the new post).
- **Replace never creates:** a post that is gone is `NotFound`.
- `Post.PostId` and `Post.VesselId` of the result must equal the ones asked for (a bug otherwise: `InvalidOperationException`).

### 5.3 Delete

```mermaid
flowchart TD
    A["DeleteAsync with vesselId, postId"] --> B["DeleteItemStream, no condition"]
    B --> C{"Status"}
    C -- "204 deleted" --> D["Result: Ok"]
    C -- "404" --> E["Result: NotFound"]
    C -- "anything else" --> F["Throw: fail loudly"]
```

- The store deletes **the document only**. Removing the photos' blobs, and refusing to delete a `Published` post (409), are the API's ([posts, section 5.1](posts.md#51-the-five-routes)); the API deletes the blobs only after this delete has succeeded, so a failed delete never loses a photo.

### 5.4 Get

`GetAsync` is one point read (id and partition): null when the document is not there, otherwise the `Post` (the version is not returned). It reads every state; whether the caller may see it is the API's check.

## 6. The provider choice

```mermaid
flowchart TD
    A["AddNashaApi calls AddNashaStorage, then AddNashaContent"] --> B{"Nasha:Environment"}
    B -- "Local" --> C{"Nasha:Storage:Provider"}
    C -- "unset or Memory" --> D["InMemoryPostStore"]
    C -- "Sqlite" --> E["CosmosPostStore over SqlitePostDocuments (the same SqliteDatabase file as the logbook)"]
    C -- "any other value" --> X["Refused by the existing StorageOptions validation at startup"]
    B -- "Test or Prod" --> F["CosmosPostStore over CosmosPostContainer: the shared CosmosClient, database from StorageOptions, container content"]
    F --> G["Never a fallback to memory: a missing endpoint stops startup"]
```

- **Registered with `TryAdd`, like every store**, so a test or a host that registers its own first wins.
- The Local rule is the existing one (`NashaStorageServices.AddLocalStorage`, `StorageProviders.Resolve`); `AddNashaContent` reads the same `Nasha:Storage:Provider` and invents no switch. The container name `content` is a constant `StorageOptions.ContentContainer` next to `LogbookContainer`.
- **SQLite:** its own table `post_documents` (vessel, id, version, body), created by `SqlitePostDocuments` on first use with `CREATE TABLE IF NOT EXISTS`, so the logbook's `documents` table and its `verify` never see a post and `SqliteDatabase`'s schema is not edited.
- `AddNashaContent` is called with one line from `AddNashaApi` (`Libs/NashaApi/Common/NashaApiServices.cs`), the same place that calls `AddNashaStorage`, so the API hosts and NashaApp get it.

## 7. The indexing policy

Declared in `Infra/modules/cosmos.bicep` (edited, not deployed). **The `content` container is listed in [storage](../common/storage.md) but not yet declared there**, so this adds it: partition `/vesselId` (Hash, version 2), no throughput of its own (it shares the database's), like `logbook`.

```text
indexingMode  consistent, automatic
includedPaths /*                      everything, like logbook (a post's fields are few and filtered on)
excludedPaths /"_etag"/?  /body/?     the body is up to 200,000 characters of opaque text and is never filtered, so it is left out of the index
compositeIndexes
  [ /sortAt desc, /postId desc ]      the list order of section 4.1
```

- **Excluding `/body/?`** (and `/media/*`) keeps the index small and writes cheap on a shared 1000 RU/s; no query filters or orders on them.
- **One composite index.** A multi-property `ORDER BY` must have an exactly matching composite index ([Cosmos indexing policies](https://learn.microsoft.com/azure/cosmos-db/index-policy#composite-indexes)), and every list is ordered by `sortAt` then `postId`, descending. The equality filters (`type`, `kind`, `state`, `audience`) use the default range index; with one vessel's few hundred posts a composite index per filter would only add write cost. If the list ever needs it, a composite `(state, kind, sortAt, postId)` is added by its own change.
- `sortAt` exists only on posts, so a later page or series document in the same container never appears in a post list.

## 8. Limits

The page size, the body and photo limits are owned by [posts, section 9](posts.md#9-limits-this-document-owns-them); the store enforces none of them (the API does) and only relies on the document staying under 2 MB (see the size remark in section 3). The store requires `Limit` of at least 1 and never holds more than `Limit + 1` posts of a page in a Cosmos answer. SQLite and memory read all of the vessel's posts to filter, which is fine for a local store.

## 9. Tests (written last)

`Tests/NashaLib.Tests/Content/Storage/`, one file `PostStoreContract.cs` with every fact below, and one small class per store that runs it ([posts, section 12](posts.md#12-where-the-tests-go)), as `MediaStoreContract.cs` does:

| Class | Store |
|---|---|
| `InMemoryPostStoreFacts` | `InMemoryPostStore` |
| `SqlitePostStoreFacts` | `CosmosPostStore` over `SqlitePostDocuments` (a temporary file) |
| `CosmosPostStoreContractFacts` | `CosmosPostStore` over a fake `IPostDocuments` that answers as Cosmos does (404, 409, 412) |
| `LiveCosmosPostStoreContractFacts` | a real container, only when `NASHA_COSMOS_TEST_ENDPOINT` is set, as for the logbook |

The facts: `UpdateAsync` does not undo a photo added by a write that lands between its read and its write (the fake forces one), and an upload change does not undo a concurrent save; a lost race is retried and `change` sees the newer post; three lost races give `Busy` and write nothing; a failure from `change` is returned as it is and writes nothing; update of a missing post is `NotFound`; the last of two saves wins; a create over an existing id is `AlreadyExists` and leaves the first post as it was; delete of a missing post is `NotFound`; list order newest first with ties by `postId`; paging with a cursor gives every post once with no gap; a post created between two pages shifts nothing; the ceiling cuts `Published` posts and never a draft that is asked for; kind, slug and `PostId` filters; `Draft` and `Unpublished` are returned only when asked for; a bad cursor throws; the media list round-trips; a `Published` post without `publishedAt` is refused.

## 10. Navin: comments

| # | Choice | My suggestion | Navin: comments |
|---|---|---|---|
| 1 | A post of page 1 that is saved again and now sorts below the cursor can show a second time on page 2. Accept it (the site de-duplicates by `postId`), or keep a snapshot of the list for the length of a scroll | Accept it | accept it.|
| 2 | Stored dates are epoch milliseconds, as everywhere in the repository, so the ISO text and lower-case enum names in the JSON example of [posts, section 3.2](posts.md#32-the-post-document) do not match the stored document (the enums are `Published`, `Public`) | Follow the repository; the API's JSON is unaffected | follow the repository|

## 11. Code changes this requires

| File | Change |
|---|---|
| `Libs/NashaLib/Content/Storage/PostDocumentMapping.cs` | None expected: `Body` is a string and stays one. Check that `StorageJson` escapes as intended (the size remark above). |
| `Libs/NashaLib/Content/Storage/Sqlite/SqlitePostDocuments.cs`, `CosmosPostContainer.cs` | None: the indexing policy already excludes `/body/?`. |
| `Tests/NashaLib.Tests/Content/Storage/PostStoreContract.cs` | If a fact uses a plain-text sample as the body, that is still fine (the body is opaque); add one fact that a body of JSON text with quotes and non-ASCII characters is stored and returned byte for byte. |
