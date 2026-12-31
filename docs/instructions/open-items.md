# Open items

> Last updated: 2026-12-31. The live list of what is still open, so a tangent never loses the main thread.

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

### 229. Close the last Leg when the boat is laid up, and show a Stay in progress (Navin, 2026-12-31)

- Today the last Leg stays Open until a later GPS fix arrives (the splitter is clock-free; a gap never ends a segment), so a boat laid up since 2025-07-06 still has an open Leg and no open Stay. Navin wants the algorithm to close that Leg and to show that the boat is on a Stay now. Decided by Navin: an Owner action only (no automatic rule), on the open Leg's card next to the eye button, with a confirmation and an undo; the Leg closes at its last GPS fix and a Laid up Stay starts there, open, created hidden (the Owner can show it or change its kind with the existing Stay kind button; a Laid up Stay counts in no night counter, a Stay the Owner sets to Marina does); the mark is stored and applied by every run and Reprocess.
- **Waits on:** Claude: the agent brief.

### 230. A Stay follows the same privacy rules as a Leg, with no exceptions (Navin, 2026-12-31)

- Today the newest Stay and an open Stay are withheld even with the rules off (delay 0), while the newest and open Leg are public. Navin wants consistency: a Stay behaves like a Leg under the same rules. Record it as a dated note with the old rule under "Was:" in the feature, and update every line that says a Stay's never are ([gps-fix-privacy.md](../architecture/tracking/gps-fix-privacy.md) Stay row 1 and the lines about the newest and open Stay). Lands together with #229.
- **Waits on:** Claude: the agent brief.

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
