# Open items

> Status: **DRAFT** (2026-12-11). The live list of what is still open, so a tangent never loses the main thread.

## How to use this list

- Every item has a **number that never changes**. A new thing gets the next number. It does not take the place of an item.
- When an item is done, it gets removed from this document.
- Each item says who it waits on: **Navin**, **an agent**, or **Claude** (main session).
- Starting a tangent: Anything that is not on this list is a tangent and gets added to the list. When that is finished, the item is deleted and we return to next item on the list. Write in chat "tangent: X, return to #N" when a new item is added to the list. When the tangent is merged or dropped, the reply ends with "Back on the list: next is #N".
- **Agent reports are triaged before the reply.** Each unresolved finding, follow-up, decision for Navin or oddity an agent lists becomes an item with a number and who it waits on, or is named as accepted. The reply says "added as #N" for each. A report that is not triaged is not finished.
- **Anything noticed while working** (a failing test, a stale doc line, a limit found in passing) goes on the list the same way.
- **Closed table:** the `#` column holds only the item number (blank when the work had none); the words go in the `Item` column. One row per closed item, with the date in the last column.
- **Commit the list.** After changing the list, commit it with the next commit, and say so when it is sitting uncommitted.
- At the end of a session, update the status section of [docs/README.md](../README.md) from this list.

## Open

### 70. Where we are: the region name comes from the last public GPS fix (from #44, S5)

- Navin's decision 2026-12-11: no setting to hide the public location or override its text (the two rows `Nasha:Public:OverrideEnabled` and `Nasha:Public:OverrideText` are dropped from the catalog, and S5's override half is amended when this is built). The "Somewhere in Florida" heading must come from the last GPS fix that is available to the public, with the privacy policy applied (after the delay, zones trimmed, hold-back), and the API returns the region name for that point. Today the heading, the "This season" card and the landing page read a fixed text in `Webs/NashaSite/src/content/site.ts` (`cruisingRegion`, "Florida"; general plans too, #18). Order: this waits until we know how to get names for places (the place-names question in #6); then an agent builds the API (the region of the last public GPS fix, from the same public source so it can never name a place the public cannot see), the page and the settings clean-up, followed by an independent review. **Waits on:** #6 (place names), then Navin's go.

### 40. Alarm recipients: the sender does not exist yet (from #14)

- `Nasha:Alerts:Recipients` is read by no production code yet; only tests read it. Reading it unset throws `InvalidOperationException` with a fixed message (default empty, `MinItems` 1), which is loud and by design; tests now cover unset, empty, one, several in order, an invalid item and a store failure. **Rule for the sender when it is built:** read through `GetAsync`, let that exception fail loudly, and raise its own alarm if nothing can be delivered. Two small leftovers: the message says "at least 1 entries" (grammar), and the store-failure message carries the store's own text, which has not been audited. **Waits on:** the alerts work; the two leftovers wait on Navin's go.

- **Alarm work plan, 2026-12-11 (Navin):** build the "Who is alerted" and "Test alarm" cards, a Pushover module in `NashaLib/Notify/Pushover/`, the Pushover application token stored as a secret (Key Vault in production, a table in the local SQLite database), and per-person subscription fields. Navin dropped the group-based subscription (matching a key to a person would depend on what the person typed) and is testing the URL-based subscription, where Pushover redirects the subscriber to our page with their own key. The weekly test timer stays "Coming soon" (a configurable one later), the delivery-failed email fallback is a TODO, and two agents will split the work after the contract. Measured with Navin's application (2026-12-11): the URL-based redirect returns our `rand` and a key specific to our application (valid for both of his phones); a blank key with `pushover_unsubscribed=1` means the person left (no key is returned for it) and the old key is then invalid; an emergency send was acknowledged and its receipt read back, and `acknowledged_by` is the account key, not the subscription key (do not store it). Design: each person subscribes from a "Pushover alarms" section on the Account page while signed in (Owner, Crew, Lookout, Editor); the return page `/alerts/subscribed/` is gated by role and the API checks the principal; a one-time `rand` (15 minutes, bound to that person, burned on use) stays because a forged return link would otherwise send a person's alarms to an attacker's phone; no shareable link. The Pushover subscription base URL must be changed from `https://www.sailingnasha.com/test/` to `https://www.sailingnasha.com/`. Navin's go 2026-12-11: the contract (`ISecretStore` in `Common/SecretStore/` (never name a folder `Secrets`: `.gitignore` ignores `secrets/`), `IPushoverClient`, `IAlertRecipients`, `IAlertMailer`, the new `PersonRecord` fields) is committed; agent A `agent/pushover-alarms` (module, secret stores, mailer, test alarm, Test alarm card, Key Vault role) and agent B `agent/alert-people` (people stores, subscribe flow, Account page, return page, routes, subscription URL and token settings, Who is alerted card) write code that compiles and do NO testing; agent C `agent/alerts-integration` then merges both and does all the testing, then the independent safety and privacy reviews, then Navin's look. Anyone who has subscribed can be added to the alert list. Settings Navin asked for: the Pushover subscription URL (`Nasha:Alerts:PushoverSubscriptionUrl`) and the API token (write-only, secret store). TODO: the delivery-failed email fallback; the configurable test timer stays "Coming soon". **Waits on:** agents A and B.

- **Agent A finished (2026-12-11), branch `agent/pushover-alarms`, last commit `3f5ff86`; nothing run but the compile checks.** Leftovers it reported, each to settle before the first real alarm:
  - Application Insights dependency telemetry may record the Pushover receipt call's address, which carries the application token in its query string. Check and redact it. **Waits on:** agent C, then a look at the telemetry.
  - The informational ACS email needs the app settings `Nasha__AlertMail__AcsEndpoint` and `Nasha__AlertMail__Sender`; they are not in Bicep, so in Azure the email reports "not set up". **Waits on:** Navin (a Bicep change, what-if first).
  - `Nasha:Alerts:Recipients` is a list of emails and `IAlertRecipients` maps people; confirm agent B's mapping keeps the setting's order. **Waits on:** agent C.
  - In Test and Prod a missing `Nasha__SecretStore__VaultName` stops startup, so the infra (vault name setting and the set-secret-only Key Vault role, which has had no what-if) must deploy before the code. **Waits on:** Navin (what-if and approval).
  - Not built: the delivery-failed email fallback (TODO), the configurable weekly test timer and its "nobody acknowledged" alert, quiet hours, and wiring `EscalationMachine` to real alarms.
  - The stored test alarm record holds Pushover receipts (usable only with the application token); no answer, log or audit carries them. Decide whether to drop them once a test finishes. **Waits on:** Navin.
  - If Pushover is down while a test runs, the result can end as "none acknowledged" with a "receipt could not be read" line; there is no separate outcome. **Waits on:** Navin.
  - Locally there is no timer, so a local test advances only while the page is open.
- **Agent B finished (2026-12-11), branch `agent/alert-people`, last commit `a0acbb5`, 62 files; nothing run but the compile checks.** Leftovers it reported:
  - `Nasha:Site:PublicUrl` (default `https://www.sailingnasha.com/`, which Pushover needs) is new: who sets it for Local and staging? **Waits on:** Navin.
  - `ReassignPerson --merge` does not carry a merged-away person's Pushover key or alert email. Decide whether it should. **Waits on:** Navin.
  - When an Owner "check subscribers" or a remove clears someone's key, the person is not told (it only audits). Decide whether to notify them. **Waits on:** Navin.
  - If Pushover's referrer is not our site, a signed-out person who returns lands on the account page, not the return page; the page says to press Subscribe again either way. Accepted unless Navin wants more.
  - The self-service subscribe routes have no rate limit of their own (they are signed in and role-gated).
  - An imported settings file can set `Recipients` ids without the "has subscribed" check (the card's save has it); the shape check and the minimum of one still apply.
  - No test for `RetirePersonCommand --erase` clearing the alert fields, and no unit test renders `AlertPeopleCard` (the e2e spec covers it). Agent C.

### 41. Hand runs: leftovers from the run lock (from #14)

- A hand step has no time budget: one that outlives the lease (5 minutes by default), most likely a `--rebuild` on a large log, can be taken over by a queued run. Documented as a known limit. Decide: leave it, or give the hand step a longer lease or a lease renewal.
- An applied hand `process` or `stats` writes two audit entries: the processor's own (actor `segments` or the stats actor) and the new one naming the person and `source:cli`. Decide: accept, or drop the new one.
- `Conflict` to `Busy` is mapped in two places (`ProcessApi` and `ProcessRunner.RunHandStepAsync`). Small cleanup.
- **Waits on:** Navin.

### 42. Small leftovers from the time zone merge and the Bicep test (from #14)

- The reference's "Used by" column names one consumer per key, so the merged boat time zone says only `LogbookApi`, not the splitter (`_consumers` holds one per key). Decide: allow a list, or leave.
- `AboutFactsMatchBicepFacts` compares only the first number in the shown text, so a changed unit ("20 GB" to "20 MB") is not caught. Accepted unless Navin wants it stricter.
- **Waits on:** Navin.

### 45. Leftovers from listing the constants (from #39)

- Not listed on purpose: the two NashaWeb basemap cache-control values (`TilesCacheControl`, `AssetCacheControl`, one day; the CLI cannot see the web host), exit codes, read chunk sizes, daylight-saving steps and the Cosmos batch limits.
- Drift risks: `PrivacyZones.MaxZones` and `PublicTrackingOptions.MaxPrivacyZones` are both 50 and nothing enforces that; `ProcessRequestHandler.MaxAttempts` (3) must equal `maxDequeueCount` in `Webs/NashaFn/host.json` and nothing enforces it. A test or one shared constant would fix each.
- Literals inside methods that matter and are not named constants: the 2 s delay in `AcsInviteMailer.cs:71`, `Take(24)` in `RequestTimer.cs:157`, the 90 s termination timeout in `Apps/NashaApp/Program.cs:35`, and the `toleranceM > 1_000_000` stop in `PublicPassagesBuilder.cs:301`. Naming them would make them listable.
- **Waits on:** Navin.

### 50. Settings import leftovers (from #46)

- No alarm setting can be exported or imported yet: every `Nasha:Alerts:*` row is not wired, so the alarm rules of import (confirm needed, recipients never emptied, `--replace` keeps them) are tested only on a catalog where those rows are wired.
- The dry run and the apply are separate runs; the ETags protect only the window inside the apply. A true "dry run now, apply later" guarantee needs a plan token passed back like `--if-match`.
- The Sensitive flag hides numeric alarm thresholds in the diff (as `settings list` does) although the audit shows them; a zone's name appears in the audit (existing behaviour).
- A dry run exits 0 even when `--apply` would be refused for lack of `--confirm` (as `set` does); an unexpected apply failure is reported as `Busy` (no infrastructure kind).
- **Waits on:** Navin.

### 53. Settings import: smaller findings still open (from #46)

- Fixed and merged: a symlinked folder or dangling link into the repo, the `exportedFrom` mismatch, write order (tightening first, numbers compared), the Owner sign-in on prod export and the import dry run, an audit error after the store write.
- Still open (Navin: later): a short 0644 window on an existing export file, an unbounded read of special files such as `/dev/zero`, invitation emails not marked `Sensitive` (latent), no audit marker tying the keys to one import. Test gaps: a world-readable file, a huge or exponent number, an alarm key against the real catalog, the production guard tests that run `ProductionGuard` with `action.WritesFor(parsed)` and not the whole verb pipeline, and symlink chains (a link target with `..` through another link; plausible only with a deliberate attack by the Owner). **Waits on:** Navin (when to do these).

### 56. Passage hiding: smaller leftovers (from #44)

- A repeat toggle is audited again (the audit goes first, and carries no id); focus on the disabled eye while a toggle is pending (F9, also #49); the rebuild dry run reads old-shape documents tolerantly while the non-rebuild path still throws on them (as before). A hidden-by-overlap Leg on a normal run is reported only in the run result (`HiddenByOverlap`) and the audit field `hidden`, not in the Process answer's words. The site has no DOM test library, so the eye's click, stop-propagation and focus ring are covered by e2e only. **Waits on:** Navin.

### 59. Season timelapse: cleanups (from #47)

- Now unused: `usePlayer` resets by the key `start-end` of the scrubber, so two years with exactly the same total sailing milliseconds would not reset the playhead (practically impossible, not guarded). `src/lib/geo.ts` (`haversineKm`, `boundsOf`, `GeoBounds`), the `GeoPoint` type in `boat-data.ts`, the `regionMap` sample flag. `useTheme` and `useNarrow` exist three times (`WherePublic`, `WhereCrew`, `timelapse/use-environment.ts`). `tech-stack.md` still proposes deck.gl `TripsLayer`, the build uses MapLibre lines and a playhead. `docs/plan/plan.md`, `parallel-work.md` and `gps-tracking.md` still describe the timelapse on the landing page. `docs/guides/e2e-specs.md` should say that a stale preview server on port 4400 from another checkout can fool the e2e run (run it with `NASHA_E2E_SERVERLESS=1`). `pnpm lint` shows 8 errors in the agent's worktree on files it did not touch (`import.meta.env` types): check on `main`. `docs/README.md` still has many older dated status blocks (queue, logbook, sign-in and so on) that nobody has audited against the code since the public passages and the steps changed.
- **Waits on:** Navin (when to clean up).

### 60. Live public passages: cost of each uncached request (from #44)

- Each uncached request reads the Legs and the GPS fixes they span, then builds the answer. It is bounded by the 60 s memory cache per host instance, the rate limit and one read at a time, but a long history makes each computation heavier. A stored cleaned line per Leg would avoid it (gps-fix-processing section 15). A computation already running when a toggle clears the cache may store an older answer for up to one cache window (accepted, not tested). **Waits on:** Navin (only if a slow answer shows up).

### 61. Old `public-passages` document in production Cosmos (from #44)

- Nothing reads or writes it after decision #103. `logbook verify` still lists `public-passages` as a known type so an old document does not look unknown. Deleting it from Cosmos is an Azure data change: needs Navin's approval, with a look first. **Waits on:** Navin.

### 65. Privacy review 4: smaller findings (from #44, #47)

- F6 (low, confirmed): the public timelapse groups years by the boat's time zone but labels times UTC, so the zone's offset shows at New Year, and `timelapse.md:15` says the zone is not public. F6 is FIXED and merged (the public gets UTC years and times in the visitor's zone). F4 is FIXED (a generation counter). F5 (low): a hide made during a rebuild is lost (flags are read before the purge). F7 is FIXED (non-finite and out-of-range coordinates fail closed). F8 (low): each uncached minute re-reads every GPS fix spanning every Leg (see #60), and the static web app rules may edge-cache error responses for 5 minutes (docs say unverified). F9 (info): the old `public-passages` Cosmos document can be deleted (#61); `RuleVersion` and a comment in `IAuditLog.cs` are dead leftovers; built pages carry `decision #25` and `decision #41` in HTML comments (view-source only; the rule says no decision numbers in site-visible text). After the next deploy, check the live `Cache-Control` of `/api/public/passages` with `curl -sI` (the static web app route rule no longer sets it, so the host's header must pass through; unverified). Test gaps: a hidden Leg that splits, shifts or merges; the cache after a settings change and the `Clear` race; a toggle during a rebuild; NaN coordinates; the year grouping pins the boat zone, not UTC. **Waits on:** Navin (F6 with the #58 answers; the rest when to do).

### 73. The browser reads the photo and PDF limits and the photo long edge from the settings (from #18)

- The server half (the two byte limits read from `Nasha:Media:MaxPhotoBytes` and `Nasha:Media:MaxPdfMiB`) is merged into `main` (`agent/media-limits`, 2026-12-11). The browser still uses its own copies: `PHOTO.maxBytes` and `PHOTO.longEdges` in `attach/photo.ts` and `PDF_MAX_BYTES` in `attach/attach.ts`.
- To do: put the limits on a signed-in response (the logbook dashboard already carries `BoatTimeZone`), regenerate the API client and the OpenAPI snapshot, read them in the attach code, make `Nasha:Media:PhotoLongEdgePx` the top rung of the shrink ladder (it has no server half), and update the e2e specs that stub that response.
- Leftovers from `agent/media-limits`: the comments at `attach/photo.ts:23` (names `LogbookLimits.MaxPhotoBytes`, which no longer exists) and `attach/attach.ts:14`, and the "50 MiB PDF" prose at `architecture.md:205` and `:207` and `site-design.md:556`, change with this item.
- Until this is done a saved photo or PDF limit changes only what the server accepts, not what the browser shrinks to, so keep `Nasha:Media:PhotoLongEdgePx` "Coming soon". **Waits on:** `agent/media-limits` being merged.

### 74. Public privacy docs match the code: leftovers (from `agent/docs-privacy-sync`)

- The catalog and the generated settings reference still list `Nasha:Public:RegionSize`, `OverrideEnabled` and `OverrideText` as "Coming soon"; S2 says there are no regions, so `RegionSize` contradicts it (#70 already drops the two override rows when it is built). **Waits on:** Navin (drop `RegionSize` now?).
- Stale comments in code: `PublicTrackingOptions.cs` header points at `docs/guides/lifetime-stats.md` (the owner is `public-passages.md` and GPS fix processing section 6); the `MaxPassages` comment in `PublicPassagesBuilder.cs` says "the stored document" though nothing is stored any more.
- `privacy.astro` line 30, "never the passage we're on now", does not mention the switch that turns the rules off; the page text is public wording, so it is Navin's to change. **Waits on:** Navin.
- GPS fix processing section 14 ("Requirements that disagree with the code") now mostly says they were updated; it can be shortened later.
- Decision #94's body still says the known limits are in `public-passages.md` (left as written; #106 points at the right place).

### 66. Privacy review 5: low findings (from #44)

- N1 (low, plausible, needs hand-edited data): a Leg with a bad point in its line is dropped from the working list in `PublicPassagesBuilder.cs`; if it was the latest or open Leg its line no longer serves as a hold-back reference (the newest GPS fixes and the newest segment end still cover the boat). Fix: fail the whole answer, as for the references; no test yet.
- N2 (low, confirmed by reading): a hidden stored document with a missing or non-integer start or end (`CosmosSegmentStore.ReadSpan`) is carried by id only (`PassageLogProcessor.cs:135`), so the confirmation text wrongly says "a leg over the same time is hidden in its place". Only old-shape or hand-edited documents. No test for a malformed span or a one-millisecond overlap.
- N3 (low): a visible Leg that overlaps a hidden one stays visible between the upsert and the forced hide, for seconds (only an enlarged existing Leg; new ones are written hidden); the processor does not clear the public answer.
- N4 (info): hiding an open Leg covers only the span it had at the click; the part after a later stay split is a new public passage by default.
- A browser or edge holding an older `public, max-age=300` answer keeps it up to 5 minutes when the rules got stricter (documented).
- A `HEAD` request to `/api/public/passages` answers 404 on the live site (a `GET` answers 200); the function route is `GET` only, so this is probably not new. Check the header with `curl -s -D - -o /dev/null <url>`, not `curl -sI`.
- **Waits on:** Navin (when to do these; none blocks the push).

### 71. Where we are: the same continuous Follow and pan-to-stop? (from #69)

- On the Where we are page the Follow button is a one-shot ease to the last GPS fix; it does not keep following and nothing ends it when you pan. The timelapse now has a continuous Follow that a hand pan switches off. Decide: give Where we are the same behaviour later, or leave it. **Waits on:** Navin.

### 4. Azure (each step needs Navin's approval)

- Queue pieces: the poison queue alert and the function app queue settings exist; the queues themselves could not be listed from the sandbox (proxy 403). Proof is pressing Process positions again after a deploy. **Waits on:** Navin.
- Basemap: in production already (fonts 1,024 files, sprites 8, `tiles.pmtiles` 130.7 GiB plus a dated copy `tiles-20261209.pmtiles`, about $5 a month in storage). Not yet verified, per the refresh runbook: the `Nasha:Basemap:TilesFile` setting and the `current.json` fallback. **Waits on:** Navin (check the setting on the settings page; I can read the blobs).

### 5. Only Navin can do these

- Close the sign-up window. It was meant to close around 2026-12-11. Claude never closes it.
- Register TOTP and require MFA on the admin account.
- Remove the temporary Edit permission rule for the deleted `PublicPassagesApi.cs` worktree path.

### 6. Design questions

- Place names: OSM, the NGA World Port Index or Natural Earth. This now blocks #70 (the region name for the last public GPS fix).
- D2 stay classification (nights at anchor, on moorings, in marinas).
- S6 live feed: Crew and the Lookout see the exact, live position, including inside a privacy zone. Built as the last known GPS fix only; there is no live feed. Decide when the boat side can send live data.
- The GeoTimeZone package: not added. The boat time zone setting covers it for now.

### 15. Decision log

- Decisions #42, #44 and #56 come closest to full supersession. Archive them, or leave them. **Waits on:** Navin.
- A "current rules" digest page was offered and not requested.
- The `docs/plan/gps-tracking.md` row "TTL between 30 and 90 days" is still a proposal. Mark it superseded by decision #82, or leave it.

### 18. Settings still to wire

The owner's settings page lists every setting; those below still show "Coming soon" because nothing reads them yet ([settings reference](../guides/settings-reference.md), "Coming soon" status; how to wire one: [admin settings guide, adding a setting](../guides/admin-settings.md#3-adding-a-setting)).

- [ ] Wire the rest as their features are built (boat devices, public override; per-passage visibility is a field on the Leg, not a setting).
- [ ] Wire the settings the site holds its own copy of: the photo and PDF limits (server half merged, browser half is #73), the photo long edge, the season text (cruising region and general plans), the boat name, the hailing port, the theme and the default map view. They need a public endpoint (an anonymous read with a fixed list of keys, never `GET /api/settings`) or a front-end change. The season text and region are now #72.

### 33. Pre-push rule in CLAUDE.md

- Proposed sentence for "Build, Test and Change Management": "Before any push, run every CI check, not a hand-picked subset: for the site that is `pnpm check`, `lint`, `format:check` (fix with `pnpm exec prettier --write <file>`), `test`, `build`, `test:dist` and `api:types:check`, and for .NET `dotnet format Nasha.sln --verify-no-changes`. `scripts/check.sh --skip-e2e` runs all of these, so prefer it over typing the list." Also: `pnpm lint` needs `pnpm check` first on a fresh checkout (it generates the Astro types). **Waits on:** Navin's approval.

## Closed

| # | Item | Closed |
|---|---|---|
| 1 | Public passages and stats read the stored segments | 2026-12-11 |
|  | Privacy review, and the best-effort simplification of the zone rule and the stats miles (decision #94) | 2026-12-11 |
|  | Privacy zone saved on the live site; the private env file and helper script deleted | 2026-12-11 |
|  | Zone dialog with a map, and the start near the browser's location (header change approved, decision #97) | 2026-12-11 |
|  | One shared rate limiter (decision #95) | 2026-12-11 |
|  | Process positions button, Owner only (decision #96), and the People list at scale | 2026-12-11 |
|  | Small fixes: the hold-back label, the `FastStoreDays` text, the basemap runbook, the "Latest fix" doc | 2026-12-11 |
|  | "Segments last built through" stays as the end of the newest stored segment | 2026-12-11 |
|  | Decisions #94 to #97 written | 2026-12-11 |
|  | Delay change built and committed locally (`0cf58d6`) | 2026-12-11 |
| 8 to 11, 25, 28 | Closed before this table was kept; the titles were not recorded | 2026-12-11 |
| 20, 22 to 24 | GPS fix rename: names in code and docs, the stored and wire names (clean break, no migration), the reimport plan | 2026-12-11 |
| 21 | Independent re-look findings fixed and pushed | 2026-12-11 |
| 27 | Mermaid diagrams in all docs | 2026-12-11 |
| 12 | Lifetime stats read only the stored segments and are live (decision #98) | 2026-12-11 |
| 16 | Rules-off runs publish without a privacy zone (Process positions button and queue) | 2026-12-11 |
| 29 | Hold-back reference from the end of the newest segment | 2026-12-11 |
| 30 | An unreadable stamp logs its own fixed warning | 2026-12-11 |
| 31 | gitleaks ignores the public Azurite key in the built site output | 2026-12-11 |
| 32 | CI format check fixed (`7c8837c`) | 2026-12-11 |
| 34 | Docs link check in CI: dropped by Navin, not needed | 2026-12-11 |
| 35 | `scripts/check.sh` already runs `dotnet test` with `-m:1`; nothing to change | 2026-12-11 |
| 36 | Stats live-data amendment applied (decision #98) | 2026-12-11 |
| 37 | Explicit types instead of `var` in all C# (about 7,000 uses in 351 files); rule in `.claude/CLAUDE.md`; `.editorconfig` makes a new `var` a build error | 2026-12-11 |
| 3 | Privacy limits listed as fixed constants in the settings reference (47 listed, the rest are #39); `CLAUDE.md` privacy lines say the rules can be off; the requirements differences are #38 | 2026-12-11 |
| 14 | Boat time zone settings merged into one; the two guessed defaults confirmed (5 notes, 60 requests a minute); alarm recipients read tested (the sender is #40); applied hand runs take the run lock (leftovers #41); About facts checked against Bicep by a test; gap label and `latest` route rule done earlier | 2026-12-11 |
| 2 | Before anything deploys: Process positions pressed on production; the live stats show 1,134.9 nm from `stored-legs-2` and the public passages answer has 11 passages (the newest and withheld ones left out); CI green on `6c54262`; the rate limiter keys on the real client address (75 calls with forged `X-Forwarded-For` values drew a 429, so the forged first entries did not give separate limits) | 2026-12-11 |
| 43 | Lifetime Passages counter counts Legs (decision #99); `docs/plan/gps-tracking.md` row 88 still words a passage as a journey between two places, which decision #99 supersedes | 2026-12-11 |
| 38 | Requirements S2 to S4 and S8 updated to match the code (S2 to S4 in the earlier edit; S8 marks nights by kind and countries as pending); S5 is #44, the S6 live feed is in #6; the `CLAUDE.md` location line corrected | 2026-12-11 |
| 26 | Old-name GPS fixes and the reimport: local and Azure `telemetry` reimported from the Garmin file (6,120 GPS fixes from 2025 on), segments rebuilt (13 Legs, 13 Stays), Process positions pressed, live stats and public passages checked; rebuilds now remove segments in an old stored shape unread | 2026-12-11 |
| 39 | Borderline fixed constants added to the settings reference (47 new, 94 in all; new areas for logbook caps, timeouts and retries, audit log and command line only); leftovers are #45 | 2026-12-11 |
| 7 | Docs housekeeping: dropped as an item; updating the status section of `docs/README.md` stays a session-end rule in `CLAUDE.md` | 2026-12-11 |
| | DNS apex: what-if showed no real change (both hostnames Ready, apex A record present, token committed); no deploy and no redirect needed | 2026-12-11 |
| | `raw` container exists (storage list, and the import kept its raw file there) | 2026-12-11 |
| | Production stats (live and correct) and the basemap upload: the basemap is live from the portal world-copy runbook, so the local `basemap-upload.ps1` extract was not needed and the script is removed | 2026-12-11 |
| 54 | Passage hiding: a crash during a rebuild loses the flags; Navin accepts the risk | 2026-12-11 |
| 55 | Passage hiding: a normal run that drops a hidden Leg only reports it; Navin accepts | 2026-12-11 |
| 46 | Settings export and import with the CLI, merged into `main` (decision #101); the blocker `--replace` resetting privacy settings (#52) and the review findings 1 to 4 and the Owner sign-in were fixed first | 2026-12-11 |
| 52 | Import `--replace` resets privacy settings the file never mentioned: fixed before the merge | 2026-12-11 |
| 48 | Hiding a passage blanked the whole public list for about five minutes: gone, the public passages are computed at request time (decision #103) | 2026-12-11 |
| 64 | Hiding a passage does not hide the places where it starts and ends: Navin decided to say so in the eye's text and the docs; no trimming of other Legs, the Owner can hide more passages | 2026-12-11 |
| 49 | Passage visibility leftovers: the eye wording is done, the span leftover is gone with the spans, the Editor role has an e2e case; the focus on the disabled eye and the missing DOM test library moved to #56 | 2026-12-11 |
| 51 | Fixes the first privacy review asked for on passage hiding: 1 and 2 moot (no spans), 3 replaced by fail-closed reads, 4 and 5 fixed; the cache windows are #65 and the toggle racing a computation is #60 and #65 | 2026-12-11 |
| 57 | Settings import fixes: N1 and N3 fixed and merged, N4 and N5 accepted by Navin, the guard test gap and symlink chains moved to #53 | 2026-12-11 |
| 58 | Season timelapse choices: public times in the visitor's zone and years grouped by UTC, loading state on a year switch, 100x default kept, year of a Leg is its start, Live panel wording confirmed | 2026-12-11 |
| 47 | Season timelapse card on the stats page (decision #102): built, reviewed, merged into `main`, and looked at by Navin; the rest of S9 (single-passage replay, every track ever, journal and photo markers, overlays, share link, MP4) is listed as not built in the requirements | 2026-12-11 |
| 62 | A hidden Leg that splits, merges or moves is hidden by overlap (normal run and rebuild): fixed, reviewed (privacy review 5) and merged | 2026-12-11 |
| 63 | A settings change clears the public answer and the rules-off answer is `no-store`: fixed, reviewed and merged | 2026-12-11 |
| 68 | Stats page: a gap between the season timelapse card and On board today (an Astro island wrapper has `display: contents`, so `space-y-14` lost the margin; the page now uses `flex flex-col gap-14`); merged, Navin's look pending | 2026-12-11 |
| 67 | Where we are: the eye on the From/To row (smaller, rounded rectangle), a second click deselects a Leg and the map shows all passages; merged, Navin's look pending; deselecting on the public page has no e2e of its own, and a click on empty map still goes back to the newest passage | 2026-12-11 |
| 44 | S5 hide a single passage from the public: built (decision #100, a field on the Leg), the public passages computed at request time (decision #103), two independent privacy reviews (SAFE TO DEPLOY), merged, deployed by CI, checked live, and Navin's live hide-and-show test done (the Leg next to a hidden newest Leg stays withheld by the hold-back rule, by design); the rules-off `no-store` header is covered by tests only and was not tried on production; the override text half of S5 is #70 | 2026-12-11 |
| 69 | Season timelapse: Play follows the boat and zooms in, Pause zooms out, Follow is a toggle (`FOLLOW_ZOOM`); merged, Navin's look pending; the actual zoom level and centring have no test assertion | 2026-12-11 |
| 13 | Simplification candidates (gps-fix-processing section 15): Navin closed it with no code change; the branch with the helper refactor and the cache drop was discarded unmerged | 2026-12-11 |
| 72 | General plans editable in admin and read from the settings (decision #104): `GET /api/public/site`, the client cache, an empty save and default, independent review SAFE TO DEPLOY; merged; Navin's look at the card on a running NashaWeb pending; NashaWeb has no exception handler (only the local host, left as it is unless Navin asks) | 2026-12-11 |
