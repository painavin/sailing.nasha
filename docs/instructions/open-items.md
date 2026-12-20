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


### 159. Documents library (Navin, 2026-12-16)

- **Feature:** [Documents library](../features.md#documents-library) (Planned; only PDFs on logbook notes exist). Following the [feature-builder](../../.claude/skills/feature-builder/SKILL.md) process; **step 1, the discussion with Navin, is under way.** Related: [Equipment register](../features.md#equipment-register) and [Maintenance and safety expiry](../features.md#maintenance-and-safety-expiry) (both Planned; expiry reminders overlap), the posts upload pipeline (`Libs/NashaLib/Common/Media/`), areas `Documents` (Editor read and edit) and `CrewDocuments` (Crew read, Editor edit) in `Areas.cs` and [security.md](../architecture/common/security.md).
- **Decided in the discussion (Navin, 2026-12-16):** one list, an audience per document (Crew, Editor or Owner; Editor and Owner write), not two folders; a document is a record (title and file) plus the file in the private media container, reusing the upload pipeline of the posts; **no expiry date and no links to projects or equipment** (these are manuals and records; the expiry and links were removed from the feature entry); keep it simple.
- **Waits on:** Navin: the last few questions (kind list, file types), then the design document review.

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
