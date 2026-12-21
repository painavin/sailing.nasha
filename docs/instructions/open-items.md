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


### 185. The editor's "View the post" link for a guide (Claude, 2026-12-21)

- The link (`idHref` in the editor) sends a published guide to `/journal/post/?id=`, not to its sheet page `/locker/guide/?id=`. It was like this before #184.
- **Waits on:** Claude: small fix, with the editor's other follow-ups.

### 186. Write the Locker guides (Navin, 2026-12-21)

- The Locker is built and committed; the guides are Navin's to write in the editor (`/journal/edit/?new=guide`): the **Radio emergency protocol** (a draft exists in his local database), the **Safety briefing**, and three with fixed address names: `sailing-with-us` (the Our Story button opens it), `float-plan` and `emergency-information`.
- The `float-plan` and `emergency-information` sheets are guides like the others. The Lookout reads only what the audience rules give them, so choose an audience the person who needs the sheet can read when you write it.
- **Waits on:** Navin.

### 188. Maintenance: built and hooked up to Readings (Navin, 2026-12-21)

- The design [maintenance](../architecture/logbook/maintenance.md) is built on `agent/maintenance-integration` (two commits on `main`'s tip `2e91317b`, not merged), including phase 3: a job's meter is a Readings counter series, the Meters setting is gone, the Maintenance page has an Add reading button. Passed: 6985 xUnit, 1511 site unit, 512 dist, 522 e2e (serverless). `scripts/check.sh` and gitleaks did not run whole.
- Navin agreed (2026-12-21): the next job is made only when an open job moves to Complete or Cancelled; a job with more than 98 tasks cannot be completed or skipped; the save response does not carry the next job's id; only the Overdue view is ordered by due date.
- Open: (a) the design says a thing the caller may not read is 404, but the logbook (new job calls included) answers 401 or 403 for roles and 404 only for an unknown vessel; Navin decides whether the doc or the code changes; (b) rows have no "last done" date and a series list's tile counts are the kind's totals; (c) the Cosmos transactional-batch path was never run against real Cosmos; (d) the Add reading dialog on the Maintenance page offers every series, not only counters; (e) a task added while a job is completed is missed by the copy onto the next job; (f) no independent review of the maintenance role and Money code has run since phase 3.
- **Waits on:** Navin: (a), your look at the demo (http://localhost:7185), the word to merge into `main`.

### 189. Readings: phase 2 built, review, then hook up maintenance (Navin, 2026-12-21)

- The design [readings](../architecture/readings/readings.md) is built on `agent/readings` (from `main`, six commits, not merged): the area with counters, gauges and events, the three stores, five routes, the audience per series (Public, Crew, Lookout, Editor, Owner; a new series starts as Crew), only Editor and Owner add readings, the "On board today" tiles by category on the stats page, the Bicep container. The sample power block and `boat-data.md` are removed. Passed: 6729 xUnit, 1486 site unit, 512 dist, 506 e2e (serverless).
- Left to do: the Cosmos store has no live test; Navin runs the Bicep what-if and deploys the `readings` container; `openapi.json` and `schema.d.ts` are regenerated (not hand-merged) when this branch and the maintenance branch meet; phase 3 (maintenance follows a series, the logbook's Add reading button, `NotUsedReadingsUsage` replaced, the `Nasha:Maintenance:Meters` setting dropped) and the merge of both into `main`.
- Merged into `main` as one commit (2026-12-21). The review agent was stopped by Navin, so the roles and public answer have had no independent review yet.
- **Waits on:** Claude: phase 3 (the maintenance integration agent). Navin: your look at the demo (http://localhost:7186/stats/); whether a review of Readings runs before deploy.

### 190. Boat check-in ingest wired to Readings (Navin, 2026-12-21)

- There is no `/api/boat/checkin` handler yet (only the token validator and a trial echo endpoint). When it is built it must call `ReadingsFeed.ApplyAsync`, `ApplyPointsAsync` and `ApplyRunsAsync` and return `GetRecordedPathsAsync` with `recordedPathsVersion`. The device gateway on the boat is built against that contract.
- **Waits on:** Navin: the word to design it.

### 191. Role order Public, Crew, Lookout, Editor, Owner, site-wide (Navin, 2026-12-21)

- Built on `agent/role-order` (from `main`, two commits, not merged): one shared rule in `Roles.cs` with levels, used by the guards, posts, Readings, people and the site (`site-tabs.ts`); `/logbook*` in `staticwebapp.config.json` now allows `lookout`. Passed: 6737 xUnit, 1499 site unit, 530 dist, 507 e2e (serverless).
- What the Lookout gains: exactly what Crew has. It now reads the whole logbook (settings, dashboard, projects, notes, attachments, search, people), the Logbook page and tab, and posts and guides with audience Crew. Still refused: logbook writes, Money, settings, Admin, user management, boat commands. Nothing changed for Public, Crew, Editor or Owner.
- Navin decides: (a) the widening in full, including that a Lookout now sees location data in logbook note photos (the exception chosen on 2026-12-10); (b) the Entra `lookout` role description still says "Sees the position during passages" (`docs/architecture/people/people.md`, `Infra/entra/Rename-ShoreContactRole.ps1`): reword in the Entra admin center and decide whether the script changes.
- Left alone: the gps-fix-serving table still has identical Lookout and Crew columns.
- **Waits on:** Navin: (a) and (b); the word for a review agent over the role code before any deploy; the word to merge.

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
| 187 | Add a DOM test library (jsdom or `@tiptap/html`) so the editor and reader blocks can be tested for what they draw; the unit tests run in `node` with no DOM today |
