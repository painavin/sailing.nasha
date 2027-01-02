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

### 304. The Logbook home list grows the page; share one scroll-box wrapper (Navin, 2027-01-02)

- Navin (2027-01-02): consistency. The Logbook home pane (`LogbookHome.tsx`: the Projects list, the Maintenance jobs list, and the Tasks-for and search views over it) keeps "Load more" but must not make the page longer. Inventory (#303) already does it with a bounded `.inv-scroll` box and `MoreControl`'s `root`. **One shared scroll-box wrapper** serves both. Not in scope (Navin): the Journal (public index and editor list), the project page's notes log, the admin People list; the Stats visits card is already bounded; the Locker and Where do not grow.
- Built on `agent/list-scroll` (commit `330623b0`): `ScrollBox.tsx`, `.lb-scroll` in `logbook.css` (moved from `inventory.css`), used by Inventory and the Logbook home (one box holds the search table, the main table and the load-more control). Staged into main, not committed. Findings: #309, #310. Brief: `.nasha-data/list-scroll-agent-brief.md`.
- **Waits on:** Navin: look at the Logbook home, run the full `pnpm test:e2e`, then commit.

### 309. The Logbook home box is a tab stop even when the list is short (Navin, 2027-01-02)

- Found by the #304 agent: the scroll box on the Logbook home is always a focusable named region, even when the list is short, empty or does not scroll; Inventory renders it only when there are rows. Harmless (axe passes) but one extra tab stop.
- **Waits on:** Navin: leave it, or render the box only when there are rows.

### 310. A short first part auto-loads the next part on the Logbook home (Navin, 2027-01-02)

- Found by the #304 agent: with auto-load on, a short first part sits fully inside the box, so the marker is in view and the next part loads at once, without the reader scrolling; one or two parts can load that way. The page does not grow. The e2e default of no observer hides it.
- **Waits on:** Navin: accept it, or have the box keep the marker out of view until the reader scrolls.

### 311. The Maintenance list has no money card (Navin, 2027-01-02)

- Navin: "it seems like there is no money card for the maintenance; we need to add one." Today `LogbookHome.tsx` shows the money totals only for Projects (`const money = settings.canSeeMoney && !jobs`), so the Maintenance jobs list has none. It is by design today: the dashboard's `money` is for `kind=Project` only and "a job is in no project total" ([logbook section 5](../architecture/logbook/logbook.md)); a job's own note costs and spent are shown on its page. A card for jobs is a server change (the dashboard's `money` for `kind=Maintenance`) and a site change. Not yet designed: what the card should total (budget and spent per currency, as for Projects, or spent this year or per series), whether Maintenance jobs carry a budget and spent at all, and who sees it (the same Money rule as Projects).
- Navin (2027-01-02): jobs carry no budget; the card is flexible on every tab (period: all time, a calendar year, this year, last 12 months; group by total, year, month, category; series on Maintenance; budget versus spent on Projects); everything is USD, so no currency blocks. Design written: [money-card.md](../architecture/logbook/money-card.md), with six decisions for Navin (section 11), among them removing the project `currency` field and leaving spares out.
- **Waits on:** Navin: review the design and answer its decisions; then the main session writes the contract and an agent builds it.

### 306. Leftovers from the settings set by hand (Navin, 2027-01-02)

- Candidates the #305 agent did not flag, for Navin to confirm: `Nasha:Alerts:PushoverSubscriptionUrl` (the address of this site's Pushover alarm app; site-specific only if the new site uses a different app; carried today); `Nasha:Basemap:GeoNamesPublic`, `GeoNamesPrivate`, `SeamapPublic`, `SeamapPrivate` (display switches that work only once the file is chosen; harmless, carried); `Nasha:Public:PrivacyZones` (coordinates only; carried). Not wired, so neither exported nor imported today, but to be flagged when wired: `Nasha:Alerts:Devices`, `Nasha:People:Invitations`, `Nasha:General:ContactForwardTo` (the catalog test does not catch these yet).
- `PersonMapRules.MapRecipients` and its test in `PersonMapFacts` are unused now (recipients are never imported): delete them, or keep.
- No test runs `ArchiveImportRunner` end to end and checks the "set by hand" line there (it is covered through `SettingsImporter`).
- **Waits on:** Navin: confirm the candidates, and say whether to delete the unused code.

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
