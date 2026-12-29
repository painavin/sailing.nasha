# Open items

> Last updated: 2026-12-21. The live list of what is still open, so a tangent never loses the main thread.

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

### 198. AI assistant connector: an MCP server on the official C# SDK (Navin, 2026-12-28)

- Feature: [AI assistant connector](../features.md#ai-assistant-connector). Decided 2026-12-29 (Navin): the official C# MCP SDK, not the Functions extension; tool code in a library, mapped in NashaWeb and (as an HTTP trigger in stateless mode) in NashaFn. The extension trial and its branches are dropped.
- First build: three ping tools (read, write, read and write), scope-checked, to prove the pattern; agent `agent/mcp-ping`. Not verified until deployed: a real Entra token, Claude.ai's sign-in, Flex, load.
- **Target behaviour (Navin, 2026-12-29):** anyone who is a site user may use the connector (the public, meaning a signed-in person with no role, and anyone with an assigned role), and every call is gated by the roles assigned: each tool declares who may use it, checked on the server with the site's own role rules. So the connector is not limited to the Owner's two clients (`AllowedClients` stays empty) and a token with no role is the Public role, not a refusal. Needed: role-gated tools with an architecture test, a `whoami` tool, per-user audit, a rate limit, and a check that ordinary users can consent in the `svnasha` tenant. Agent `agent/mcp-role-gating`.
- Role gating built on branch `agent/mcp-role-gating` (commit bdca6b68): Public served, each tool declares its lowest role (`whoami` and `ping_read` Public; the write pings Crew), tools hidden and refused as unknown outside it, an audit entry per call. Not built or not verified: real read tools must apply their area's role rules to the data; the audit log takes an entry per read call (sample or skip reads if volume grows); no rate limit (cheapest standard option: the Functions host's concurrency settings for an endpoint-wide ceiling; a per-caller limit waits until a tool writes data); external-tenant customers cannot consent themselves, so the Owner grants admin consent once for `mcp.read` and `mcp.write`, and whether the clients' pre-authorization avoids a prompt for a non-admin is untested; Claude.ai sign-in (T5) and the Static Web Apps `Authorization` pass-through still untested.
- **Waits on:** Navin: say whether to stage the role gating on main; then CI, deploy, T5, and a test sign-in with a non-admin account.

### 199. One Entra tenant for the site's roles and the connector (Navin, 2026-12-29)

- Navin: the connector must use the site's roles, and the answer is one tenant even if that means dropping `svnasha.onmicrosoft.com` (external) for `navinpai.onmicrosoft.com` (workforce). Today the roles live in the external tenant and the connector's sign-in in the workforce one, so a connector token carries no site role. A trial (agent `agent/tenant-trial`) writes the questions, the facts from the docs and the read-only and preview scripts for both directions: the connector's server app in the external tenant, or the site's sign-in and roles in the workforce tenant. It creates nothing in Azure.
- Until it is decided, the connector stays public-data only (no real tool beyond "Where we are"). Reasoning is in [mcp-connector.md](../architecture/common/mcp-connector.md).
- Agent report (branch `agent/tenant-trial`, commit 1846e075): [tenant-trial.md](../../.claude/worktrees/agent-add1dd07336d3a35c/docs/architecture/common/tenant-trial.md) recommends direction A with `svnasha-web` itself as the connector's server. Not yet verified: Claude.ai against the external tenant, `resource` and PKCE through `ciamlogin.com`, a subdomain verified in `svnasha` while the apex stays in `navinpai.onmicrosoft.com`, guest billing and MFA policy in `navinpai.onmicrosoft.com`. Three scripts in `Tests/Scripts/tenant-trial/` (none run).
- Results so far (Navin ran them): T1 passed (the `oauth21` metadata answers on both the tenant-id host and `svnasha.ciamlogin.com`); T3 passed (a Google user's token carries `roles` once assigned; an unassigned user gets none, so the connector must refuse a token with no role; no `email` claim, key on `oid`); T4 passed (our validator and the pings work with the external tenant's token, locally). Code to change later: `Instance` needs a sign-in host and an issuer host.
- Navin 2026-12-29: direction A, move `sailingnasha.com` to `svnasha` and run T5; the agent is writing the runbook (nothing irreversible before it names what is unverified).
- **Waits on:** an agent (domain-move runbook); then Navin: run it step by step and try T5 in Claude.ai.

### 200. Make www.svnasha.com the site's main address (Navin, 2026-12-29)

- Navin likes `svnasha.com` and wants `www.svnasha.com` going forward. Both `svnasha.com` and `www.svnasha.com` are already custom domains of `svnasha-swa` (answering 200), and `svnasha.com` is verified in the `svnasha` tenant. The connector uses `https://www.svnasha.com/api/mcp` from the start (part of #199). The rest of the site moving is this item: sign-in redirect URIs, the email sender domain, CORS, canonical and Open Graph URLs, a redirect from the old address, tests and about 57 files of docs that name `sailingnasha.com`. The agent on #199 lists every place (read-only); nothing is changed until Navin says.
- Navin 2026-12-29: `sailingnasha.com` keeps working, because `svnasha-swa` holds both domains. Open: whether one is the main address with the other redirecting, or both serve the site as they do now (each address then needs its own sign-in redirect URI and has its own session).
- **Waits on:** Navin: say whether the whole site moves to `www.svnasha.com` as the main address, and whether the old address redirects or serves as it does now.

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
