# Open items

> Last updated: 2026-12-20. The live list of what is still open, so a tangent never loses the main thread.

## How to use this list

- Every item has a **number that never changes**. A new thing gets the next number. It does not take the place of an item.
- When an item is done, it moves to [closed-items.md](closed-items.md) (one row, with the date) and is removed from this document.
- Each item says who it waits on: **Navin**, **an agent**, or **Claude** (main session).
- Starting a tangent: Anything that is not on this list is a tangent and gets added to the list. When that is finished, the item is deleted and we return to next item on the list. Write in chat "tangent: X, return to #N" when a new item is added to the list. When the tangent is merged or dropped, the reply ends with "Back on the list: next is #N".
- **Agent reports are triaged before the reply.** Each unresolved finding, follow-up, decision for Navin or oddity an agent lists becomes an item with a number and who it waits on, or is named as accepted. The reply says "added as #N" for each. A report that is not triaged is not finished.
- **Anything noticed while working** (a failing test, a stale doc line, a limit found in passing) goes on the list the same way.
- **Future todo:** an idea that is not wanted now goes in the Future todo table (after the Open section, at the end of the file) with its number and **one line**. The details are not kept in this file: write them when the idea moves back to Open (Navin asks for it).
- **Closed items** live in [closed-items.md](closed-items.md): the `#` column holds only the item number (blank when the work had none); the words go in the `Item` column. One row per closed item, newest first, with the date in the last column.
- **Keep the Open section sorted by item number, lowest first** . When adding or closing an item, put it in its numeric place.
- **Commit the list.** After changing the list, commit it with the next commit, and say so when it is sitting uncommitted.
- At the end of a session, update the status section of [docs/README.md](../README.md) from this list.

## Open


### 173. The Captain's Locker (Navin, 2026-12-20)

- **Feature:** [Captain's Locker](../features.md#captains-locker), design [locker](../architecture/site/locker.md) (draft for review). **Decided (Navin, 2026-12-21):** a Locker card is a post of the new kind `guide`, written in the post editor with the six layout blocks (built and committed, `2335faea`); `/locker/` lists the guides; a card on the Boat page opens it; a guide opens on a sheet page with a title banner and a print layout. A PDF, a link and a video are guides too: PDFs become an allowed file type on posts, with a `file` block; the Documents library (was #159) is dropped. The radio emergency protocol exists as a Draft in Navin's local database.
- **Branches kept:** `agent/post-blocks-integration` holds the temporary trial pages (`/trial/blocks/`, the three sample bodies) and the six block branches; delete only when Navin says.
- **Found by the block agents:** the unit tests run in `node` with no DOM library (adding jsdom or `@tiptap/html` is Navin's call); the site has no print styles (the sheet template brings the first); the e2e edits to `journal-editor.spec.ts` (table actions, New post) were only read, not run.
- **Built and pushed (2026-12-21):** committed to `main`; the branch `agent/locker-guides` is a leftover. Done: kind `guide`, `excludeKind` journal filter, PDFs on posts, `file` block, `/locker/`, sheet page and print styles, Boat card, tests, docs. Not seen in a browser yet.
- **Waits on:** Claude: start a demo server for Navin; Navin: look at it, say when to merge, write the two first guides in the editor (not seeded), whether to add a DOM test library.

### 176. Locker: a print check not done (Claude, 2026-12-21)

- The full `pnpm test:e2e` ran green on 2026-12-21 (485 passed, 7 skipped, none failed), including the 18 Locker specs. Still not seen in a browser: the print layout (hidden header and footer, light colours, page breaks) and `astro check`.
- **Waits on:** Claude: a print preview check, with Navin's look at the Locker.

### 177. Locker: the Cosmos list query is unproven (Claude, 2026-12-21)

- The journal route's new `excludeKind` (`c.kind != @excludeKind`) ran only against the in-memory and SQLite stores, not Cosmos.
- **Waits on:** Claude: check the query text against the Cosmos container's indexes (and run it against Cosmos when it is first deployed, read-only).

### 178. Docs: post-blocks.md still describes a trial (Claude, 2026-12-21)

- [post-blocks.md](../architecture/content/post-blocks.md) says the six blocks are on `agent/post-blocks-integration` with a temporary `/trial/` page; they are on `main` now and the trial branch and pages are to be deleted.
- **Waits on:** Claude: rewrite its status line; Navin: say when the `agent/post-blocks-integration` branches may be deleted (listed under #173).

### 179. Locker pages do not highlight the Boat tab (Navin, 2026-12-21)

- The tab follows the page path (a dist test enforces it), so `/locker/` highlights nothing. An override broke `site-shell.test.ts` and was removed.
- **Waits on:** Navin: leave it, or have the tab rule know the Locker belongs to the Boat tab.

### 181. A print version of a journal post (Claude, 2026-12-21)

- **Decided (Navin, 2026-12-21):** the only recipe-related feature wanted. Printing a Journal post page (blog, journal or recipe) prints the post on its own, with no header, footer or menus, light colours and the blocks' page breaks honoured, and a Print button. The Locker's `sheet.css` on `agent/locker-guides` is the first print layout and can be shared.
- **Waits on:** Claude: start after the Locker branch is merged (it touches the same styles); Navin: the word to start.

### 182. Float plan as a Locker guide: what happens to the overdue alarm (Navin, 2026-12-21)

- **Decided (Navin, 2026-12-21):** the float plan and the emergency information are guides in the Locker, not a feature. A guide is text with fill-in lines, so the server cannot know the destination or the expected arrival.
- **Open:** [alarms.md](../architecture/notify/alarms.md) (section 5, the "float plan overdue" alarm and the Lookout alert), the settings `Nasha:Alerts:FloatPlanLookout` and `FloatPlanMarginMinutes`, and the Lookout role text ("emergency information, float plans") all assume a stored float plan. Drop the overdue alarm and those settings, or keep a minimal stored float plan (destination and expected arrival) that feeds the alarm. A safety alarm is never removed as a side effect, so nothing was changed.
- **Waits on:** Navin: drop the alarm, or keep a minimal stored float plan; and whether the Lookout reads Crew guides.

### 184. Named guide addresses (an agent, 2026-12-21)

- **Decided (Navin, 2026-12-21):** a guide may be given a fixed name instead of an auto-made id, so `/locker/guide/?id=sailing-with-us` is a stable link (Our Story's "Sailing with us" button, the float plan and emergency sheets). Only guides; other kinds keep ULIDs.
- **Waits on:** an agent (`agent/guide-names`), launched 2026-12-21; then Navin: write the guides `sailing-with-us`, `float-plan` and `emergency-information`.

## Future todo

Ideas that are not wanted now, one line each. Move one back to Open (with its details) when Navin asks for it.

| # | Idea |
|---|---|
| 84 | Record each pause inside a Leg (start, end, place), so a lunch stop can be shown |
| 100 | Detect a Stay's kind (anchor, mooring, marina) automatically; Navin sets it by hand today |
| 101 | Let the Owner change a Stay's kind (and hide it) from a phone |
| 119 | A separate store for what the Owner chooses, so a Reprocess needs no carry-over |
| 120 | Let the Owner edit a Stay's place by hand |
| 144 | GPS tracking work not built yet is listed in the feature entries (`features.md`, `position-data.md` section 10, `gps-fix-processing.md` section 14); two things wait on Navin: the MapShare password secret in Key Vault and the wording of the public location override text and the AIS reminder |
| 157 | Documentation polish: the leftovers of the closed documentation items |
| 168 | Reprocess and review leftovers: `ProcessApi.FailureText` wording, a stored `Stopped` summary on the card, the CLI not printing the pinned end, the unmeasured `CountUpToAsync` query, the `Nasha:Data:` Export and Reset lock guard, a hide slipping past the lock, the dry pass's memory, `AlertFixture.cs` header, a `Local/ui` step in `scripts/check.sh`, a stale comment in `VisitSinks.cs` and a line in `basemap-and-places.md` |
| 169 | Reprocess duration against the 10-minute host timeout: the first production Reprocess (2026-12-20, 26 segments, one chunk) took about 1 s of work (read 520 ms, split 26 ms, lookups 210 ms, write 102 ms), 72 lease renewals and a longest gap of 156 ms of the 60000 ms lease; add a resume point only if a run nears the limit as the history grows |
| 170 | Alarm unknown-send leftovers (was #167): cancel by tag on a real emergency receipt has only been run against a fake Pushover; the site card's two failure texts ("It may have rung; it was cancelled by tag.", "It may be ringing; cancel failed.") have no e2e or unit case (`test-alarm.spec.ts` line 216); a failed cancel by tag is not retried by a timer (accepted); when the alarm sources are built: tag each send per person per run, run a step's actions in order, poll every receipt, feed a trusted monotonic clock, add the Owner-friendly unset-recipients text ([alarms.md](../architecture/notify/alarms.md)) |
| 171 | Public files and the Our story carousel, leftovers (was #160): the token is not renewed for photos loaded later; `BASEMAP_PRECONNECT_ORIGIN` pre-connects for the basemap only; nothing is announced to screen readers while the carousel turns (Swiper turns it off during autoplay, by design); separate rate-limit buckets per visitor behind the proxy are unit-tested (last public `X-Forwarded-For` entry) but not proven live |
| 172 | Blog and journal posts, leftovers (was #158): run `LiveCosmosPostStoreContractFacts` once a test Cosmos account exists (it refuses `svnasha-cosmos`; set `NASHA_COSMOS_TEST_ENDPOINT`); run `pnpm audit` again when `svgo` moves to `css-what` 8.1.0 or later (3 moderate findings, build time only; Astro 7.5.2 and `svgo` 4.1.0 do not yet; Navin decided to wait, no override) |
| 175 | Locker sections: a Section dropdown in the post editor (shown for the kind Guide), an optional `section` field on a guide, an ordered list of section names in Settings (for example Core tools, Checklists and guides, Skills videos, Case studies), a heading per section on `/locker/`, cards A to Z inside a section, guides with no or an unknown section under "More" ([locker](../architecture/site/locker.md)) |
