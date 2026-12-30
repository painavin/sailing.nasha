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

- All 18 findings are fixed and committed on `agent/docs-review` (worktree `.claude/worktrees/docs-review`, commit a79d7225, 33 files, docs and CLAUDE.md only), with the docs now naming `www.svnasha.com` as the site (see #206). Staged into `main` 2026-12-30 (uncommitted); the one conflict, in `docs/README.md`, was resolved to the branch's wording.
- Left open: `docs/guides/settings-reference.md:130` still cites "open item #123" (generated from `SettingsCatalog.cs`: needs a catalog change and a regenerate); two `media:ID` example strings are not links.
- **Waits on:** Navin: review the staged files and say "commit and push". Navin also supplies the live connector client id for `docs/guides/deploy.md` (the placeholder points at `Tests/Scripts/create-connector-client.ps1`) and says whether the 14 read tools are deployed.

### 206. Make www.svnasha.com the canonical address in code (Navin, 2026-12-30)

- Built on `agent/canonical-svnasha` (worktree kept; one commit `7daeefd8` on top of `8ff7b1ef`; code, tests, scripts, CI URLs, OG image and docs; Infra, DNS, email sender, CORS and Entra untouched). Ran: build 0 warnings, CSharpier clean, NashaLib.Tests 7509 passed 47 skipped, site unit 1524 passed, dist-tests 530 passed, `scripts/check.sh --skip-e2e` passed. **Not run:** Playwright e2e (two specs edited: `e2e/locker.spec.ts:246` expects the new sheet footer; `e2e/account-pushover.spec.ts:28` stub URL only).
- To check: a `Nasha:Site:PublicUrl` setting in the deployed app would override the new default (none found in the repo). The agent saw 8 lint errors once that did not come back after a reinstall (cause unknown).
- **Waits on:** Navin: review, the full `scripts/check.sh` with e2e, then "stage it into main"; check the deployed `Nasha:Site:PublicUrl`.

### 207. Cross-site fallback names only the canonical or request host (from #206, 2026-12-30)

- `CrossSiteCheck` trusts `Sec-Fetch-Site: same-origin` first, so both domains work in modern browsers. Only a request without that header falls back to comparing `Origin` with `SiteOptions.PublicUrl` or the request host; after #206 a header-less request from `sailingnasha.com` is refused (a test now says so), as `svnasha.com` already was.
- **Waits on:** Navin: accept as is, or have the fallback accept a second host from a setting.

### 208. Email sender and the site's own domain settings move to svnasha.com (Navin, 2026-12-30)

- Built on `agent/svnasha-primary` (commit `9a3fc7a5`, not staged): `svnasha.com` email domain beside the old one, then the sender `donotreply@svnasha.com`, then the old domain removed; Bicep, `scripts/deploy-infra.ps1 -EmailStage a|b|c|d`, three scripts in `Tests/Scripts/` (`check-email-domains.ps1` read-only, `set-alert-sender.ps1`, `remove-legacy-email-domain.ps1`, both preview then typed `yes`), and the docs rewritten. Ran: `az bicep build` clean, build 0 warnings, CSharpier clean, NashaLib.Tests 7510 passed. Not run: any what-if or deploy, the PowerShell scripts (syntax only), site tests, `scripts/check.sh`.
- Navin's steps, in order (full commands in `docs/guides/deploy.md` section 5.3): read the `svnasha.com` apex TXT with `Tests/Scripts/check-email-domains.ps1` first; copy any value that is not the site token (an `MS=ms...` Entra value) into `extraApexOtherTxtValues` in `Infra/main.prod.bicepparam` or stage a removes it; keep `NASHA_DMARC_RUA` exported for stage a; then stages a, b (wait for Domain, SPF, DKIM and DKIM2 to verify), c, d.
- Oddities: (1) the Entra redirect and logout URIs are registered by hand, no Bicep or script: Navin compares the Authentication page of `svnasha-web` with the full list in `people.md` (login and logout callbacks on both domains, both hosts each) and adds what is missing; the single front-channel logout URL is documented as `https://www.svnasha.com/.auth/logout/entra/callback`. (2) `NASHA_ENTRA_DOMAIN_TXT` is unresolved: Bicep writes it into the `sailingnasha.com` apex TXT, but the connector's identifier URI is on `svnasha.com`: read both zones' apex TXT first (this is also in #201). (3) We send only the alarm email and its test email ourselves; sign-in codes come from Entra and budget and alert mails from Azure Monitor.
- **Waits on:** Navin: review, then "stage it into main"; then he runs the stages.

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
| 209 | Alarm email settings (`Nasha__AlertMail__Sender` = `alert@svnasha.com`, `Nasha__AlertMail__AcsEndpoint`) are now in the Function App's Bicep and staged in `main`; waits for Navin to deploy (`scripts/deploy-infra.ps1 -EmailStage c`, preview first), then compare the settings and the endpoint with the `emailSenderAddress` and `emailEndpoint` outputs (the endpoint is built from names) |
| 210 | Rename the Bicep parameters and modules still called `extra...` (`extraDomainName`, `extraApexValidationToken`, `registerExtraApex`, `extraApexTxt`) now that `svnasha.com` is the main domain |
