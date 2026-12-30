# Journal pages: the index, the post view and the editor

> Feature: [Blog and journal](../../features.md#blog-and-journal).
> Last updated: 2026-12-30 (status: in `main`; earlier: 2026-12-21 (a printed post; choosing Public has no confirmation; the Journal leaves out guides) (the editor list has one New post button at the right of the state filters; the .nasha-data paths follow its folder layout; earlier 2026-12-16: the editor page is described in [post editor](post-editor.md); the editor and the reader are TipTap, built; the server never parses the body). Built, in `main`. The data, the five API routes and the privacy rules are in [posts](../content/posts.md) (read it first); this document is the site side only. Brand and tokens: [site design](site-design.md#2-colour-tokens).

Three static shell pages, each with one React island that fetches everything from `/api`. **No post content is ever built into a page** (posts.md section 1). The editor is TipTap; the post view and the index draw the stored body with TipTap's own `generateHTML` built from the same extension list as the editor, so the editor and the readers cannot drift.

## 1. The URLs

| Page | Path | Who | Shell file | Island |
|---|---|---|---|---|
| Journal index | `/journal/` | everyone | `src/pages/journal/index.astro` (replaces `JournalComingSoon.astro`) | `JournalIndex` |
| One post | `/journal/post/?id=<postId>` | everyone (the API decides what a reader may see) | `src/pages/journal/post/index.astro` | `PostPage` |
| Editor | `/journal/edit/` and `/journal/edit/?post=<postId>` | Editor, Owner | `src/pages/journal/edit/index.astro` | `EditorApp` |

- **A shared link** looks like `https://www.svnasha.com/journal/post/?id=01JF3K8Z4QXR7T2M9V5WB6NHPD`. A static site cannot have a path per post, so the id is in the query string, as the logbook does; there is no slug. A missing or hidden post shows "We can't find that post" (the API answers 404 for both, nothing is revealed).
- **The Journal never lists a guide** (a post of kind `guide`, [locker](locker.md)): the All filter asks the route with `excludeKind=guide` and the kind filters ask for their own kind, so a guide is only in the Captain's Locker (and in the editor's list).
- **The Journal tab** stays as it is; the post page belongs to it through `activeTabFor()` (`/journal/post/` starts with `/journal/`). No tab label changes.
- **Route rule:** `public/staticwebapp.config.json` gets `/journal/edit*` with `allowedRoles` `editor` and `owner` and `Cache-Control: no-store`, next to `/logbook*`. `swa-config.test.ts` gets the same row. Hiding the "Write a post" link is cosmetic; the route rule and the API check the role.
- **Search engines:** posts.md section 10 says posts are not indexed. `lib/seo.ts` gets `/journal/edit` in the signed-in prefixes and a new "not indexed" prefix `/journal/post`, so both pages get `noindex`, no canonical, and stay out of the sitemap. `/journal/` keeps its canonical.
- **Editor entry:** the index page has a "Write a post" button (`data-show-for="editor owner"`, built hidden, shown by the header's roles check, like the Logbook tab). It is passed to `JournalIndex` as a child and sits on the right of the filter row, styled like the filter buttons.

## 2. Wireframes

### 2.1 Index (`/journal/`)

Phone (375 px):

```text
+-------------------------------+
| header: SV Nasha   theme  acct|
| tabs: Home [Journal] Where..  |
+-------------------------------+
| Show: (All)(Blog)(Journal)(Recipe)   (Write a post)
|   toggle buttons, aria-pressed; the last is editors only
|                               |
| +---------------------------+ |
| | [thumb] BLOG  14 Dec 2026 | |
| | [     ] Refit, part I     | |
| | [     ] What came out of..| |
| +---------------------------+ |
| +---------------------------+ |
| | [thumb] JOURNAL NOTE 13 Dec | | untitled journal entry:
| | [     ] the note text     | | no heading, the text IS the card
| | [     ] Read more         | |
| +---------------------------+ |
| +---------------------------+ |
| | [cover]  RECIPE  lock Crew| |
| | Shannon's banana bread    | |
| +---------------------------+ |
|                               |
|     [ Load more posts ]       |   visible button + observer
+-------------------------------+
```

Desktop (1280 px): the same list in one column of `max-w-3xl` (a journal reads best narrow); every card with a photo is a row with a small square thumbnail on the left (7 rem on a phone, 10 rem from 640 px) and the text on the right; a journal note is the same row with its text. The thumbnail is the cover, else the first photo of the text (a photo that is Ready); cards never draw the full-size photos of the text. The filter sits on one line under the lead.

### 2.2 Post view (`/journal/post/?id=...`)

```text
+-------------------------------+
| <- Journal                    |
| BLOG   (lock Crew)  chips     |
| Refit, part I           (h1)  |
| Shannon Sample · 14 Dec 2026  |
| [cover, if not in the text]   |
|-------------------------------|
| body: h2/h3, paragraphs,      |
| lists, figure + caption,      |
| YouTube player (a node)       |
|-------------------------------|
| <- Back to the journal        |
| [Print this post]             |
| [Edit this post] (editors)    |
+-------------------------------+
```

**Printing:** the Print button calls the browser's print. The printed page (`journal.css`, `@media print`) is the post alone: the site's header and footer, the back links and the buttons are left off (the `post-actions` class), the colours are the light ones whatever the theme (`print-light`), headings stay with their text, photos and tables are not split, a video player is not printed, and a page break block ends the page.

Desktop: the same single column, `max-w-3xl`, with photos at the column width. The h1 is the title the browser works out of the text's first heading; an untitled journal entry has the h1 "Journal entry, 13 Dec 2026". There is no summary line under it ([post editor, section 2](post-editor.md#2-how-the-browser-works-out-the-title-and-the-summary)).

### 2.3 Editor (`/journal/edit/`)

List view:

```text
| Posts you can edit
| State: (All)(Draft)(Published)(Unpublished)            [New post]
| +-----------------------------------------------------------------+
| | Refit, part I      BLOG  [Published]  Public   updated 14 Dec   | Edit  View
| | (no title) 13 Dec  JOURNAL [Draft]    Owner    updated 13 Dec   | Edit
| +-----------------------------------------------------------------+
| [ Load more posts ]
```

Edit view: one page-like writing surface with TipTap's Simple Editor template (copied by its CLI and adapted), **no Title or Summary inputs and no preview pane**; the first block is the title and the browser works out `Title` and `Summary` when it saves. The wireframes, the toolbar and the rules are in [post editor](post-editor.md).

Panels that replace the status line when needed (all inline, none a modal): the **delete confirmation**. The Add menu opens a YouTube address form and the toolbar's link form ([post editor, sections 5 and 6](post-editor.md#5-the-toolbar-and-the-template)).

## 3. The index: lazy loading

```mermaid
flowchart TD
    A["Island mounts"] --> B["GET journal?limit=10 (kind if chosen)"]
    B --> C{"Answer"}
    C -- "failed" --> E["Error note with Try again"]
    C -- "no posts" --> F["Empty state: first entries are on their way"]
    C -- "posts" --> G["Draw 10 complete posts, keep nextCursor"]
    G --> H{"nextCursor present?"}
    H -- "no" --> Z["End of list: nothing more"]
    H -- "yes" --> I["Marker near the end of the list (IntersectionObserver, 240 px margin) plus a visible Load more button"]
    I --> J["Marker seen or button pressed, and no load in flight"]
    J --> K["GET journal?cursor=nextCursor (same kind)"]
    K --> L["Append, drop any post id already shown, replace nextCursor"]
    L --> H
    K -- "failed" --> M["Keep the posts, show the error with Try again, scroll trigger off until pressed"]
```

- **One call draws a page** (posts.md section 5.2): bodies and photo links arrive with the posts, so there are never calls to fill a post in. A photo is an `<img loading="lazy">` on its own read link.
- **Choosing a kind** starts a new first-page call and bumps a generation counter, so a slow answer for the old kind is dropped (the logbook's `createRequestSequence()` pattern).
- **In flight:** the index holds one call plus the header's `/api/me`.
- **Focus:** after Load more focus stays on the button (it moves down as posts are added); a polite live line says "10 more posts loaded.".
- **Expired photo link** (links last up to 30 minutes): an `<img>` that fails shows its alt text in a box with a **Reload photo** button that repeats the one-post call for that id. Nothing else refreshes on its own.
- **No `IntersectionObserver`:** the button alone works.

## 4. The post card, per kind

| Kind | Look |
|---|---|
| `blog` | Thumbnail on the left (cover, else the first photo), kind chip, date, the derived title as an `h2` link, the derived summary. |
| `recipe` | As blog, with the Recipe chip and a different icon. |
| `guide` | Not listed in the Journal. The Locker draws it with this same card, linking to its sheet page. |
| `journal` with a title | As blog, no summary needed. |
| `journal` with no title | No heading. The date is the link; the text is drawn in full without its photos (they are the thumbnail). Past `JOURNAL_INLINE_MAX_CHARS` (600, owned here) it shows the start and a "Read more" link to the post. |

- One link per card (the title, or the date for an untitled note), stretched over the card with a `::after`, so a screen reader gets one stop per post.
- A post whose audience is not `public` shows a lock and the audience word ("Crew"), never colour alone.
- Dates show in the **reader's own browser time zone** (Navin's answer, comment 2), formatted with `Intl.DateTimeFormat` and its default zone; the API sends UTC.

### 4.1 What the editor's list shows

Title (or "Untitled journal note" plus the first words), kind chip, state chip (word and icon), audience, `updatedAt`. Edit always; View for a published post.

### 4.2 The state chips

Draft: outline, muted ink. Published: white on teal-ink (light) and night on teal (dark). Unpublished: outline, dusk and fog. Each has its word.

### 4.3 Choosing Public

Choosing **Public** in the Audience list applies at once, with no confirmation panel (Navin, 2026-12-21: it was annoying). The Publish button's label always names the audience: "Publish to Crew", "Publish to everyone"; nothing is public until it is published.

## 5. The editor

### 5.1 One queue

Last write wins (Navin, 2026-12-16): there is no ETag, no `If-Match`, no 412 and no conflict panel. The queue in `save-queue.ts` exists only so that an older autosave cannot arrive after a newer one. Rules (posts.md section 5.5):

- **Every call goes through one queue, one at a time:** autosave, create, the photo upload (request and complete inside `uploadPostPhoto`), publish, unpublish, delete.
- **Pending saves collapse:** while a job runs, only the newest waiting save is kept (it carries the whole form). A Publish waiting behind a save replaces any waiting save, because it carries the whole form too.
- **Create:** the browser makes the post id (a ULID, `lib/ulid.ts`). The **first** `PUT` of a new post carries `Create: true` (409 if the id exists); every later `PUT` has `Create` false, so a save of an id that does not exist answers 404 and the editor says the post is gone. A new post is not created until it has a title or some text, so an empty page leaves nothing behind.
- **A photo on a new post** first queues the create, then the upload.
- **Opening a post:** `EditorApp` reads it with `GET journal?postId=<id>` (Editor and Owner, whatever its state), so `/journal/edit/?post=<postId>` works for a Draft; from the list it uses the post already loaded.

```mermaid
stateDiagram-v2
    [*] --> Clean: opened (from the list, by id, or new)
    Clean --> Dirty: the Editor changes a field
    Dirty --> Dirty: more changes (Draft or Unpublished: wait 2 s after the last one)
    Dirty --> Queued: autosave timer fires (Draft or Unpublished only)
    Dirty --> Queued: Publish pressed (whole form)
    Queued --> Saving: queue is idle, takes the newest job
    Saving --> Clean: 200 or 201 (the first save sent Create true)
    Saving --> Dirty: 200 but the form changed meanwhile
    Saving --> Failed: network error or 5xx
    Failed --> Queued: Try again
    Saving --> Invalid: 400 with a field name
    Invalid --> Dirty: the Editor corrects the field
    Saving --> Missing: 404 on a later save, the post is gone
    Saving --> Forbidden: 401 or 403
    Clean --> Queued: Unpublish (a Published post)
    Clean --> Queued: Delete confirmed (Draft or Unpublished)
    Saving --> Gone: delete done, back to the list
```

- **Autosave runs only while the post is new, `Draft` or `Unpublished`.** A `Published` post has **no autosave**: its edits stay in the form, the status says "Changes not published", and the explicit **Publish changes** button sends the `PUT` with `Published`. When Publish, Publish changes or Unpublish succeeds, a bordered confirmation under the buttons says so in words that name the audience ("Published. Anyone can read it now.", "Changes published. The crew can read the new version.", "Unpublished. Only the people allowed to edit can see it."; `doneText` in `editor-model.ts`), with an "Open the post" link after a publish. It is a polite `role="status"` region, stays until the next edit or action, and a failed publish shows only the error.
- The delay is `AUTOSAVE_DELAY_MS` = 2000 (owned here). The queue also flushes when the page becomes hidden (`visibilitychange`), which does not block the back/forward cache (no `beforeunload`, as `bfcache.test.ts` insists).
- **Delete** is offered only for `Draft` or `Unpublished`, after an inline confirmation ("Delete this post and its photos? This cannot be undone."). For a `Published` post the button is disabled with "Unpublish it first".
- **Unpublish** takes the post down at once (the readers lose it), no confirmation, with the status "Unpublished; readers no longer see it".

### 5.2 A sequence of one session

```mermaid
sequenceDiagram
    autonumber
    actor Ed as Editor
    participant UI as EditorApp
    participant Q as save queue
    participant API as /api
    Ed->>UI: types in the page
    UI->>Q: after 2 s, save (Draft, Create true)
    Q->>API: PUT posts/{id}
    API-->>Q: 201
    Q-->>UI: status Saved
    Ed->>UI: Add photo
    UI->>Q: upload job
    Q->>API: uploadPostPhoto: request, blocks, complete
    API-->>Q: the Ready media item
    Q-->>UI: the Ready photo
    UI->>UI: inserts an image node holding the media id, form dirty
    Ed->>UI: Publish to Crew
    UI->>Q: publish (whole form, replaces any waiting save)
    Q->>API: PUT with state Published, Create false
    API-->>Q: 200 (or 400 with a field name)
    Q-->>UI: state Published, link to the post
```

### 5.3 The photo button

- It uses `uploadPostPhoto` from `src/lib/post-media.ts`, which returns the `Ready` photo's media id ([post media, section 5](../content/post-media.md#5-the-browser-helper-uploadpostphoto)). One photo at a time (no `multiple`); the picker accepts `image/*`; a progress bar and a cancel; a photo the browser cannot decode is refused in plain words by the pipeline.
- The template's **Add** button puts an upload placeholder in the text and uploads the file in place ([post editor, section 6](post-editor.md#6-the-photo-flow)); when the photo is `Ready` the image node is put in the text. The editor only ever offers a photo that is `Ready`. A photo already uploaded is put back through the Add menu ([post editor, section 6](post-editor.md#6-the-photo-flow)).
- The upload puts an **image node** at the caret with the attribute `mediaId` only; the node keeps TipTap's own `alt`, `title`, `width`, `height` and `textAlign`, which nothing of ours fills in. The server never looks at any of them. A photo that is never inserted stays in the post's list until the post is deleted.
- Inside the editor a photo node shows the photo on its read link from the post's media list, so it appears as soon as it is `Ready`.

## 6. The editor and the reader on TipTap

- **Packages (installed, exact versions in `package.json`, all 3.35.2):** `@tiptap/core`, `@tiptap/react` and `@tiptap/pm` (the editor), `@tiptap/starter-kit` (paragraphs, headings, lists, quotes, bold, italic, code and the history), `@tiptap/extension-image`, `@tiptap/extension-youtube`, `@tiptap/extension-link` and `@tiptap/static-renderer` (the readers). Standard extensions only; no custom JSON walker, no hand-written renderer, no `markdown-it`.
- **One extension list** in `src/lib/post-extensions.ts`, imported by the editor and by the reader, so the schema is the same on both sides. The starter kit's own Link is switched off and the Link extension is configured (`https`, `http`, `mailto`, in the editor and the reader alike; the extension list of the editor page is in [post editor, section 7](post-editor.md#7-extensions-and-packages)); the Image extension is the standard one with the one extra node attribute `mediaId` (the caption is its `title`); the YouTube extension is the standard one with `nocookie: true`.
- **The reader** is `PostBody.tsx`: the island has the stored body text and the media list from the same answer, and draws it with TipTap's static renderer (`renderToReactElement` from `@tiptap/static-renderer/pm/react`), so no HTML string is built and the site's no-innerHTML test stays as it was. An image node is drawn by `PostPhoto` from the media list's read link by `mediaId` (an unknown or `Pending` id is the quiet "Photo not available" box with the alt text; the address saved in the text is ignored); a link mark is drawn only for `https`, `http` and `mailto`; a YouTube node is drawn as a `youtube-nocookie.com` iframe of the video id only; a body that is not a document draws as nothing and a render failure as one line. An expired link is handled as in section 3 (the **Reload photo** button). The plain text for the long-note excerpt is `lib/post-text.ts` (TipTap's `generateText`).
- **The index** draws a card's text the same way; an untitled journal entry is drawn in full up to `JOURNAL_INLINE_MAX_CHARS` of plain text (`generateText` from `@tiptap/core`), and "Read more" past it.
- **No preview pane and no `markdownExcerpt`:** the editor is the preview; the editor's list shows the derived title, or for an untitled entry the first words of the plain text.
- **Autosave** stays as in section 5.1: the editor's `getJSON()` is turned into the text with `JSON.stringify` and sent as `body`, with `title` and `summary` worked out from the document by `post-fields.ts` ([post editor, section 2](post-editor.md#2-how-the-browser-works-out-the-title-and-the-summary)). The extension list, the toolbar and the reader's extra marks are in [post editor](post-editor.md), which replaces the packages and link rule above for the editor.
- **Decided 2026-12-16 (Navin's go, defaults for the four points):** the reader draws React elements (no `generateHTML`, no exception to the no-innerHTML test); YouTube is the standard extension with its no-cookie address and **loads when the page opens**, which the [privacy page](../../../Webs/NashaSite/src/pages/privacy.astro) says; Image is extended with `mediaId` only; the body limit is 200,000 characters.

## 7. Components and files

```text
Webs/NashaSite/src/
  pages/journal/index.astro            index shell (h1 and lead stay; island below)
  pages/journal/post/index.astro       post shell
  pages/journal/edit/index.astro       editor shell (noindex, signed-in)
  lib/post-extensions.ts, post-text.ts the one TipTap extension list, used by the editor and the reader, and the plain text of a body (section 6)
  lib/ulid.ts                          the post id (20 lines; a package for this is not worth a dependency)
  components/journal/
    post-model.ts                      the post types built on the generated schema; the only place the wire's numbers become names and back
    journal-api.ts                     the calls, each returning the logbook's ApiResult
    journal.css                        prose and card styles from the site tokens, light and dark
    JournalIndex.tsx, use-post-list.ts, journal-list-model.ts, PostListStatus.tsx   the list, filter, lazy loading (model is pure; the hook also serves the editor's list)
    PostCard.tsx, PostMeta.tsx, post-format.ts   cards, chips, dates in the reader's time zone, words
    PostPage.tsx, PostArticle.tsx      the post view
    PostBody.tsx                       the reader: TipTap's static renderer to React elements (replaced MarkdownView.tsx, YouTubeEmbed.tsx)
    PostPhoto.tsx                      a photo that failed to load, with its Reload button
    editor/EditorApp.tsx               list, new post or one post, by the address
    editor/EditorList.tsx
    editor/PostEditor.tsx              Kind, audience and cover above one TipTap page (no Title or Summary inputs), Publish, Unpublish, Delete and the public and delete confirmations (the settings page's ConfirmPanel)
    editor/SaveStatus.tsx, AddMenu.tsx   the save line and the Add menu; the toolbar is TipTap's Simple Editor template, copied into `src/components/tiptap/` ([post editor, section 5](post-editor.md#5-the-toolbar-and-the-template)); post-fields.ts works out Title and Summary
    editor/editor-model.ts             the pure rules: request, limits, checks, autosave rules
    editor/save-queue.ts               the one-at-a-time queue
    editor/use-editor.ts               the hook joining model, queue and api (and the photo upload, loaded when a photo is added)
src/lib/post-media.ts                  the photo upload helper (post media)
Tests/NashaSite.Tests/
  unit/lib/post-text.test.ts (also covers post-extensions), ulid.test.ts, seo.test.ts (additions), swa-config.test.ts (addition)
  unit/components/journal/            list model, api, editor model, queue, PostBody and cards, addresses
  e2e/journal.spec.ts, journal-editor.spec.ts   every /api call stubbed
  dist-tests/journal-shells.test.ts   the built journal pages hold no post content, post and edit are noindex
```

`journal-api.ts` uses the site's resilient `fetch` and the generated types, converts each answer through `post-model.ts` and wraps it in the same `ApiResult` the logbook uses.

## 8. Accessibility

- **Headings:** the shell supplies one `h1` (index: "Journal", visible to screen readers only; post: the title the browser works out of the text ([post editor, section 2](post-editor.md#2-how-the-browser-works-out-the-title-and-the-summary)); editor: "Write a post"). Index cards are `h2`; inside a post the body headings start at `h2` (section 6). An untitled note has no heading of its own; its `article` is named by its date link (`aria-labelledby`).
- **Focus order:** header, skip link target `main`, (index) filter, posts, Load more; (post) Back link, body links, Play buttons, Edit link; (editor) back link, kind, audience, cover, the toolbar, the page (title first), Publish, Unpublish, Delete. Opening a panel moves focus to its first control; closing returns it to the button that opened it.
- **Live regions:** the index has one polite `role="status"` line ("10 more posts loaded", "No Blog posts yet", the error). The editor has a visible status text and a separate screen-reader line that speaks only events: first save, failures, deleted; publish and unpublish are spoken by the confirmation region under the buttons. A successful autosave is not spoken (it would repeat every 2 seconds).
- **Load more:** a real button (named "Load more posts"), reachable by keyboard, disabled while loading; the observer is only an extra trigger.
- **Filter:** four toggle buttons with `aria-pressed`, in a `role="group"` named "Show".
- **Images:** a photo draws the `alt` of its image node, which is empty (a decorative image) because nothing in the editor writes one; the cover has the title as its alt; it is drawn above the text only when the same photo is not already in the text (otherwise the page would show it twice), and it is always the list thumbnail.
- **Reduced motion:** nothing animates except the YouTube button's small hover; under `prefers-reduced-motion` that is removed. No scroll animation.
- **Targets:** buttons at least 44 px tall on a phone, as the rest of the site.
- **No colour alone:** state, audience and kind are words with an icon.

## 9. Contrast, both themes

Only pairs already measured in [site design, colour tokens](site-design.md#2-colour-tokens) are used, through the semantic tokens, so both themes follow:

| Use | Pair (light / dark ratio) |
|---|---|
| body text, card text | ink on surface (12.75 / 13.78) |
| dates, summaries, muted text | ink-muted on surface (7.67 / 8.28) |
| kind chips, links, focus ring | accent on surface (6.22 / 6.23) |
| Published chip | white on teal-ink (6.22) / night on teal (7.17) |
| confirmation panels | the settings page's amber panel classes, unchanged |

New CSS in `journal.css` (prose, blockquote, code, tables) uses the same tokens only. axe runs in both themes in the e2e specs for the three pages. Teal on white is never used for text.

## 10. Safety and privacy notes

- The island draws what the API sends; hiding something in the page is not access control (the server checks the audience and the Editor role on every call).
- A `Draft` or `Unpublished` post is read only in the editor (`state=All`, Editor and Owner); the post page reads published posts only, so a link to a taken-down post says "We can't find that post".
- The editor never sends the media list, and sends its calls one at a time so an older save never lands after a newer one.
- Audience starts at `owner`; `public` applies at once (section 4.3). Location in the text is the Editor's responsibility (posts.md section 8); the editor shows a one-line reminder under the Audience list when `public` is chosen: "Writing where we are now? Posts about a place are published after we have left it."
- Photo location is dropped by the browser pipeline before upload (`uploadPostPhoto` uses the default strip mode); nothing here touches `NOTE_PHOTO_METADATA`.

## 11. What the build taught

- **The editor's address:** `/journal/edit/` (list), `?new=<kind>` (a new post), `?post=<id>` (one post, read with `postId`). The first save rewrites the address to `?post=<id>`, so a reload opens the post.
- **Built shells have one `h1`** (a dist test requires it), so the post and editor shells show the loading message as the `h1` until the island draws the real one.
- **The photo pipeline is loaded when a photo is added** (`import()` in `use-editor.ts`): it pulls in `exifr`, which cannot be imported while the page is built, and writing text does not need it.
- **A re-render must not cancel the autosave timer**: the timer and the tab-hidden flush call the latest `saveNow` through a ref (an e2e spec caught the first version clearing it).
- Enums are numbers on the wire (Audience Public 0 to Owner 3; State Draft 0, Published 1, Unpublished 2; media status Pending 0, Ready 1); `post-model.ts` converts them in one place.

## 12. Navin: comments

| # | Choice | My proposal | Comments |
|---|---|---|---|
| 1 | Opening a Draft by id. | Settled by the contract: route 1 takes `postId` (Editor and Owner). Last write wins also removed the ETag and the conflict panel. | settled (2026-12-16) |
| 2 | Time zone for public readers: there is no public boat time-zone setting. | Show dates in `America/New_York` (the fallback the logbook uses) until a public setting exists. | Time zone for public reader should come from their browser just like any time we display today. |
| 3 | A single newline in Markdown: line break or space. | Line break, for notes typed on a phone. | agreed. **Void under TipTap** (2026-12-16): Enter makes a paragraph, Shift+Enter a line break.|
| 4 | Untitled journal notes show their text in the index, up to 600 characters, with their photos as the thumbnail. | Yes; longer ones show the start and "Read more". | yes|
| 5 | Leaving the editor with a `Published` post's edits not published: no `beforeunload` (it would break the back/forward cache). | A visible "Changes not published" status and a confirmation on the in-page back link only. | yes|
| 6 | `lib/ulid.ts` written by hand (20 lines) instead of a package. | Hand-written and tested; swap to a package if you prefer. | yes|
| 7 | The package registry (`npm.apple.com`) answered 401 from my sandbox, so `markdown-it` could not be looked up or installed. | I will try `pnpm install` after your go and report if it is still blocked. | okay. **Void under TipTap**: `markdown-it` goes; the TipTap packages have the same registry problem (section 6).|

## 13. What the reader page costs

TipTap is shipped to every reader's browser: the reader needs the editor's schema (ProseMirror, the core and the extensions of section 6) for the static renderer. Measured 2026-12-16 with `pnpm build`, following each island's static imports and gzipping each file (a throwaway script, not kept):

| Page island | Files | Raw | Gzip |
|---|---|---|---|
| `/journal/post/` (PostPage) | 12 | 451,009 bytes | 144,611 bytes |
| `/journal/` (JournalIndex) | 10 | 450,927 bytes | 144,242 bytes |
| `/journal/edit/` (EditorApp) | 17 | 503,577 bytes | 162,342 bytes |

- The one shared chunk `journal.*.js` is 474,689 bytes raw and about 149 KB gzip of those (measured 2026-12-16): TipTap's core, ProseMirror, the starter kit, Image, Link, Table, YouTube and the static renderer. The editor page's own chunk is 482,154 bytes raw and about 150 KB gzip (`@tiptap/react`, the toolbar, the Add menu).
- **Before (Markdown) is not measured:** `markdown-it` was removed from the install before this build, so the old code no longer builds. By the package's size it was about 30 KB gzip, so the reader page costs roughly 120 KB gzip more than it did.
- Only the journal pages load it (the islands' own imports); the other pages do not.
- **The decision for Navin** if that is too heavy: the small hand-written tree walker over the same JSON was rejected for now (no custom walker).

## 14. Code changes this requires

**Done 2026-12-16** on branch `agent/posts-tiptap`. The list is kept for the record. The packages were installed in the main checkout; the exact-version pins were copied into the lockfile's importer section by hand (the registry was unreachable from the agent), so run `pnpm install` once and check `pnpm-lock.yaml` does not change.

| File | Change |
|---|---|
| `Webs/NashaSite/src/lib/markdown.ts`, `markdown-rules.ts` | Delete. |
| `Webs/NashaSite/package.json`, `pnpm-lock.yaml` | Remove `markdown-it` (and its types); add the TipTap packages of section 6, exact versions, then `pnpm audit`. The lockfile is regenerated by `pnpm install` in a shell with registry access. |
| `Webs/NashaSite/src/components/journal/MarkdownView.tsx`, `YouTubeEmbed.tsx` | Replace with `PostBody.tsx` (section 6). `PostArticle.tsx`, `PostCard.tsx`, `PostPhoto.tsx` call it instead. |
| `Webs/NashaSite/src/components/journal/editor/PostEditor.tsx` | The textarea and the preview pane go; the TipTap editor and `PostToolbar.tsx` come. |
| `editor/AltTextPanel.tsx`, `editor/use-editor.ts` | The panel is deleted; `use-editor.ts` stops building `![alt](media:ID)` and inserts an image node; autosave sends the document as JSON text. |
| `editor/editor-model.ts` | Drop the Markdown helpers (`markdownExcerpt`, alt-text and `media:` checks); `MAX_BODY` 200,000 (mirror of the server's limit); an empty body is an empty document. |
| `Webs/NashaSite/src/components/journal/post-model.ts`, `journal-api.ts` | None expected: the body is still one string. |
| `Webs/NashaSite/src/lib/post-extensions.ts` | New (section 6). |
| `Tests/NashaSite.Tests/unit/lib/markdown.test.ts`, `markdown-rules.test.ts`, `unit/components/journal/MarkdownView.test.tsx` | Delete; replace with tests of `post-extensions.ts` and `PostBody.tsx` (a link with another scheme is dropped, an unknown photo id is the quiet box, no `<script>` survives). |
| `Tests/NashaSite.Tests/unit/components/journal/editor/editor-model.test.ts` | Remove the Markdown and alt-text facts; add the alt-text-required rule of the photo dialog. |
| `Tests/NashaSite.Tests/e2e/journal.spec.ts`, `journal-editor.spec.ts` | The stub bodies become TipTap JSON text; the editor spec types into the TipTap editor instead of a textarea, has no Preview toggle, and asserts the photo dialog's alt text requirement. |
| the unit test that searches the site for `dangerouslySetInnerHTML` | An open point (section 6): one allowed use in `PostBody.tsx`, or another way to put `generateHTML`'s output in the page. |
