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
- Until this is done a saved photo or PDF limit changes only what the server accepts, not what the browser shrinks to, so keep `Nasha:Media:PhotoLongEdgePx` "Coming soon". **Waits on:** Navin (go for an agent).

### 74. Public privacy docs match the code: leftovers (from `agent/docs-privacy-sync`)

- The catalog and the generated settings reference still list `Nasha:Public:RegionSize`, `OverrideEnabled` and `OverrideText` as "Coming soon"; S2 says there are no regions, so `RegionSize` contradicts it (#70 already drops the two override rows when it is built). **Waits on:** Navin (drop `RegionSize` now?).
- Stale comments in code: `PublicTrackingOptions.cs` header points at `docs/guides/lifetime-stats.md` (the owner is `public-passages.md` and GPS fix processing section 6); the `MaxPassages` comment in `PublicPassagesBuilder.cs` says "the stored document" though nothing is stored any more.
- `privacy.astro` line 30, "never the passage we're on now", does not mention the switch that turns the rules off; the page text is public wording, so it is Navin's to change. **Waits on:** Navin.
- GPS fix processing section 14 ("Requirements that disagree with the code") now mostly says they were updated; it can be shortened later.
- A link check over the merged alarm doc found three pre-existing failures that are not from that work: two percent-encoded PDF links and the anchor `#11-export-and-import-decision-101` in `docs/guides/admin-settings.md`.
- An abort in the test alarm answers 412 (`Error.Conflict` maps to 412 in `ApiProblems.StatusCodeFor`; Busy is 409, RateLimited 429, Validation 400); earlier agent reports and briefs said 409. The merged alarm doc now says 412, matching the code.
- Decision #94's body still says the known limits are in `public-passages.md` (left as written; #106 points at the right place).

### 75. Stays: the deploy rebuild and the stricter readings to confirm (Navin, 2026-12-12)

- The Stay work is built and folded into one local commit (719f48a); it is not pushed. It is location-privacy code and waits for the three independent reviews (running) before any deploy.
- **Deploy done 2026-12-12 (rebuild and recount applied).** Original note: the splitter rules version is now 3 plus `stay-kind=1`, so after the deploy the public passages answer is empty and the lifetime stats step refuses until `NashaApp tracking process --rebuild --env prod` runs (dry run and read the Hidden passages and Stays lines, then `--apply --rebuild`, then `tracking stats --apply --env prod`; `deploy.md` section 4.3). Check #79 first.
- **For Navin to confirm** (where a Leg rule could not apply to a Stay the server took the stricter reading; decision #107): (1) a Stay that starts before `Since` is withheld whole; (2) the newest and any open Stay are withheld even with the rules off; (3) a Stay is dropped whole when its centre is within zone radius + margin + its own radius; (4) the hold-back is measured from the centre; (5) a Stay ending ahead of the clock by more than the tolerance is withheld in both modes; (6) only the newest `MaxPassages` Stays are kept; (7) a Stay of another splitter version is withheld while Legs stay public; (8) a Stay with no centre or radius, a malformed kind or flag fails the call. The integration agent's view: none publishes more than a Leg would.
- Leftovers: decision #108's text does not say the recount now skips the batching delay (needs a new entry, not an edit); the kind menu opens downward inside the scrolling list and for the last item extends the scroll height (checked by e2e only); the eye's and kind's failure messages sit inside the card; `SeasonTimelapse.tsx:104-108` repeats `WhereView`'s badge strings; the visibility tooltip says "this passage" for a Stay; `PublicPassageSourceFacts.cs:256` has "NeverAStay" in a test name; `ProcessHostFacts` has a `StayKind` constant that shadows the enum; `dev-setup.md` section 4 should say that `scripts/check.sh`'s dotnet test step fails in the Apple sandbox (vstest socket error) while `dotnet test -m:1` works; recheck the Process button wording; a hide made between a rebuild's read and write can be lost (as for Legs); the old-database recount fails until `--rebuild`. Not in this item: public Stays in the timelapse, countries, place names (#6). **Waits on:** the reviews, then Navin.


### 77. Alarm review: what is still open (from the independent reviews of the alarm commit, 2026-12-12)

- **Fixed and folded into the alarm commit:** the `--merge` and `--retire-from` refusals, naming not-rung and email-only people, abort that cancels every receipt with a save retry, the token checked with Pushover first with the audit first, the thrown-store-failure abort, the audit that survives a failed close, and the retried cancel. A third final review is running.
- Notes, none a blocker: a mistaken test rings about once a minute for up to `EscalateMinutes` (an abort exists now); `EscalationMachine.OnTimeout` ignores a timeout while `SentAt` is null, so a lost send event stalls it (`EscalationMachine.cs:149-152`; fix before it is wired to a real alarm); a person with one acknowledgement and one failed send reads "No acknowledgement" (`TestAlarmApi.cs:167`); sends run one at a time, up to about 250 s for five people against the roughly 230 s limit; the resilience handler's POST retry can ring a person twice or leave an untracked second receipt (`NotifyServices.cs:58-66`); display names stay in audit entries and the last five stored test alarms after `--erase`; the signed-out return URL carries `pushover_user_key` into the sign-in redirect and `Referer` until the page strips it (`staticwebapp.config.json:166-169`); `AcsAlertMailer` words any non-ACS exception as "Could not get a token" (`AlertMailers.cs:62-66`); `RingOneAsync` keeps sending if the timer finishes the run mid-loop (each late send is cancelled); `AbortAsync` closes the record with `ResultAudited=true` before the audit is written; `CloseRecordAsync` can show a person whose save failed as "Stopped before it was sent"; the final save and `SendEmailsAsync` after the loop sit outside the abort handling; a pending cancel blocks a new test for about 10 minutes; a person added to the list between the merge check and `RetireAsync` is deleted anyway; `AbortEntry` labels never-rung people "stopped".
- **Final review of the alarm commit (2026-12-12): safety "safe with fixes", privacy and security "safe to rely on".** The earlier blocker and S1 to S3 are confirmed fixed. New: **N1 (should fix)** a send whose outcome is unknown can ring a phone nothing tracks (the POST retry after a timeout can leave two messages; all attempts timing out after Pushover accepted one reads "Not rung"; a client cancel mid-send leaves a phone ringing with no receipt); fix: cancel by the message tag `test-{id}` (Pushover `receipts/cancel_by_tag`) in the abort and when a send ends Unavailable, and word those cases "may have rung". Only the test alarm today, a real alarm would inherit it. Notes: N2 the retry audit can be written twice (audit before the ETag save); N3 the "sent" audit says "emailed" for a run that was then aborted; N4 `SendEmailsAsync` (~line 266) has no try/catch (a mailer throw gives a 500 and leaves the run to the timer, acceptable); N5 people given up in an early retry round are not counted in the final audit; N6 a large forward clock jump makes the retry give up early. Not checked: the tests were not run (restore failure in the reviewer's tree), live Key Vault, whether the Functions host's own telemetry channel sees outbound calls, and the other alert routes' role-before-body order. **Waits on:** Navin (send N1 and the notes to an agent?).
- Plausible: `PushoverClient.cs:277-280` treats `user: "invalid"` as a dead key and clears it for good; Pushover may say that for a valid key with no active devices. Check with a real send.
- Not checked: live Static Web Apps route precedence and the Entra redirect, real Pushover behaviour on cancelling an acknowledged or expired receipt, host-side Application Insights. **Waits on:** the final review, then Navin (which to fix, and when).


### 78. A title and notes on a passage or stay that survive a rebuild (Navin, 2026-12-12)

- Wanted: the Owner can give a Leg or Stay a title and notes, kept in the database. Proposed design (not decided): a separate `passage-annotation` document in the `logbook` container (id `annotation:{vessel}:{startMs}`; anchor kind, start and end; title up to 120 characters; notes up to 4,000; `titlePublic` default false; who and when; ETag), attached to the Segment of the same kind whose span overlaps the anchor the most, so a rebuild needs no carry-over; an annotation with no match is listed to the Owner, never deleted. Notes never public; a title public only when the Owner publishes it (it could name a place, so the Owner gets a plain warning). Owner and Editor edit through one route (role before body, size cap, audit with field names only). Navin asked whether an annotation id on the Segment, carried over like `publicVisible`, would do instead; see the answer in the thread, to be decided. Also open: whether `--erase` covers notes, and place names (#6) filling the title. **Waits on:** Navin (design choice), then a brief.

### 80. `e2e/season-card.spec.ts:89` is a load flake (from #75, stay integration)

- Failed once in three full Playwright runs, passes alone: it reads localStorage right after the text disappears, so it races the write. A load flake is fixed, not retried. **Waits on:** Navin (a fix; with #76).


### 81. Stay privacy review: what the public can learn (from review 1 of 3 of 719f48a, 2026-12-12)

- Verdict **safe with fixes**, no blocker; the allow-list is five fields plus the kind, the guard tests would catch any added field, and each Stay rule is the same as or stricter than the Leg's.
- **Hidden Leg and the Stays at its ends: decided by Navin, 2026-12-12, no change.** After `--rebuild` the Stays next to a hidden Leg are public unless the Owner hides them; the Owner alone decides what is hidden or visible, and the public only goes through the existing filter rules. The Owner should hide those Stays by hand after the rebuild if wanted (add a line to `deploy.md` section 4.3).
- **For Navin to decide:** (a) the stats cache went from 3600 s to 60 s for all counters, so with the 5-minute process delay a poller can tell underway from stopped within about 6 minutes, and read speed from the change in miles; decision #108 says only the nights are live (accept in #108 or #98, or keep the long cache for miles and passages); (b) the night counters include the open Stay, hidden Stays and Stays inside privacy zones with no delay, so a poller sees the current kind of place and, by comparing with the public Stay list, how many nights were hidden or in a zone (say so in #108, or leave those Stays out of the counters).
- Notes: one corrupt Stay makes the anonymous answer a 500 cached 5 s (loud, same as a Leg); check that nothing still says "a Stay is never public" (`Segment.cs:59-60`). Not checked: tests and `pnpm` were not run, the built pages were not inspected, the deployed edge cache.

### 82. Stay access and integrity review: findings (from review 2 of 3 of 719f48a, 2026-12-12)

- Verdict **safe with fixes**, no blocker: no role gets what only the Owner should, the Owner check runs before the body on both hosts and in the Static Web Apps rules, and a rebuild or run cannot flip a hidden Stay or Leg to public.
- **SHOULD FIX:** (1) `StayKindApi.cs:73-84`: if the kind is saved and `RequestNowAsync` then throws, the Owner gets a 500, and a retry finds the kind unchanged and never queues the recount, so the counters stay stale until the next GPS fix; call it also when nothing changed, or return "saved, recount not queued". (2) the "about two minutes" claim for a recount is optimistic when a run from GPS fixes is already waiting out its delay (`ProcessRequests.cs:94-97`); say it as a known limit in `gps-fix-processing.md:207`.
- Notes: a hide made between a rebuild's read and its purge is lost, and the item becomes public (fix by taking the run lock in both routes or re-reading before the purge); the NashaWeb visibility route lacks `MarkNoStore` (local only); a stored kind written as `"3"` is read as Marina normally but as unreadable by a rebuild (loud); the kind audit is written before the existence and no-op checks (field name only). Not run: nothing was built or tested; no Functions-host test found for `SetStayKind`'s body cap.
- **Waits on:** Navin (send the two should-fix items to an agent).

### 83. Alarms: leftovers after #40 closed (Navin, 2026-12-12)

- #40 is closed: the alarm flow is built and Navin verified it live. What is left, none of it blocks what works now:
  - The ACS app settings `Nasha__AlertMail__AcsEndpoint` and `Nasha__AlertMail__Sender` are not in Bicep, so in Azure the information email reports "not set up". **Waits on:** Navin (a Bicep change, what-if first).
  - One Application Insights `dependencies` row for api.pushover.net, to confirm the token is cut from the address. **Waits on:** Claude.
  - Not built: the delivery-failed email fallback, the configurable weekly test timer and its "nobody acknowledged" alert, quiet hours, and wiring `EscalationMachine` to real alarm sources (only the Owner's test sends). **Rule for any real alarm sender:** read `Nasha:Alerts:Recipients` through `GetAsync`, let its `InvalidOperationException` fail loudly when unset, and raise its own alarm if nothing can be delivered. Review notes for that wiring are in #77.
  - Decisions for Navin: drop stored test receipts once a test finishes; a separate outcome when Pushover is down during a test; `Nasha:Site:PublicUrl` for Local and staging; tell a person when an Owner clears their key; a validation message instead of a 500 when the recipients list is unset (`TestAlarmService.cs:154`); the "at least 1 entries" grammar; whether the erase audit lists the cleared alert fields.
  - Small: the subscribe routes have no rate limit of their own; an imported settings file can set `Recipients` ids without the "has subscribed" check; no test for `RetirePersonCommand --erase` clearing the alert fields and none renders `AlertPeopleCard`; `fixtures.ts:184` button text differs from the catalog action; locally a test advances only while the page is open.

### 84. Record pauses inside a Leg (future idea, Navin, 2026-12-12)

- Today a stop that is not a Stay (it lasts under 30 minutes, or it spans no local midnight in the boat's zone) is a pause inside its Leg and gets no entry; the Leg keeps only a total of stopped seconds. Idea: record each pause (start, end, place) so a lunch stop at anchor between A and B can be shown, maybe with a kind (lunch, fuel, swim). Open questions: another Segment kind or a list on the Leg; whether the Owner can hide one (the eye); the privacy rules for a public pause (the same filter as a Stay, with the zone and hold-back); the word "pause" is already used for the plain stop in the glossary; a splitter rules-version change and a rebuild. Not started and not decided. **Waits on:** Navin (when, and the design).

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

### 4. Azure: the queue consumer is still unproven (each step needs Navin's approval)

- Checked 2026-12-12 in Application Insights (7 days): "Process positions" was pressed 7 times, all 200, but that button runs the run inline, so it does not use the queue. No `ProcessRequestsFunction` execution is recorded at all, and the poison alert is quiet. The queue consumer will first run for real when a kind change or new GPS fixes enqueue a request after the stay deploy: look for a `ProcessRequestsFunction` request then, and for the poison queue. The queues themselves could not be listed from the sandbox (proxy 403). **Waits on:** the stay deploy.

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
|  | Stays (#75, built): kind for each Stay, the eye, public Stays through the Leg rules, live night counters, one shared Where we are view for crew and public, the kind menu; folded into one local commit (719f48a), full checks green (5093 .NET, 1085 unit, 320 built-page, 357 Playwright); deploy and confirmations stay under #75 | 2026-12-12 |
|  | Alarm flow (#40, part): verified live by Navin: Key Vault role deployed, Pushover application token and subscription address set, subscribed, test alarm sent and acknowledged | 2026-12-12 |
|  | Alarm review (#77, part): findings fixed and folded into the alarm commit (80e3c78, local): merge and retire refusals, not-rung people, abort and cancel, token check and audit order, thrown-failure abort, audit after a failed close | 2026-12-12 |
| | Docs merged: alarm-delivery and alert-people into one document in the style of gps-fix-processing; gps-fix-processing audited against the stay work | 2026-12-12 |
|  | Basemap in production: `Nasha:Basemap:TilesFile` is the dated file (2026-12-11 export), `current.json` absent so the fallback is unused, tiles and the dated copy are the same size, 1,024 fonts present, 92 of 94 token calls in 7 days succeeded (#4, basemap part) | 2026-12-12 |
| 40 | Alarms: Pushover module, secret stores, Key Vault role, test alarm, subscribe flow, Who is alerted and Test alarm cards; reviewed, pushed and verified live by Navin; leftovers are #83 and #77 | 2026-12-12 |
|  | Stay deploy: #79 fixed and pushed (068c700), production rebuilt 2026-12-12 (13 Legs, 13 Stays, 26 created, 26 removed), lifetime stats recounted (1134.9 nm, 13 passages, nights 0 anchor, 0 mooring, 15 marina), public answer 13 passages and 12 Stays; the deploy runbook now lists the production setup values | 2026-12-12 |
