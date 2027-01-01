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

### 231. Audit log you can search: an index, an Owner route and an assistant tool (Navin, 2026-12-31)

- Today the audit log is write only: one immutable append blob per vessel per UTC day, no index and no read side, so "when was project X last changed" or "show me every time it was modified" means reading blobs by hand. Wanted: (1) a coverage review: a list of realistic questions, each checked against what an entry records today, writers fixed where an entry lacks context (for example a note or task entry recording its project), and the missing actions (post create and update, person create and update, device certificates, commands, alarm responses) proposed to Navin, not added; (2) a rebuildable Cosmos `audit` container as the index (the blobs stay the record), written after the blob append, with a rebuild command; (3) an Owner-only search route (404 below Owner); (4) the Owner-only read tool `search_audit_log`. Navin deploys the Bicep change after a preview.
- **Waits on:** an agent.

### 232. The Owner's end-of-Leg mark and the Reprocess loss confirmation (Claude, 2026-12-31)

- The mark that ends a Leg is not counted in a Reprocess's "Owner choices lost" confirmation, and a Leg that changes its start loses the mark silently. Decide whether the confirmation should count the mark and whether a Leg that moves its start should keep or warn.
- **Waits on:** Navin: decision.

### 233. One future-time limit: 15 minutes at ingest, no untrusted time in the builder (Navin, 2026-12-31)

- Today the ingest and the Garmin import reject a GPS fix more than a day ahead of the clock (`GpsFix.MaxFutureSkew`), while the public builder treats anything more than 15 minutes ahead as an untrusted time (rule 5, Stay row 2). Navin: 15 minutes is enough and anything above it is thrown away. Set `MaxFutureSkew` to 15 minutes at the door (ingest and import), and remove the untrusted-time handling from `PublicPassagesBuilder` (`FutureTolerance`, the trusted-time concept, rule 5, Stay row 2, their counters, tests and doc lines, and the fixed-limit entries), as a dated decision with the old rule under "Was:". A read-only look at production for stored GPS fixes more than 15 minutes ahead of their receipt.
- **Waits on:** an agent.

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
