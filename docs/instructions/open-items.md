# Open items

> Last updated: 2026-12-18. The live list of what is still open, so a tangent never loses the main thread.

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


### 108. Reprocess must not be one pass inside the 60 second limit (Navin, 2026-12-13)

- **The problem:** a Reprocess is a single pass that cannot be cancelled once it has purged the stored segments (the Owner's hidden flags and Stay kinds are held in memory until they are written back). `functionTimeout` in `Webs/NashaFn/host.json` is 60 seconds, so a Reprocess that outgrows it is cut off in the middle of the rewrite, and a failed Reprocess is aborted, never retried. Today it takes seconds to a minute on a small history, so it is close to the limit and gets worse as the history grows. Process positions already works in chunks and requeues itself; Reprocess does not.
- **Options to decide (Navin asked to fix it):** (a) raise `functionTimeout` (Flex Consumption allows any value, the docs say 30 minutes by default and no maximum, 60 minutes of scale-in grace, HTTP cut at 230 s; one value for the whole app, so check first whether the isolated worker can set a timeout per function) and the `RunBudgetSeconds` range with it; (b) make a Reprocess chunked and resumable: write the reprocessed segments to a staging area or keep the purge until the last chunk, with the Owner choices carried in the run record, so a stop between chunks leaves the old data intact and the next message carries on; (c) both.
- **Waits on:** Navin (option), then an agent. Decision entry needed (it supersedes the "cannot stop part way" paragraph in `docs/architecture/tracking/gps-fix-processing.md` section 3.5). Tests: a Reprocess that stops part way and resumes gives the same segments as one pass; the Owner choices survive.
- **Not forgotten:** the splitter gap fix (`RulesVersion` "6") also needs a Reprocess to reach stored data, so the production Reprocess you owe waits on this only if you prefer not to run it before.
- **Step (a) built (2026-12-13), branch `agent/function-timeout`, not merged:** `functionTimeout` 10 minutes (app-wide: the isolated worker has no per-function timeout), `RunBudgetSeconds` range 15 to 540 and default 240, `RunLeaseMinutes` default 12 with a startup check that the lease outlasts the budget plus the stop margin. 12 files, +76 -19; full .NET tests 5,421 passed. **Still open:** (b) the Reprocess is still one pass and cannot stop or resume after its purge, so a Reprocess past 10 minutes fails with the data already purged; the docs found no sentence that a queue message's visibility is renewed while a run goes on, so a run past 10 minutes could be delivered twice (the 12 minute lease and the ETag lock protect against it). Check the saved Process settings on the settings page: a value saved in production overrides the new defaults.

### 118. The independent reviews: your opinions, and what is left (Navin, 2026-12-14)

- **The reports:** [full-review-report.md](full-review-report.md) (the first review, and the second in its section 2b). On 2026-12-19 every finding was checked against the code and the fixed or moot ones were removed (R-001, R-002, R-003, R-009, R-011, R-017, R-029, C-001, C-002, C-010, C-011): 39 rows remain (Critical 0, High 0, Medium 10, Low 29; R-004 and R-005 removed 2026-12-20, accepted; R-010 fixed, see below). Your opinion column is empty. The questions are in section 4 of the report (Q1 to Q5).
- **C-003, the cancel tag per person per run (Navin, 2026-12-19: yes), built and staged in main, not committed:** agent `agent/alarm-cancel-tag-per-person`, commit `7249cc49`: tag `test-{run id}-{person id}` (letters, digits, `-`, `_`, at most 80; Pushover documents no limit); a send in doubt cancels only its own receipt; an abort still reaches every receipt and the send in flight; the fake models the cancel; NashaLib 6224 passed, 40 skipped. A review agent is checking it before any deploy; leftover: a skim of the abort prose in `alarm-delivery.md` 10.3.
- **R-010 fixed (Navin, 2026-12-20), committed `71a8941c` (not pushed); the review follow-up is built and staged in main, not committed:** agent `agent/reprocess-delete-unreadable`, commits `f5633c27` and `186a261d`. A stored document with no readable start and end counts as in range, so a Reprocess deletes it at the end; one with a single readable time is judged by that time (kept when it lies outside the range or at its edge; Navin chose this, 2026-12-20); a hidden one, or one with an Owner kind or place or an unreadable kind or place, of any id shape, is counted in the loss confirmation before anything is written (an unconfirmed apply is refused); with no GPS fix at all nothing is deleted. A confirmed run can leave a replacement public beside the removed hidden one, and the warning says so. Agent checks: NashaLib 6230 passed, 40 skipped. The privacy review found two gaps (the loss count by id shape, the partly readable span) and test gaps; the follow-up closes them. **Leftovers:** an end-only document whose end lies inside the range could have started before the oldest GPS fix and is deleted (as decided); while a hidden span-less document is stored, every segment read fails until a Reprocess deletes it (existing behaviour, now in `gps-fix-privacy.md` section 9); the warning for a kept choice that was not written only logs and has no unit test; `FakeLogbookDocuments` throws a `NullReferenceException` on a span-less document where the real store throws `InvalidDataException`; `LogbookNoteCostFacts.ATotalSentInAProjectRequestIsIgnored` failed once when a random id contained "9999" (flaky, unrelated). A second reviewer's look is still to do before the deploy.
- **Next, in order of risk:** R-007 and R-008 (escalation machine, Q1), C-005 (real-alarm policy, Q4), R-014, R-006, then the small ones (the report lists them).
- **Reprocess (was Rebuild), pushed and deployed 2026-12-19:** the chunked Process from the oldest GPS fix; `RefreshDerived` never overwrites the Owner's hide flag, Stay kind or place; stale ids deleted once at the end and only inside the covered range; a 60 second lease renewed after every successful operation, and the hide, Stay-kind and settings-save routes take the same lock; 3-day GPS fix read windows; per-chunk timing logged and `Renewals` and `LongestRenewalGapMs` in the run summary (KQL in `observability.md` section 8.6). The old names (`Rebuild`, `RebuildRequested`, `--rebuild`, `tracking.process.rebuild`) are gone; old stored audit entries keep their words.
- **After the deploy, for you:** look at the Process card for a pending Reprocess request or a waiting failure note (the renamed run-record fields read an old one as none; press Reprocess again if there was one); run the first Reprocess on production; then read the lease-gap KQL (needs your word, it is a production read): a longest gap near 60000 ms means a step is too long.
- **Open questions about Reprocess:** a history too long for the 10-minute host timeout restarts a Reprocess from the oldest GPS fix after each cut (measure, or give it a resume point); whether a Reprocess reads the archive once the 90-day TTL exists (future, with the archive); a separate shorter lease for edits (60 seconds now); the Blob lease stays a possible future option; moving the Reprocess to the command line only is on hold.
- **Small leftovers:** a stored `Stopped` summary can sit on the card until the next run (C-015); the extra `CountUpToAsync` query is unmeasured on Cosmos; the `Nasha:Data:` Export and Reset must call the lock when built; the CLI `tracking process` does not print the pinned end; `ProcessApi.FailureText` still says "may be incomplete" (your call; it touches `ProcessPositionsCtl.test.tsx:105` and `admin-settings.spec.ts:172,752`); a hide that slips past the lock onto an id a Reprocess stops producing is deleted with it; the dry pass holds the whole range in memory; the old-code run is not kept as a test.
- **Waits on:** Navin: opinions on the report rows and its questions; your check of the Process card; your first Reprocess; the `visit-telemetry.md` banner (R-015, C-007); #108 can close as moot on your word.

### 140. `logbook verify` reports 8 false problems on production (found 2026-12-15 by the date check)

- `NashaApp logbook verify --env prod` fails check 2 (vessel id and document type) with "8" problems: the documents `alerts:pushover-token`, `settings:alerts`, `settings:changes`, `settings:general`, `settings:map`, `settings:projects`, `settings:public` and `test-alarm:nasha`. They are valid document types the check does not know (settings, alerts and the test alarm were added after it was written), so the command exits non-zero on a healthy store. The other seven checks pass (check 7, timestamps, passes; 59 Complete projects without a completed date is only an information line, 53 projects with no owner and 23 tasks with no assignee are counted). Fix the check's list of known types and its test. **Waits on:** Navin's go (a small agent, or added to the review in #118).

### 142. Delay and real-time wording on the public site (Navin, 2026-12-12; moved from the audience labels sheet 2026-12-15)

- Navin's principle: the public has no need to know whether the site is delayed or real time. Rows 25 to 42 of the retired review sheet (`docs/plan/audience-labels.md`, in git history) list every other place that says so; none was changed and Navin had not chosen. Places (file lines may have moved): the Where we are meta description ("shown on the map after a delay"); the map's aria-label ("shared after a delay"); the list heading "Past passages" for the public while the rules are on (the word "Past" exists only because of the delay); the load-error text "The past passages could not be loaded"; the Privacy card sentences (shown only after a delay, places close to the boat left out, "We can switch the delay and the hidden places off"); the timelapse facts line "times in your time zone"; the timelapse map label; "Last known GPS fix" against "Last GPS fix"; the Journal description ("published only after we've left it"); the landing Explore blurb ("never a pin on a map"); the Stats description; the empty and loading texts. The Privacy policy page (`/privacy/`) promises the public things and needs care, as a promise the site must keep: the short-version list and the paragraph "only after a delay and never the passage we're on now", the AIS paragraph, and the meta description ("regional-only boat location"). Location privacy rules do not change; this is wording only. **Waits on:** Navin's choices per place (a short list per place with a proposal, from an agent).

### 147. Leftovers from retiring plan.md (agent `agent/instructions-folder`, 2026-12-15)

- Navin: decide the repository LICENSE. The file is MIT today, but the repository also holds Shannon's designs and personal photos; the old plan said to decide before the repo is shared or made public. Not tracked anywhere else.
- Check the Phase 0 leftovers against the code and Azure: whether CI is green, `func start` works locally, the Bicep budget alerts exist, and what the anonymous `/api/health` returns publicly (raise this one first: it is public). The plan's tick-list held them and nothing else tracks them.
- Wording: some Infra comments (`Infra/main.bicep`, `main.prod.bicepparam` "Phase 2" markers), `site-design.md:74`, `public-site-values.md:7`, `tech-stack.md:276`, `architecture.md:469` and some site code comments still say "Phase N" without a plan to point at; reword if wanted.
- `parallel-work.md` stays, cut from 202 to 66 lines (the stage-by-stage briefing material, progress reporting rules, inspect-the-branch-server rule and practical limits are only there). **Waits on:** Navin (the LICENSE; go for the health and Phase 0 check).

### 158. Blog and journal posts: leftovers (Navin, 2026-12-15)

The posts feature is built, live and in use ([posts.md](../architecture/content/posts.md); the finished parts are in [closed-items.md](closed-items.md)). Left, all mine (the blog features not built yet stay tracked in `docs/features.md`):

- No live Cosmos contract test for the post store has been run (`LiveCosmosPostStoreContractFacts`, only with `NASHA_COSMOS_TEST_ENDPOINT`).
- `pnpm audit` ran 2026-12-18: nothing in the TipTap packages; 3 moderate findings in `css-what` 7.0.0, pulled in by Astro's `svgo` (build time only, fixed in `css-what` 8.1.0). **Decided by Navin: wait for Astro to update `svgo`**; run `pnpm audit` again at the next Astro update.

### 159. Documents library (Navin, 2026-12-16)

- **Feature:** [Documents library](../features.md#documents-library) (Planned; only PDFs on logbook notes exist). Following the [feature-builder](../../.claude/skills/feature-builder/SKILL.md) process; **step 1, the discussion with Navin, is under way.** Related: [Equipment register](../features.md#equipment-register) and [Maintenance and safety expiry](../features.md#maintenance-and-safety-expiry) (both Planned; expiry reminders overlap), the posts upload pipeline (`Libs/NashaLib/Common/Media/`), areas `Documents` (Editor read and edit) and `CrewDocuments` (Crew read, Editor edit) in `Areas.cs` and [security.md](../architecture/common/security.md).
- **Decided in the discussion (Navin, 2026-12-16):** one list, an audience per document (Crew, Editor or Owner; Editor and Owner write), not two folders; a document is a record (title and file) plus the file in the private media container, reusing the upload pipeline of the posts; **no expiry date and no links to projects or equipment** (these are manuals and records; the expiry and links were removed from the feature entry); keep it simple.
- **Waits on:** Navin: the last few questions (kind list, file types), then the design document review.

### 160. Public files: one token route for every public container, and the Our story carousel (Navin, 2026-12-16)

- **Built, pushed and deployed (2026-12-17):** [public-files.md](../architecture/site/public-files.md): `GET /api/public-files/token?container=&folder=` for the allowlisted containers `basemap` and `site` (the map moved onto it; `/api/basemap/token` is gone), the `site` container and its Owner role (Bicep deployed), the Our story carousel (Swiper coverflow: every image in `site/our-story/` sorted by name, the built-in photo as fallback, Pause, reduced motion). CI green on the pushed commit.
- **For Navin:** upload 3 or 4 photos to `site/our-story/` in Storage Explorer (GPS stripped by the BMP round trip in [public-files.md](../guides/public-files.md); ideally 4:3, about 1600 px); then look at sailingnasha.com/our-story/. Decide whether the carousel gets visible previous and next arrows (today only the arrow keys work).
- **For Claude after the upload:** check the live map still loads (the basemap is on the new route) and that visitors do not all share one rate-limit bucket behind the proxy (`ClientAddress.From` takes the last `X-Forwarded-For` entry; the same check as #161).
- **Leftovers:** the token is not renewed for photos loaded later; `BASEMAP_PRECONNECT_ORIGIN` pre-connects for the basemap only; nothing is announced to screen readers while the carousel turns (Swiper turns it off during autoplay, by design).
- **Waits on:** Navin (photos, arrows), then Claude (the live check).

### 163. For Navin to look at on production (2026-12-17)

- **Phone camera (was #103):** on the phone, the Attach menu now has a separate **Take photo** item (`capture="environment"`, no `multiple`). Try it and say whether the camera opens.
- **Privacy zones (was #128):** save a zone again (it failed with 412 "Someone else changed this"). Then Claude checks in Application Insights that `settings/changes` logs as `ListSettingChanges` and that `settings/people` answers.
- **Dark map (was #156 and #137):** the chosen dark colours are in the site (variant C, committed). Look at the real map in dark mode.
- **Waits on:** Navin (the three looks), then Claude (the Application Insights check).

### 167. Alarm unknown-send change: follow-ups (agent `agent/alarm-unknown-send`, 2026-12-18)

R-003 is built: the send is no longer retried, an unknown outcome cancels by the message tag and reads "may have rung" or "may be ringing; cancel failed" (see [alarm-delivery.md](../architecture/notify/alarm-delivery.md)). Left:

- **Navin:** a real send to check that `cancel_by_tag` works on emergency receipts with the `tags` field as sent (the tag is `test-{run id}`).
- **Claude:** the site card now shows new failure text ("It may have rung; it was cancelled by tag." and "It may be ringing; cancel failed."); `Tests/NashaSite.Tests/e2e/test-alarm.spec.ts` (line 216, "Not rung: Lars.") and the unit tests have no case for it: add one.
- **Decide, with the alarm sources:** `EscalationMachine` receives the new `Doubt` field and ignores it, so an unknown-outcome send escalates as a plain failure (with R-007 and R-008 of the review); a failed cancel by tag is not retried by a timer (the Owner is told in the answer, the audit and the run problem; accepted unless Navin says otherwise).
- **Review agent** before any deploy, with the R-001 change (`agent/settings-recipients-check`).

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
