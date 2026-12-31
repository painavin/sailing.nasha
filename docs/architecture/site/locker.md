# The Captain's Locker: guides as posts

> Feature: [Captain's Locker](../../features.md#captains-locker).
> Last updated: 2026-12-31 (no item number in the text; earlier: 2026-12-30 (no note about a dropped feature; earlier: 2026-12-21 (the role order Public, Crew, Lookout, Editor, Owner; earlier: built and on `main`; named guides; the Journal asks the route with `excludeKind=guide`; the sheet page is `noindex`). Reviewed by Navin 2026-12-21. It rests on [post blocks](../content/post-blocks.md) (built and committed) and on [posts](../content/posts.md).

## 1. The design in short

- **A Locker card is a post of a new kind, `guide`.** The radio emergency protocol, the safety briefing, the letters and the longer guides are written in the post editor with the layout blocks (callouts, columns of cards, blanks, labels, page breaks) and read through the post reader. There are no JSON files and no build step for content: **Navin writes and changes a guide on the site, as Owner, whenever he likes.**
- **Who reads it follows the post's audience** (Public, Crew, Editor, Owner; a Lookout reads as Crew) and its state (Draft, Published, Unpublished), exactly as for any post. A signed-in Crew member sees the Crew guides on the same page; an anonymous visitor sees the Public ones.
- **`/locker/`** is a page of cards in the site's theme (light and dark): one card per published guide the caller may read, each with the title, the opening words of the guide (the excerpt the Journal list already draws) and an Open link. It asks the same posts route the Journal uses, for the kind `guide`.
- **A card on [the Boat page](../../../Webs/NashaSite/src/pages/the-boat/index.astro)** named "Captain's Locker" opens `/locker/`; it sits above the Equipment card.
- **A guide opens on its own page**, `/locker/guide/?id=<postId>`, drawn by the post reader inside a **sheet page template**: a navy title banner with the post's title, cream paper (night blue in the dark theme), the sheet's footer line, and a **print layout** (Letter, the site's header, footer and menus hidden, the colours kept, the page breaks honoured, a Print button). The Journal's own post page does not change.
- **The editor is the existing one.** The Kind dropdown gets "Guide"; the blocks and the Add menu are there already. A guide is saved as a Draft, published, unpublished and deleted like any post.
- **Journal and Locker are separate lists.** The Journal page lists the kinds `blog`, `journal` and `recipe`; the Locker page lists `guide` only. A guide never appears in the Journal.
- **A PDF card and a link card are guides too** (section 5): a PDF is a guide with a **file block** (a download button for a PDF uploaded to the post); a link or a video is a guide whose body holds a link or the cookie-free YouTube embed that the editor already has. There is no second record type and no separate library.
- **Not built:** sections or headings between cards (a future item: a Section dropdown in the editor and a heading per section on the page), search, tags, a card summary field, comments, an email sign-up for new guides, a separate admin screen, JSON files.

## 2. Words

| Word | Meaning |
|---|---|
| Guide | A post of kind `guide`: a sheet or a page of advice, written in the post editor. |
| Card | One entry on `/locker/`: a guide, shown as a title, an excerpt and an Open link. |
| Sheet page | The page of one guide, `/locker/guide/?id=…`: the guide inside the sheet template (banner, paper, footer, print layout). |
| Blocks | The six layout blocks of [post blocks](../content/post-blocks.md). |

## 3. What changes in the code

| Where | Change |
|---|---|
| `Libs/NashaLib/Content/PostKinds.cs` | Add `Guide = "guide"` to the list of kinds. Nothing else in the store, the routes, the audience rules or the publish flow changes ([posts, section 3.4](../content/posts.md)). |
| Generated API types and `openapi.json` | Regenerated once (the kind is a string, so only the allowed list changes). |
| `Webs/NashaSite/src/components/journal/post-model.ts`, `editor-model.ts`, `post-format.ts` | `PostKind` gains `guide`; the Kind dropdown shows "Guide"; the kind's label in lists and on a post is "Guide". |
| Journal list (`journal-list-model.ts`, `JournalIndex.tsx`, `journal-api.ts`) and the posts route | **Built as:** the route `GET …/journal` has a new query value `excludeKind` (one known kind left out; `PostQuery.ExcludeKind`, applied by the store, in Cosmos as `c.kind != @excludeKind`). The Journal's All filter sends `excludeKind=guide`; the other filters send `kind`; the Locker sends `kind=guide`. Chosen over one call per kind because paging with three cursors is not possible, and over a client-side filter because a page of guides would show as empty. The editor's list sends neither, so it shows guides too. |
| `Webs/NashaSite/src/pages/locker/index.astro` and `components/locker/` | The Locker page: a heading, a short line, and a grid of cards (reuse the Journal's post card with the kind `guide`), a loading, empty and error state, and a link to the editor for Editor and Owner ("Write a guide"). |
| `Webs/NashaSite/src/pages/locker/guide/index.astro` and `components/locker/` | The sheet page: reads `?id=`, asks the posts route for that post (the same call as the Journal post page), draws it with `PostBody` inside the sheet template, with the Print button. A guide that cannot be read is a 404 page, never "forbidden" (as for posts). |
| `Webs/NashaSite/src/components/locker/sheet.css` | The sheet template: banner, paper, footer line, and the print layout (`@page` Letter with margins; hide the site header, footer, menus and buttons; `print-color-adjust: exact`; the light colours always; `break-inside: avoid` on callouts and cards; headings keep with their text). This is the first print style on the site. |
| PDF on posts (`Libs/NashaApi/Content/ContentApi.Media.cs`, `Libs/NashaLib/Common/Media/`) | A post's upload route also accepts `application/pdf` (the first bytes must be `%PDF-`, the size within `MediaOptions.MaxPdfMiB`); the media list item records a PDF; the read link is made as for photos, and only for a post the caller may read. The scans that list blobs already skip the post prefix. |
| `Webs/NashaSite/src/lib/post-blocks/file.ts` and `components/journal/blocks/file.css` | A seventh block, `file`: an atom node with the PDF's `mediaId` and its name, drawn as a download button (the reader swaps the read link into the address, as it does for a photo); a Add menu entry "A PDF" uploads and inserts it. |
| `Webs/NashaSite/src/pages/the-boat/index.astro` | One more card, "Captain's Locker", linking to `/locker/`. |
| `Webs/NashaSite/public/staticwebapp.config.json` | **No change was needed:** a route with no rule is open to anyone, and the pages are shells (what is shown is decided by the API per caller). |
| `Libs/NashaLib/Common/Visits/VisitPaths.cs` (visit paths list) | `/locker/` and `/locker/guide/` get their own row in the page allow-list. |
| Docs | This document, [posts](../content/posts.md) section 3.4 (the new kind), [site design](site-design.md) (the Boat page card), the feature entry, the README status. |

- **Built as (2026-12-21):**
  - The sheet page is kept out of search engines and the sitemap like a post page (`NOT_INDEXED_PREFIXES` in `lib/seo.ts` has `/locker/guide`); `/locker/` is indexable.
  - The sheet page shows a post of another kind, or one the caller may not read, as the same "We can't find that guide" message (a static host answers 200 for the shell; the server answers 404 for the post).
  - The print styles live in `components/locker/sheet.css`, in the page's own inline style (the CSS reaches only the sheet page); the light tokens for paper come from the `.print-light` class in `styles/global.css` and the cream paper from `--color-nasha-cream`. The `file` block's download button is not drawn in print.
  - The Locker page loads the guides 20 at a time (the route's largest page) and follows the cursor itself until all are in, so the A to Z order is of the whole list.
  - A cover must be a photo: a PDF cannot be the cover of a post.
- **The cards need no new field.** The title is the post's first heading; the excerpt is what the Journal list card already draws from the body.
- **Order of cards:** by title, A to Z, so the Locker reads as a stable list (the Journal is newest first).
- **Where the sheet page is cached:** like the Journal post page; public answers are cacheable, signed-in answers private.

## 4. Privacy and safety

- **A guide is a post**, so it follows the post rules: a Draft or Unpublished guide is never in a reading answer for anyone but Editor and Owner; what the caller may not read is a 404; Public means the world.
- **Never in a Public guide:** a person's name, passport or medical details, an email or phone number, the boat's current position or a location that breaks the [GPS fix privacy](../tracking/gps-fix-privacy.md) rules, and **where equipment is stowed aboard** (the public rule for the [Boat page](../../features.md#the-boat-page): names and makes only). The templates leave stowage lines blank, to be filled in by hand on the printed sheet. The call sign and MMSI are Navin's to publish and are blank by default. **There is no automatic check in this design**: the Owner is the writer and the reviewer.
- **Public photos carry no location or camera data** (the post pipeline strips them in the browser at upload, [photos and attachments](../logbook/photos-and-attachments.md)).
- **These are safety procedures.** A wrong step in a real emergency is worse than no card. Navin reviews every step before a guide is published; the sheets claim nothing like "official" and say "Know your own radio: read its manual and practise the DSC distress call in test mode where it has one." The draft state is the review step: nobody but the Owner and Editors sees a Draft.
- **No visitor tracking is added**: the Locker pages are page views like any page ([visit telemetry](../common/visit-telemetry.md)).
- **The wording and the layout are ours.** The standard Mayday and Pan-Pan calling procedure is the international procedure; the printed sheets Navin looked at (bethecaptain.com) were studied for structure only.

## 5. PDF and link cards

A PDF card, a link card and a video card need no new record type. They are guides.

| Card | How it is written | What the sheet page shows |
|---|---|---|
| PDF (a waiver, a manual, a checklist) | A guide with a title, a few lines, and the **file block** (the editor's Add menu, "A PDF": upload, then insert) | the title and text in the sheet, and a download button for the PDF (opens in a new tab) |
| Link | A guide whose body holds a link (the editor's link button) | the title and text in the sheet, with the link |
| Video | A guide whose body holds the cookie-free YouTube embed (the Add menu, "A YouTube video") | the title and the player |

- **The audience, draft and publish rules are the post's**: a Public guide's PDF is public; a Crew guide's PDF is for signed-in Crew; the read link is made for each reader and expires, so the sheet page asks again when it does.
- **A PDF is not cleaned by the server** (it can carry embedded photos with location, author names or hidden text), so the editor says so next to the "A PDF" entry and the Owner checks a file before publishing a Public guide. The server checks the first bytes and the size only.
- **Manuals, records and other crew paperwork** can be Crew, Editor or Owner guides with a file block, written the same way. They use one set of audiences, one editor and one upload path.
- **Invoices, surveys and anything with personal or money detail stay out of the Locker** (the Owner audience or the logbook notes' PDFs, which keep their own area rules); the Locker page lists Public and Crew guides only.
- **A click on a card always opens the sheet page** (one extra click for a PDF); opening the PDF straight from the card can be added later.

## 6. The two first guides

Both are written by Navin in the editor with the blocks, with the blocks (the radio emergency protocol already exists as a Draft in the local database). On production they are created by Navin through the editor, not by a script. The content rules of section 4 apply; the Ship's data and briefing lines that name a place aboard stay blank.

| Guide | Audience | Shape |
|---|---|---|
| Radio emergency protocol | Public | a dark notice and a gold DSC notice, four numbered cards, the red Mayday panel with its nine numbered steps and fill-in blanks, a dark "If no reply" band, the Pan-Pan panel, Ship's data in two cards, a closing band |
| Safety briefing | Public | a row of blanks (vessel, captain, date), ten numbered cards in two columns with fill-in lines and Yes / No boxes, a dark closing band with signature blanks |

### 6.1 Named guides

- A guide may have a **fixed name as its id**, so `/locker/guide/?id=<name>` is a stable link. The rule, and why only guides have it, is [posts, section 3.6](../content/posts.md#36-the-post-id-a-ulid-or-for-a-guide-a-name); the editor field is [post editor, section 2.3.1](post-editor.md#231-the-address-name-of-a-new-guide). The sheet page and the cards read the id from the post and need nothing else (they never parsed it as a ULID).
- **The three planned names:** `sailing-with-us` (the Our Story "Sailing with us" button links to it), `float-plan` and `emergency-information`. Navin creates them in the editor by typing the name when starting the guide; a name cannot be changed afterwards.
- A named guide that is a Draft, Unpublished or above the caller's audience is a 404 exactly like any other post, so a guessable name leaks nothing.

## 7. Tests

- **Unit** (`Tests/NashaSite.Tests/unit/`): the kind list and label; the Journal list excludes `guide`; the Locker card list and its states (loading, empty, error); the sheet page reading `?id=`; the Print button.
- **Dist-tests** (`dist-tests/`): the built `/locker/` and `/locker/guide/` pages are shells (no guide text built in), carry the print stylesheet, and the Boat page links to `/locker/`.
- **e2e** (`e2e/locker.spec.ts`, every `/api/*` call stubbed): the Locker page shows the stubbed cards and opens one; the Boat page card opens the Locker; axe in light and dark; keyboard use; the Print button is present.
- **NashaLib** (`Tests/NashaLib.Tests/Content/`): the guide-name rule, a name for a guide only (create and later saves), a taken name refused in every store, a Draft named guide a 404 below Editor; `guide` is an allowed kind; an unknown kind is still refused; a post accepts a PDF upload (first bytes `%PDF-`, size limit) and refuses a renamed non-PDF; the read link is made only for a post the caller may read; the blob scans skip it.

## 8. Streams and order of work

One agent builds this on a branch `agent/locker-guides`, because the pieces are small and share files: the kind, PDFs on posts and the file block, the Journal list change, the Locker page, the sheet page and template, the Boat card, the route rule, the visit path, the tests and the docs. Nothing is merged by the main session; Navin looks at a local server and says when to commit.
