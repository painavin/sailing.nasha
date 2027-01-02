# Open items

> Last updated: 2027-01-02. The live list of what is still open, so a tangent never loses the main thread.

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

### 296. Trial: can a code-made disabled account be enabled and signed in to? (Navin, 2027-01-02)

- The real Graph calls of #295 are unproven (create disabled and uninvited; PATCH `accountEnabled`). A code account made by `users create` was not found by the sign-in flow on 2026-12-09, so a re-enabled, import-created account may still fail to sign in, and a person who comes back through the sign-up window may clash with their disabled account (people.md says: always use `users enable`). The trial is in people.md under "Trial: disabled accounts with no invitation": create a disabled account for a spare address, `users enable` it and sign in, disable and sign in again (must be refused), sign up through the window with the same email. It changes a tenant, so it needs Navin's confirmation, on a test tenant, not the real one.
- **Waits on:** Navin: confirm the trial and which tenant.

### 312. Two points of the Money card server to confirm (Navin, 2027-01-02)

- (1) **Last 12 months** is the current calendar month and the eleven before it, not a window ending at this instant; a note dated later this month counts. Say if you want a sliding window. (2) The `NoteCosts` read in Cosmos (`IS_NUMBER(c.cost)`) has run only against the fake and SQLite stores; it needs one read-only run against a real Cosmos account before the first production use.
- **Waits on:** Navin: confirm the Last 12 months definition; a read-only live-Cosmos run of the store contract (with your endpoint variable) when wanted.

### 318. A note's cost counts on the date it was entered, not the date it was spent (Navin, 2027-01-02)

- The Money card dates a project note's cost by `RecordedAt`, which the server sets and nobody can edit, so an expense from last year entered today counts today (and in the wrong year across New Year). Inventory is fine: the purchase date is typed in.
- Options: (1) an optional "spent on" date on the note that the card uses, falling back to `RecordedAt` (recommended; a contract change, then an agent); (2) let an Editor change the recorded date (simpler, but rewrites the log's order and audit); (3) accept it and say so in the design.
- Decided (Navin): option 1. An optional `SpentOn` on the note (only with a cost; the form pre-fills today; null means `RecordedAt`; update with null clears it), used by the card as `SpentOn ?? RecordedAt`. Contract written in main (uncommitted); one agent `agent/spent-on` writes the code and the tests (none run); then staged into main.
- **Waits on:** the `spent-on` agent; then Navin runs the tests.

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
