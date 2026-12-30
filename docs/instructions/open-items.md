# Open items

> Last updated: 2026-12-30. The live list of what is still open, so a tangent never loses the main thread.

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


### 190. Boat check-in ingest wired to Readings (Navin, 2026-12-21)

- There is no `/api/boat/checkin` handler yet (only the token validator and a trial echo endpoint). When it is built it must call `ReadingsFeed.ApplyAsync`, `ApplyPointsAsync` and `ApplyRunsAsync` and return `GetRecordedPathsAsync` with `recordedPathsVersion`. The device gateway on the boat is built against that contract.
- **Waits on:** Navin: the word to design it.

### 201. Entra and tenant leftovers (from #199, 2026-12-30)

- Delete the hotmail tenant: `Tests/Scripts/delete-hotmail-tenant.ps1 -Clean`, paste the output.
- Confirm the old assistant setup is gone: `Tests/Scripts/remove-assistant-consent-setup.ps1` (preview; `-Apply` if it still lists the "Claude" agent identity, its grants or stale pre-authorized entries).
- Find which `svnasha-microsoft-signin` app is live (navinpai tenant `0e991a22-…` or svnasha tenant `ae63b12a-…`; External Identities, All identity providers, Microsoft shows the client id) before touching either.
- Navin's shell still holds `NASHA_*` deploy variables; the docs' `NASHA_ENTRA_DOMAIN_TXT` wording about verifying `sailingnasha.com` in the old tenant is stale.
- **Waits on:** Navin (the scripts); Claude (the stale doc wording, once the live app is known).

### 205. Documents disagree with the code and each other (docs review, 2026-12-30)

- All 18 findings are fixed and committed in `8ff7b1ef`; the docs name `www.svnasha.com` as the site (see #206).
- Left open: `docs/guides/settings-reference.md:130` still cites "open item #123" (generated from `SettingsCatalog.cs`: needs a catalog change and a regenerate); two `media:ID` example strings are not links.
- **Waits on:** Navin: the live connector client id for `docs/guides/deploy.md` (the placeholder points at `Tests/Scripts/create-connector-client.ps1`), and whether the 14 read tools are deployed.

### 206. Make www.svnasha.com the canonical address in code (Navin, 2026-12-30)

- Committed and pushed in `86fa115f`; CI green. Playwright e2e was not run on the branch (two specs edited: `e2e/locker.spec.ts:246`, `e2e/account-pushover.spec.ts:28`).
- Left: a `Nasha:Site:PublicUrl` setting in the deployed app would override the new default (none in the repo); review the live site on both domains.
- **Waits on:** Navin: check the deployed `Nasha:Site:PublicUrl` and the live site.

### 207. Cross-site fallback names only the canonical or request host (from #206, 2026-12-30)

- `CrossSiteCheck` trusts `Sec-Fetch-Site: same-origin` first, so both domains work in modern browsers. Only a request without that header falls back to comparing `Origin` with `SiteOptions.PublicUrl` or the request host; after #206 a header-less request from `sailingnasha.com` is refused (a test now says so), as `svnasha.com` already was.
- **Waits on:** Navin: accept as is, or have the fallback accept a second host from a setting.

### 208. Email sender and the site's own domain settings move to svnasha.com (Navin, 2026-12-30)

- Done and deployed (stages a to d): `svnasha.com` verified, sender `alert@svnasha.com`, old email domain deleted, alarm email settings set by Bicep.
- Left: (1) the Entra redirect and logout URIs are registered by hand: compare the Authentication page of `svnasha-web` with the full list in `people.md` (login and logout callbacks on both domains, both hosts each) and add what is missing; the front-channel logout URL is `https://www.svnasha.com/.auth/logout/entra/callback`. (2) `NASHA_ENTRA_DOMAIN_TXT` is unresolved (also in #201).
- **Waits on:** Navin: the URI comparison.

### 213. A job with a repeat rule but no due date is never due (Navin, 2026-12-30)

- Staged into `main` 2026-12-30 (uncommitted), from `agent/maintenance-due-default` (worktree kept; commit `7bbbede3`): the server fills an empty due date on a Maintenance job with `repeatDays` (start date, else now, plus the days on the boat's calendar), on create and update; a date sent is kept; `repeatUsage` only invents none; a job with no meter works end to end. Ran: build 0 warnings, CSharpier, Logbook and Maintenance tests 2361 passed 47 skipped (8 new). Not run: `scripts/check.sh`, site tests (no site code changed).
- Navin sets the two live jobs by hand: AC Maintenance 22 Mar 2027, Defrost Fridge/Freezer 27 Jan 2027.
- Leftovers: (1) no API test that a POST or PUT returns the filled date; (2) the form says "Due (optional)" with no hint the server fills it; (3) accepted, documented: a due date cleared in an edit while the rule stays is filled again, and so is a reopened job with none.
- Decision: on an update "else now" means the edit time, not the job's creation date (adding a rule to an old job gives a date one interval from today). Recommend keeping that.
- **Waits on:** Navin: review the staged files, accept the "now" choice, say "commit and push". Then the expiry renewal rules (renew from the old due date for expiries; `remindDays` default) are a second task.

### 214. Renewals in Maintenance (Navin, 2026-12-30)

- Decided: a **renewal** (insurance, registration, passports, life raft service, flares, EPIRB battery, medications) is a Maintenance job with a repeat rule and usually no meter, plus one flag "This is a renewal". No separate type, no Service/Renewal filter, no serial or location fields (they go in the description). Completing a renewal asks "New date" (pre-filled old due date + `repeatDays`, editable) with a "Not renewing" option that makes no next job; skipping a renewal makes no next job. A service still counts from when it was done. The "due soon" window is the job's own `remindDays`, default 14. A **Renewals due** tile on Maintenance (open renewals inside their window; overdue ones stay in Overdue) and a "Renewals due" card (next three) on Projects.
- Staged into `main` 2026-12-30 (uncommitted), from `agent/maintenance-renewals` (worktree kept; last commit `b1f1037d` (the Renewals due tile was removed again at Navin's request; the Projects card stays); ran: build 0 warnings, NashaLib.Tests 7532 passed, vitest 1531 passed, `pnpm build`; **not run:** Playwright (the new e2e case was only read), `scripts/check.sh`): the flag, the "New date" / "Not renewing" completion step, the server date rules, the tile and the Projects card; minimal tests; docs in the same change. What goes in a description is Navin's call (no privacy handling built).
- **Waits on:** Navin: look at the form on http://localhost:7180, then "commit and push".

### 215. Declutter the job creation form (Navin, 2026-12-30)

- Staged into `main` 2026-12-30 (uncommitted), from `agent/job-form-declutter` (worktree kept; commit `209e53dc`): the layout above, "Remind me before (days)" pre-filled with the default (14; an empty value still means "use the default"), a shared `Disclosure` component, the Projects form with the same More details fold. Ran: format, eslint on the changed files, vitest 1526 passed, dist-tests 530 passed, `pnpm build`. **Not run:** Playwright (two specs edited: `e2e/logbook-maintenance.spec.ts`, and the unit `maintenance.test.tsx`; e2e only read).
- Left: (1) no axe spec for the job dialog in light and dark (#216); (2) whole-repo `pnpm lint` failed in the worktree on `TrackMap.tsx`, `register-pmtiles.ts`, `content/site.ts` (unresolved css, image and `import.meta.env` types; unchecked on `main`, #217).
- **Waits on:** Navin: review the staged files, say "commit and push".

### 216. Axe check for the job dialog in both themes (from #215, 2026-12-30)

- No spec runs axe on the New job dialog; the new folds and buttons are checked by reading the CSS only. Needs the e2e harness.
- **Waits on:** Claude (an agent), with #215 staged.

### 217. Whole-repo `pnpm lint` failing in a worktree (from #215, 2026-12-30)

- Errors on unresolved `*.css`, image and `import.meta.env` types in `TrackMap.tsx`, `register-pmtiles.ts`, `content/site.ts`; probably the worktree's missing generated types, not checked on `main`.
- **Waits on:** Claude: run `pnpm lint` on `main` and report.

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
| 193 | Maintenance polish (was #188): a "last done" date on each row and tile counts per series on a series list (today they are the kind's totals); the Add reading dialog on the Maintenance page offering counters only (today it offers every series); 404 instead of 401 or 403 for roles on the new job calls (the code and doc agree on the logbook's current rule) |
| 196 | Export and import leftovers: the people part holds everything in memory, import is not rate-limited, `import people-map` could print who a map retires, and eight nits (people-map file mode, the `check.sh` archive check misses `-unfinished` and `--out` in the repo, blob upload without a condition, blob "same" ignores content type, problem-list off-by-one and duplicate ids, Local export skips `.tmp` blobs, `export.run` target is free text, three doc wording points); a live Cosmos and Blob run is the proof | 
| 202 | Connector rate limit (Functions host concurrency settings; per-caller needs API Management) and audit volume if read calls grow |
| 203 | Try the connector with a signed-in account that has no role (`whoami` shows no roles; lists show Public only) |
| 204 | Connect Claude Code to the Nasha connector: add a `http://localhost` redirect URI to `svnasha-mcp-client` (`Tests/Scripts/create-connector-client.ps1`), then `claude mcp add --transport http nasha https://www.svnasha.com/api/mcp` and sign in through `/mcp` (unverified that Entra accepts any localhost port) |
| 210 | Rename the Bicep parameters and modules still called `extra...` (`extraDomainName`, `extraApexValidationToken`, `registerExtraApex`, `extraApexTxt`) now that `svnasha.com` is the main domain |
| 211 | The `scripts/deploy-infra.ps1` alert-email prompt should say it is the Azure alert receiver (action group `svnasha-alerts`), and refuse an address on `svnasha.com` or `sailingnasha.com` (no mailbox there; one was typed by mistake on 2026-12-30) |
| 212 | The email move is deployed: a normal deploy is `scripts/deploy-infra.ps1` with no `-EmailStage`. Stages a to c now fail (they re-add the deleted `sailingnasha.com` email domain: DomainValidationError on 2026-12-30). Fix `docs/guides/deploy.md`, then remove `-EmailStage` and `Tests/Scripts/remove-legacy-email-domain.ps1` once #208 closes |
