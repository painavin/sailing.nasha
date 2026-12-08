# Project tracking: landing page prototypes

> Only the approved prototype, **D** (`d-chart-log.html`, decision #41), is kept; prototypes A–C and the screenshots were removed on 2026-12-08. References to them below are history.

**Status:** DRAFT · last updated 2026-12-08

Four static mock-ups of the logbook's project landing page (P1, P2, part of P3), for Navin to choose between. Each file opens by double-clicking: inline CSS and JS, no network, no build step, sample data only. All four use the same fictional 14 projects and a fixed sample date (Tuesday 8 December 2026), so they compare like for like. D adds to that data: Blocked reasons, the rigging project moved to Blocked, created and due dates, and note entries with photos and documents.

| File | Approach |
|---|---|
| [`a-dashboard.html`](a-dashboard.html) | Status panels, a sortable list and a detail pane |
| [`b-board.html`](b-board.html) | A board with one lane per status |
| [`c-next-up.html`](c-next-up.html) | "Next up": the tasks that need doing, then projects by state |
| [`d-chart-log.html`](d-chart-log.html) | A with Navin's changes: assignee filter, full-page detail, a dated notes log with photos and documents, Blocked status, four dates |

**Common to all three**
- **Prototype bar** (dashed, top of the page): switch between *Owner or Editor* and *Crew*. In the Crew view, budget and cost are never rendered, as the API won't send them (decision #36). URL parameters `?role=crew`, `?theme=dark|light|system` and `?project=<id>` (for example `watermaker`) open a given state.
- **Brand:** the page-4 tokens copied from `Webs/NashaSite/src/styles/global.css` and the interim emblem. No red, orange or purple. Overdue is shown as an inverted navy tag (mist in dark) with a warning icon and the words "Overdue N days". System fonts stand in for Bodoni Moda and Figtree.
- **Status is text plus a shape:** each status chip has its own icon (ring, half-filled, pause, target, tick, slash) as well as its own colour. Tasks show *To do*, *In progress* or *Done* with a box icon. Priority is a word, and High also gets a flag.
- **Accessibility:** a skip link, real headings and landmarks, labelled radio groups and selects, a 3 px focus ring in the accent colour, focus moved to the detail heading and back again, and Esc to close the detail view. Reduced motion is respected (the only animation is B's dialog).
- Tasks are assigned only to Navin or Shannon (decision #37). Categories are placeholders.

## A: chart table (`a-dashboard.html`)

A navy header band with the hull-ribbon stripe, then seven tiles: Active, Planned, Waiting for parts, High priority, Completed, Overdue tasks and, for Owner and Editor only, money for open projects. Clicking a tile filters the list. Below that is a list of every project with sortable columns (`aria-sort`); on a phone the rows become stacked cards with a Sort menu. On desktop the right-hand pane shows *Recently updated* plus marked placeholders for maintenance (P4) and boat status. Choosing a project replaces the pane with its detail; on a phone the detail opens full screen.
**Best at:** covering every P3 panel and answering "how are we doing overall", including the money. **Trade-offs:** the densest of the three. On a phone you have to scroll a long list to find what to do today, and the table is hard to read in sunlight at small sizes.

## B: board (`b-board.html`)

Five lanes: Planned, In Progress, Waiting for Parts, Testing and Complete, with Cancelled folded into a section at the bottom of Complete. Each card shows the category, priority, one segment per task, the next task with its owner and timing, what a Waiting-for-Parts project is waiting for, and (Owner and Editor only) a spend bar. Lane headers total the money. Filters: by person, High priority only, and Updated this week. On a phone the lanes swipe sideways, with status tabs that jump between them. The detail is a native modal `<dialog>` with a task table.
**Best at:** seeing the work pipeline at a glance on a laptop, and later, if Navin wants it, moving a project by changing its status. **Trade-offs:** on a phone you see one lane at a time, so nothing ranks today's work across lanes. Overdue tasks are spread over several lanes. Maintenance and boat status have no natural place on a board, so they're left out.

## C: next up (`c-next-up.html`)

One column of large type and large tap targets, led by the date and a one-line summary ("2 overdue and 1 due today, then 9 more this week…"), with a *Whose list* switch (Everyone, Navin or Shannon). Then come *Needs attention* (overdue and due today), *This week*, *Waiting for parts*, *On the go* (cards with progress rings), *Planned*, *Finished or dropped*, *Latest updates* and a placeholder for maintenance. Owner and Editor also see an open-budgets strip. The detail is its own view (`#project/<id>`, so the back button works): still-to-do tasks first, done tasks folded away, then the details and money.
**Best at:** the phone on the boat. It answers "what do I do next" without any scrolling or sorting, and its big, high-contrast rows hold up in sunlight and at night. **Trade-offs:** there's no single sortable list of every project, and the money is a summary rather than a breakdown. Its sections are rules we'd have to agree on (what counts as "this week", what "needs attention" includes).

## D: chart table with a notes log (`d-chart-log.html`)

D is A with Navin's changes.
- **Assignee filter:** a *Tasks for* switch (Everyone, Navin or Shannon) next to the heading. It narrows the count panels, the list, Recently updated and the "Next task" column to projects with tasks for that person.
- **State in the URL:** the filter, the Show menu, the panel filter and the sort are kept in the query string (`?who=navin&sort=priority`), so Back and reload restore them.
- **Full-page detail:** opening a project shows its detail as its own full-width view at `#project/<id>`. The browser's Back button returns to the list with the filter, sort and scroll position kept, and focus goes back to the row. Below 1440 px the side pane (Recently updated and the placeholders) moves under the list, so every column fits.
- **Blocked replaces Waiting for Parts.** A Blocked project carries a required *Blocked because* reason, shown under the title in the list and in a box on the detail. The sample has two parts reasons and one other ("Rigger booked for 6 January"). The count panel is now *Blocked*, and task statuses are *To do*, *In progress*, *Blocked* and *Done*.
- **Four dates per project:** *Created* (set automatically, read-only), *Started*, *Finished* and *Due* (optional; "No due date" when empty).
  - Due is a sortable column on desktop and a "Project due" line on phone cards.
  - An open project past its due date gets the same navy "Overdue N days" tag as tasks: LiFePO4 by 3 days and the bilge pump by 2. Eight of the 14 sample projects have a due date.
- **Notes are a dated log,** newest first. Each entry shows who wrote it, when it was recorded and the text. The latest **3** show by default, with older ones behind "Show N older notes".
  - **Add note** (Editor and Owner only) opens a form with the text and an **Attach** button. It accepts photos from the camera or library and PDF files.
  - Chosen photos show as thumbnails with a description field. PDFs show as file chips (icon, name, size) with a "Receipt or invoice: Editor and Owner only" checkbox. Each item has a Remove button.
  - Saving stamps the entry with the sample date (8 Dec 2026) and the browser's current time.
  - The form notes that photos are stored with location and camera data removed (S7).
- **Photos** open in a full-screen lightbox. It is a native modal `<dialog>` with Tab kept inside it, Esc to close, the arrow keys (and buttons) to move between photos, and a caption with who added it and when. Focus returns to the thumbnail. Sample photos are CSS gradients with an icon and a "Sample photo" tag.
- **Documents** show as file chips with the name, "PDF", the size and the page count. A chip opens a placeholder viewer with a mocked Download button and where the file is kept in the documents area (F1).
- **Crew view:** read-only. Crew see notes, photos and ordinary documents, but no Add note form, no money area and no receipts or invoices. Those attachments are left out entirely, not hidden.
- **Task notes stay a single field.** Tasks are small and short-lived, and their history belongs in the project's log, where one entry can cover several tasks. A second log per task would double the API and UI for little gain. This is easy to revisit if tasks start to carry real history.
- **Notes are append-only** in this prototype. **Decided 2026-12-08 (decision #41): notes can be edited and deleted**, each change audited (X4); the build adds Edit and Delete to each entry for Editor and Owner.

**Best at:** everything A does, plus the history of a job with its evidence (photos, manuals, receipts) in one place. **Trade-offs:** the detail page is long on a phone, which is why older notes fold away. Note entries and attachments add the most API surface of any prototype.

### Data-model implications for the API contract

- **Project:**
  - `status`: one of `Planned | InProgress | Blocked | Testing | Complete | Cancelled`. `Blocked` replaces `WaitingForParts`.
  - `blockedBecause`: a string, required when `status` is `Blocked` and rejected otherwise.
  - Dates: `createdAt` (a timestamp, set by the server, read-only), `startDate`, `completedDate` (optional) and `dueDate` (optional). `completedDate` and `dueDate` must be on or after `startDate`.
  - "Overdue" is derived, not stored: `dueDate` before today and the project still open. Today is in the boat's time zone (an open point).
  - The project's `notes` string is replaced by `noteEntries`.
- **Task:**
  - `status`: one of `ToDo | InProgress | Blocked | Done`.
  - It keeps a single `notes` string.
- **NoteEntry:** `id`, `projectId`, `createdAt` (set by the server, never typed), `author` (from the sign-in token: Navin or Shannon, decision #37), `text`, and `attachments[]`. Entries can be edited (text only) and deleted by Editor and Owner (decision #41); every change is written to the audit log (X4).
- **Attachment:** `id`, `type` (`photo | document`), `fileName`, `contentType`, `sizeBytes`, `caption` or `altText` (photos), `pageCount` (documents, optional), and `money` (boolean; true for receipts and invoices).
  - Photos are stored with EXIF and GPS removed (S7).
  - Documents live in the documents area (F1), and the entry links to them.
  - `money: true` puts the attachment in the Money area (decision #36). The API leaves those attachments out of every Crew response, rather than the UI hiding them.
  - An entry whose only content is a money attachment would look empty to Crew. Either require text or leave such entries out for Crew.
- **Lists:** the project list can return note, photo and document counts per project (already filtered by role), so the list doesn't need every entry.

## Recommendation

**First round (A–C):** make C the landing page, and add A's sortable list as an "All projects" view one tap away. The page will mostly be used on a phone aboard, and C is built for that. A's table, tiles and filters are the right tool for planning at a desk and for checking money as an Editor or Owner. B is the nicest to look at on a laptop, but on a phone it repeats what C does less well. Keep it in mind as an optional desktop view if status changes by drag-and-drop ever become wanted.

**After D:** D is the most complete design and the best base for the build. Its detail page (Blocked reason, four dates, tasks, the notes log with attachments) suits the whole logbook. On the phone its list is still long, so C's "Needs attention / This week" lists are worth adding above D's panels as a later step.

## Open points for Navin

- **Task statuses:** P2 doesn't list them. A–C use *To do*, *In progress* and *Done*; D adds *Blocked*, as Navin asked.
- **"Waiting for" text:** B and C take it from the first sentence of the project's notes. D replaces it with a required *Blocked because* field.
- **Alert colour:** overdue stays in brand (inverted navy). If something louder is wanted, a dedicated alert token would need choosing, one that doesn't echo pages 6–7.
- **D:**
  - ~~Should notes stay append-only?~~ No: editable and deletable (decision #41).
  - Is 3 the right number of notes to show before folding?
  - Should "today", for overdue, be the boat's local date?

## How these were checked

- **Contrast:** every text and background pair the prototypes use was computed with the WCAG formula, and all pass AA. The status chips range from 5.31 (Testing, teal ink on tint) to 15.87, and the bars and borders pass 3:1. The project's own pairs are in [site-design §2](../../../docs/architecture/site-design.md).
- **axe-core 4.14.1** (WCAG 2.0, 2.1 and 2.2 A/AA) ran in Edge through the Playwright MCP on 68 states, with no violations:
  - A, B and C: two themes, phone and desktop widths, and the Owner, Crew and detail views.
  - D, at the same themes and widths: those views plus the Navin filter, the Crew detail with documents, the note form, the lightbox and the document viewer.
  - axe could not judge contrast for text over the sample-photo gradients and inside the open dialogs; those pairs were checked by the formula above.
  - Automated checks don't replace a manual screen-reader pass, which hasn't been done.
- **D's behaviour was scripted in Edge, and every check passed:**
  - Back keeps the `who` filter and the sort, restores the rows and focuses the project again.
  - "Show 2 older notes" expands the list.
  - The lightbox: Enter opens it, the arrow keys move and wrap round, Tab stays inside, Esc closes it and focus returns to the thumbnail.
  - The note form:
    - Saving an empty note shows an error.
    - Picking two image files and removing one works.
    - A saved note appears first, stamped "8 Dec 2026, HH:MM", and takes focus.
  - Attachments:
    - A picked PDF shows as a chip with the receipt checkbox, and once saved, carries the Editor and Owner marker.
    - Crew see 1 of the watermaker's 2 documents, and no receipt.
  - Due:
    - Sorting by Due puts LiFePO4 and the bilge pump (overdue) first.
    - Crew get no money in the list.
  - File picking was simulated by giving the input real `File` objects. The real phone camera and file chooser haven't been tried.
- **Screenshots** are in [`screenshots/`](screenshots/), named `<a|b|c|d>-<phone|desktop>-<light|dark>.png`. Phone is 390 px wide and desktop 1280 px; both are full page. Extra states:
  - A–C: `-detail` (phone light, desktop dark; these capture the visible screen only), `-crew` and `-crew-detail` (desktop light).
  - D:
    - Filter set to Navin: `d-desktop-light-navin`, `d-phone-dark-navin`.
    - Detail with the notes log and photo entries: `d-phone-light-detail`, `d-desktop-dark-detail`.
    - Blocked project with documents: `d-desktop-light-blocked-docs`, `d-phone-light-docs`.
    - Document viewer: `d-phone-light-docviewer`.
    - Lightbox: `d-desktop-dark-lightbox`, `d-phone-light-lightbox`.
    - Note form with a photo and a PDF receipt attached: `d-phone-light-compose`, `d-desktop-light-compose`.
    - Crew views: `d-desktop-light-crew`, `d-desktop-light-crew-detail`, `d-desktop-light-crew-docs` (receipt left out), `d-phone-dark-crew-detail`.
