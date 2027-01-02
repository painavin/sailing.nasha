# Open items

> Last updated: 2027-01-01. The live list of what is still open, so a tangent never loses the main thread.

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

### 234. An explicit switch for the public privacy rules, not "delay 0" (Navin, 2026-12-31)

- Today a delay of 00:00 also switches off the hold-back and the zones, so one number means two things, and the rules-off mode touches `PublicPassagesBuilder.Build`, `PublicPassageSource` and `PublicPassagesApi` (`privacyRulesOff`). Replace it with a separate on/off setting for the public privacy rules (Owner only, with the confirmation the delay has today), so the delay means only a delay. The Owner's current choice (delay 0, rules off) must carry over unchanged; the setting, its confirmation and every doc line about "delay 0" change together ([gps-fix-privacy.md](../architecture/tracking/gps-fix-privacy.md) section 8 and 17).
- **Waits on:** Navin: the go-ahead and the setting's name.

### 237. Say what `GapHours` does (Navin, 2026-12-31)

- `GapHours` is used by the cleaner (a gate not compared across a gap) and by the splitter (the gap speed rule), and the settings catalog text still says a gap "ends a segment", which it never does. Fix the label and the doc lines; no behaviour changes. The generated settings reference is regenerated, not edited by hand.
- **Waits on:** Navin: the go-ahead.

### 263. A project edit can get 412 after someone else's note or task write (Navin, 2027-01-01)

- Found by the #260 agent: the project edit and delete routes need `If-Match`, and a bump changes the project's ETag. Someone (or an assistant) writing a note while you have the project form open now makes your save fail with 412. The site reloads after its own writes, so ordinary use is unaffected. A fix would be on the site (reload on 412, or refresh the project's ETag after a note or task write), not on the server.
- **Waits on:** Navin: watch whether it bites; if it does, an agent changes the site.

### 272. Links are added and edited differently from files (Navin, 2027-01-02)

- Files, photos and links are all attachments, but a file is added one at a time and never replaced, while a link is added through a `links` list on `create_note`, `update_note`, `create_spare` and `update_spare`, and an update replaces every stored link and gives the kept ones new ids.
- **Decision (Navin, 2027-01-02):** every attachment works identically; a link is no exception. The same add route and tool (a link is `Ready` at once, no upload address), the same id for life, the same delete, the same read route (a link answers with its own address), the same audit entries. The `links` field is dropped everywhere (API, tools, site forms, docs, tests, generated files: every trace).
- **Waits on:** agent `agent/links-as-attachments`.

### 276. Nobody can change an attachment's caption or title from the site or the assistant (Claude, 2027-01-02)

- Found by the #272 agent: no route existed to change a file's caption or a link's title, so it added `PUT .../attachments/{id}` (`{caption | title}`, audited `note.attachment.update` and `inventory.attachment.update`) for notes and items. It has no site control and no assistant tool yet, so a caption or title can only be changed by the API. Decide whether a control in the attachments area and an `update_attachment` tool are wanted, or whether delete and add is enough.
- **Waits on:** Navin: decision.

### 277. `Attachments` on the note request is always refused (Claude, 2027-01-02)

- Found by the #272 agent: `ProjectNoteRequest.Attachments` (`NoteAttachmentRequest`) is still in the request and is always refused (400), a leftover of the old create-with-files path. Remove the field, its type, its check, the generated files and every doc and test that names it, or say why it stays.
- **Waits on:** Navin: go-ahead, then an agent (with the next attachment change).

## Future todo

Ideas that are not wanted now, one line each. Move one back to Open (with its details) when Navin asks for it.

| # | Idea |
|---|---|
| 84 | Record each pause inside a Leg (start, end, place), so a lunch stop can be shown |
| 119 | A separate store for what the Owner chooses, so a Reprocess needs no carry-over |
| 120 | Let the Owner edit a Stay's place by hand |
| 175 | Locker sections: a Section dropdown in the post editor (shown for the kind Guide), an optional `section` field on a guide, an ordered list of section names in Settings (for example Core tools, Checklists and guides, Skills videos, Case studies), a heading per section on `/locker/`, cards A to Z inside a section, guides with no or an unknown section under "More" ([locker](../architecture/site/locker.md)) |
| 190 | Boat check-in ingest wired to Readings: build `/api/boat/checkin` (only the token validator and a trial echo exist) so it calls `ReadingsFeed.ApplyAsync`, `ApplyPointsAsync` and `ApplyRunsAsync` and returns `GetRecordedPathsAsync` with `recordedPathsVersion`; the boat gateway is built against that contract |
| 202 | Connector rate limit (Functions host concurrency settings; per-caller needs API Management) and audit volume if read calls grow |
