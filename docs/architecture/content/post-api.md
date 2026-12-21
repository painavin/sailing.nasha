# Posts API: reading, saving, publishing and deleting

> Feature: [Blog and journal](../../features.md#blog-and-journal).
> Last updated: 2026-12-21 (the role order Public, Crew, Lookout, Editor, Owner; earlier: a guide name as `postId`; a taken name answers 409; excludeKind; guide; a PDF has a read link like a photo) (no title, summary or slug on the server; one post by id for any role that may read it; the body is TipTap's JSON, never parsed by the server). Routes 1 to 3 are built (answers to the questions below are in the table at the end). Privacy-relevant: have a reviewer read sections 3, 4 and 8 before any post is served. The contract is `Libs/NashaApi/Content/ContentContracts.cs`; the design is [posts](posts.md) (sections 4, 5 and 5.5), which this document does not reopen. **The last save wins: there is no ETag, no `If-Match` and no 412** ([posts, 5.5](posts.md#55-concurrency-the-last-save-wins)). Routes 4 and 5 (photo upload) are [post media](post-media.md).

This document is how routes 1 to 3 behave, to the last status code: `GET vessels/{vesselId}/journal`, `PUT vessels/{vesselId}/posts/{postId}` and `DELETE vessels/{vesselId}/posts/{postId}`.

## 1. Where the code lives

```text
Libs/NashaApi/Content/ContentApi.cs            the shared partial class: constructor, the access check, the response mapping, audit, rate limits
Libs/NashaApi/Content/ContentApi.Journal.cs    route 1, the read
Libs/NashaApi/Content/ContentApi.Posts.cs      routes 2 and 3, PUT and DELETE
Libs/NashaApi/Content/ContentApi.Media.cs      routes 4 and 5 (post-upload's file; not here)
Libs/NashaLib/Content/PostRules*.cs            pure rules, no I/O (section 2)
Apps/NashaWeb/Apis/Content/ContentEndpoints.cs        NashaWeb mapping (thin)
Webs/NashaFn/Apis/Http/Content/*.cs                    NashaFn triggers (thin)
```

- `ContentApi` is one `sealed partial class` with a primary constructor: `IPostStore`, `IMediaStore`, `IAuditLog`, `IPeopleDirectory`, `RoleGuard`, `IRateLimiter`, `IOptionsMonitor<MediaOptions>`, `TimeProvider`, `ILogger<ContentApi>`. It is registered with one line in `NashaApiServices.cs` (`AddSingleton<ContentApi>`). The stores are registered by post-store.
- Every operation returns `Result<T>`; the hosts turn it into HTTP with `ApiProblems.ToProblemDetails`, exactly as for the logbook and settings. No logic in the hosts.
- A new area, `Area.Content`, in `Libs/NashaLib/Common/Domain/Areas.cs`: read `Role.Public` (the audience check on top of it, section 3), edit `Role.Editor`. The security area table gets one row ([security, section 1](../common/security.md#1-roles-and-visibility-by-area-and-role)).
- The blob names are `PostBlobNames.For(vesselId, postId, mediaId)` and `PostBlobNames.PrefixOf(vesselId, postId)` (already in the contract); this API defines no name of its own.

## 2. The rules in NashaLib (pure, no I/O)

`PostRules` is one static partial class in four files, so each can be tested alone. All values are the ones [posts, section 9](posts.md#9-limits-this-document-owns-them) owns; the constants live in code beside the check that uses them.

| File | What it holds |
|---|---|
| `PostRules.cs` | The shape checks (section 5.1), the id checks (a ULID or a guide name, and a name for a guide only), the audience ceiling of a role set (section 3). |
| `PostRules.Transition.cs` | The PUT state table (section 4.1): `(current state or none, wanted state) -> Save, Publish, Unpublish or Refuse`. |
| `PostRules.Publish.cs` | The publish checks (section 5.2). The body is not looked into. |
| `PostRules.Media.cs` | The read link expiry only. |

## 3. Who sees what: the caller-to-ceiling table

The ceiling is the highest audience the caller may read. It is worked out on the server from the roles in the sign-in header, never from the request.

| Caller | Ceiling | Reads published posts of audience | May use `state=` or `postId=` |
|---|---|---|:-:|
| Anonymous (not signed in) | `Public` | public | no (401) |
| Guest (signed in, no app role) | `Public` | public | no (403) |
| Crew | `Crew` | public, crew | no (403) |
| Lookout | `Crew` | public, crew | no (403) |
| Editor | `Editor` | public, crew, editor | yes |
| Owner | `Owner` | all four | yes |

- The roles run Public, Crew, Lookout, Editor, Owner and each includes the ones before it ([security](../common/security.md#1-roles-and-visibility-by-area-and-role)); a person with several roles gets the highest ceiling. There is no `lookout` audience: a Lookout reads up to `crew`.
- **A post above the caller's ceiling is a 404, never a 403,** in a one-post read (`postId=`), in a `PUT` and in a `DELETE`. In a list it is simply left out.
- The ceiling applies to **Published** posts. A Draft or Unpublished post is only ever in an answer for Editor and Owner who asked with `state=` or `postId=`; for anyone else it does not exist (a one-post read of one is a 404).
- **An Editor cannot see or change a Published post whose audience is `owner`** (it is above the Editor's ceiling, so it is a 404 to them, in the list, the `PUT` and the `DELETE`). Publishing a post with an audience above your own ceiling is refused with 400 on `audience`; saving a Draft with any audience is allowed, because a new post starts at `owner` ([posts, section 8](posts.md#8-privacy)). See "Navin: comments", question 1.

## 4. The three routes

### 4.1 Route 2, `PUT`: the state table

The body's `state` says what the Editor wants (`PostWriteRequest.State`); the post's stored state says where it is now. `PostWriteRequest.Create` is true on the first save of a post the browser has just made.

| Post is now | `Create` | Body `state` | Result | Status | Audit |
|---|:-:|---|---|:-:|---|
| (does not exist) | true | `Draft` | Created as a Draft | 201 | none |
| (does not exist) | true | `Published` | Created, then the publish checks run | 201 | `post.publish` |
| (does not exist) | true | `Unpublished` | Refused: a new post is a Draft or Published | 400 `state` | none |
| (exists) | true | any | Refused: a create never overwrites | 409 | none |
| (does not exist) | false | any | Nothing to save: a late autosave cannot revive a deleted post | 404 | none |
| `Draft` | false | `Draft` | Saved (autosave), no publish checks | 200 | none |
| `Draft` | false | `Published` | **Publish:** checks | 200 | `post.publish` |
| `Draft` | false | `Unpublished` | Refused: it was never published | 400 `state` | none |
| `Published` | false | `Published` | **Publish again:** checks, the audience may change | 200 | `post.publish` (with the previous audience when it changed) |
| `Published` | false | `Unpublished` | **Unpublish:** readers lose it at once; the other fields of the body are saved with it | 200 | `post.unpublish` |
| `Published` | false | `Draft` | Refused: unpublish it first | 409 | none |
| `Unpublished` | false | `Unpublished` | Saved | 200 | none |
| `Unpublished` | false | `Draft` | Saved (back to a Draft) | 200 | none |
| `Unpublished` | false | `Published` | **Publish** (the original `publishedAt` stays; see question 2) | 200 | `post.publish` |
| any | false | any | Several writes landed at once and the store's three tries ran out (`PostStoreErrors.Busy`) | 409 | none |

- **Every `PUT` runs the shape checks first** (section 5.1), Draft or not, and reports every bad field together.
- **The save is `IPostStore.UpdateAsync` with a change function** that takes the post as the store just read it and returns it with only the editor's fields replaced (`kind`, `body`, `audience`, `coverMediaId`, `state`, `updatedAt`, `updatedBy`, `publishedAt` and `publishedBy` at the first publish). **It never reads or changes the media list** except to drop photos at publish (section 7), and it works on the list the store just read, so a save cannot undo an upload that finished a moment earlier.
- **The change function is pure.** The store may call it up to three times (a lost race re-reads and applies it again), so it does no I/O and writes nothing but its returned post; the state table and the publish checks run inside it against the freshly read post, and a refusal is returned as the function's failure (nothing is written). The audit entry and the blob deletes happen **after** the store returns, once, using what the last run decided.
- `publishedAt` and `publishedBy` are set at the first publish and never change.
- `updatedAt` and `updatedBy` are set by every successful `PUT`, from the injected clock and the signed-in person.
- A create is `IPostStore.CreateAsync` with a new `Post` (empty media list). `PostStoreErrors.AlreadyExists` is answered 409.
- The last save wins: two saves of one post are applied one after the other, and the later one is what is stored.

```mermaid
flowchart TD
    A["PUT vessels/vesselId/posts/postId"] --> B{"Vessel known?"}
    B -- "no" --> E404a["404 no such vessel"]
    B -- "yes" --> C{"Caller is Editor or Owner? (Area.Content edit)"}
    C -- "not signed in" --> E401["401"]
    C -- "signed in, other role" --> E403["403"]
    C -- "yes" --> D{"Rate limit ok? (per person per minute)"}
    D -- "no" --> E429["429"]
    D -- "yes" --> F{"Body is JSON and under the size cap?"}
    F -- "not JSON, or null" --> E400a["400 the request needs a JSON body"]
    F -- "too large" --> E413["413"]
    F -- "yes" --> G{"postId is a ULID or a guide name?"}
    G -- "no" --> E400b["400 on postId"]
    G -- "yes" --> H{"Shape checks pass? (section 5.1)"}
    H -- "no" --> E400c["400 with every bad field"]
    H -- "yes" --> I{"Create true?"}
    I -- "yes: first save" --> J{"Wanted state is Draft or Published?"}
    J -- "Unpublished" --> E400d["400 on state"]
    J -- "yes" --> K{"Published: publish checks pass? (section 5.2)"}
    K -- "no" --> E400e["400 on the failing field"]
    K -- "yes or Draft" --> L["IPostStore.CreateAsync"]
    L -- "id exists" --> E409a["409 already exists"]
    L -- "stored" --> M["Audit post.publish if Published"]
    M --> OK201["201 PostResponse"]
    I -- "no: save" --> N["IPostStore.UpdateAsync with the change function (up to 3 tries inside the store)"]
    N -- "missing" --> E404b["404 not found"]
    N -- "Published and audience above the caller's ceiling" --> E404c["404 not found"]
    N -- "Published to Draft" --> E409b["409 unpublish it first"]
    N -- "Draft to Unpublished" --> E400f["400 on state"]
    N -- "publish checks fail against the stored media list" --> E400g["400 on the failing field"]
    N -- "three lost races" --> E409c["409 someone else is saving"]
    N -- "stored" --> T["Audit post.publish or post.unpublish when it applies"]
    T --> OK200["200 PostResponse"]
```

### 4.2 Route 3, `DELETE`

- A `Draft` or `Unpublished` post is deleted with its photos. A `Published` post is refused (409): unpublish it first, so a live page never disappears by one click.
- The state is read with `GetAsync` and the delete is `IPostStore.DeleteAsync(vesselId, postId)`, which has no condition. A post published in the instant between the two would be deleted; with one writer in practice that is accepted, and the editor sends its calls one at a time.
- Order: **the document is deleted first, then audited, then the blobs by `PostBlobNames.PrefixOf`** (data before files, as for the logbook: a post with missing files is worse than files with no post). If the blob delete fails the request fails loudly (a 5xx) after the post is gone; the orphan files are the ones section 7 names.
- 204 on success, with no body.

```mermaid
flowchart TD
    A["DELETE vessels/vesselId/posts/postId"] --> B{"Vessel known?"}
    B -- "no" --> E404a["404 no such vessel"]
    B -- "yes" --> C{"Caller is Editor or Owner?"}
    C -- "not signed in" --> E401["401"]
    C -- "signed in, other role" --> E403["403"]
    C -- "yes" --> D{"Rate limit ok?"}
    D -- "no" --> E429["429"]
    D -- "yes" --> F{"postId is a ULID or a guide name?"}
    F -- "no" --> E400["400 on postId"]
    F -- "yes" --> G["IPostStore.GetAsync"]
    G -- "missing, or a Published post above the caller's ceiling" --> E404b["404 not found"]
    G -- "found" --> H{"State is Published?"}
    H -- "yes" --> E409["409 unpublish it first"]
    H -- "no" --> I["IPostStore.DeleteAsync"]
    I -- "gone meanwhile" --> E404c["404 not found"]
    I -- "deleted" --> J["Audit post.delete"]
    J --> K["IMediaStore.DeletePrefixAsync of PostBlobNames.PrefixOf"]
    K --> OK["204 no content"]
```

### 4.3 Route 1, `GET`: the read

`GET vessels/{vesselId}/journal?kind=&excludeKind=&postId=&state=&cursor=&limit=` answers a `PostPageResponse`: one page of complete posts, newest first (by `publishedAt` for Published, by `updatedAt` for the rest), with `nextCursor` absent on the last page.

| Parameter | Rule |
|---|---|
| `kind` | One of the kinds in `PostKinds` (`blog`, `journal`, `recipe`, `guide`); else 400 `kind`. |
| `excludeKind` | One of the kinds in `PostKinds`, left out of the answer (the Journal asks for everything but `guide`); else 400 `excludeKind`. Combines with `kind` and the other values; a post of that kind is still read by its `postId`. |
| `postId` | One post by its id (the post page's link is `?id=`): the page holds that post alone. **Editor and Owner get it in any state; everyone else only a Published post their audience ceiling allows; anything else is a 404, never a 403.** A malformed id is 400 `postId`. Combines with `kind`. |
| `state` | **Editor and Owner only**: any caller with a `state` parameter who is not Editor or Owner is refused (401 not signed in, 403 otherwise), whatever its value. Values `Draft`, `Unpublished`, `Published`, `All` (all three), case-insensitive; else 400 `state`. Without it only Published posts are returned (but `postId=` alone returns the post, for Editor and Owner in any state). |
| `limit` | Whole number from 1 to 20; default 10; else 400 `limit`. |
| `cursor` | The previous `nextCursor`, opaque, at most 512 characters (else 400 `cursor`). A cursor the store cannot read is a `FormatException` from the store, which the API answers as 400 `cursor`. |

```mermaid
flowchart TD
    A["GET vessels/vesselId/journal"] --> B{"Vessel known?"}
    B -- "no" --> E404a["404 no such vessel"]
    B -- "yes" --> C["Ceiling from the caller's roles (section 3)"]
    C --> D{"Caller may read the vessel? (Vessels.ReadRole: the simulator vessel needs Editor)"}
    D -- "not signed in" --> E401a["401"]
    D -- "no" --> E403a["403"]
    D -- "yes" --> F{"state= or postId= present, caller not Editor or Owner?"}
    F -- "not signed in" --> E401b["401"]
    F -- "signed in" --> E403b["403"]
    F -- "no, or allowed" --> G{"Anonymous: rate limit ok? (per address per minute)"}
    G -- "no" --> E429["429"]
    G -- "yes" --> H{"kind, state value, postId, limit, cursor valid?"}
    H -- "no" --> E400["400 on the field"]
    H -- "yes" --> I["IPostStore.ListAsync with the ceiling, the states, the kind, the postId, the cursor and the limit"]
    I -- "cursor unreadable" --> E400b["400 on cursor"]
    I --> J{"Each item: Published and audience at or below the ceiling, or a non-Published item and the caller is Editor or Owner?"}
    J -- "no" --> K["Leave it out (a store bug must not leak it)"]
    J -- "yes" --> L["Read links for the Ready photos (anonymous: only for Public posts) and the author name from the people list"]
    K --> L
    L --> M{"postId= and nothing left?"}
    M -- "yes" --> E404b["404 not found"]
    M -- "no" --> N{"Anonymous caller?"}
    N -- "yes" --> OKa["200 PostPageResponse: Cache-Control public, max-age 60"]
    N -- "signed in" --> OKb["200 PostPageResponse: Cache-Control private, no-store"]
```

- **`PostQuery.PostId` makes the store ignore `States` and `Ceiling`.** The API sets it only after the Editor or Owner role check, and then applies the ceiling itself to a Published result (an Editor asking for a Published `owner` post gets 404).
- Each post carries **everything needed to draw it**: the stored body text exactly as saved (the editor's JSON, never parsed or changed by the server), its media list with a `Url` for each `Ready` photo (null for `Pending`), `AuthorName`, times and `CoverMediaId`. There is no ETag.
- **Read links** (`IMediaStore.GrantReadAsync`), one per `Ready` photo, for the blob `PostBlobNames.For(vesselId, postId, mediaId)`. The link's expiry is rounded up to a half-hour boundary so the same photo has the same address within the window and the browser can cache it. **This needs one change to the shared media store that is not mine** (section 9, item A).
- **A PDF in the media list has its read link made the same way as a photo's**, by the same rule (a post the caller may read; Draft and Unpublished only for Editor and Owner), with the PDF's own content type.
- **Anonymous callers get links only for photos of Public posts.** Their answer can only hold Public posts anyway; the check is repeated per post so a store that returned too much would still not leak a link.
- **AuthorName** comes from `IPeopleDirectory.ListAsync` (read once per answer, after the role check, skipped for an empty page), matched on `createdBy`. A person not in the list gives `null`, never the object id or an email. A directory failure is an infrastructure failure: it throws and the host answers its fixed 5xx, never a list without names.

## 5. The checks

### 5.1 Shape checks (every `PUT`, Draft or not)

All failures are returned together in the 400's `errors` map, keyed by the **wire field name** (the camel-case name in `PostWriteRequest`).

| Field in the 400 | Check |
|---|---|
| `postId` | A 26-character ULID in Crockford base32, upper case, first character 0 to 7; **or**, for a post of kind `guide` only, a guide name: lower-case letters and digits with single hyphens between them, 3 to 40 characters ([posts, section 3.6](posts.md#36-the-post-id-a-ulid-or-for-a-guide-a-name)). A name with any other kind is refused, on the create and on every later save ("Only a guide can have a name as its address."). |
| `kind` | A kind in `PostKinds.All`. |
| `body` | At most 200,000 characters (`PostRules.MaxBodyLength`, owned by [posts, section 9](posts.md#9-limits-this-document-owns-them)). Nothing else about the text is checked. |
| `audience` | A defined `PostAudience` (an undefined number is refused). |
| `state` | A defined `PostState`, and a state the table in section 4.1 allows. |
| `coverMediaId` | When present: 1 to 64 characters from `A-Z a-z 0-9 _ -`. Its existence is checked at publish only. |

The request is the whole post; the media list is not in `PostWriteRequest` and a client that sends one has it ignored by the binder.

### 5.2 Publish checks (only when the wanted state is `Published`)

These are [posts, section 5.3](posts.md#53-what-publish-checks), run against the **stored** media list (the one the store just read). They run after the shape checks and report together.

| # | Field in the 400 | Check |
|---|---|---|
| 1 | `body` | Not empty after trimming. |
| 2 | `coverMediaId` | When present, it names a `Ready` photo in the media list. |
| 3 | `audience` | Defined (shape check) and **not above the caller's ceiling**. |

- **The server never parses, validates or looks inside the body.** It does not check for photos, links or videos: the editor does that, and the reader draws only what TipTap's schema knows ([posts, section 7](posts.md#7-the-body-and-safety)).
- Unknown checks are `Result` failures with a field name, never a thrown exception.

## 6. No title, summary or slug

The server stores none of the three: the browser works the title and summary out of the body and a post's page is found by its id ([post editor, section 2](../site/post-editor.md#2-how-the-browser-works-out-the-title-and-the-summary)). Nothing here parses the body.

## 7. Photos nothing refers to

- **Nothing is removed at publish or at save.** A photo that the text and the cover no longer refer to stays in the post's media list and in private storage until the post is deleted; its blob then goes with the prefix (section 4.2). The server cannot know what the body refers to, because it never looks inside it.
- The orphan scan skips `<vessel>/posts/` (done in the integration pass: `Libs/NashaLib/Logbook/Commands/OrphanScanner.cs`), so `clean-orphans` never touches post photos.

## 8. Errors, headers and audit

### 8.1 Error mapping

Both hosts use `ApiProblems.ToProblemDetails`; the body is RFC 9457 problem JSON (a 400 is always an `errors` map). There is no 412 and no `current` body.

| Status | When | `Error` made by the API |
|:-:|---|---|
| 400 | A shape or publish check failed; a bad query value; a bad `postId`; no JSON body | `Error.Validation(field, message)` |
| 401 | Not signed in and the route (or `state=` or `postId=`) needs a role | `Error.Forbidden`, not signed in |
| 403 | Signed in without the role | `Error.Forbidden` |
| 404 | No such vessel; a post that is missing or above the caller's ceiling; the `postId=` miss; a save (`Create` false) of a missing id | `Error.NotFound` |
| 409 | `Create` over an existing id (for a guide name the message is "That address name is already taken."; the existing post is never overwritten, in the Cosmos, SQLite and in-memory stores alike); Published to Draft; delete of a Published post; the store's three tries ran out (`PostStoreErrors.Busy`) | `Error.Busy`, which `ApiProblems` maps to 409; each case has its own message |
| 413 | Body over the size cap | the host, as for settings (the cap is owned here: 1.5 MB (`ContentApi.MaxRequestBytes`), six bytes (an escaped control character) for each of the 200,000 body characters, with room for the other fields; it also applies to routes 4 and 5, whose bodies are tiny) |
| 429 | Rate limit | `Error.RateLimited` |
| 5xx | Directory, store, blob or audit failure | thrown, never swallowed |

- The 401 versus 403 choice is `ApiProblems`' (Forbidden for someone not signed in is 401).
- **Order of checks: vessel, then role, then everything else.** A caller outside the role list learns nothing about the post's existence: no 404 for them before the 401 or 403.

### 8.2 Rate limits

Per client, per minute, per server instance (the plain `IRateLimiter` the other routes use; policies are declared in `ContentApi.cs`, not in the shared `RateLimitPolicy.cs`).

| Policy | Applies to | Limit | Key |
|---|---|---|---|
| `public-journal` | Route 1 for **anonymous** callers | `SiteOptions.PublicRateLimitPerMinute`, the limit the other public reads share | client address |
| `content-write` | Routes 2 and 3 | 120 a minute (autosave every few seconds is about 12) | person |

Signed-in readers are not limited (they are few and known).

### 8.3 Cache headers

| Answer | `Cache-Control` |
|---|---|
| Route 1, **anonymous**, 200 | `public, max-age=60` (the same lifetime as the other public reads) |
| Route 1, **any signed-in caller**, 200 | `private, no-store` |
| Every error answer, every route | `no-store` (set by the host for all `/api` answers; a failure is never cached) |
| Routes 2 and 3, every answer | `no-store` |

- A cacheable answer can only hold Public, Published posts: the ceiling of an anonymous caller is Public and `state=` and `postId=` are refused for them, so a draft or a non-public post is never in a cacheable answer. The API returns a flag with the page (`Cacheable`: the caller is anonymous), and the host sets the header from it, so the host holds no rule.
- The photo links inside a public answer are valid at least 10 minutes (section 9, item A), longer than the answer's 60 seconds in a cache.

### 8.4 Audit

Written through `IAuditLog` after the write (the same `AppendAuditAsync` pattern as the logbook: a failed append rethrows, so an edit that cannot be audited does not look successful; it is not tied to the caller's token).

| Action (new in `AuditActions`) | When | Changed fields (names, never text) |
|---|---|---|
| `post.publish` | A `PUT` that makes or keeps a post Published (also a create with `Published`) | `audience=<value>`, and `previousAudience=<value>` when it differs from the stored one |
| `post.unpublish` | Published to Unpublished | `audience=<value>` |
| `post.delete` | A successful delete | none |

- Target type `post`, target id the `postId`, the actor the signed-in person's object id. Saves of a Draft or an Unpublished post are not audited (autosave would flood the log).
- The audience is a label of who may read, not personal data, so it is allowed in the entry; the text never is.

## 9. What the API needs from other streams

| | What | Who |
|---|---|---|
| A | **`IMediaStore.GrantReadAsync` cannot give a repeating address.** It signs `now + ReadUrlLifetime` and sets `Cache-Control: private, no-store` on the blob. The read link needs an optional `ExpiresAt` and an optional `CacheControl` on `MediaReadRequest` (additive). With them the API passes the next half-hour boundary that leaves at least 10 minutes (see question 3) and, for a Public post's photo, `public, max-age=1800`. Without them the code works but the address changes on every call and no photo is cached. | post-upload (it moves `IMediaStore` to `Common/Media/`); the main session decides |
| B | The orphan scan skips `<vessel>/posts/` (section 7). | main session, an open item |
| C | A malformed cursor is a `FormatException` from `IPostStore.ListAsync` (it returns a page, not a `Result`, and the contract is fixed). | post-store |
| D | The store calls the change function of `UpdateAsync` up to three times; mine is pure and takes the freshly read post each time. | post-store (for its tests) |
| E | `NashaApiServices.cs` gets one `AddSingleton<ContentApi>` line, `ApiEndpoints.cs` one `api.MapContentApis()` line, both hosts' own new files do the rest. | me |

## 10. Role matrix

Y is allowed. 401 and 403 as in section 8.1. "public only", "up to crew" and the like mean the caller sees only posts at or below their ceiling.

| Route | Anonymous | Guest | Crew | Lookout | Editor | Owner |
|---|:-:|:-:|:-:|:-:|:-:|:-:|
| 1 `GET journal` (no `state`, no `postId`) | Y, public only | Y, public only | Y, up to crew | Y, up to crew | Y, up to editor | Y, all |
| 1 `GET journal` with `state=` or `postId=` | 401 | 403 | 403 | 403 | Y | Y |
| 2 `PUT post` | 401 | 403 | 403 | 403 | Y | Y |
| 3 `DELETE post` | 401 | 403 | 403 | 403 | Y | Y |

The tests ([section 11](#11-tests)) prove each cell outside Y for the role being refused.

## 11. Tests

Written last, under `Tests/NashaLib.Tests/Content/`, with a private in-memory store of my own (the real stores are post-store's), whose `UpdateAsync` can be told to lose a race a set number of times. Each file cites this document in its header's `Reference` block.

| File | What |
|---|---|
| `ContentApiFixture.cs` | The API over a fake store, `FakeMediaStore`, `RecordingAuditLog`, a manual clock. |
| `ContentApiFacts.Reading.cs` | The ceiling for each role, `state=`, `postId=`, `kind`, paging and `nextCursor`, `limit` bounds, links only on Ready photos and none for anonymous callers on a non-public post, `AuthorName` never an id, the cache flag. |
| `ContentApiFacts.Saving.cs` | Every row of the state table, create versus save, the shape checks together. |
| `ContentApiFacts.Publish.cs` | Every publish check with its field, that a photo nothing refers to stays at publish, and that delete removes them all by prefix. No fact about the body's content: the server does not look at it. |
| `ContentApiFacts.Concurrency.cs` | The facts of [posts, 5.5](posts.md#55-concurrency-the-last-save-wins): a save does not undo a photo added concurrently, and an upload does not undo a concurrent save (the change function works on the freshly read post and does not touch the media list); a save of an id that does not exist is 404; a create over an existing id is 409; the last of two saves wins; three lost races are 409; a lost race run twice writes one audit entry and deletes nothing at a save. |
| `ContentApiFacts.Audit.cs` | The three actions and the previous audience; a Draft save writes nothing. |
| `ContentApiRoleFacts.cs` | One fact per route: a role outside the list can neither read nor edit. |
| `PostRulesFacts.cs` | The pure rules, with the edge cases (the half-hour boundary, a body of exactly 200,000 characters and of 200,001). |

## 12. What the build changed

- `ContentApi` takes no `IOptionsMonitor<MediaOptions>` (nothing in routes 1 to 3 reads it); routes 4 and 5 add what they need.
- **Temporary, to drop at merge:** `MediaReadRequest.ExpiresAt` and `CacheControl` in `IMediaStore.cs` and their use in `BlobMediaStore` and `LocalMediaStoreBase`; and `NoteMedia.IsValidBlobName` accepting `<vessel>/posts/<postId>/<mediaId>`. post-upload's move to `Common/Media/` is the real home of both.
- Two existing logbook host tests counted every `vessels/` route as a logbook route; they now leave out the `/journal` and `/posts/` routes (`LogbookFnTriggerFacts`, `LogbookHostFacts`).
- `IPostStore` is registered by post-store; until that branch is merged every host test that builds the container fails on it.

## Navin: comments

Settled by Navin: the last save wins (no ETag, no 412), and `Busy` from the store, "already exists" and "unpublish it first" are 409.

| # | Choice | My default | Navin: comments |
|---|---|---|---|
| 1 | May an Editor see and change a Published post whose audience is `owner`? | No: it is a 404 to them, and they cannot publish a post above their own role (they can still draft one). | no.|
| 2 | After Unpublish and Publish again, does the post keep its first `publishedAt` (stays where it was in the list) or move to the top? | Keep the first. | keep the first|
| 3 | A photo's read link expires at the next half-hour boundary **at least 10 minutes away** (so 10 to 40 minutes), not the bare next boundary (0 to 30 minutes, so a link may be seconds from expiry when the page loads it). posts.md says "up to 30 minutes". | 10 to 40 minutes. | 10 to 40.|

## 13. Code changes this requires

The merged branch was built for the Markdown design. A list, not a change:

| File | Change |
|---|---|
| `Libs/NashaLib/Content/PostRules.Publish.cs` | Delete the image pattern, `MediaScheme`, `MediaIdsIn`, the alt and caption checks and the "written wrongly" error; keep non-empty body, cover `Ready`, audience ceiling. Correct the header. |
| `Libs/NashaLib/Content/PostRules.Media.cs` | Delete `Unreferenced`; keep `MinReadLinkLifetime` and `ReadLinkExpiry`. |
| `Libs/NashaLib/Content/PostRules.cs` | `MaxBodyLength` 100,000 to 200,000; delete `MaxAltLength` and `MaxCaptionLength`. |
| `Libs/NashaLib/Content/PostRules.Transition.cs` | Comment: no photos go at publish. |
| `Libs/NashaApi/Content/ContentApi.Posts.cs` | Drop the `removed` and `dropped` handling in the change function (lines about 133 to 177) and the blob delete loop after the write (about 209 to 212); delete by prefix stays in `DeletePostAsync`. |
| `Libs/NashaApi/Content/ContentApi.cs` | `MaxRequestBytes` 512 KB to 1.5 MB (`1536 * 1024`); correct the comment. Done 2026-12-16 (with the rest of this list, except the openapi check). |
| `Tests/NashaLib.Tests/Content/PostRulesFacts.cs`, `ContentApiFacts.Publish.cs`, `ContentApiFacts.Saving.cs`, `ContentApiFacts.Concurrency.cs`, `ContentApiFixture.cs` | Delete the Markdown, alt-text and `media:` facts and the photo-removal facts; add the 200,000 and 200,001 facts and "a photo nothing refers to stays". |
| `Webs/NashaSite/src/api/openapi.json`, `schema.d.ts` | No change expected (comments only in the contract); regenerate once to confirm. |
