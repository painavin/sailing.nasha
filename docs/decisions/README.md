# Decision log

> Status: live. **Add new decisions at the bottom.** Never edit an old decision. If it changes, add a new entry and mark the old one **Superseded by #N**.
> A decision big enough to need more than a few lines gets its own file, `NNNN-short-title.md`, linked from its entry here.

| # | Date | Decision | Status |
|---|---|---|---|
| 1 | 2026-12-06 | [Visual identity comes from page 4 of Shannon's concept PDF.](#decision-1) | Accepted |
| 2 | 2026-12-06 | [Hosted on Azure](#decision-2) | Accepted; language replaced by [#19](#decision-19) |
| 3 | 2026-12-06 | [No IoT Hub.](#decision-3) | Accepted; mutual TLS replaced by [#32](#decision-32) |
| 4 | 2026-12-06 | [All connections start from the boat, and nothing on the boat accepts connections from the internet](#decision-4) | Accepted |
| 5 | 2026-12-06 | [Pushover for alarms and for Navin's and Shannon's routine updates.](#decision-5) | Accepted |
| 6 | 2026-12-06 | [Two independent alarm paths: the boat may alert phones directly, and the server raises the alarms only it can see, such as "boat gone silent"](#decision-6) | Accepted |
| 7 | 2026-12-06 | [Public location shown as regions](#decision-7) | Accepted |
| 8 | 2026-12-06 | [Hindi comes last in the landing-page meanings: Slavic → Persian → Arabic → Hindi/Urdu](#decision-8) | Accepted; order and Hindi/Urdu wording replaced by [#45](#decision-45) |
| 9 | 2026-12-06 | [Named-storm watch](#decision-9) | Accepted |
| 10 | 2026-12-07 | [No blog comments at launch](#decision-10) | Accepted |
| 11 | 2026-12-07 | [YouTube Live for Public camera streams.](#decision-11) | Accepted |
| 12 | 2026-12-07 | [Domain is sailingnasha.com, which is in `sub-paid` with Azure DNS.](#decision-12) | Accepted |
| 13 | 2026-12-07 | [All resources go in `sub-free`.](#decision-13) | Accepted; resource groups replaced by [#24](#decision-24), subscription question closed by [#28](#decision-28) |
| 14 | 2026-12-07 | [Docs live in `docs/` with an index (`docs/README.md`), folders by type, and this decision log](#decision-14) | Accepted |
| 15 | 2026-12-07 | [Keep the spending limit on `sub-free`.](#decision-15) | Accepted |
| 16 | 2026-12-07 | [MCP connectors:](#decision-16) | Accepted |
| 17 | 2026-12-07 | [Node.js 24 LTS for the front end, build tools and any Node code](#decision-17) | Accepted |
| 18 | 2026-12-07 | [Astro with React islands for the front end, built as static pages and rebuilt when something is published](#decision-18) | Accepted |
| 19 | 2026-12-07 | [Back end in C# on .NET 11](#decision-19) | Accepted |
| 20 | 2026-12-07 | [Repo structure follows `paisa`:](#decision-20) | Accepted |
| 21 | 2026-12-07 | [`<Nullable>enable</Nullable>`](#decision-21) | Accepted |
| 22 | 2026-12-07 | [Commit directly to `main` until the code matures.](#decision-22) | Accepted |
| 23 | 2026-12-07 | [Phase order: logbook before the boat link and alarms.](#decision-23) | Accepted; phase order changed by [#37](#decision-37) |
| 24 | 2026-12-07 | [One resource group for all SV Nasha resources: `rg-free-sailing-nasha` in `sub-free`.](#decision-24) | Accepted; test environment deferred by [#26](#decision-26), names replaced by [#29](#decision-29) |
| 25 | 2026-12-07 | [The website supports both light and dark themes on every page.](#decision-25) | Accepted |
| 26 | 2026-12-07 | [Production only, no test environment in Azure for now.](#decision-26) | Accepted |
| 27 | 2026-12-07 | [NashaApp parses its command line with `System.CommandLine`: nested verbs (`device issue`, `job run <name>`), generated help, tab completion, `@file.rsp` response files, and a `CancellationToken` for every verb's action.](#decision-27) | Accepted |
| 28 | 2026-12-07 | [Everything stays in `sub-free`. The subscription question is closed.](#decision-28) | Accepted |
| 29 | 2026-12-07 | [Resource names follow `svnasha-<type>`; storage is `svnashastorage` (no hyphens allowed).](#decision-29) | Accepted |
| 30 | 2026-12-07 | [Scale assumption: a small personal site, a few visitors a day, for its whole life.](#decision-30) | Accepted |
| 31 | 2026-12-07 | [Phase 1 (public face) runs in parallel with the end of Phase 0.](#decision-31) | Accepted |
| 32 | 2026-12-07 | [The boat authenticates with OAuth 2.0 client credentials (Entra ID), not mutual TLS.](#decision-32) | Accepted |
| 33 | 2026-12-07 | [Sign-in and roles.](#decision-33) | Accepted; roles replaced by [#35](#decision-35) |
| 34 | 2026-12-07 | [No second sign-in factor.](#decision-34) | Accepted; portal role management replaced by [#35](#decision-35) |
| 35 | 2026-12-07 | [Roles are Entra app roles](#decision-35) | Accepted |
| 36 | 2026-12-07 | [Visibility is by area and role, not per item.](#decision-36) | Accepted |
| 37 | 2026-12-07 | [Project tracking comes next, before publishing.](#decision-37) | Accepted; audit container replaced by [#38](#decision-38), assignees by [#42](#decision-42) |
| 38 | 2026-12-07 | [The audit log is write-once blob storage, not a Cosmos container.](#decision-38) | Accepted |
| 39 | 2026-12-08 | [Project status "Waiting for Parts" becomes "Blocked", with a reason.](#decision-39) | Accepted |
| 40 | 2026-12-08 | [Project notes are a dated log of entries, not one text box.](#decision-40) | Accepted; author names from settings replaced by [#42](#decision-42), edit changing only the text by [#52](#decision-52) |
| 41 | 2026-12-08 | [Designs approved for the build.](#decision-41) | Accepted; single list kept and paged by [#46](#decision-46), stacked sections of #44 not approved |
| 42 | 2026-12-08 | [The logbook's people come live from Entra app role assignments, not settings.](#decision-42) | Accepted; reading people through Entra and Graph replaced by [#43](#decision-43) |
| 43 | 2026-12-08 | [The logbook's people list is built from sign-ins, not read from Entra.](#decision-43) | Accepted; "in no log" part replaced by [#47](#decision-47) |
| 44 | 2026-12-08 | [The projects page loads in sections, with counts that don't need the projects.](#decision-44) | Accepted; stacked five-section layout replaced by [#46](#decision-46) |
| 45 | 2026-12-08 | [The Our Story cards show a full sentence per language, and the fourth card is Hindi and Sanskrit.](#decision-45) | Accepted |
| 46 | 2026-12-08 | [The logbook landing page is one list pane again, as prototype D was approved (decision #41); the paging stays.](#decision-46) | Accepted; Show select removed by [#53](#decision-53) |
| 47 | 2026-12-09 | [Logs may carry the signed-in person's name, email and object id.](#decision-47) | Accepted |
| 48 | 2026-12-09 | [Local can keep its data in a SQLite file.](#decision-48) | Accepted |
| 49 | 2026-12-09 | [A project has an owner, new projects and tasks default to the signed-in person, and a task's mark is a checkbox.](#decision-49) |  |
| 50 | 2026-12-09 | [Cached roles only decide which tabs are drawn; the server enforces access.](#decision-50) | Header name and initial replaced by [#79](#decision-79) |
| 51 | 2026-12-09 | [The logbook's HTML may be revalidated instead of never stored, and the logbook remembers its list in the tab.](#decision-51) |  |
| 52 | 2026-12-09 | [A note can carry a cost, an edit changes the text and the cost, and what a project spent is the sum of its notes' costs, computed on read.](#decision-52) |  |
| 53 | 2026-12-09 | [The logbook landing page loses its Show select and gains a Cancelled tile; the default stays the open projects.](#decision-53) | Accepted |
| 54 | 2026-12-09 | [Testing is retired as a project status, `InProgress` is renamed `Active`, and stored documents are migrated by a command with a tolerance window.](#decision-54) | Accepted; compatibility window removed by [#56](#decision-56) |
| 55 | 2026-12-09 | [People are managed by `NashaApp users`, not by a script: it uses the Owner's own `az` login and a thin typed Graph client.](#decision-55) | Masking rule replaced by [#64](#decision-64) |
| 56 | 2026-12-09 | [The #54 compatibility window is removed.](#decision-56) | Accepted |
| 57 | 2026-12-09 | [A project note can carry web links; they are https only, never fetched by the server, and YouTube plays only after a click.](#decision-57) |  |
| 58 | 2026-12-09 | [Photos and PDFs on project notes: the browser shrinks photos, the server stores only that file, where and when a photo was taken is for Owner and Editors only, and a note holds up to 1000 attachments.](#decision-58) | Accepted; "no EXIF or GPS" for note photos replaced by [#75](#decision-75) |
| 59 | 2026-12-09 | [`users invite` is detached; `users finish` gives the role and closes sign-up; nothing closes the window automatically.](#decision-59) | Accepted; masked outputs replaced by [#64](#decision-64) |
| 60 | 2026-12-09 | [Note attachments in the site: one Attach control, photos shrunk in the browser, one upload at a time, photo grid below the text, autolinked https addresses.](#decision-60) | Accepted; "no EXIF or GPS" for note photos replaced by [#75](#decision-75) |
| 61 | 2026-12-09 | [Guest is the effective role of anyone signed in with no app role; `ShoreContact` is renamed `Lookout`; "assignment required" is turned off after the code is live.](#decision-61) | Masked outputs replaced by [#64](#decision-64) |
| 62 | 2026-12-09 | [One human with two sign-in identities is merged by a command, `NashaApp logbook reassign-person`, not automatically.](#decision-62) | Accepted; masked outputs replaced by [#64](#decision-64) |
| 63 | 2026-12-09 | [Retention and erasure of people: names and emails are kept so history stays correct; "former" marks who left; erasure is an explicit Owner command that keeps ids and assignments.](#decision-63) |  |
| 64 | 2026-12-09 | [`NashaApp` prints email addresses and display names in full; API responses, audit entries and the invitation email body stay email-free.](#decision-64) | Accepted |
| 65 | 2026-12-09 | [A signed-in Guest lands on the home page after sign-in; the account page stays reachable from the menu.](#decision-65) | Accepted |
| 66 | 2026-12-09 | [`NashaApp users remove` also retires the person in the logbook, in the same run, after the Entra account is deleted.](#decision-66) |  |
| 67 | 2026-12-09 | [The CSP allows our own media container for uploads and previews.](#decision-67) |  |
| 68 | 2026-12-09 | [A project note's text may be empty when the note has an attachment.](#decision-68) |  |
| 69 | 2026-12-09 | [The footer health badge keeps the Functions HTTP instance warm: it re-checks `/api/health` periodically from the browser.](#decision-69) | Accepted |
| 70 | 2026-12-10 | [Logbook reads time out and retry once on the site; the server states its own timeouts.](#decision-70) | Accepted |
| 71 | 2026-12-09 | [Every API call is timed, and Cosmos and Blob calls are recorded as Application Insights dependencies.](#decision-71) | Accepted |
| 72 | 2026-12-10 | [Media files that no note owns are found and removed by `NashaApp logbook clean-orphans`, run by Navin, not by a timer.](#decision-72) | Accepted |
| 73 | 2026-12-09 | [Failures can be diagnosed from the logs: a trace reference in every error, structured server lines, and a first-party endpoint the browser reports its own failures to.](#decision-73) | Accepted |
| 74 | 2026-12-09 | [`NashaApp logbook verify` check 7 no longer treats a Complete project with no `completedDate` as a problem.](#decision-74) | Accepted |
| 75 | 2026-12-10 | [Logbook note photos keep their EXIF, GPS included, when uploaded; every other photo path still strips it.](#decision-75) | Accepted |
| 76 | 2026-12-09 | [`logbook reassign-person --merge` removes the old person record when one human merges two of their own sign-ins; this is a deliberate exception to #63's "person records are never deleted".](#decision-76) | Accepted |
| 77 | 2026-12-09 | [The header shows the signed-in account as soon as `/.auth/me` answers, times out its two calls at 10 s, and never flashes "Sign in" at a returning signed-in visitor.](#decision-77) | Accepted |
| 78 | 2026-12-10 | [A page load keeps its concurrent /api calls to 3 or fewer.](#decision-78) | Accepted |
| 79 | 2026-12-10 | [The header remembers the signed-in person's display name and initial, and draws a same-size placeholder chip at first paint.](#decision-79) | Accepted |
| 80 | 2026-12-10 | [Anchor watch runs on the boat. The server shows its state and, later, runs its own independent check that also alerts the phones, labelled as from the server.](#decision-80) | Accepted |
| 81 | 2026-12-10 | [Every stored date is UTC epoch milliseconds (a JSON integer, int64); the API stays ISO; reads accept both forms forever.](#decision-81) | Reads accepting both forms replaced by [#83](#decision-83) |
| 82 | 2026-12-10 | [Position fixes go in the Cosmos `telemetry` container with a deterministic id, a hierarchical partition by the fix's own UTC day, a trimmed index, no TTL, and nothing about the device.](#decision-82) | Accepted |
| 83 | 2026-12-10 | [Readers accept epoch milliseconds only; old ISO text is an error that names the document; `migrate-dates` stays as the repair tool.](#decision-83) | Accepted |
| 84 | 2026-12-10 | [One ingest core for every position door; raw payloads are content-addressed, compressed and write-once; dedupe, validation and audit live only in the core.](#decision-84) |  |
| 85 | 2026-12-10 | [Code is organised by feature, not by technical layer: one folder per feature (`Logbook/`, `Tracking/`, `People/`, `Boat/`) and `Common/` for what several share, with a fixed sub-folder vocabulary (`Domain/`, `Storage/`, `Sources/<System>/`, `Commands/`, and other folders only when needed); the same feature names in every project, test folder and doc.](#decision-85) |  |
| 86 | 2026-12-10 | [Maps use MapLibre GL JS behind one narrow `TrackMap` interface; the basemap is OpenStreetMap data as PMTiles (Protomaps build) in a private blob container, read with short-lived read-only tokens from NashaApi; first region Florida and the Bahamas; the public delay after departure is 24 h and configurable; every past passage is public by default until the Owner changes it from the admin page.](#decision-86) | Decided |
| 87 | 2026-12-10 | [Lifetime stats are computed on the server, stored as one derived `lifetime-stats:<vessel>` document in the `logbook` container, served by the anonymous `GET /api/stats/lifetime` and fetched in the browser.](#decision-87) | Decided; wording of (1) replaced by [#89](#decision-89) |
| 88 | 2026-12-10 | [Owner settings live in the `logbook` Cosmos container, one document per area (`type: "setting"`), saved immediately per row, validated by the existing options validators, audited and ETag-checked; the admin page shows every setting we have thought of, wired or not; the basemap file name moves from `current.json` into this store.](#decision-88) | Decided |
| 89 | 2026-12-10 | [Stays in progress and the public lifetime stats: supersedes the wording of #87 (1); the cutoff is whole UTC days.](#decision-89) | Decided |
| 90 | 2026-12-10 | [The Lookout sees location as Crew does, in real time and always: supersedes A8's "the position during passages".](#decision-90) |  |
| 91 | 2026-12-10 | [A Stay needs a local midnight; a silent gap never ends a segment; the stay limit is a diameter; every threshold is a setting.](#decision-91) | Decided; one zone for the whole log is replaced by [#112](#decision-112) |
| 92 | 2026-12-10 | [Positions are processed when new fixes arrive, not on a timer: the ingest door asks for a run, a delayed queue message starts it.](#decision-92) |  |
| 93 | 2026-12-11 | [Public passages and the lifetime stats will read the stored segments, not a splitter of their own; `GET /api/tracking/tracks` and `GapLegDetector` are to be removed.](#decision-93) | Decided; zone-cut wording replaced by [#94](#decision-94) |
| 94 | 2026-12-11 | [Location privacy is best effort: the boat's AIS is public, so the public passages use one simple zone rule and the lifetime miles are the published miles; supersedes the zone-cut wording of #93.](#decision-94) | Decided |
| 95 | 2026-12-11 | [One shared per-client rate limiter for every anonymous or signed-in route that needs one; the client address is the last forwarded entry.](#decision-95) | Decided |
| 96 | 2026-12-11 | [Only the Owner can press Process positions or ask for a rebuild.](#decision-96) | Decided |
| 97 | 2026-12-11 | [The site's own pages may ask the browser for its location; only the new-zone map does.](#decision-97) | Decided |
| 98 | 2026-12-11 | [The public delay is in minutes and 0 switches the public privacy rules off; the lifetime stats are live: no delay, the open Leg counts; supersedes the published-miles point of #94 and the whole-day cutoff of #89.](#decision-98) | Decided |
| 99 | 2026-12-11 | [The lifetime Passages counter counts Legs: a passage is one Leg.](#decision-99) | Decided |
| 100 | 2026-12-11 | [The Owner can hide a single passage from the public; the choice is a field on the Leg, carried over a rebuild by Leg id.](#decision-100) | Decided |
| 101 | 2026-12-11 | [Settings can be exported to and imported from a JSON file by the CLI; import is a dry run with a diff, validates everything first, and `--replace` never resets alarm or privacy settings.](#decision-101) | Decided |
| 102 | 2026-12-11 | [The season timelapse is a card on the stats page: one calendar year, played from two role-picked endpoints.](#decision-102) | Decided |
| 103 | 2026-12-11 | [Public passages are computed at request time from the stored Legs by the same builder, through one narrow source; there is no stored public record, stamp or processing step for them.](#decision-103) | Decided; supersedes the last line of [#93](#decision-93); the fail-closed answer for another splitter version is relaxed by [#110](#decision-110) |
| 104 | 2026-12-11 | [Public site values are served by one allow-listed anonymous read and cached on the client (stale-while-revalidate).](#decision-104) | Decided |
| 105 | 2026-12-11 | [Alarms go out by Pushover with a key per person from the URL-based subscription; the application token is a secret in Key Vault (a local table in development), written through a custom set-secret-only role; the Owner can send a test alarm.](#decision-105) | Decided |
| 106 | 2026-12-11 | [Public location privacy as built: the delay has no 24-hour floor, the rules are listed once, and delay 0 still honours a hidden passage; documents were brought into line with the code.](#decision-106) | Decided; supersedes the delay floor and rule list of [#94](#decision-94) and the "everything is public" wording of [#98](#decision-98) |
| 107 | 2026-12-12 | [Public Stays go through the Leg rules, in the same order; each Stay has a kind (Anchor, Mooring, Marina) that is public, and its own eye.](#decision-107) | Decided |
| 108 | 2026-12-12 | [The night counters count the stored Stays by kind, live, like the miles.](#decision-108) | Decided; the zone and the version refusal are replaced by [#112](#decision-112) and [#110](#decision-110) |
| 109 | 2026-12-12 | [The crew and public Where we are views share one set of components and differ only by the data they get and the role signed in.](#decision-109) | Decided |
| 110 | 2026-12-12 | [A rule change applies forward only: no stored segment is stale because of its splitter version, and the public guards accept older versions.](#decision-110) | Decided; its version guard superseded by [#118](#decision-118) |
| 111 | 2026-12-12 | [Passage log runs are incremental: GPS fixes already analysed are read again only on the Owner's ask, and a Stay kind change reads none.](#decision-111) | Decided; the full-run and dirty-time parts are replaced by [#113](#decision-113) |
| 112 | 2026-12-12 | [The time zone of a Leg or Stay comes from its position, is stored on it and is never judged again by a run.](#decision-112) | Decided |
| 113 | 2026-12-12 | [Two ways to run the passage log (Process positions and Rebuild), unprocessed derived from the data, the queue stops a margin before its budget, and late GPS fixes are loud.](#decision-113) | Decided; supersedes the full-run and dirty-time parts of [#111](#decision-111); its restart rule replaced by [#116](#decision-116), then [#118](#decision-118); "equals a Rebuild" superseded by [#118](#decision-118) |
| 114 | 2026-12-12 | [Nights on passage: a fourth night counter, the local midnights inside every stored Leg, live and public like the miles.](#decision-114) | Decided |
| 115 | 2026-12-12 | [An open Leg keeps an internal checkpoint of its running totals at a settled GPS fix, so a long passage is not read again at every run.](#decision-115) | Decided; completes the restart rule of [#113](#decision-113); exactness superseded by [#118](#decision-118) |
| 116 | 2026-12-12 | [A run restarts at the latest segment that began a moving span before the end of the stored data, because a boundary inside that span is provisional.](#decision-116) | Decided; supersedes the restart rule of [#113](#decision-113); itself superseded by [#118](#decision-118) |
| 117 | 2026-12-12 | [Logbook search (P7) reads note text, matches every word across a project, its tasks and its notes, never reads Money, and returns every match.](#decision-117) | Decided; supersedes the line "no other code reads note text" of [#68](#decision-68) |
| 118 | 2026-12-12 | [Active development: a live passage-log run may be a few minutes off near a stop or start until a Rebuild; no restart margin, version guard or lease heartbeat; the checkpoint is an optimisation.](#decision-118) | Decided; supersedes the "equals a Rebuild" claim of [#113](#decision-113), the exactness of [#115](#decision-115), [#116](#decision-116) and the version guard of [#110](#decision-110) |
| 119 | 2026-12-12 | [Days sailed: the distinct local calendar dates on which any Leg was underway, a fifth counter, API only.](#decision-119) | Decided |
| 120 | 2026-12-12 | [The country of a segment comes from Natural Earth polygons with a 22.2 km sea rule and is stored like the zone; countries visited counts the distinct stored countries.](#decision-120) | Superseded by [#131](#decision-131) (the country source and rule; the counter and storage stay) |
| 121 | 2026-12-13 | [One private, git-ignored working folder, `<repo root>/.nasha-data/`; the local database moves to `.nasha-data/localdb/`.](#decision-121) | Decided |
| 122 | 2026-12-13 | [The settings export and import have no "inside the repository" path guard; the default folder is `.nasha-data/`.](#decision-122) | Decided |
| 123 | 2026-12-13 | [The CLI has no second confirmation: `--confirm`, `--replace` and `--yes` are removed, and `--apply` alone confirms.](#decision-123) | Decided |
| 124 | 2026-12-13 | [The Process positions and Rebuild buttons queue the work and answer 202; the queue handler is the only caller of `ProcessRunner` except the command line.](#decision-124) | Decided; supersedes the "button runs it in the request" line of [#108](#decision-108) and [#113](#decision-113) |
| 125 | 2026-12-13 | [A button press sends its own message at once; a failed Rebuild is aborted (no retry, alert at once) and shown once to the Owner, then acknowledged.](#decision-125) | Decided; supersedes the "flag stays set after a failure" and "one message" lines of [#124](#decision-124) |
| 126 | 2026-12-13 | [A Leg starts at the previous Stay's last GPS fix and ends at the next Stay's first: the boundary GPS fix is in two segments (splitter rules version 7).](#decision-126) | Decided; supersedes the "exactly one Segment" sentence of [GPS fix processing §5.3](../architecture/gps-fix-processing.md#53-the-splitter-legstaysplitter) |
| 127 | 2026-12-13 | [There is no splitter version: no rules version, threshold string, stay-kind version, segment stamp or checkpoint version check; a rule change is applied by a Rebuild.](#decision-127) | Decided; supersedes the version-stamp parts of [#110](#decision-110) and [#118](#decision-118) and the "rules version 7" line of [#126](#decision-126) |
| 128 | 2026-12-13 | [The Functions timeout is 10 minutes, and one Process run may use up to 9.](#decision-128) | Decided; supersedes the 60 s function timeout part of [#70](#decision-70) |
| 129 | 2026-12-13 | [A sat-still gap belongs to the Stay: the Stay's time runs to the first GPS fix after the gap, which starts the Leg and is not a member.](#decision-129) | Decided; refines the gap rule of [#126](#decision-126) |
| 130 | 2026-12-13 | [GeoNames replaces Natural Earth for a segment's country and place name; the index format is decided later.](#decision-130) | Decided; Natural Earth is removed when the splitter switches over |
| 131 | 2026-12-14 | [The country of a segment is the country of the nearest GeoNames place within 3 km, else within 12 nautical miles, read by range from the GeoNames PMTiles file; Natural Earth is removed.](#decision-131) | Decided; supersedes the country source, the 22.2 km polygon rule and the splitter-sets-it line of [#120](#decision-120), and completes [#130](#decision-130) for the country; its "newest `geonames-*.pmtiles`" selection is superseded by [#132](#decision-132) |
| 132 | 2026-12-14 | [The basemap and GeoNames files are chosen by the Owner from the dated files in the container (`maptiles-<yyyymmdd>.pmtiles`, `geonames-<yyyymmdd>.pmtiles`); there is no `current.json` and no default file in Azure; with no valid choice the map shows "not set up" and the country lookup answers nothing.](#decision-132) | Decided; supersedes the `current.json` fallback and the `tiles-` list of [#88](#decision-88) and the follow-ups that kept it, and the "newest `geonames-*.pmtiles`" selection of [#131](#decision-131) |

Each decision below has the same layout: the decision, then **Why**, **Rejected options** and **Status**.
To add one, append a row to the index table above and a new `### N.` section, with an `<a id="decision-N"></a>` line before it, at the bottom of the file.

<a id="decision-1"></a>

### 1. Visual identity comes from page 4 of Shannon's concept PDF.

*2026-12-06*

Pages 6 and 7 (red, orange, purple) are never used.

- **Why:** Navin's choice
- **Rejected options:** Pages 3, 5, 6, 7
- **Status:** Accepted

<a id="decision-2"></a>

### 2. Hosted on Azure

*2026-12-06*

… with a TypeScript stack *(language superseded by #19: the back end is C#)*: Static Web Apps (Standard), Functions (Flex Consumption), Cosmos DB (free tier), Blob Storage, Key Vault, Bicep, GitHub Actions

- **Why:** Low cost; Navin's preference for Azure; one language everywhere, matching Signal K's Node ecosystem
- **Rejected options:** —
- **Status:** Accepted

<a id="decision-3"></a>

### 3. No IoT Hub.

*2026-12-06*

The boat checks in with **HTTPS every few seconds over mutual TLS**, and commands come back in the reply.

- **Why:** The boat side will do whatever the server requires, so judge only on server simplicity and cost. Saves about $25/month.
- **Rejected options:** IoT Hub, our own MQTT broker, Event Grid MQTT
- **Status:** Accepted (mutual TLS superseded by #32)

<a id="decision-4"></a>

### 4. All connections start from the boat, and nothing on the boat accepts connections from the internet

*2026-12-06*

- **Why:** Starlink blocks incoming connections by default, and it's more secure
- **Rejected options:** The cloud connecting to the boat
- **Status:** Accepted

<a id="decision-5"></a>

### 5. Pushover for alarms and for Navin's and Shannon's routine updates.

*2026-12-06*

Browser notifications are optional, for other people only.
Delivery is pluggable.

- **Why:** Works on iPhone and Android, repeats until acknowledged, $5 one-off per platform. Browser notifications on phones are unreliable (Navin's experience with Edge).
- **Rejected options:** Our own app (iPhone critical alerts need Apple's approval), browser notifications only
- **Status:** Accepted

<a id="decision-6"></a>

### 6. Two independent alarm paths: the boat may alert phones directly, and the server raises the alarms only it can see, such as "boat gone silent"

*2026-12-06*

- **Why:** Each path covers the other's blind spots
- **Rejected options:** Relying only on the boat, or only on the server
- **Status:** Accepted

<a id="decision-7"></a>

### 7. Public location shown as regions

*2026-12-06*

(never a point, and no random jitter).
Exact places are revealed only after departure; privacy zones; the owner can override.

- **Why:** A delay alone gives the position away once the boat has sat at anchor longer than the delay (Navin's catch). Jitter can be averaged out.
- **Rejected options:** A delayed exact position, random jitter
- **Status:** Accepted

<a id="decision-8"></a>

### 8. Hindi comes last in the landing-page meanings: Slavic → Persian → Arabic → Hindi/Urdu

*2026-12-06*

- **Why:** Navin's choice
- **Rejected options:** —
- **Status:** Accepted (order and Hindi/Urdu wording superseded by #45)

<a id="decision-9"></a>

### 9. Named-storm watch

*2026-12-06*

(N10) is a core requirement

- **Why:** The boat is in Florida
- **Rejected options:** A later phase
- **Status:** Accepted

<a id="decision-10"></a>

### 10. No blog comments at launch

*2026-12-07*

- **Why:** Moderation and spam work
- **Rejected options:** Comments with moderation
- **Status:** Accepted

<a id="decision-11"></a>

### 11. YouTube Live for Public camera streams.

*2026-12-07*

Crew and Private streams never go to YouTube.

- **Why:** YouTube pays to serve any number of viewers. Unlisted YouTube links don't control access.
- **Rejected options:** Our own relay for everyone, a third-party service for everyone
- **Status:** Accepted

<a id="decision-12"></a>

### 12. Domain is sailingnasha.com, which is in `sub-paid` with Azure DNS.

*2026-12-07*

**Sending email only at launch**, with a mailbox later.

- **Why:** Navin already owns it, and there's no email on it yet
- **Rejected options:** —
- **Status:** Accepted

<a id="decision-13"></a>

### 13. All resources go in `sub-free`.

*2026-12-07*

Only the domain and its DNS stay in `sub-paid`.

- **Why:** Navin's choice
- **Rejected options:** Production in `sub-paid`
- **Status:** Accepted (resource groups superseded by #24; subscription question closed by #28).

<a id="decision-14"></a>

### 14. Docs live in `docs/` with an index (`docs/README.md`), folders by type, and this decision log

*2026-12-07*

- **Why:** Many documents are expected
- **Rejected options:** One flat folder
- **Status:** Accepted

<a id="decision-15"></a>

### 15. Keep the spending limit on `sub-free`.

*2026-12-07*

Rely on the $150/month credit, with budget alerts and an outside uptime check.

- **Why:** Navin's usage has been about $30 a month or less for 4 years, and this project is about $10–35 a month
- **Rejected options:** Removing the spending limit
- **Status:** Accepted

<a id="decision-16"></a>

### 16. MCP connectors:

*2026-12-07*

Microsoft Learn and Playwright (with Edge, isolated profile) go in the project's `.mcp.json`.
**Azure MCP Server** goes in local scope once Node 24 is installed, read-only if possible.

- **Why:** Current Azure docs for Claude; browser checks of the site; inspecting Azure resources
- **Rejected options:** —
- **Status:** Accepted

<a id="decision-17"></a>

### 17. Node.js 24 LTS for the front end, build tools and any Node code

*2026-12-07*

- **Why:** Node 20 is past end-of-life. Node 24 has the longer support window and is fully supported on Flex Consumption (Node 26 is only a preview there).
- **Rejected options:** Node 22, Node 26
- **Status:** Accepted

<a id="decision-18"></a>

### 18. Astro with React islands for the front end, built as static pages and rebuilt when something is published

*2026-12-07*

- **Why:** Content pages that are fast, search-friendly and beautiful, plus React for the signed-in app. Works with Static Web Apps linked to our own Functions app.
- **Rejected options:** Next.js, SvelteKit
- **Status:** Accepted

<a id="decision-19"></a>

### 19. Back end in C# on .NET 11

*2026-12-07*

(Azure Functions isolated worker, Flex Consumption).
The front end stays TypeScript, and the API client is generated from OpenAPI.

- **Why:** Navin's main language, and he already runs a .NET 11 Functions app. Built-in certificate-chain checking for mutual TLS, and the most mature Durable Functions. .NET 11 is supported until 14 Nov 2028, the same as .NET 10.
- **Rejected options:** TypeScript back end (one language, but weaker certificate tooling, and not Navin's main language). .NET 10 (same support end date, older).
- **Status:** Accepted

<a id="decision-20"></a>

### 20. Repo structure follows `paisa`:

*2026-12-07*

`Apps/NashaApp` (CLI) and `Apps/NashaWeb` (local host), `Libs/NashaLib` and `Libs/NashaApi` (host-independent API), `Webs/NashaFn` (Azure Functions) and `Webs/NashaSite` (Astro), `Tests/`, `Infra/`, `Build/`

- **Why:** Navin's established layout. The same API runs in Azure and locally without the Functions runtime, and a CLI handles utilities.
- **Rejected options:** The `src/`/`apps/`/`packages/` layout proposed earlier
- **Status:** Accepted

<a id="decision-21"></a>

### 21. `<Nullable>enable</Nullable>`

*2026-12-07*

… across the .NET projects, plus the SV Nasha design rules in [tech-stack §2](../architecture/tech-stack.md#2-repository-layout): safety logic as testable state machines in NashaLib, safeguards on each environment for NashaWeb and NashaApp, event processing in NashaLib, host-independent NashaApi

- **Why:** Safety-critical code should be testable locally and without Azure. The local development host must never be able to act on production data.
- **Rejected options:** Nullable off (paisa's setting). Safety logic written directly inside Durable orchestrations.
- **Status:** Accepted

<a id="decision-22"></a>

### 22. Commit directly to `main` until the code matures.

*2026-12-07*

Branches and pull requests come later.

- **Why:** Solo project in its early stage, so the overhead isn't worth it yet
- **Rejected options:** A branch per change
- **Status:** Accepted

<a id="decision-23"></a>

### 23. Phase order: logbook before the boat link and alarms.

*2026-12-07*

After the public face (1) and accounts and publishing (2), the logbook comes next (3), then the boat link (4a), stats and timelapse (4b), alarms and commands (5), crew and cameras (6).
**Until live boat data arrives, screens use placeholder values**, labelled "Sample data", from a single source that never feeds alarms, maintenance due dates or exports.

- **Why:** Navin wants projects and maintenance tracked early, and the screens built before the boat link exists. Until Phase 5 the boat's own alarms on board are the only alarm path.
- **Rejected options:** Alarms before the logbook (the first draft of the plan). Hiding boat-data screens until real data exists.
- **Status:** Accepted (phase order changed by #37)

<a id="decision-24"></a>

### 24. One resource group for all SV Nasha resources: `rg-free-sailing-nasha` in `sub-free`.

*2026-12-07*

The static web app is **`swa-sailing-nasha`** and the linked Functions app is **`fn-sailing-nasha`**.
Test and spike resources go in the same group, with `-test` or `-spike` suffixes and an `env` tag.
**Navin confirms before any Azure resource is created.**

Supersedes the resource-group part of #13 (the domain and DNS stay in `sub-paid`).

- **Why:** Navin's choice
- **Rejected options:** Separate groups for production, test and spikes (`rg-nasha-prod`, `rg-nasha-test`, `rg-nasha-spike`)
- **Status:** Accepted (test environment deferred by #26; names superseded by #29)

<a id="decision-25"></a>

### 25. The website supports both light and dark themes on every page.

*2026-12-07*

It follows the visitor's device setting, with a switch to override it, and contrast is checked in both themes.
Confirms Q9.

- **Why:** Navin's choice
- **Rejected options:** Light only
- **Status:** Accepted

<a id="decision-26"></a>

### 26. Production only, no test environment in Azure for now.

*2026-12-07*

Every push to `main` that passes CI deploys the app to production; Bicep changes deploy only after Navin approves.
Nothing may block adding a test environment later: the Bicep derives every name from an `environment` parameter.
Local development uses a local store, never production data.

The simulator reports as a separate, always-Private simulated vessel, and its alarms are marked [SIM].
Defers the separate test setup in Q12 and supersedes the test-environment parts of #24.

- **Why:** Navin's choice: the code is young, and a second set of resources isn't worth it yet
- **Rejected options:** A test environment from the start (the first draft of the plan)
- **Status:** Accepted

<a id="decision-27"></a>

### 27. NashaApp parses its command line with `System.CommandLine`: nested verbs (`device issue`, `job run <name>`), generated help, tab completion, `@file.rsp` response files, and a `CancellationToken` for every verb's action.

*2026-12-07*

Verb classes live in `NashaLib/Commands` and are created through DI.
The `--env` production safeguard is unchanged in behaviour.

- **Why:** Navin's choice after comparing: the verbs nest naturally, and we don't want to own a parser in a safety-related CLI
- **Rejected options:** A Nasha rewrite of paisa's attribute-based parser (`-cmd:x -arg:value`, argument files where the command line wins); copying paisa's parser as it is
- **Status:** Accepted

<a id="decision-28"></a>

### 28. Everything stays in `sub-free`. The subscription question is closed.

*2026-12-07*

The project is in development and testing.
Only Navin decides if and when anything moves to another subscription; it isn't to be raised again.
Spike experiments run on the real resources, with no separate `-spike` copies.

- **Why:** Navin's choice
- **Rejected options:** Moving production to `sub-paid` before launch
- **Status:** Accepted

<a id="decision-29"></a>

### 29. Resource names follow `svnasha-<type>`; storage is `svnashastorage` (no hyphens allowed).

*2026-12-07*

The resource group is **`svnasha-rg`**, the static web app **`svnasha-swa`**, the Functions app **`svnasha-fn`**; the full list is in [tech-stack §6](../architecture/tech-stack.md#6-azure-layout).
Supersedes the names in #24 (`rg-free-sailing-nasha`, `swa-sailing-nasha`, `fn-sailing-nasha`); the one-group rule in #24 still stands.

- **Why:** Navin's choice
- **Rejected options:** The `<type>-sailing-nasha` names from #24
- **Status:** Accepted

<a id="decision-30"></a>

### 30. Scale assumption: a small personal site, a few visitors a day, for its whole life.

*2026-12-07*

The Functions app `svnasha-fn` is capped at **1 instance** (`maximumInstanceCount: 1`, the Flex minimum; it applies per function group, so HTTP, timers, Durable and the photo trigger can each have at most one).
Design for low volume; don't add capacity for traffic that isn't expected.

- **Why:** Navin's choice
- **Rejected options:** Flex's default of 100 instances
- **Status:** Accepted

<a id="decision-31"></a>

### 31. Phase 1 (public face) runs in parallel with the end of Phase 0.

*2026-12-07*

The landing page doesn't depend on the architecture doc or trials 1–2; its hosting, domain and HTTPS are already in place.
Phase 1's agents start once the Functions-stack and Phase-2 Bicep agents finish; the architecture doc is written in the main session meanwhile.

- **Why:** Navin's choice: nothing blocks Phase 1
- **Rejected options:** Finishing Phase 0 first (the plan's original order)
- **Status:** Accepted

<a id="decision-32"></a>

### 32. The boat authenticates with OAuth 2.0 client credentials (Entra ID), not mutual TLS.

*2026-12-07*

The gateway has its own app registration with a **certificate credential** (the private key never leaves the boat; MSAL gets tokens with it) and the app role `Boat.CheckIn`.
It calls **`https://www.sailingnasha.com/api/boat/...`**, the same linked route as the website.
NashaApi validates the token with Microsoft.Identity.Web (issuer, audience, role, allowed client id).

Revoking a device = removing its credential or client id.
Supersedes the mutual-TLS part of #3 (check-ins every few seconds with commands in the reply still stand) and changes T3/T9.

- **Why:** Navin: use standards and standard libraries as much as possible. Works through the existing route (Static Web Apps drops client certificates), no CA of our own, and the same mechanism serves the AI connector later (LP10). The boat refreshes tokens early, so a short Entra outage doesn't stop check-ins.
- **Rejected options:** Mutual TLS with our own CA (needs a separate route and a CA); signed requests (RFC 9421; fewer standard libraries); shared secrets and function keys (too weak); a tunnel, a device broker or Azure Arc (cost or complexity)
- **Status:** Accepted

<a id="decision-33"></a>

### 33. Sign-in and roles.

*2026-12-07*

The External ID tenant is `svnasha` (svnasha.onmicrosoft.com).
Sign-in is **email one-time passcode only** for now; social providers can be added later.
Roles (Public, Crew, ShoreContact, Editor, Owner) are kept in **our own store** (Cosmos `people`) and handed to Static Web Apps at sign-in by our roles function; NashaApi re-checks them on every request.

Navin is the Owner, granted once with `NashaApp role grant --env prod`.
Shannon will be an Editor and the custodian of the sealed backup Owner account (A9); she's added later.
No email addresses are committed.

- **Why:** Navin's choice: simplest sign-in that works for everyone, free
- **Rejected options:** Google/Apple/Microsoft sign-in at launch (Apple needs a $99/year developer account); roles kept as Entra app roles
- **Status:** Accepted (roles superseded by #35)

<a id="decision-34"></a>

### 34. No second sign-in factor.

*2026-12-07*

Everyone, editors and the Owner included, signs in with the **email one-time code** only, through **one** custom OpenID Connect provider and one app registration (`svnasha-web`).
The website is the boat's management portal: the Owner manages roles, alarm recipients and (later) boat commands there.

Every request is checked on the server, and role changes, alarm-recipient changes and boat commands are audited (X4).
`NashaApp role grant --env prod` is only for making the first Owner.
Changes requirements A7, A9, T6 and C2.

Trial 2's findings are in [trials.md](../plan/trials.md).

- **Why:** Navin's call: the email account already has its own two-factor sign-in, and remote compromise of it is hard. External ID can't use the email code as a second factor, and Conditional Access there targets apps, not groups, so a second factor for editors alone would mean two sign-ins, two app registrations and an authenticator app.
- **Rejected options:** A second factor (authenticator app or SMS) for editors and the Owner through a second sign-in; a second factor for everyone; keeping risky actions out of the portal
- **Status:** Accepted (portal role management superseded by #35)

<a id="decision-35"></a>

### 35. Roles are Entra app roles

*2026-12-07*

(Owner, Editor, Crew, ShoreContact) on the `svnasha-web` app registration, assigned in the Entra admin center.
The sign-in token carries them; the roles function only passes them to Static Web Apps, and NashaApi checks the roles Static Web Apps sets on every request.
Our own role store (Cosmos `people`, `NashaApp role` commands) is removed.

A role change takes effect at the person's next sign-in.
Crew access for a trip (CR3) is removed by the Owner afterwards rather than expiring by itself, and roles aren't per vessel.
Supersedes the roles part of #33 (and the portal role management in #34).

**Standing rule:** use standard libraries, packages and platform offerings instead of rolling our own; build our own only when a stated requirement needs it.

- **Why:** Navin's call: the standard Microsoft pattern, far less of our own security code to keep correct (the custom store produced a high-severity review finding). At a handful of people, removing crew by hand is fine.
- **Rejected options:** Our own role store with automatic Crew expiry and portal role management; Static Web Apps role invitations (built-in providers only)
- **Status:** Accepted

<a id="decision-36"></a>

### 36. Visibility is by area and role, not per item.

*2026-12-07*

Each area has a fixed role list:

- *Public* (landing page, published blog and journal, the Boat page) is seen by everyone and edited by Editor and Owner
- *Logbook* (projects, tasks, maintenance, equipment, ship's log) is seen by Crew, Editor and Owner and edited by Editor and Owner
- *Money* (budget, cost and invoice fields, purchase records) and *Documents* are Editor and Owner only, apart from a *Crew documents* folder
- *Admin* is Owner only.

Items carry no visibility setting.
To show a project publicly, write a blog or journal post about it.
The Boat page (F6) shows a public summary of equipment (names and makes, no serials, costs or locations aboard).

Location privacy (S2–S6) and photo location stripping (S7) are unchanged.
Changes A5, B1, B2, P1, P7 and F1.

- **Why:** Navin's call: far simpler and harder to get wrong. Lists, search and the dashboard need no per-item filtering, and route rules gate whole areas.
- **Rejected options:** Per-item Public/Crew/Private (A5 as written); one role list for the whole logbook, which would show Crew the money and documents
- **Status:** Accepted

<a id="decision-37"></a>

### 37. Project tracking comes next, before publishing.

*2026-12-07*

Once sign-in and roles (trial 2) work, the first slice is projects, tasks and the dashboard's project panels (P1 without attachments, P2, part of P3), with area role checks, the audit log (X4), the Cosmos `logbook` and `audit` containers, and a generated API client (OpenAPI from NashaWeb via `Microsoft.AspNetCore.OpenApi`, types via `openapi-typescript`, calls via `openapi-fetch`, with a drift check).

Attachments and photos are the next slice.
Tasks can be assigned to **Navin or Shannon**, a list kept in settings, not read from the tenant.
Project categories start as placeholders for Navin to edit.

Changes the phase order of #23.

- **Why:** Navin's choice: the logbook is what he needs first, and roles were its only real prerequisite.
- **Rejected options:** Blog and publishing first (Phase 2 as planned); reading assignees from the tenant's role assignments (needs Graph read permission)
- **Status:** Accepted (audit container superseded by #38; assignees superseded by #42)

<a id="decision-38"></a>

### 38. The audit log is write-once blob storage, not a Cosmos container.

*2026-12-07*

Container `audit` in `svnashastorage`, with a **time-based immutability policy and protected append writes**: one append blob per day of JSON lines, written through one NashaApi helper, so entries can be added but never changed or deleted, even by `svnasha-fn`.

Role changes are recorded by **Entra's own audit log** (kept 7 days on the free tier; exporting it through Azure Monitor diagnostic settings is a later choice).
The policy stays **unlocked** while the code is young; locking it, and its retention period, are Navin's call later, because a locked policy can't be shortened.
Supersedes the `audit` container in #37.

- **Why:** Navin's choice, from the standard-offerings review: a platform guarantee that history can't be rewritten, at storage cost only
- **Rejected options:** A Cosmos `audit` container, append-only by convention; the Cosmos change feed
- **Status:** Accepted

<a id="decision-39"></a>

### 39. Project status "Waiting for Parts" becomes "Blocked", with a reason.

*2026-12-08*

A project can be held up by parts, a rigger, the weather or anything else; `blockedReason` says what, is required when the status is Blocked and empty otherwise.
The dashboard's panel is "Blocked".
Task statuses are To do, In progress, Blocked, Done.

Changes P1 and P3.

- **Why:** Navin's call: waiting for parts is only one way a project gets stuck; a reason field is clearer than inferring it from notes (prototype review)
- **Rejected options:** Keeping "Waiting for Parts"; a separate "waiting for" field alongside it
- **Status:** Accepted

<a id="decision-40"></a>

### 40. Project notes are a dated log of entries, not one text box.

*2026-12-08*

Each entry records its date and time automatically (set by the server, never changed), its author and its text, and the log shows newest first; editing changes only the text.
An entry can carry **photos and PDF documents** (receipts, invoices, manuals).

These attachments belong to the project's log, so they're in the **Logbook** area (Crew can see them), except **receipts and invoices**, which are marked as money and are in the **Money** area (Editor and Owner only), left out of responses for everyone else.

The author is shown by name from the assignee list in settings, matched by object id (set in app settings, never committed), else as "Owner" or "Editor".
Task notes stay a single short field.
Attachments are stored and uploaded in slice 2; until then a note with attachments is refused.

Changes P1; refines #36 for note attachments and #37's slice split.

- **Why:** Navin's call (prototype review): a project's history reads as a series of dated entries, and receipts and manuals belong next to the entry they explain. Marking receipts as money keeps prices from Crew without hiding ordinary photos and manuals.
- **Rejected options:** One notes text box per project (slice 1 as first written); every note attachment in the Documents area (would hide ordinary photos and manuals from Crew)
- **Status:** Accepted (author names from settings superseded by #42; that an edit changes only the text superseded by #52)

<a id="decision-41"></a>

### 41. Designs approved for the build.

*2026-12-08*

1. **Project tracking follows prototype D** (`design/prototypes/projects/d-chart-log.html`) as is: A's count panels and sortable list, the Everyone/Navin/Shannon filter, a full-width detail page, the dated notes log with photos and PDFs.
2. **Notes can be edited and deleted** by Editor and Owner, each change audited (X4); the prototype's append-only log is not used.
3. **Crew see everything in the logbook except prices**: tasks, notes, photos, manuals and other documents on notes; only the Money area (budget, cost, and receipts and invoices, which carry prices) is hidden, confirming #40.
4. **The site becomes tabbed** per `design/prototypes/site/site-tabs.html`: Home, Journal, Where we are, Stats, The boat, Our story, then Logbook (Crew and up) and Admin (Owner), with Sign in and an account menu (Account, Sign out) in the header.

- **Why:** Navin's review of the prototypes
- **Rejected options:** Prototypes A, B and C; append-only notes; a single long landing page
- **Status:** Accepted (the landing page's single list is kept and paged by #46; #44's stacked sections were not approved)

<a id="decision-42"></a>

### 42. The logbook's people come live from Entra app role assignments, not settings.

*2026-12-08*

Who can be assigned tasks, and the names on tasks and notes, are read through **Microsoft Graph**: read-only, cached, using **Application.Read.All** on a separate app registration, **`svnasha-directory`**, so the sign-in app (`svnasha-web`) gets no Graph permission.
Display names are Entra's.
Anyone holding an assignable role (`Nasha:Logbook:AssignableRoles`, default Owner, Editor and Crew) appears in the "Tasks for" switch.

Tasks store the assignee's object id.
The site only ever sees an opaque **person key** derived from it on the server (one-way, no secret; architecture §8), so object ids still never leave the server.
Someone no longer listed shows as "Former member" on their tasks, and their notes fall back to "Owner" or "Editor".

A directory failure fails the call (5xx), never a made-up list.
Supersedes the assignee list in settings from #37 and the settings-based author names from #40; categories stay in settings.

- **Why:** Navin's call: one place to manage people (the Entra assignments the Owner already makes, decision #35), and names that stay right without a deploy
- **Rejected options:** Keeping the list in settings with object ids in app settings (#37, #40); reading assignments through `svnasha-web` with a Graph permission on the sign-in app
- **Status:** Accepted (reading people through Entra and Graph superseded by #43; the rest stands)

## Proposed (waiting on Navin)

| Topic | Proposal | Where it's described |
|---|---|---|
| *(none right now)* | | |

<a id="decision-43"></a>

### 43. The logbook's people list is built from sign-ins, not read from Entra.

*2026-12-08*

Each time someone signs in, the roles function (`RolesApi`, where the name and email claims arrive; the API's `x-ms-client-principal` header carries only the object id) records a `person:{objectId}` document in the `logbook` container's Nasha partition: display name, app roles, **email** (lower case, trimmed), and `lastSeen`.

It writes only when the name, email or roles changed or `lastSeen` is over a day old.
The display name is the sign-in's name claim, else the part of the email before the `@`, else the role's name; never hard-coded.
Anyone whose recorded roles include an assignable role appears in "Tasks for".

Roles are as fresh as the person's last sign-in.
**The email is stored for the Owner's own tracking of who has signed in and is in no API response, log, audit entry or public page**; the people list is readable only through logbook-area calls.
Recording failure never stops a sign-in, but logs a warning.

Users editing their own display name is a later feature.
Removes the `svnasha-directory` registration, the Graph packages and the `Nasha:Directory` settings.
Supersedes #42's reading of Entra app role assignments through Graph; the person keys, "Former member" and fallback author names stand.

- **Why:** Reading assignments through Graph from a Functions app needs app-only Graph access in the external tenant, which needs a premium add-on, and Navin takes no premium add-ons (cf. #28)
- **Rejected options:** Graph with Application.Read.All (#42); keeping people in settings (#37)
- **Status:** Accepted (the "in no log" part superseded by #47)

<a id="decision-44"></a>

### 44. The projects page loads in sections, with counts that don't need the projects.

*2026-12-08*

1. **Five sections, each project in exactly one**, in this order and precedence: *Blocked* (status Blocked, whatever its priority), *Active* (In progress, Testing), *High priority* (the open projects left over that are High: that is, Planned and High), *Planned* (Planned, not High), *Completed* (Complete **and Cancelled**, so closed work is in one place).
   The counts add up to the project total.

   The dashboard keeps its own panels (decision #41), which overlap, and an agreement test ties them to the same status and priority rules.
2. **The server sends every Blocked, Active and High-priority project and only the first page of Planned and Completed**; the client loads more of any section with an opaque cursor (`GET projects?section=&cursor=&limit=`), by endless scroll and a visible **Load more** button.
   Each section carries its accurate `total`, from a `COUNT` query, never from the page.

   Order: Planned by priority then latest update, Completed by completion date (the last update when none), the rest by latest update, the id breaking ties.
3. **The cursor is a position, not authority:** base64url JSON naming the vessel, the section and the last project shown.
   A malformed cursor, or one issued for another vessel or section, is a 400; the vessel and role are checked on every request, so a forged position can only move the page.

   It is not signed, because there is nothing in it to protect (standard-first: no hand-rolled crypto).
4. **Cosmos reads per page no longer depend on the number of projects shown.**
   Ordering reads only the matching rows' sort fields (no documents, **no composite index**), then one read for the page's documents; tasks of all shown projects come in one query and note and attachment tallies in one more, replacing the 1 + 2N reads.

   Stored counters were rejected: a task or note create and a delete touch the project document only in a second write, so the counters could drift, whereas a query is always exact at this size.
   The dashboard uses the same counts, a paged read per panel, and one query for overdue tasks.
5. **Tasks for filters only what is loaded**, and the page says so; the tiles and section counts stay whole-vessel.

Sorting also applies to the loaded projects of each section, and the server's order stands until a column is chosen.

- **Why:** Navin asked that 92 imported projects, and many more completed ones, not all load every time, with accurate counts and endless scroll
- **Rejected options:** A single list with a status filter (loads everything); keyset paging on `ORDER BY` with composite indexes (breaks until the index is deployed, and can't order by "completed date, else updated"); counters on the project document (can drift between two writes); a server-side person filter (needs a task-to-project join the store doesn't have)
- **Status:** Accepted (the stacked five-section layout is superseded by #46; the paging, exact counts and cursor stand)

<a id="decision-45"></a>

### 45. The Our Story cards show a full sentence per language, and the fourth card is Hindi and Sanskrit.

*2026-12-08*

1. Each card shows a sentence about the word, without outer quotation marks, instead of a one-word gloss.
2. The fourth card shows नशा (Devanagari) once, labelled "Hindi and Sanskrit", instead of Hindi / Urdu; the Urdu word and its Nastaliq font are removed.
3. The order is now Slavic, Hindi and Sanskrit, Persian, Arabic.

Supersedes the order and the Hindi/Urdu wording of #8 and the glosses and Urdu wording in requirements L4 and L12.

- **Why:** Navin's choice
- **Rejected options:** Keeping the one-word glosses; keeping Urdu on the Hindi card
- **Status:** Accepted

<a id="decision-46"></a>

### 46. The logbook landing page is one list pane again, as prototype D was approved (decision #41); the paging stays.

*2026-12-08*

The stacked five-section layout of #44 changed the approved design without approval and is withdrawn: it removed the tile filter and the Show filter.

1. **One pane**: the count tiles filter it (a tile is `aria-pressed`; a second click clears it), the **Show** select (open by default, all, or one status) picks the unfiltered set, and the Tasks for switch, sorting, the filter note and the URL state (`tile`, `show`, `who`, `sort`, `dir`) work as approved.
2. **The server pages each pane.**
   `GET projects` gets a `view` query beside `section` (kept, with its tests): `Open`, `All`, the six tile and status sets (`Active`, `Planned`, `Blocked`, `HighPriority`, `Completed`, `Overdue`) and `InProgress`, `Testing`, `Cancelled`.
   A view is a *filter*, not a partition, so a Blocked High project is in both Blocked and High priority, as the old tile was.

   The tile views use the dashboard panels' own filters, so a tile's count and its list's total are the same number by construction (Overdue tasks counts tasks; its list is their projects, counted as the tile's sub-line says).

   `Open` and `All` list every Blocked, Active and High-priority project first, then Planned by priority, then (for `All`) closed work, one cursor over the whole order, so the default pane is every open project with only a page of Planned loaded.
   Totals are exact `COUNT` queries (Overdue: the dashboard's own count).

   The cursor is the same unsigned position as #44's, now also bound to its view.
3. **No new store query**: views reuse the existing filter, count and page reads (one new order, `OpenFirst`), so the store contract changes only by tests.
4. Tasks for still narrows only the loaded rows and says so.
5. The default sort is the server's order (not "next task"), because re-sorting pages as they arrive would shuffle rows the person already saw.

- **Why:** Navin did not approve the layout change in #44; the approved design is one list with tiles and a Show filter
- **Rejected options:** Keeping the sections and adding filters; loading every project to filter in the browser (what #44 set out to avoid); one request per section merged in the browser (no single cursor, so no exact total for the merged pane)
- **Status:** Accepted; its Show select is removed by #53

<a id="decision-47"></a>

### 47. Logs may carry the signed-in person's name, email and object id.

*2026-12-09*

The site is for friends and family, so each sign-in logs one line (`Signed in: <name> <email> <oid> roles=… recorded=true|false|updated`), and a failed recording's warning names the person next to the Cosmos status codes.
Values go through `UntrustedText.ForLog` (log injection).
**Still never logged:** tokens, secrets, client secrets, the raw request body, the full claim set (claim types only) or an exception's message.

**The email is still in no API response, audit entry or public page** (`StoredEmailStaysPrivateFacts`).
Supersedes only the "in no log" part of #43.

- **Why:** The failed sign-in recording couldn't be diagnosed without knowing whose it was, and a log that names who signed in is useful for a household-sized site
- **Rejected options:** Keeping logs anonymous (#43)
- **Status:** Accepted

<a id="decision-48"></a>

### 48. Local can keep its data in a SQLite file.

*2026-12-09*

`Nasha:Storage:Provider` is `Memory`, `Sqlite` or `Cosmos`; Local defaults to `Memory` (nothing changes unless asked), Test and Prod to `Cosmos`.
`Sqlite` is accepted **only in Local** (refused at startup elsewhere, and its services are registered only on the Local path), so it can't be selected for Test or Prod.

`SqliteLogbookDocuments` implements the existing `ILogbookDocuments` seam with `Microsoft.Data.Sqlite` and plain SQL, so `CosmosLogbookStore` and `CosmosPeopleStore` run unchanged; `SqliteAuditLog` keeps the audit in the same file.
The file is `.local/nasha.db` under the repo root (gitignored), shared by NashaWeb and NashaApp, so `NashaApp import projects --env local --apply` seeds what NashaWeb shows.

It can't prove RU charges, throttling, indexing or Cosmos's ETag format; the live Cosmos facts still cover those.
Refines the "Cosmos DB locally" row of tech-stack §8.

- **Why:** Navin's call: test every feature on his Mac, with data that survives restarts, before pushing
- **Rejected options:** The Cosmos emulator (needs Docker, which this Mac doesn't have, and isn't supported in the sandbox); JSON files in a folder (our own query logic, which would drift from the store's); EF Core (more than a seam needs; standard-first is met by Microsoft.Data.Sqlite)
- **Status:** Accepted

<a id="decision-49"></a>

### 49. A project has an owner, new projects and tasks default to the signed-in person, and a task's mark is a checkbox.

*2026-12-09*

1. `Project.AssignedTo` (stored as an object id, sent as a person key with `assignedToName`, validated and audited exactly like a task's assignee, "Former member" once they leave; older documents have none and read as nobody).
   The label is **Assigned to**, never "Owner", which is a role.

   The Tasks for filter keeps a project assigned to the person or with a task for them.
2. The settings carry `currentAssignee` (the caller's own key and name, null when they aren't assignable); the site starts **creating** a project or a task on them and never prefills an edit.
3. For Editor and Owner the task mark is a real checkbox that saves Done or ToDo through the task PUT with its If-Match.
4. `NashaApp import projects --assign-owners` backfills the owner of already-imported, unassigned projects and never overwrites one.

Why: Navin's request; one person per project is how the boat's jobs are really divided.
Where: [architecture §8](../architecture/architecture.md#8-logbook-api-p1p3-decision-37), [site-design §8](../architecture/site-design.md), [import guide](../guides/import-projects.md).

<a id="decision-50"></a>

### 50. Cached roles only decide which tabs are drawn; the server enforces access.

*2026-12-09*

The header remembers the last role list in `sessionStorage` (`nasha.roles`, role names and a time, nothing about the person) and a small inline script draws Logbook and Admin from it at first paint, so they stop flickering in on each page.
The first answer from `/.auth/me` also draws them at once, and `/api/me` then wins and corrects them.

A forged, stale or unknown entry can reveal a tab at most; the route rules, NashaApi's area and role checks and every request's token are unchanged and decide access (A5, decision #36).
The entry expires, is ignored if malformed or naming an unknown role, and is removed on sign-out and on a signed-out answer.

Rejected: Astro view transitions (a larger change to every page, not chosen), a cookie (sent with every request and readable by the server as if it were proof).
Why: Navin saw the private tabs pop in after a slow `/api/me` (about a second, seconds on a cold start).
Where: [site-design §7.3](../architecture/site-design.md), [site-plumbing §3](../architecture/site-plumbing.md).

<a id="decision-51"></a>

### 51. The logbook's HTML may be revalidated instead of never stored, and the logbook remembers its list in the tab.

*2026-12-09*

1. `/logbook*` is `Cache-Control: private, no-cache` (was `no-store`): the pages are a static shell with no private data (everything comes from `/api` after sign-in, decision #36), so the browser may keep them, must revalidate each time, and may restore them from the back/forward cache; shared caches may not keep them.
   `/api/*`, `/account*`, `/admin*` and `/documents*` stay `no-store`.

   NashaWeb sends the same header for `/logbook`.
2. The landing page keeps its last answer (a **snapshot**) and the settings in `sessionStorage`, scoped to the role set, cleared with the roles cache on sign-out, dropped after any change and after a refused refresh, and replaced quietly by the real answer; a page restored from the back/forward cache re-checks the session and revalidates.

Nothing is cached server-side and the server sends nothing different.
Why: Navin measured Back to `/logbook/` as slow because the HTML, settings, dashboard and list were fetched again each time.
Where: [site-design §8](../architecture/site-design.md), [site-plumbing §3](../architecture/site-plumbing.md).

<a id="decision-52"></a>

### 52. A note can carry a cost, an edit changes the text and the cost, and what a project spent is the sum of its notes' costs, computed on read.

*2026-12-09*

1. `ProjectNote.Cost` (decimal, optional, not negative, in the project's currency; older notes read as no cost) is Money-area data: only Editor and Owner receive it or may set it, and every other response carries none.
2. `PUT` on a note now changes its text **and** its cost (null clears it); `recordedAt`, the author and the attachments still never change, and the audit entry names `text` and/or `cost`.
   This supersedes only the "changes only the text" part of #40.
3. The stored project **no longer has an actual cost**: `ProjectMoney` is budget and currency.

   The responses carry `money.spent`, the sum of all the project's notes' costs (null when no note has a cost), computed on read from one notes projection (`NoteTally.Cost`) that the list, the detail and the dashboard already make; the dashboard's money tile sums the same figure over open projects.

   A client can't send it: `actualCost` or `spent` in a request is ignored.
4. Existing costs are carried over, not lost: `NashaApp logbook carry-over-costs` (dry run, then `--apply`) adds one note per project with a stored actual cost above zero (cost = the old amount, by the Import actor, id derived from the project id so a rerun adds nothing) and rewrites the project without the legacy field, keeping its updated stamp; run it right after the deploy, and until then a legacy cost is hidden.

Why: Navin wants each cost recorded where it happened and the total always agreeing with the log; one typed total could drift from the notes.
Where: [architecture §4 and §8](../architecture/architecture.md), [site-design §8](../architecture/site-design.md), [import-projects](../guides/import-projects.md).

<a id="decision-53"></a>

### 53. The logbook landing page loses its Show select and gains a Cancelled tile; the default stays the open projects.

*2026-12-09*

1. The **Show** select is removed: the tiles cover every set it offered.
   With no tile pressed the list is `Open`; pressing a tile picks its view and a second press goes back (this changes only the Show part of #46; the single pane stays).
2. A seventh tile, **Cancelled** (muted, not an alert), is drawn after Completed; the row order is Active, Planned, Blocked, High priority, Overdue tasks, Completed, Cancelled.
   It picks `view=Cancelled`.
3. The dashboard gets a `Cancelled` panel (`DashboardPanel.Cancelled`) that is a **count only** (read with `Limit` 0, so `projects` is empty); its `total` and the `Cancelled` view's `total` are the same `COUNT`, and a test checks it.
   Cancelled projects stay out of the money totals, the overdue count and the other panels, as before.
4. The API keeps `Open`, `All`, `InProgress` and `Testing` unchanged; the site just stops using them, so a toggle can come back later.
5. `show=` is no longer written to the URL.

Old links keep working:

- `show=Planned`, `Blocked`, `Complete` and `Cancelled` open the same-named tile, `InProgress` and `Testing` the Active tile, `open`, `all` and anything unknown the default
- `tile=` wins over `show=`
- a saved list-return that holds a `show` is read the same way.

Where: [site-design §8](../architecture/site-design.md), [architecture §8](../architecture/architecture.md).

- **Why:** Navin asked for it: one way to pick a set, and Cancelled work had no tile
- **Rejected options:** Keeping the select beside the tiles (two controls for one choice, and the select said "All projects" whenever a tile was pressed); adding Cancelled's projects to the Completed tile (it would change that count and the Completed list, #44); listing Cancelled projects on the dashboard (nothing uses them)
- **Status:** Accepted

<a id="decision-54"></a>

### 54. Testing is retired as a project status, `InProgress` is renamed `Active`, and stored documents are migrated by a command with a tolerance window.

*2026-12-09*

1. Testing is a task, not a project state: the project's creator completes the project when its testing task is done, and no testing task is added anywhere.
   `ProjectStatus` is now `Planned`, `Active`, `Blocked`, `Complete`, `Cancelled` (stored and sent as names; the enum's numbers are never stored, and 3 is left unused).

   `InProgress` becomes `Active` in the domain, API, OpenAPI types, site, importer (sheet "In progress" maps to `Active`; its ids hash the vessel, task name and row, never the status, so they are unchanged) and docs; the `Active` view, section, panel and tile are the status of the same name, and the `InProgress` and `Testing` views are removed.

   A client that sends `InProgress` or `Testing` as a `status` or a `view` gets a 400; old site links with `show=InProgress` or `show=Testing` still open the Active tile (#53).
   Task statuses are unchanged (a task can still be `InProgress`).
2. **Compatibility window:** documents stored before this hold `InProgress` or `Testing`.
   Every store reads both as `Active` (the next write stores `Active`), and every status filter or `COUNT` for `Active` also matches both stored names, so counts are right between deploy and migration.

   The whole window is `ProjectStatusStorage` (`Libs/NashaLib/Storage/ProjectStatusStorage.cs`) plus `StoredProjectStatusConverter`, used by Cosmos, SQLite and the test fake; contract tests seed legacy documents through the raw document seam on both document stores.
   The site's remembered snapshot version is bumped so an old cached list is dropped.
3. `NashaApp logbook migrate-statuses [--apply]` rewrites each legacy project as `Active` (If-Match, updated stamp unchanged, one audit entry per project with `status`), dry run by default and idempotent.

**Order at deploy:** deploy, then the dry run, then `--apply` against prod straight away.
**Follow-up:** once it has run in every environment, delete the legacy names, the converter, the query expansion and the verb.
Where: [architecture §8](../architecture/architecture.md), [import guide](../guides/import-projects.md).

- **Why:** Navin decided: a testing task, not a project state; and one word, Active, everywhere
- **Rejected options:** Keeping Testing as a status (it duplicated Active in every count and view); renaming without a tolerance window (the site would show wrong counts between deploy and migration); accepting the old words from old cached clients (stored data is tolerated, requests are not); a Cosmos change-feed migration (a one-off command is enough at this size)
- **Status:** Accepted

<a id="decision-55"></a>

### 55. People are managed by `NashaApp users`, not by a script: it uses the Owner's own `az` login and a thin typed Graph client.

*2026-12-09*

1. **Where:** verbs in NashaApp (`Libs/NashaLib/People/Commands/Users*.cs`, logic in `Libs/NashaLib/People/`), because they are then testable against a fake `IEntraDirectory`, use the same dry-run, `--apply` and guard pattern as `import projects`, and leave the roles themselves in Entra (decision #35 stands: NashaApp stores nothing).
2. **Credential:** Navin's own sign-in through `Azure.Identity`'s `AzureCliCredential` (Standard First), in a **separate profile folder** (`~/.azure-svnasha`, `AZURE_CONFIG_DIR`, set only while the token is fetched, under a lock, by `ProfileCredential`) so the svnasha tenant login never disturbs the `sub-free` login.

   **Never an app secret, key or certificate**, and no app permission is granted to any application; the token's `tid` must equal the tenant named by `--tenant` or `NASHA_ENTRA_TENANT_ID` (never committed), and Graph's own organization id is checked too.

   The verbs have no `--env`; they only ever act on the real tenant, show its name and the signed-in admin's masked name, and need a typed `yes` (the exact email for `remove`).
3. **Graph approach:** a thin typed `HttpClient` client (`GraphEntraDirectory`) behind `IEntraDirectory`, not the Microsoft Graph SDK:

   - about a dozen calls are needed
   - sign-up toggling lives only on the **beta** `authenticationEventsFlows` endpoint (the v1.0 SDK doesn't have it, and the Beta SDK is a second large package)
   - and a plain client keeps the retry rule (429 and 503, four tries, `Retry-After`), paging (`@odata.nextLink`) and JSON (System.Text.Json) in view and testable with a fake `HttpMessageHandler`.

   Users are listed in full and filtered here (a small tenant), which avoids Graph's advanced-query headers.
4. **Invitation:** `users invite` opens sign-up on `svnasha-signin`, emails one link, polls, assigns, and **closes sign-up on every exit** (success, timeout, error, Ctrl+C, with its own token and limit; `Program.cs` waits up to 90 seconds after Ctrl+C for it); an unconfirmable close is reported loudly.
5. **Email:** sent through Azure Communication Services with `Azure.Communication.Email` and an Entra token from the default login (the existing custom role `SV Nasha email sender`, assigned once to Navin; no connection string or key), from `donotreply@sailingnasha.com`; the two profiles' tokens come from two `ProfileCredential`s in one process (a per-process `az` child per profile was the fallback, not needed).

   A send failure never stops the invitation: the link is printed to share by hand.
6. `users create`, which tries to make a code-shaped account without the window, is **experimental** and unproven.

Details: [users runbook](../runbooks/users.md).

<a id="decision-56"></a>

### 56. The #54 compatibility window is removed.

*2026-12-09*

`NashaApp logbook migrate-statuses --apply` has run on production and found nothing left (0 `InProgress`, 0 `Testing`, 7 already `Active`), so the tolerance #54 (2) planned to delete is deleted: `ProjectStatusStorage`, `StoredProjectStatusConverter`, the Cosmos `IN (Active, InProgress, Testing)` expansion and the legacy contract tests.

Every store now reads a stored project status strictly: `InProgress`, `Testing` or any unknown name fails loudly on read instead of showing as `Active`.

`migrate-statuses` and `carry-over-costs` stay for local databases and restores; `migrate-statuses` now rewrites the raw documents with its own two retired names (the typed reads refuse them), and `carry-over-costs` still reads the old `actualCost` property from raw documents (a leftover `actualCost` is otherwise ignored by the JSON reader, there was never code for it).

`logbook verify` check 1 still reports the retired and unknown names.
Where: [architecture §8](../architecture/architecture.md), [import guide](../guides/import-projects.md).

- **Why:** Production has nothing left to migrate, so the tolerance only hides bad data and costs a query clause on every count
- **Rejected options:** Keeping the window until the verbs are deleted (it silently turned any stale document into Active)
- **Status:** Accepted

<a id="decision-57"></a>

### 57. A project note can carry web links; they are https only, never fetched by the server, and YouTube plays only after a click.

*2026-12-09*

1. A link is another **note attachment kind** (`Link`, or `YouTube` when the host is `youtube.com`, `www.youtube.com`, `m.youtube.com` or `youtu.be` with a valid video id, which is stored); it shares the one attachment list and limit with the photos and PDFs coming later, and has no blob, size or content type and is never money.

   The server sets the kind; the client sends only `url` and an optional `title`.
2. The address must be `https://` (no `http`, `javascript:`, `data:`, `file:`, or user name and password in the URL), within the length limits in [architecture §8](../architecture/architecture.md), parsed by `System.Uri`.
3. **The server never fetches a link** (no previews, titles or thumbnails, so no SSRF); the title is what the person typed.
4. Links are Logbook-area data, shown to everyone who can read the note.
5. On the page a link is an anchor with `rel="noopener noreferrer nofollow"` and `target="_blank"`; a YouTube link has a **Play video** button, and **nothing is requested from YouTube until it is pressed**, then a sandboxed iframe loads `https://www.youtube-nocookie.com/embed/<id>`.
6. **CSP change:** `frame-src https://www.youtube-nocookie.com` is added to both halves (the Static Web Apps header and Astro's meta policy), the narrowest value that lets the player load; `default-src 'self'` would otherwise block every frame.

This is the only third-party origin the site allows.
Why: Navin wants to keep how-to videos and manuals next to the work they explain, without uploads and without tracking visitors who never press Play.
Where: [architecture §8](../architecture/architecture.md), [site-design §8](../architecture/site-design.md), [site-plumbing §3](../architecture/site-plumbing.md).

<a id="decision-58"></a>

### 58. Photos and PDFs on project notes: the browser shrinks photos, the server stores only that file, where and when a photo was taken is for Owner and Editors only, and a note holds up to 1000 attachments.

*2026-12-09*

1. **Originals are dropped.**
   The browser (built with the site job) resizes each photo to under 1 MB and re-encodes it as JPEG or WebP, which removes all EXIF; only that file is uploaded and stored.
   There is **no server image processing**, no imaging library and no Event Grid trigger.

   This supersedes F7's "the originals are kept", S7's "optionally keep the original privately", [architecture §2](../architecture/architecture.md) step 5 (HEIC conversion, renditions and location stripping by a blob trigger) and the `media-originals` and `media-renditions` rows of the containers table, which become one private `media` container; HEIC and HEVC conversion move to the browser.

   S7 stands: nothing Public or Crew is ever served with GPS or EXIF, because the stored file has none.
2. **Capture data** (`capture`: `capturedAt`, `latitude`, `longitude`, read by the browser before it strips the photo) is stored on the attachment and sent **only to Owner and Editors**: left out of every response for Crew, Shore contacts and anyone else, on every route that returns a note, and never logged or put in the audit log (S2, decision #36's pattern).

   A caller who can't see it can't send it either (400); today only Editors and the Owner can upload at all.
3. **The per-note limit is 1000** attachments, files and links together (it was 10, decisions #40 and #57), with a size budget so a note document stays under Cosmos's 2 MB item limit even at the longest names and captions.
   The values are owned by [architecture §8](../architecture/architecture.md#8-logbook-api-p1p3-decision-37) and [§3.2](../architecture/architecture.md#32-blob-storage-svnashastorage-keys-disabled-entra-only).
4. **The flow:** the API creates the attachment `Pending` and returns a short-lived **write-only user-delegation SAS** for one blob whose name the server chose (`<vessel>/<note>/<attachment>`); the browser uploads straight to the blob (block upload, resumable); `complete` checks the blob exists, has the announced size and starts with the right magic number (JPEG, WebP, PDF), else deletes it and the attachment; only then is it `Ready`.

Reads are a short-lived read-only SAS after the area and Money checks, `Cache-Control: private, no-store`, never a public address.
The signing key is an Entra-issued user-delegation key (account keys are off), which `svnasha-fn`'s existing Storage Blob Data Owner already allows, so **no role changes**; the only infrastructure changes are the `media` container and the blob CORS rule.

Pending uploads older than a day are removed by `NashaApp logbook clean-pending` (dry run by default), not by a timer.
Locally, `Nasha:Storage:Provider` picks memory or files under `.local/media`, and NashaWeb's Local-only, signed `/api/local-media` route stands in for the SAS endpoints.

Why: Navin wants the simplest thing that keeps originals' location out of the site, with no image-processing service to run or pay for on the Flex free grant, and a boat's photos for one refit are far fewer than a few hundred a note.

Rejected: server-side processing with Event Grid (cost, a library, a failure path to watch), keeping originals (location risk and storage for little use), a limit of 10 (a refit's before-and-after photos exceed it), account-key SAS (keys are off).
Where: [architecture §2, §3.2, §8](../architecture/architecture.md), [deploy runbook §4.1](../runbooks/deploy.md), [dev-setup, photos and PDFs locally](../guides/dev-setup.md#photos-and-pdfs-locally-decision-58).

- **Why:** Photos stay small and metadata-free by construction, the server does no image work, and the one place location lives is a field only Owner and Editors can read
- **Rejected options:** Server processing and renditions (the earlier design), keeping originals, the 10-attachment limit
- **Status:** Accepted

<a id="decision-59"></a>

### 59. `users invite` is detached; `users finish` gives the role and closes sign-up; nothing closes the window automatically.

*2026-12-09*

1. `invite --apply` opens sign-up, reads it back, sends the one email (deadline in boat time, default 30 minutes, 1 to 60) and **returns**, printing the `users finish` command to run; the old wait-assign-close behaviour stays behind `--wait` (it still closes the window on success, timeout, error and Ctrl+C).
2. `users finish --email --role [--keep-open] [--apply]` finds the person, gives the role (idempotent), closes sign-up and reads it back; for a person who has not signed up yet it changes nothing and says so.
   Its last line is always the sign-up state, and `users status` warns when it is ON and names `finish` and `close-window`.
3. **Live finding (2026-12-09):** an account made by `users create` is **not found** by the sign-in flow ("We couldn't find an account with this email address"), so the sign-up window is the only proven way to make a code account; `create` stays experimental.
4. The window is closed only by `finish` or `close-window`, by a person, so forgetting is the risk; `status` is the guard.

Details: [users runbook](../runbooks/users.md).

- **Why:** Waiting in a terminal for up to 15 minutes is not how people sign up; the person may take hours, and the role can be given later
- **Rejected options:** **A timer in NashaFn that closes the window:** it needs an app registration in the svnasha tenant, an Entra change that needs a security review; revisit if forgetting becomes a real problem. Closing automatically from `invite` itself: it would close before the person signed up
- **Status:** Accepted

<a id="decision-60"></a>

### 60. Note attachments in the site: one Attach control, photos shrunk in the browser, one upload at a time, photo grid below the text, autolinked https addresses.

*2026-12-09*

Navin approved these from a prototype.

1. **One Attach button** replaces the separate Links section of decision #57: a menu of **Photo or camera**, **PDF or document** and **Link**, all in one list under the note field with Remove before saving; a link is still an attachment of kind `Link` or `YouTube` on the server.

   The file picker uses `accept="image/*"` with no `capture` attribute, so phones offer both camera and library.
   Crew never see it.
2. **The browser pipeline** reads capture time and GPS with `exifr` first, decodes with the camera's rotation applied, scales to a 2048 px long edge, encodes JPEG stepping quality from 0.85 to 0.5 and then the long edge down to 1024 px until the photo is under the server's limit, and **always re-encodes** (the original bytes are never uploaded, so EXIF and GPS go); a photo the browser can't decode is refused in plain words, never uploaded as it was.
3. **Files go up after the note exists and one at a time**, because each upload request rewrites the note's document (parallel uploads would race and fail with 412s); PDFs over one block use `@azure/storage-blob` block upload with retry of failed blocks and resume; a Pending link that expired is renewed.
4. **A note as shown:** the photo grid below the text with a larger view (layout A of the prototype), PDF rows with Open PDF, links with an external mark; photos, then PDFs, then links; the first 12 show and the rest fold behind Show all.

   Owner and Editor alone see the capture date, "Photo location is saved." and Money badges (the API already omits them for Crew, and the page says nothing about hidden items).
5. **Plain https addresses in a note's text become links** when shown (https only, host plus a trimmed path, trailing punctuation outside, drawn as React nodes, never HTML); a pasted YouTube address stays a plain link.

The tunable values are owned by [site-design §8](../architecture/site-design.md) and [architecture §8](../architecture/architecture.md#8-logbook-api-p1p3-decision-37).
Why: one place to attach anything is what Navin and Shannon asked for, and shrinking in the browser keeps location out of the stored file (decision #58).

Rejected: a separate Links section beside Attach; parallel uploads; uploading the original when the browser can't decode it (it would carry GPS); a server-side image library (decision #58).

- **Why:** One control for every kind of attachment, files sent sequentially and safely, no location in any stored photo
- **Rejected options:** Separate sections for links and files, parallel uploads, falling back to the original photo
- **Status:** Accepted

<a id="decision-61"></a>

### 61. Guest is the effective role of anyone signed in with no app role; `ShoreContact` is renamed `Lookout`; "assignment required" is turned off after the code is live.

*2026-12-09*

1. **Guest.**
   A person who signs in (so is recorded in the people list, decision #43) but holds no app role is a **Guest**: the same rights as the public (A1), no private area, no extra page, no money, no documents.

   It is **not an Entra app role and is never assigned by hand**: the roles function (`RolesApi`, the Static Web Apps `rolesSource`) answers `["guest"]` when there is no recognised app role, and `NashaPrincipal` derives `Guest` the same way from the header, so a header that merely says `guest` grants nothing.
   Any real role replaces it.

   An unknown or retired role value in a token (`shorecontact`, `admin`) is ignored, so a person holding only one is a Guest.

   Every area check stays closed to Guest exactly as for an anonymous caller (`RoleRules.Satisfies` has no case for it); `NashaApp users` shows Guest instead of NO ROLE, counts them in `status`, lists Guest as implicit in `roles`, and refuses `guest` in `assign`, `set-role`, `invite`, `finish` and `create`.

   Recording in the people list stays as before: Guest is never written as a role.
2. **Why not an Entra role that is assigned automatically.**
   Nothing in Entra gives every new sign-up a default app role (assignment is by hand, decision #35).
   Doing it ourselves would need custom code with a cross-tenant Graph write permission (app-only access to assignments, which decision #43 avoided) and a security review.

   Revisit later if the effective-role approach proves too limited; nothing here blocks it.
3. **"Assignment required" off.**
   `svnasha-web` has had it ON (architecture §4), which sends a no-role sign-up to Entra's AADSTS50105 error before the site sees them, so there would be no Guest.
   It is turned OFF with `Infra/entra/Set-AssignmentRequired.ps1` (dry run, `-Apply`; Navin runs it).

   **Deploy order: the code first, then the setting**, otherwise a role-less person could sign in before the Guest handling exists.
   The sign-up window stays closed except during an invitation (decision #59), which is what keeps strangers out.
4. **Rename.**
   `ShoreContact` (A8) becomes **`Lookout`**, one word: the person ashore keeping an eye out for the boat.
   Names considered: Watcher, Keeper.

   The app role keeps its id; only its value (`lookout`) and display name change, with `Infra/entra/Rename-ShoreContactRole.ps1` (dry run, `-Apply`, refuses if anyone holds the role).
   Nobody holds it today, so no assignments move.
   `users` accepts `lookout`; the old `shorecontact` gets a clear "renamed to lookout" error, and it is no longer an app role value anywhere in the code.

   Rights are unchanged (A8).
5. **One more change to the CLI:** the `Tenant: ... Signed in as: ...` line of `users` shows the operator's own name and address in full (their own sign-in, on their own terminal); every other person stays masked, which narrows decision #55 (2)'s "masked name".

Details: [architecture §4](../architecture/architecture.md#4-security-model), [users runbook](../runbooks/users.md), [site-design §7](../architecture/site-design.md).

<a id="decision-62"></a>

### 62. One human with two sign-in identities is merged by a command, `NashaApp logbook reassign-person`, not automatically.

*2026-12-09*

1. **Assignments always move:** every project and task `assignedTo` equal to the old object id is set to the new one (a different assignee is never touched), the updated stamps are left as they are because a reassignment is not an edit by a person, and one audit entry per changed document names the fields only.
2. **Authorship moves only with `--include-authors`:** the stamps' `createdBy` and `updatedBy` on projects, tasks and notes (a note's author) go to the new id, `authorRole` stays as stored; without the flag history keeps who actually signed in.
3. **The old person document is retired** with `--retire-from` (the people list then shows one person), refused while anything in any vessel still points at the old id.
4. It is a dry run unless `--apply`, counts only in the report (masked email, display name, short id prefix), rerunnable, behind the production guard like every writing verb; people are found by email or object id, an email matching none or several people is an error.
5. `logbook verify` check 3 already flags an assignee with no person document, which is what a retire without a reassign would leave.

- **Why:** The same human signing in through a second provider is a second object id (decision #43 keys people by object id, #49 stores it in `assignedTo`); the old account is about to be removed from Entra, and its work must move first. A command run once by the Owner, with a dry run and an audit trail, is the smallest thing that cannot merge two different people by mistake.
- **Rejected options:** **Merge automatically on sign-in** (matching on email or name: a claimed email can't be verified across providers, and a wrong guess would silently hand one person's work and history to another, with no review). **Key people by email** (an email is not a stable key: it differs between providers, can change, and decision #43/#47 chose the object id because only that comes from Entra). Moving authorship always (it rewrites who wrote what; the Owner chooses).
- **Status:** Accepted

<a id="decision-63"></a>

### 63. Retention and erasure of people: names and emails are kept so history stays correct; "former" marks who left; erasure is an explicit Owner command that keeps ids and assignments.

*2026-12-09*

1. **Kept by default.**
   A `person:{objectId}` document (display name, email, roles, `lastSeen`) is never deleted, and removing someone's Entra account (`users remove`, which stays Entra-only) doesn't touch it, so a task, project or note that was assigned to or written by them keeps their name.
   The email stays private: no API response, audit entry or public page carries it (decision #43).
2. **Former.**
   `PersonRecord.LeftAt` (UTC, optional; documents written before it read as not left) is set by `NashaApp logbook retire-person --person <email or object id> [--left-at <date>] [--erase] [--vessel] [--apply]`.

   A former person is left out of the assignee picker (the settings' `assignees`), and assigning a task or project **to** them is a 400 on `assignedTo`; keeping an existing assignment while editing other fields is allowed (only a change to a former person is refused).

   Responses still carry their name, with `assignedToFormer` (tasks, projects) or `authorFormer` (notes) set to true only when they are former; the site writes "Name (former)".
3. **A returning sign-in clears it.**
   A sign-in with the same object id has no `LeftAt`, so it is a change and the record is rewritten without it: signing in again is the proof they are back.
4. **Erasure** (`--erase`) is for someone who asks for their data to be removed.

   It needs an extra typed confirmation (`erase <first 8 characters of the id>`, on any environment, and never from redirected input), cannot be undone, and does exactly this: the display name becomes "Former crew member" and the stored email is removed; the id, `roles`, `lastSeen`, `LeftAt`, assignments and authorship stay, so history still reads correctly.

   A later sign-in by that person would record their name and email afresh.
5. **One person, one sign-in method.**
   The same human under a second sign-in method (a different object id) is a separate identity; their history is joined with `logbook reassign-person`, not by guessing.
6. The verb is a dry run unless `--apply`, idempotent (a second run changes nothing and writes no audit entry), counts as writing for the production guard, and appends one `person.retire` audit entry naming only the fields (`leftAt`, `displayName`, `email`) with the person key as target.

`NashaApp logbook people` is the read-only list.
Operator output shows emails in full and ids only as 8 characters.

- **Why:** Navin's call (2026-12-09): crew come and go; their names must stay on their work, but a person can ask to be forgotten. Standard first: no store of our own, the existing person document grows one field.
- **Where it's described:** [Architecture §8](../architecture/architecture.md#8-logbook-api-p1p3-decision-37), [users runbook §5](../runbooks/users.md#5-removing-people), [import guide](../guides/import-projects.md#retiring-a-person-logbook-retire-person-and-logbook-people)

<a id="decision-64"></a>

### 64. `NashaApp` prints email addresses and display names in full; API responses, audit entries and the invitation email body stay email-free.

*2026-12-09*

1. Every verb of `users` (list, status, invite, finish, assign, unassign, set-role, remove, create, roles) and `logbook reassign-person` prints the person's whole email, in plan lines, confirmation prompts, summaries and dry-run text.
   `UserRules.MaskEmail` and `MaskName` are deleted.
   `--show-email` on `users list` is still accepted and does nothing.

   Short object-id prefixes and the sign-in-name shape (`MaskUpnShape`) stay as they were; `logbook verify` still prints ids-prefix and counts only.
2. **Unchanged:** an email is in no API response (`StoredEmailStaysPrivateFacts`), no audit entry (`NoAuditEntryCarriesAnEmail`) and not in the body of the invitation email; logs keep the decision #47 rule (the sign-in line may carry the email; the CLI writes no logs).

Who can see what is not changed.
Supersedes the masking rule of #55 (2) and the masked outputs of #59, #61 (5) and #62 (4).

- **Why:** The CLI runs on the Owner's own terminal on their own tenant, so masking only made the output harder to use (which `n*****` was that?); the risk was always in what the hosts publish or store, and that is untouched.
- **Rejected options:** Keeping masking behind `--show-email` (the flag was the only way to be useful, so it was always passed).
- **Status:** Accepted

<a id="decision-65"></a>

### 65. A signed-in Guest lands on the home page after sign-in; the account page stays reachable from the menu.

*2026-12-09*

1. A Guest (decision #61: signed in, no app role, the public rights) goes to `/` after sign-in, never an error page and not the account page.
2. **Client-side, on arrival.**
   The header island (`checkAccount()`, `guestLandingTarget()` in `src/lib/guest-landing.ts`) calls `location.replace("/")` once `/api/me` confirms a Guest and the page load is the return from sign-in; nothing moves anyone on an unconfirmed answer, a person with any real role, or a page that is already `/`.

   Arrival is the URL `/account/?from=signin` (the sign-up email link and the account page Sign in link) or a one-shot `sessionStorage` marker the header Sign in link sets on click (15 minutes), so a Guest who opens `/account/` from the menu still sees it (sign-out, email).
3. **Why not server-side.**
   Static Web Apps has no hook between sign-in and the redirect target, and the role is only known after sign-in (`/api/me`); the redirect target is chosen before it, so the site decides on arrival.
4. **Invitation email.**
   The sign-up link target changes to `post_login_redirect_uri=/account/%3Ffrom%3Dsignin` (`UserRules.SignUpUrl`); links already sent still work and land on `/account/`, where a Guest reads the "Thanks for signing up" message.
5. **Deep link to a private page** (`/logbook/`): a signed-in person without the role gets the `403` response override, now a 302 to `/` instead of a rewrite to the account page; no route is opened, no rule names `guest`, and only `/account*` admits every signed-in person.
6. The account menu shows a Guest the text line "Guest: private areas need a role from Navin."
7. **`NashaApp users`:** `list` shows `guest` in Roles (not "Guest (no role)"), `status` counts `guest`; an identity with issuer `login.live.com` is a `microsoft` account (address from `mail`); the tenant administrator (issuer exactly `MicrosoftAccount`) shows `admin (tenant)` and is counted on its own `admin` line, not as a Guest.
8. **Navin's order:** deploy the code first, then `pwsh Infra/entra/Set-AssignmentRequired.ps1` (dry run, then `-Apply`) so a no-role sign-up is let in as a Guest instead of Entra's AADSTS50105 page.

- **Why:** Navin's call (2026-12-09): a Guest can browse the whole public site, so the home page is the friendly first page; an error or a bare account page reads as a failure. Standard first: the existing `post_login_redirect_uri` and response overrides, plus a few lines in the header that already reads the roles.
- **Rejected options:** A server-side post-sign-in redirect (Static Web Apps offers no such hook); rewriting 403 to a Guest page (keeps the private URL in the bar and reads as an error); always redirecting `/account/` for a Guest (they could never see their own sign-out page).
- **Status:** Accepted

<a id="decision-66"></a>

### 66. `NashaApp users remove` also retires the person in the logbook, in the same run, after the Entra account is deleted.

*2026-12-09*

Navin's request; builds on #63 (former, not deleted) and #64.

1. **Order:** the person's object id and email are read before deleting; the Entra delete (and purge) comes first, and only a successful delete is followed by retiring, so a failed delete never leaves a retired person with a live account.
2. **Same code, same guard:** it runs `RetirePersonCommand` (not a copy) against production services behind the same typed `prod` prompt and owner-sign-in check as `--env prod`, via `ProductionPersonRetirer` in `Libs/NashaLib/People/Commands/UsersRemoveCommand.cs`.
   The `users` verbs still have no `--env` (decision #55).
3. **Dry run** also previews the retire (and so also asks for `prod`, since it reads production).
4. **No person record:** said plainly, succeeds.
5. **Fails loudly:** if retiring fails or `prod` is declined after the delete, the run prints that the Entra account IS deleted but the person is NOT retired, with the exact `retire-person` command, and exits non-zero.
6. `--no-retire` removes from Entra only and prints that command.
7. **Only people with a site role are retired:** anyone holding a role in `UserRules.SiteRoles` (owner, editor, crew, lookout), read before the delete, can make entries or be assigned work.

A Guest (no recognised role) is skipped: no `prod` prompt, no logbook access, and the output says "Guest: nothing to retire."
(dry run too).
Requirements: A5, X4.

<a id="decision-67"></a>

### 67. The CSP allows our own media container for uploads and previews.

*2026-12-09*

Photo and PDF uploads PUT straight from the browser to `https://svnashastorage.blob.core.windows.net` (decision #58), and photos show from there and from `blob:` previews, but `connect-src 'self'` and `img-src 'self' data:` blocked both: the first live upload failed with "The upload was interrupted" although the API had issued the upload address.

Both halves (the Static Web Apps header and Astro's meta policy) now add that one host to `connect-src` and `img-src`, and `blob:` to `img-src`.
No other origin is added.
Why: found on Navin's first live upload test.

Where: [site-plumbing §3](../architecture/site-plumbing.md).

<a id="decision-68"></a>

### 68. A project note's text may be empty when the note has an attachment.

*2026-12-09*

Navin's request; relaxes the text rule of #40 and builds on #57, #58 and #60.

1. **The rule:** text that is empty or only whitespace is allowed when the note has at least one attachment (photo, PDF, link or YouTube, `Pending` files included); a note with neither is still a 400 on `text` ("A note needs some text or an attachment.").
   The limit (4,000 characters) is unchanged.
2. **Create:** links are in the request, so they count at once.
   Files upload after the note exists, so the request carries `filesFollow: true` (set by the site when it has files to send and no text); without links or that flag a blank note is refused.
3. **No empty note is left behind:** removing a `Pending` file (the site's discard after a failed upload, or a failed `complete`), or the stale-pending clean-up job, deletes a note that would be left with no text and no attachment; the delete is audited.

   Removing a `Ready` file, or the last link by an edit, from a text-less note is refused (400) instead, so a person never loses a note by editing.
4. **Site:** the Save button stays enabled; with no text and nothing attached the error reads "Write the note or add a photo, PDF or link before saving."; on an edit with no text, new files go up before removed ones come off.

A text-less note shows no text paragraph, only its attachments and its "Note by ...
" label.
No other code reads note text (no search, export or dashboard use it).

Who sees what is unchanged.
Requirements: P1.

<a id="decision-69"></a>

### 69. The footer health badge keeps the Functions HTTP instance warm: it re-checks `/api/health` periodically from the browser.

*2026-12-09*

1. `svnasha-fn` (Flex Consumption, one instance) unloads after one to three minutes without a call ("Job host stopped"), and the next call pays a cold start of about 1.3 to 2 s.
2. **Client ping, not a server timer.**
   On Flex, HTTP functions are their own scale group, so a timer function wakes a different instance and leaves the HTTP one asleep; an always-ready instance would cost a baseline charge, which decision #28 rules out.
3. `HealthBadge.tsx` runs `startHealthKeepAlive` (`src/lib/health-keepalive.ts`):

   - one check on load, then one per interval, only while the tab is visible and the visitor has interacted recently
   - never overlapping
   - a visitor with data-saver or `prefers-reduced-data` gets the load check only.

   The interval and idle limit are in [site-design](../architecture/site-design.md) (footer).
4. **Calm and private:** the badge changes (and so the live region announces) only when the status changes; no cookies, storage or extra data; `/api/health` stays anonymous and public, with no server or Static Web Apps change.
5. **Cost:** about 80 calls per hour of active browsing, against the Flex Consumption on-demand free grant of 250,000 executions and 100,000 GB-s per month per subscription (Azure Functions pricing page, checked 2026-12-09), so trivial; nothing is called when nobody is browsing.

- **Why:** Navin's request: cold starts after short idle gaps made the logbook's first call slow. Standard first: a plain health check the site already makes, no new infrastructure.
- **Rejected options:** A timer function (wakes the wrong instance on Flex); always-ready instances (baseline cost, against #28); a synthetic uptime ping from outside Azure (new service, and it would ping when nobody is browsing).
- **Status:** Accepted

<a id="decision-70"></a>

### 70. Logbook reads time out and retry once on the site; the server states its own timeouts.

*2026-12-10*

1. **Site:** every GET through the generated client has a 20 s per-attempt timeout and one automatic retry (timeout, network error, 502/503/504); writes are never timed out or retried; a read slower than 4 s shows a calm "Still waiting for the server…" status; a final failure offers **Try again**; leaving the page cancels its reads.

   Numbers and files: [site design §8](../architecture/site-design.md).
2. **Server:** `host.json` `functionTimeout` 60 s and explicit Cosmos `RequestTimeout`, rate-limit retries and wait, owned by [architecture §3.1](../architecture/architecture.md).
3. **Why:** Navin saw one logbook call wait 35.6 s with nothing slow in our logs (max about 0.5 s), so the delay is before our code runs (platform specialisation after a deploy or idle stop, or the Static Web Apps proxy), and nothing on the page ever gave up.

   Findings of the investigation:

   - hosts stop 150 s after the last request and start again on the next call
   - every deploy (nine on 2026-12-09) starts new hosts within about 15 s
   - `InstanceCount` stayed at 1 (2 for a minute while one replaced another)
   - no out-of-memory, exit-code or health-recycle evidence, only one `Process reporting unhealthy` (AzureWebJobsStorage client, 22:18)
   - after the warm-up (commit 263260c) a first call costs 1.2-3.4 s on a new instance (8-11 s before it).

4. **Not decided here:** the instance size and an always-ready instance stay as they are (#28, #30); the evidence and the costs are in the 2026-12-10 status note in [docs/README](../README.md).

- **Why:** Navin's request: slow first calls left the page waiting with no word and no way out. Standard first: `AbortSignal.timeout` and `AbortSignal.any`, the Functions `functionTimeout` and the Cosmos SDK's own client options.
- **Rejected options:** A custom retry or queue library (not needed for one retry on GET); retrying writes (a repeated POST could create a second note); lowering the function timeout below the Cosmos limits (it restarts the worker).
- **Status:** Accepted

<a id="decision-71"></a>

### 71. Every API call is timed, and Cosmos and Blob calls are recorded as Application Insights dependencies.

*2026-12-09*

Navin's request after a browser waited 35 s with nothing slow in the server log.

1. **Dependencies:** `svnasha-fn` gets worker-side Application Insights (`Microsoft.Azure.Functions.Worker.ApplicationInsights` with `Microsoft.ApplicationInsights.WorkerService` 2.x, `ConfigureFunctionsApplicationInsights`), which sends Cosmos and Blob SDK calls as `AppDependencies`; the Cosmos client sets `DisableDistributedTracing = false` so each operation carries status and request charge. host.json sampling now excludes `Request;Exception;Dependency`, and the worker's adaptive sampling is off, so a slow call's records are never dropped; the cost against the 0.2 GB daily workspace cap is in the [runbook](../runbooks/api-timing.md#3-what-each-piece-costs).
2. **A per-call timer** in NashaApi (`RequestTimer`, `ApiTiming`; no Functions SDK reference) with named phases (`cosmos` and `blob` filled automatically from the SDKs' Activity sources by `DependencyTimingListener`), a structured `ApiSlow` warning for any call over `ApiTiming.SlowThreshold`, an `ApiColdStart` line for the first call of each process, and a `HostStart` line (process start, instance id) so restarts can be counted.

   A thin `ApiTimingMiddleware` in NashaFn drives it.
3. **A `Server-Timing` response header** (`coldstart`, phases, `total`; coarse milliseconds and fixed names only, the same for every role, no ids, paths, roles or emails), as Paisa does.
   CORS, CSP and the privacy rules are untouched.
4. Queries and how to read them: [runbook](../runbooks/api-timing.md).

- **Why:** Standard first (#35): Microsoft's documented Application Insights integration for isolated-worker apps and the SDKs' own Activity sources, no custom telemetry store. Without worker-side Application Insights the host sends no dependency telemetry at all.
- **Rejected options:** OpenTelemetry mode (`telemetryMode: OpenTelemetry` plus `Azure.Monitor.OpenTelemetry.Exporter`): Microsoft's longer-term direction, but it switches the whole app's telemetry model and turns off host.json's `logging.applicationInsights` settings, which is too large a change to ship untested; revisit when the classic SDK is retired. Instrumenting every store method by hand. A custom timing table.
- **Status:** Accepted

<a id="decision-72"></a>

### 72. Media files that no note owns are found and removed by `NashaApp logbook clean-orphans`, run by Navin, not by a timer.

*2026-12-10*

1. **The leak:** deleting a project or note deletes its data first and its files second (`LogbookApi.DeleteProjectAsync` / `DeleteNoteAsync`), so a blob stays in the private `media` container when (a) the file delete fails and is only logged, (b) the app is stopped between the two (a deploy, the 60 s function timeout of #70), or (c) the note list could not be read before the project was deleted.

   Nothing found them: `clean-pending` (#58) handles only stale `Pending` uploads and `verify` reads no blobs.
2. **The verb:** a dry run unless `--apply`, `--vessel`, `--min-age-hours` (default 24); an orphan is a blob whose note is gone or whose note has no attachment with that file id; blobs younger than the minimum age and `Pending` attachments are never touched.

   It stops and deletes nothing when a note list cannot be read or no notes come back while files exist; it deletes at most 500 per run; one audit entry per run (`media.orphans.remove`, counts only).
   Production writes need the typed `prod` and the owner sign-in (#32 pattern, as the other verbs).
3. **Reading blobs:** a new `IMediaStore.ListAsync` (paged listing of name, creation time and size) in the Blob, Local and InMemory stores; names are parsed by `NoteMedia.TryParseBlobName`.
4. **`logbook verify`** also prints the orphan count from the same scan, read-only.
5. Details and the cap are in the [runbook](../runbooks/clean-orphans.md).

- **Why:** A real boat logbook is small and deletes are rare, so a leaked file is cheap to keep for a while but should not stay forever. The delete order (data first) is right, because a note with missing files is worse than a file with no note.
- **Rejected options:** A timer in `NashaFn` (a timer can only delete, so a bad read becomes a silent mass delete with nobody watching; the stops, the dry run and the cap need a person reading the report, and #58 already chose a command for `clean-pending`); deleting files before data (a failed data delete would leave notes pointing at missing files); Azure Blob lifecycle rules (they work by age or tags, not by whether a Cosmos note exists).
- **Status:** Accepted

<a id="decision-73"></a>

### 73. Failures can be diagnosed from the logs: a trace reference in every error, structured server lines, and a first-party endpoint the browser reports its own failures to.

*2026-12-09*

Navin's request after "PDF upload failed ...
HTTP 500" left no trace in Application Insights and browser-side failures were invisible.

1. **Reference.**
   Every `/api` answer carries `X-Trace-Id` (the W3C trace id, which is the Application Insights `OperationId`; `TraceReference`, set by `ApiTimingMiddleware` in NashaFn and `UseApiNoStore` in NashaWeb); the 500 body already carried the same id as `traceId`.

   The site shows the first 12 characters as "Reference: ..." at the end of API and upload error messages (not for an ended sign-in), and finds the call with `OperationId startswith`.
2. **Server lines.**

   One `ApiOutcome` line for every call that ends 4xx or 5xx (`ApiProblems.ToProblemDetails` records the refusal on the call's `RequestTimer`, `ApiTiming.Finish` logs it with status, error kind, field names and the reason shown to the caller:

   - 401, 403 and 5xx at Warning, other 4xx at Information)
   - attachment step lines (`UploadRequested` with kind, type, bytes and block count, `SasIssued` with permission and lifetime only, `UploadRenewed`, `UploadVerified`, `UploadBlobMissing` and `UploadVerifyFailed` with expected and actual bytes and the reason, `AttachmentRemoved`) and a `NoteWritten` line with counts and flags
   - all `[LoggerMessage]` templates with named properties.

   Never a link, SAS token, file name, caption or note text.
3. **Browser reports: option (a), `POST /api/client-log`**, chosen over (b) the Application Insights JavaScript SDK.

   The endpoint takes a fixed-shape record (allow-listed event and step, bounded numbers, tokens matched against strict patterns, the page path without query, the route template, hex reference and fingerprint, browser and system family), at most 2 KB, never free text; it answers 204 and logs one `ClientEvent` line.

   **Who may call it:** a signed-in Owner, Editor, Crew or Lookout (a Guest, an anonymous caller or a missing sign-in is refused, 401 or 403, before the body is read).

   Anonymous-but-limited was rejected: the logbook (where the uploads fail) is signed-in only, so nothing needed is lost, and an open write path into the telemetry store would let anyone on the internet fill the 0.2 GB daily cap and hide real alarms.

   **Limits** per instance and per minute, per caller and in total (`ClientLogApi`), answered 429 and ignored by the browser; the page caps itself at 20 reports per load, sends each distinct failure once, is off for data-saver visitors, uses `sendBeacon` with a keepalive `fetch` fallback and never throws.

   **Instrumented:** direct blob writes (status, `x-ms-error-code` when readable, network or CORS/CSP block, abort), each block attempt and the commit, link renewals, slot request and complete refusals, photo EXIF, decode, encode and "too large" failures, `window` `error` and `unhandledrejection` (error class and a hash of the message, no text or stack), and logbook API calls that end in a network error, timeout, abort or 5xx (route template, status, duration, whether `Server-Timing` and a cold start were present; wired through openapi-fetch middleware, no call site changed).
4. **Alternative (b), not chosen:** `@microsoft/applicationinsights-web` would give automatic page, fetch and exception telemetry, but per Microsoft Learn it uses cookies and local storage by default (switch off with `disableCookiesUsage`), sends from the browser to the Application Insights ingestion endpoint (a new third-party `connect-src` origin in both halves of the CSP, which today allows only our own origin and the media container), adds a script to every page, and cannot be limited to a fixed list of fields without custom telemetry initialisers.

   Revisit if automatic dependency tracing in the browser is wanted.
5. Queries and reading: [runbook](../runbooks/diagnosing-failures.md).

No CSP, CORS, role or privacy rule changes.

- **Why:** Standard first (#35) where it fits: the platform's trace id and `ILogger` structured logging; the endpoint is first-party because the SDK would add an origin and storage and loosen what is sent, against the privacy rules.
- **Rejected options:** The Application Insights JavaScript SDK (see 4); an anonymous endpoint (see 3); logging free-text messages from the page; showing the full 32-character trace id.
- **Status:** Accepted

<a id="decision-74"></a>

### 74. `NashaApp logbook verify` check 7 no longer treats a Complete project with no `completedDate` as a problem.

*2026-12-09*

The 75 production projects imported from the spreadsheet carry no completion date, and the app already reads the completion time as the date or else the last update (`ProjectSections.CompletedAt`).

Check 7 (label now "Timestamps are UTC, created not after updated") still fails on non-UTC or unparsable timestamps and `createdAt` later than `updatedAt`; the undated Complete projects are one `[INFO]` line ("Complete projects with no completed date: N (the app uses the last update)"), never counted as a problem.
Stored data is not changed.

Supersedes only the "Complete has a date" part of the verify design.
Code: `Libs/NashaLib/Logbook/Domain/VerifyRules.cs`.

- **Status:** Accepted

<a id="decision-75"></a>

### 75. Logbook note photos keep their EXIF, GPS included, when uploaded; every other photo path still strips it.

*2026-12-10*

Navin's informed choice, "for now".

1. **What changes.**

   The browser still resizes each note photo under the size limit, then writes the original camera EXIF (all directories: GPS, date and time, camera make and model) into the re-encoded JPEG, with Orientation reset to 1 (the pixels are already upright) and the pixel width and height set to the new size; the embedded thumbnail and the MakerNote are always dropped, and the block stays inside one 64 KB APP1 segment.

   The output is always JPEG (the codec never makes WebP), so WebP and RIFF EXIF are not involved; a PNG, HEIC or any file with no EXIF block uploads stripped as before.

   If writing the EXIF fails for any reason the stripped photo is uploaded, the row shows a calm note, and the failure is reported as `photo.failed` step `exif` (decision #73).
   Code: `Webs/NashaSite/src/components/logbook/attach/photo-exif.ts` (a small, tested copy-and-patch of the TIFF block; no maintained npm package both writes and reads EXIF safely without a second imaging stack, and `exifr` only reads), `photo.ts`.
2. **Consequence, accepted.**
   Everyone who can open note photos in the Logbook (Owner, Editor, Crew and Lookout) can read the exact location from the file, by saving it and opening its properties.

   This is wider than the separate `capture` data, which stays Owner and Editor only (decision #58) and whose rules are unchanged; Guests and the public still get nothing (route and role rules are unchanged).
   The server stores the file as it arrives and does not read the EXIF.
3. **Guardrail, S7 is not repealed.**
   Photos that are Public or Crew-visible outside the Logbook must still have GPS and EXIF stripped (S7).
   `preparePhoto` strips unless the caller passes `metadata: 'keep'`; the one switch, named for note photos, is `NOTE_PHOTO_METADATA` in `photo.ts`, and a test fails if any other source file uses it.

   A future public photo feature must not pass it.
4. **Turning it back.**

Set the switch to `'strip'`; photos already uploaded keep the EXIF they were uploaded with and would need `NashaApp` to rewrite them.
The switch is described in [site-design §8](../architecture/site-design.md) only.

Supersedes decision #58 (1) and decision #60 (2) where they say the uploaded file has no EXIF or GPS and "S7 stands: the stored file has none", for note photos only.

Rejected: server-side stripping on read (an imaging step decision #58 avoided), uploading the original bytes (size limit and decision #58's rule that the original is never stored), keeping only GPS and dropping the rest (Navin asked for the full data).

- **Why:** Navin keeps the full location and camera data on his boat's refit photos; the cost is that every Logbook role can read it, and S7 still holds everywhere else
- **Rejected options:** Strip as before, keep GPS only, upload the original file, WebP output
- **Status:** Accepted

<a id="decision-76"></a>

### 76. `logbook reassign-person --merge` removes the old person record when one human merges two of their own sign-ins; this is a deliberate exception to #63's "person records are never deleted".

*2026-12-09*

1. `--merge` (not with `--retire-from`) implies `--include-authors`, moves `assignedTo` and `createdBy`/`updatedBy` on **every** vessel, then deletes `person:{oid}` of the old id, and only if a fresh read of every vessel shows **no** reference left to it; a vessel that can't be read, or a reference that appears meanwhile, stops the run loudly (counts only) and leaves the record.
2. Audit action `person.merge` (target = old object id, field `document`; no names or emails).
3. Dry run by default, `--apply` is the guarded write (typed `prod` on `--env prod`), a rerun with nothing left succeeds as a no-op.
4. Because `GetRoles` records every sign-in, an open browser session of the old account re-creates the record; the CLI prints a reminder to sign out of it first or run the merge again.
   A server guard (refusing to record a sign-in for a merged id) is possible but not built.
5. Retire (`retire-person`, `--retire-from`, `--erase`) stays for people who leave: they keep a record shown as "Name (former)".

No API response or visibility changes.

- **Why:** Navin is one person with two accounts and does not want a "former" duplicate in the assignee list
- **Rejected options:** Reusing `--retire-from` (keeps a "former" twin); merging automatically on sign-in; a server guard now
- **Status:** Accepted

<a id="decision-77"></a>

### 77. The header shows the signed-in account as soon as `/.auth/me` answers, times out its two calls at 10 s, and never flashes "Sign in" at a returning signed-in visitor.

*2026-12-09*

Navin, production: after signing out and in again the button still said Sign in (tabs came from the cache) until a hard refresh, because the button waited for `/api/me`, which can take seconds on a cold start and has no timeout.

1. `/.auth/me` with a principal shows the account button at once, with the role label from the principal; `/api/me` then updates the roles and label if they differ (server wins).
2. Both calls give up after 10 s; a hung `/api/me` keeps the `/.auth/me` roles, a hung `/.auth/me` is signed out.
3. While checking, a fresh roles cache hides the Sign in link (same size, `visibility: hidden`) via `data-account-hint`; no cache shows Sign in as before.
4. #65 stands: a Guest is redirected only from the server's answer on the return from sign-in, never from provisional roles.

No access control changes (A5).
HTML caching was already `no-cache`.
Details: [site-design §7.3](../architecture/site-design.md).

- **Why:** The header must tell the truth the moment the browser knows it, and a slow Function must not decide that
- **Rejected options:** Waiting for `/api/me` with a spinner; a longer cache; showing the button only from the cache
- **Status:** Accepted

<a id="decision-78"></a>

### 78. A page load keeps its concurrent /api calls to 3 or fewer.

*2026-12-10*

Production HAR: a /logbook/ load fired five calls together (the header's /api/me, logbook settings, projects list, dashboard, footer /api/health); `svnasha-fn` (one instance, then 512 MB) took 4 at a time, so two waited 15-19 s before reaching our code.

1. The footer health check starts 3 s after load and waits for the page's other /api calls to settle (a shared in-flight count, capped wait), keeping its 45 s cadence and 3x15 s retries (decision #69 stands).
2. `overview()` runs settings and the list together and the dashboard after the first of them answers.
3. The header is unchanged (decision #77) and the 20 s read timeout and retry (decision #70) are unchanged.

The instance was raised to 2048 MB (16 at a time) the same day as a separate infra change; the page must still hold on a small one.
The number and details: [site-design, API calls](../architecture/site-design.md).

- **Why:** Slow first paint came from the platform queue, not from our code
- **Rejected options:** Raising the instance only; delaying the header's /api/me instead; a hard cap in a queueing fetch wrapper
- **Status:** Accepted

<a id="decision-79"></a>

### 79. The header remembers the signed-in person's display name and initial, and draws a same-size placeholder chip at first paint.

*2026-12-10*

1. **What changes.**
   The `nasha.roles` entry gains an optional `who` of `{ name, initial }`, written with the roles after `/.auth/me` and again after `/api/me`.

   The inline boot script fills a hidden chip in the header (same classes and size as the account button, `aria-hidden`, not focusable, text set with `textContent` only) and marks `<html>` with `data-account-who`; the chip then replaces the hidden Sign in link until the real checks answer and draw the real button, so the theme toggle no longer jumps when the button pops in.
2. **Supersedes** decision #50's "role names and a time, nothing about the person" for the header **name and initial only**.
   Never an email or an id; the lifetime, the ignore-if-malformed rules and the removal on sign-out or a signed-out answer are unchanged (the whole entry goes together).

   It is the person's own name, in their own tab's `sessionStorage`, and decides only what is drawn (A5, decision #36 unchanged).
3. No remembered entry, or no `who` in it, behaves exactly as under decision #77.

Details and values: [site-design §7.3](../architecture/site-design.md).

- **Why:** Navin: after every tab click the header showed an empty slot until `/.auth/me` answered, then the button popped in and the toggle jumped ~60 px; the header must not pop in after every tab click
- **Rejected options:** Keeping the empty slot; a fixed-width box with no name; a cookie or `localStorage` (longer-lived, shared across tabs); a placeholder with a generic icon only
- **Status:** Accepted

<a id="decision-80"></a>

### 80. Anchor watch runs on the boat. The server shows its state and, later, runs its own independent check that also alerts the phones, labelled as from the server.

*2026-12-10*

Navin, while designing live tracking.
Decided:

1. the boat's own anchor alarm is the primary one and goes to the phones directly (decision #6, N7);
2. the anchor point is set and cleared only in the boat's own UI, never from the website;
3. the server shows the watch's state (T7) and forwards the boat's alarms (N6);
4. the server also runs an independent check on the position stream, and when it trips it alerts both phones, labelled as coming from the server.

**Left open on purpose, to settle later:** what the boat sends (the Signal K `navigation.anchor.*` paths are only a proposal), the check's rules and thresholds, and whether the server's check alerts at all; Navin may change (4) later.
Until the check is built and reviewed, no alarm behaviour or alert recipient changes.

Supersedes N4's "anchor drag (server-side anchor watch)" as the first alarm.

- **Why:** The boat's alarm must work without the internet; an independent server check covers a boat-side failure
- **Rejected options:** A server-only anchor watch (N4 as written); arming from the website
- **Status:** Accepted

<a id="decision-81"></a>

### 81. Every stored date is UTC epoch milliseconds (a JSON integer, int64); the API stays ISO; reads accept both forms forever.

*2026-12-10*

Navin's decision (option 1 of the discussion: only the storage layer changes; Q3, "all times are UTC, shown in the boat's local time zone", is unchanged).

1. **Writes:** `UtcDateTimeOffsetConverter` (`Libs/NashaLib/Common/Storage/StorageJson.cs`) writes `ToUnixTimeMilliseconds()` for every `DateTimeOffset` in a Cosmos or SQLite document and every audit entry; the SQLite `updated_at` and audit `at` columns hold the same number as text.
2. **Reads accept both** the integer and the earlier fixed-width ISO text (`StoredInstant`), because old documents, a half-migrated database and the **write-once audit blobs** (they are never rewritten) hold the text: this dual read stays for good.
3. **Cosmos queries** compare dates as numbers; `TasksDueBefore` also keeps the string comparison for documents not yet migrated; `ORDER BY` on a number is unchanged and the composite index (`recordedAt` DESC, `id` DESC) still serves it.

   While the migration runs a list ordered by a date can briefly sort wrongly (Cosmos sorts numbers before strings), so it is run at a quiet time with the dual-read code already deployed.
4. **Contract unchanged:** OpenAPI `format: date-time`, the generated client, the site and the e2e tests; the mapping layer converts.
5. **Precision:** ticks below one millisecond are dropped, rounded down (also before 1970).
   Nothing depended on finer ticks: ETags are Cosmos's or a random GUID, never a time; a project cursor (`ProjectCursor`) carries ticks of a stored value, which is now whole milliseconds, so only a cursor issued before the migration could differ by under 1 ms on a page edge.
6. **Migration:** `NashaApp logbook migrate-dates [--apply] [--vessel]` ([runbook](../runbooks/migrate-dates.md)): dry run by default, rewrites every fixed-format ISO value found anywhere in a document, idempotent and resumable, one counts-only audit entry (`logbook.dates.migrate`) per vessel.
7. **Telemetry** (the `telemetry` container when it is built, T8) and any later store follow the same rule: dates are epoch milliseconds, and a field fixed to a machine's own clock keeps its raw value in a separate field.

<a id="decision-82"></a>

### 82. Position fixes go in the Cosmos `telemetry` container with a deterministic id, a hierarchical partition by the fix's own UTC day, a trimmed index, no TTL, and nothing about the device.

*2026-12-10*

1. **Id:** `{source}:{sourceFixId}` (for example `inreach-1:1001`); a repeat is a 409 that is counted and ignored, so imports and retries are idempotent; **no unique-key policy**.
2. **Partition:** hierarchical `/vesselId` + `/day`, where `day` is the UTC date of the fix's `time`, **never of receipt**, so a late or re-imported fix lands where it always did.
3. **Index:** only `/time/?` and `/source/?`; `/*` excluded.
4. **No TTL**, item or default, until the archive tier exists: imported history must never expire.
5. **`time` is stored as UTC epoch milliseconds**, a JSON integer written by the fix document itself, not through `StorageJson`'s date converter.
6. **No IMEI, message text or receipt time on a fix**; Garmin source events are counted by the import, never stored.

The first loader is `NashaApp tracking import-garmin` (dry run by default, counts only).
Details: [position-data.md](../architecture/position-data.md).

- **Why:** Navin (2026-12-10): build the hot telemetry store and load the 2025 inReach history, locally first. The id is what makes a retry and a re-import safe; the fix-time day keeps the same fix in one partition forever; the trimmed index keeps write cost low on the shared 1000 RU/s; expiry without an archive would lose history.
- **Rejected options:** A unique-key policy (the id already is unique in a partition); a day taken from receipt time; the default full index; a default TTL; storing `time` as an ISO string (sorts, but is wider and slower to compare); keeping the device id or message text on the fix
- **Status:** Accepted

<a id="decision-83"></a>

### 83. Readers accept epoch milliseconds only; old ISO text is an error that names the document; `migrate-dates` stays as the repair tool.

*2026-12-10*

Navin's decision, superseding the part of decision #81 that says reads accept both forms (the rest of #81 stands: epoch-millisecond writes, the unchanged API contract, the dropped sub-millisecond ticks, the migration verb).

**Why:** production (`migrate-dates --apply` ran), the production audit log (emptied) and the local SQLite database (including `audit_log.at`) are all migrated, so no ISO text remains anywhere that matters; keeping the dual read cost code (two branches in every reader, two parameters in the Cosmos due-date query) and ambiguity (a store that silently works half-migrated).
**What changes:**

1. `StorageJson`'s converter throws a `JsonException` for a JSON string where a date is expected, and the document mapping rethrows it as an `InvalidDataException` naming the document id and the path; `StoredInstant.ReadField` and the SQLite stores do the same for `dueDate`, `recordedAt`, a project row's dates, `documents.updated_at` and `audit_log.at`.
   The message for ISO text says to run `NashaApp logbook migrate-dates --apply`.
2. The Cosmos due-date query has only the numeric branch.
3. `logbook verify` check 7 reports a document holding ISO text anywhere in its body as a problem (a count, example ids and the fix), and a document the orphan scan cannot read is a problem line too, so verify never crashes or passes over it.
4. `StoredInstant.IsoFormat`, `IsStoredIso` and `ParseIso` stay for `migrate-dates` and verify only.

**Risk accepted:** restoring an older Cosmos export, Cosmos backup or SQLite file puts ISO text back; it must be run through `migrate-dates --apply` before the app reads it ([runbook](../runbooks/migrate-dates.md) §6).
`migrate-dates` converts document bodies only, not the two SQLite columns.
Code: `Libs/NashaLib/Common/Storage/StoredInstant.cs`, `StorageJson.cs`, `Libs/NashaLib/Logbook/Domain/VerifyRules.cs`.

- **Status:** Accepted

<a id="decision-84"></a>

### 84. One ingest core for every position door; raw payloads are content-addressed, compressed and write-once; dedupe, validation and audit live only in the core.

*2026-12-10*

Builds on #82 and #83.

1. **One core.**
   `IFixIngest` / `FixIngest` takes a `FixIngestRequest` (source descriptor, parsed fixes, optional raw payload, dry run, a `requestedBy` label) and returns counts.
   `tracking import-garmin` becomes parse and print; the check-in endpoint, the inReach poller and the simulator call the same code.

   No door reads stored fixes, skips, chunks or audits on its own.
2. **Pipeline:** validate (a bad fix refuses all), one range read bounded to the batch's own time span, write only new fixes in chunks, keep the raw payload, one audit entry, counts back.
   Late, repeated and racing delivery is harmless; a lost race is counted as a duplicate, not an error (T5).
3. **Raw payloads:** `IRawPayloadStore` keeps the received bytes gzip-compressed under `raw/{source}/{yyyy}/{MM}/{sha256-first-16}.{ext}.gz`, so the same file is stored once; each newly written fix gets `rawRef` = `{name}#{sourceFixId}`.
   A new private `raw` container in `svnashastorage` (declared, not deployed); locally, files under `.local/raw`.
4. **No immutability policy yet:** retention is open in the GPS plan and a locked policy cannot be undone, so write-once is enforced by the code until then.
5. **Audit:** `telemetry.import` for imports, new `telemetry.ingest` for pushes and polls, one entry per request that wrote, counts only.

Details and limits: [position-data §9](../architecture/position-data.md).

<a id="decision-85"></a>

### 85. Code is organised by feature, not by technical layer: one folder per feature (`Logbook/`, `Tracking/`, `People/`, `Boat/`) and `Common/` for what several share, with a fixed sub-folder vocabulary (`Domain/`, `Storage/`, `Sources/<System>/`, `Commands/`, and other folders only when needed); the same feature names in every project, test folder and doc.

*2026-12-10*

Navin: easy to understand, no wondering which folder holds what, with alarms, cameras, blog, maintenance and crew still to come (a feature had spread over 11 to 16 folders).
`Directory/` and `Entra/` merged into `People/` (name approved by Navin); the audit log, the shared storage plumbing and the CLI plumbing are in `Common/`.

Namespaces follow the folders: `NashaLib.Logbook`, `NashaLib.Tracking`, `NashaLib.People`, `NashaLib.Boat`, `NashaLib.Common`, with sub-namespaces only for outside-system adapters (`...Sources.Garmin`, `...Sources.Entra`, `...Sources.AzureEmail`).
`Tests/NashaLib.Tests/Common/DomainPurityFacts.cs` fails the build when `Domain/` code does I/O, reads the clock or names Storage/Sources types, with a short reasoned allow-list for existing exceptions.
Supersedes nothing; moves only, no behaviour change.

Rule and table: [code-layout](../guides/code-layout.md).

<a id="decision-86"></a>

### 86. Maps use MapLibre GL JS behind one narrow `TrackMap` interface; the basemap is OpenStreetMap data as PMTiles (Protomaps build) in a private blob container, read with short-lived read-only tokens from NashaApi; first region Florida and the Bahamas; the public delay after departure is 24 h and configurable; every past passage is public by default until the Owner changes it from the admin page.

*2026-12-10*

Navin's decisions (Q-9, Q-2).

1. **Interface:** GeoJSON and our own types in, no MapLibre types out; MapLibre is the only implementation for now.
2. **Hosting:** private `basemap` container, user-delegation SAS issued by NashaApi (rate-limited, also for the public view), upload from the dev box now, refresh from the admin page later.
3. **Public tracks:** past passages only, after the delay, privacy zones trimmed, and a track in progress is cut at the last point older than the delay and outside any current stay (S2, S3, S4).

Details in [gps-tracking.md](../plan/gps-tracking.md).

- **Why:** A public-read container would let anyone hotlink the file and we would pay the egress. A map that fits one provider's API would make a later switch a rewrite.
- **Rejected options:** Azure Maps and Google Maps: kept as a possible second implementation of the interface; a public-read container; a hard-coded delay.
- **Status:** Decided

<a id="decision-87"></a>

### 87. Lifetime stats are computed on the server, stored as one derived `lifetime-stats:<vessel>` document in the `logbook` container, served by the anonymous `GET /api/stats/lifetime` and fetched in the browser.

*2026-12-10*

Navin's decisions.

1. The public delay (`Nasha:Public:DelayHours`, default 24 h) cuts off the fixes counted, so a stay in progress is never counted; "lifetime" starts 2025-01-01 UTC (`Nasha:Stats:Since`), no backfill.
2. A **night** is a local midnight in the boat's time zone spent in a stay; a **passage** is a journey between two places with no night in between, so a lunch stop at anchor does not split it.
3. All six counters show at once; counters whose detector does not exist yet read 0 with source `pending`.

Details in [lifetime-stats.md](../guides/lifetime-stats.md).

- **Why:** The page is static, so figures baked in at build time would only change on a deploy; a stored record keeps the endpoint cheap and the numbers reproducible.
- **Rejected options:** Counting at request time; building the numbers into the page; showing made-up numbers beside real ones.
- **Status:** Decided

<a id="decision-88"></a>

### 88. Owner settings live in the `logbook` Cosmos container, one document per area (`type: "setting"`), saved immediately per row, validated by the existing options validators, audited and ETag-checked; the admin page shows every setting we have thought of, wired or not; the basemap file name moves from `current.json` into this store.

*2026-12-10*

Navin's decisions.
Public text such as the cruising region and general plans publishes on save, with no Publish step.
Secrets, credentials and anything in Bicep stay out and appear read-only under About.

Plan: [admin-settings.md](../guides/admin-settings.md#the-page-design-choices-and-categories).

- **Why:** No new Azure resource, one place for every setting, per-field validation and our own audit log. Azure App Configuration was checked: its Free tier is for non-production evaluation (1,000 requests a day, no SLA) and the paid tiers charge daily, so it does not fit a handful of values (Standard First, decision #35).
- **Rejected options:** Azure App Configuration; settings in blob files such as `current.json`; a separate Cosmos container.
- **Status:** Decided

<a id="decision-89"></a>

### 89. Stays in progress and the public lifetime stats: supersedes the wording of #87 (1); the cutoff is whole UTC days.

*2026-12-10*

1. #87 said the public delay "means a stay in progress is never counted".
   That is wrong: a delay cuts fixes by age, so a boat that has sat in one place longer than the delay is still in a stay in progress, and a night or stay counted from fixes older than the delay would show she is still there.

   **Rule for every future detector:** a count that includes a stay in progress (nights, stays, passages ending in a stay, countries) must cut at the **last point outside the current stay**, not at now minus the delay.
2. The stored cutoff (`ComputedThrough`) is rounded down to the UTC day and is no longer in the public response (nothing on the site reads it), so neither the record nor the answer carries a time finer than a day.
3. The endpoint ignores the query string, has a per-address rate limit, and serves the zero (pending) form, with a fixed warning, when the stored record runs newer than now minus the current delay.
4. The audit entry of `tracking stats --apply` names the real actor.

Details in [lifetime-stats.md](../guides/lifetime-stats.md).

- **Why:** Found by the independent leak review of the public endpoint (2026-12-10); a precise cutoff and a stay-blind rule would let a reader narrow where and when the boat is now
- **Rejected options:** Keeping #87 (1) as written; dropping the cutoff entirely from the stored record (the operator still needs to see what it covers)
- **Status:** Decided

<a id="decision-90"></a>

### 90. The Lookout sees location as Crew does, in real time and always: supersedes A8's "the position during passages".

*2026-12-10*

Navin's decision.
The Lookout (the person ashore keeping an eye out for the boat) can read `tracking/latest`, `tracking/segments` and `tracking/tracks` and sees the crew view of Where we are, whether or not a passage is under way.

Reason: "during a passage" depends on float plans and passage detection that do not exist yet, and the Lookout is needed most when the boat is at anchor (a drag at night) or the tracker is off.
The role keeps no logbook, money, documents or settings, and still has the emergency page and float plans.

Privacy zones apply to the public only, so a Lookout sees the exact position inside one.
The Lookout is therefore a high-trust role: the Owner picks Lookouts the way crew are picked.
Requirements A8 and S6 are updated.

<a id="decision-91"></a>

### 91. A Stay needs a local midnight; a silent gap never ends a segment; the stay limit is a diameter; every threshold is a setting.

*2026-12-10*

Navin's decisions, built in the passage log ([passage-log](../guides/passage-log.md)).

1. The tracker is often off, so a stop is a Stay only if it spans a local midnight in the boat's time zone; a stop without one is a pause inside the Leg.
2. A gap with no fixes never ends a segment: if the speed implied across it is at or below the moving speed and it spans a midnight, it is an overnight Stay whose position is approximate (its centre and radius come from the fixes either side); a faster gap keeps the Leg whole, and the straight line across it is not counted as distance.
3. A boat swinging on its chain stays one Stay: the limit is the largest distance between any two fixes (`StayDiameterM`, default 400 m, twice the anchor scope plus margin), not the distance from the first fix.
4. Stay size, moving speed and time, the gap, the speed gate, the minimum leg fixes and the time zone are validated options AND wired settings, never constants.

Result on the 2025 data: 13 legs and 13 stays.

<a id="decision-92"></a>

### 92. Positions are processed when new fixes arrive, not on a timer: the ingest door asks for a run, a delayed queue message starts it.

*2026-12-10*

Navin's decision.

After `IFixIngest` writes at least one new fix it sets an ETag-checked "requested" flag on the run record and sends one queue message with a delay (`Nasha:Tracking:Process:DelayMinutes`, default 5, a setting); a queue-triggered function takes the run lock and runs the passage log, the public passages and the lifetime stats in that order as the system, with 3 tries and a poison queue with an alert.

A busy feed therefore means about one run per delay.
The same run service sits behind an Owner-only Process button on the settings page (to be built).
A queue run never requests a rebuild, and the public step is skipped when no privacy zone is saved.

Safety alarms never depend on it (#80).
Azure: a storage queue and its poison queue (Bicep).

<a id="decision-93"></a>

### 93. Public passages and the lifetime stats will read the stored segments, not a splitter of their own; `GET /api/tracking/tracks` and `GapLegDetector` are to be removed.

*2026-12-11*

Navin's decision (not yet built, brief 4).
The legs, pauses and stays are decided once in the passage log, so the public rules get simpler and there is one source of truth.
The public record stays its own stored document with its own field allow-list and stamp.

Zones are trimmed on the segment lines by cutting each crossing at the circle's edge.
The newest fix is still read from the fix store as the hold-back reference, so stale segments are safe.
Every change to the public builder needs a separate independent review before it is deployed.

<a id="decision-94"></a>

### 94. Location privacy is best effort: the boat's AIS is public, so the public passages use one simple zone rule and the lifetime miles are the published miles; supersedes the zone-cut wording of #93.

*2026-12-11*

Navin's decision.

The boat's AIS transmits its position publicly all the time, as the law requires, so anyone with a receiver can see where it is.
The site protects against casual lookup, not against a determined person who combines responses over time.
The code stays simple to read and to build on.

The rules that stay:
- The public sees past passages only, after a delay of at least 24 hours.
- The newest leg is never public.
- A leg is held back if it comes within the hold-back distance of the latest leg or the newest fixes.
- Privacy zones are always trimmed out.
- No jitter, positions rounded to 4 decimals, an exact list of fields, Stays and the open segment never published.

The zone rule (replaces "cutting each crossing at the circle's edge" in #93):
1. Drop every fix inside a zone's radius plus a safety margin.
2. End the public piece at the last real fix outside, and start the next at the first real fix outside; no point is invented.
3. Split where a straight run between two kept fixes passes through a zone.

The lifetime miles are the miles of the published passages, so the stats never show distance the passages do not.
#93's other points stand and are built: the public passages and the stats read the stored segments, and `GapLegDetector` and `GET /api/tracking/tracks` are gone.
The known limits are listed in [public-passages.md](../guides/public-passages.md).
Every change to the public builder still needs a separate independent review before it is deployed.

- **Why:** An independent review found that the point invented at a zone's edge lay on the line to the first hidden fix, so two legs could be used to find the berth, and that the lifetime miles included distance sailed inside zones. Defending against that kind of inference is not worth the complexity when AIS is public.
- **Rejected options:** Defending against comparison of responses over time; keeping a published leg once it is out; checking straight runs of the latest leg against the hold-back; jitter (never).
- **Status:** Decided

<a id="decision-95"></a>

### 95. One shared per-client rate limiter for every anonymous or signed-in route that needs one; the client address is the last forwarded entry.

*2026-12-11*

Navin asked for one shared limiter; the design choices below were made while building it.

`IRateLimiter` in NashaApi takes a named policy per route (basemap token, public stats, public passages, client log).
Every limit and window stays as it was.
The client address is the last `X-Forwarded-For` entry, the one the platform proxy adds, because the first entry can be set by the caller.
When the table of tracked clients is full, the oldest caller is dropped, so a flood of made-up addresses can neither grow memory nor lock out a real visitor.
The rules are in [rate-limiting.md](../architecture/rate-limiting.md).

- **Why:** There were four copies with different address rules and different full-table behaviour, and two of them could be dodged with a forged header.
- **Rejected options:** The standard .NET rate-limiting middleware (no injectable clock for tests, windows reset on its own timers, cannot take limits that change at run time); keeping separate limiters.
- **Status:** Decided. To confirm after the next deploy: the Static Web Apps proxy adds exactly one entry; if it adds more, every caller would share one key.

<a id="decision-96"></a>

### 96. Only the Owner can press Process positions or ask for a rebuild.

*2026-12-11*

Navin's decision.

`POST /api/tracking/process` and `GET /api/tracking/process/last` are Owner only on both hosts, and the role is checked before the body is read.
A rebuild needs a confirmation (a 400 without it), a run that is already going answers 409, and a queue run never rebuilds.
The answer carries counts and fixed phrases only.

- **Why:** The button rewrites the stored passage log and then publishes passages and stats from it.
- **Rejected options:** Letting Editors press it; making the role a setting.
- **Status:** Decided

<a id="decision-97"></a>

### 97. The site's own pages may ask the browser for its location; only the new-zone map does.

*2026-12-11*

Navin approved the header change.

The `Permissions-Policy` header is now `geolocation=(self)` instead of `geolocation=()`; every other feature in it stays blocked.
Only Add zone asks, once, after the dialog is open, and the answer only sets where the map starts.
It is never stored, logged, put in a URL or sent anywhere.
Edit never asks, and a refusal or a timeout keeps the world view.

- **Why:** Starting the map where the person is makes placing a zone quick, and the header was the only thing preventing it.
- **Rejected options:** Keeping geolocation blocked everywhere; allowing it for other origins or frames.
- **Status:** Decided

<a id="decision-98"></a>

### 98. The public delay is in minutes and 0 switches the public privacy rules off; the lifetime stats are live.

*2026-12-11*

Navin decided two things.

**The delay.** `Nasha:Public:DelayMinutes` runs from 0 to 4320 minutes (the page has a slider in 5-minute steps and an hh:mm field), replacing the old whole-hours setting with its 24-hour floor.
A delay of 0 switches the public privacy rules off: no delay, no hold-back and no zone cut, so everything the owner records is public.
It is the owner's deliberate choice; saving 0 asks for a confirmation, the page shows a notice while it is 0, and the public answer says the rules are off.
A delay of 1 to 59 minutes keeps every rule on.

**The stats.** The lifetime stats show true live data and nothing is cut off for the public.
`LifetimeStatsProcessor` reads only the stored Segments, never the public passages: the miles are every Leg from `Nasha:Stats:Since`, the open Leg included, with no delay, zones or hold-back.
`ComputedThrough` and the guard in `StatsApi` that held back a newer record are gone, and the source string is `stored-legs-2`.
This supersedes the "lifetime miles are the published miles" point of #94 and the whole-UTC-day cutoff of #89 for the miles.

- **Why:** The boat's AIS is public anyway (#94), so hiding the total adds nothing, and the home page should tick up while the boat sails. A delay of 0 is the owner's choice to show everything.
- **Rejected options:** Keeping a delay cutoff on the stats; a separate setting for the stats delay; keeping the 24-hour floor.
- **Status:** Decided

<a id="decision-99"></a>

### 99. The lifetime Passages counter counts Legs: a passage is one Leg.

*2026-12-11*

Navin decided that each Leg is a passage.
The public `Passages` counter is the number of Leg segments that start at or after `Nasha:Stats:Since`, the open one included, counted exactly like the miles: Stays never count, and there is no delay, zone or hold-back (#98).
Its `Sources` entry is `stored-legs-2`, the same string as the miles; the other four counters stay `0` and `pending`.

- **Why:** With the midnight rule (#91) a Stay needs a local midnight, so a Leg is a journey with no night in between, and the where-we-are page already shows each Leg as a passage.
- **Rejected options:** A passage as a whole journey made of several Legs and Stays.
- **Status:** Decided

<a id="decision-100"></a>

### 100. The Owner can hide a single passage from the public; the choice is a field on the Leg, carried over a rebuild by Leg id.

*2026-12-11*

Navin decided that the Owner can hide any one passage (a Leg, #99) from the public, and show it again, with one click on an eye in the corner of its card (S5, the hide half; the override text is not built).
The choice is a field on the stored Leg, `Segment.PublicVisible`, default true. There is no separate store, no time span and no hash of the hidden set: the public builder removes every Leg whose flag is false, last of all, also with the rules off (#98) and without changing what the hold-back and newest-GPS-fix rules use as references.
The public passages read the flag live (#103), so a hide shows on the next uncached request, within the cache windows, and the list is never blank while it waits.
A normal run never changes a stored flag (the same Leg id keeps it as the Leg grows). A rebuild reads each stored segment's id and flag tolerantly before it purges, and writes the flag on the new Legs that have the same id. A hidden Leg whose id no longer exists is reported with a count in the dry run and the apply, and an apply needs `--confirm` (CLI) or a second confirmation (the Process button) when the count is above zero. Added after the privacy review: on every run, a Leg whose time range overlaps a Leg that was hidden before the run is written hidden too (a split, a shifted start, a merge; hidden wins), so a replacement is never public by accident; the Owner can show a Leg again with the eye.
The segments answer tells the Owner, and no one else, which Legs are hidden; it says "not hidden", not "the public can see it", because the delay, hold-back and zones still apply.

- **Why:** The flag is the simplest thing that works and uses the one document that already describes the passage. Because Leg ids come from the start time, a rebuild that keeps a Leg's start keeps its flag, and one that moves it is the case the warning and the confirmation exist for. It removes the overlap rule, the cap, the hash of spans and the unmatched-span leftovers of the first version.
- **Rejected options:** A separate `passage-visibility` document hidden by time span (the first version: more moving parts, a sibling Leg could be published when one was shown again, an open Leg's span was a snapshot, a malformed entry failed open); a catalog setting holding a list (a setting is for a value); publishing straight after a toggle by running step 2 in the request (the existing queue and lock own processing).
- **Fail closed:** a stored `publicVisible` that is not a boolean is refused by the segment read, so the public path fails instead of publishing; the tolerant id-and-flag read for a rebuild counts it as hidden.
- **Known cost:** a rebuild that moves a hidden Leg's start loses the id match (the warned and confirmed case), but the overlapping new Leg is hidden by the overlap rule; hiding one passage hides that passage only, so the places it starts and ends can still show in its neighbours. A crash between the purge and the write of the new segments loses the flags too (open item #44).
- **Status:** Decided

<a id="decision-101"></a>

### 101. Settings can be exported to and imported from a JSON file by the CLI; import is a dry run with a diff, validates everything first, and `--replace` never resets alarm or privacy settings.

*2026-12-11*

Navin approved `NashaApp settings export` and `settings import` (open item 46). The file is one JSON document of every wired, editable setting, in the order of the settings reference ([admin settings §11](../guides/admin-settings.md#11-export-and-import-decision-101)).
Import is a dry run unless `--apply`; it refuses the whole file if any entry is invalid; every change keeps the `set` rules (ETag, confirmation, audit); `--replace` resets absent settings to their defaults with `--confirm`, but never an alarm or privacy setting (any setting with a confirmation rule, and the alerts and public-and-privacy areas; they change only when the file names them).
The file holds personal data, so the verbs refuse a path that resolves into the repository (links followed) and create an export owner-only. On prod, export and the dry run need the owner sign-in like an apply. A file exported from another environment needs `--confirm` to apply. Tightening privacy changes are written before loosening ones.

- **Why:** A new site (or a restore) needs dozens of settings set in one reviewed step, not one `set` at a time. A dry run with a diff lets Navin read what will change, and refusing the whole file on one error means a typo never half-applies. Alarm and privacy settings are never reset as a side effect (CLAUDE.md); the first review found `--replace` removing zones and the delay for a key the file never mentioned.
- **Rejected options:** A file of defaults kept in the repository (it would drift from the catalog, which is the only source of defaults, and could end up holding personal data); an import with no dry run; skipping bad entries and applying the rest.
- **Status:** Decided

<a id="decision-102"></a>

### 102. The season timelapse is a card on the stats page: one calendar year, played from two role-picked endpoints.

*2026-12-11*

Navin decided the season timelapse (S9) lives on the **stats page**, not the landing page (L8 is amended), and how it works.
A **season is a calendar year**, grouped on the server: in the boat's time zone (`Nasha:Logbook:BoatTimeZone`) for crew roles, in **UTC for the public**, because the boat's zone says roughly where she is. A Leg belongs to the year it started in. The public browser shows times in the visitor's own zone and says so (amended 2026-12-11, privacy review finding F6).
Two endpoints serve it: `GET /api/timelapse/years` (the years, newest first, that hold a passage the caller may see) and `GET /api/timelapse/years/{year}` (the year's Legs in time order as one `MultiLineString` with each GPS fix's real time and each Leg's id, span and distance, plus the year's total sailing time and distance).
The **server picks the source from the caller's role and the client never chooses it**: Crew, Lookout, Editor and Owner read the stored Legs the way `GET /api/tracking/segments` does, everyone else (anonymous and Guest) reads the public passages through one seam, `ITimelapsePublicLegs`, today the same call as `GET /api/public/passages`.
Stays are never in the answer for any role. No privacy rule is new and none is weakened: the public answer is exactly the public passages, so every point an anonymous caller gets is one `GET /api/public/passages` returns.
The answer is never HTTP-cached, because one URL answers differently by role. The card plays the Legs back to back with every Stay cut out, so the scrubber covers sailing time only.

- **Why:** A year is what a visitor means by "a season", and a role-picked source gives one card for every audience with no second privacy path to review. Playing only Legs makes a year of mostly anchoring watchable.
- **Rejected options:** Choosing the source in the URL or the query (the client could ask for the wrong one); a season as a date range or a sailing season (needs a rule that can disagree with the boat's calendar); a stored precomputed track per year (not needed until the measured payload says so); the landing page (the stats page already holds the voyage's numbers).

<a id="decision-103"></a>

### 103. Public passages are computed at request time from the stored Legs by the same builder, through one narrow source; there is no stored public record, stamp or processing step for them.

*2026-12-11*

Navin decided this. It supersedes the last line of [#93](#decision-93) ("The public record stays its own stored document with its own field allow-list and stamp"); the rest of #93 stands.
The anonymous `GET /api/public/passages` now asks one interface, `IPublicPassageSource`. Its implementation reads the stored Leg segments (with the Owner's public flag, #100), each Leg's cleaned line, the newest GPS fix and the settings, runs the same pure `PublicPassagesBuilder`, and returns only the builder's output type (`PublicPassageSet`: the allow-listed `PublicPassage` records and the rules-off flag).
The API holds no segment store and no GPS fix store, and no raw segment type can reach it (tests walk the types). The answer is kept in memory for one cache window (`PublicPassagesApi.CacheLifetime`) with the HTTP cache window in front of it; the toggle clears the memory copy on its own host.
Removed: the stored `public-passages` record and its store, the stamp and `SegmentSetFingerprint`, step 2 of the processing run (the run is now the passage log and the lifetime stats), the "skipped when no zone" rule of that step, the `tracking public` verb and the Process button's wording about the public step.

- **Why:** the record and its stamp existed only because the anonymous API could not recompute the answer. Any new closed Leg or settings change made the stamp differ and blanked the whole public list until the next run (open item #48), and the hold-back was only read at build time. With visibility a field on the Leg (#100), the endpoint can apply the same rules itself on each request.
- **Fail closed:** with the rules on and no zone saved, the answer is empty; segments of another splitter version give an empty answer and a fixed warning; an unreadable Leg, a flag that is not a boolean, a store failure or settings that never loaded give an error, never an unchecked answer. Logs carry fixed words only.
- **Cost, accepted:** each uncached request reads the Legs and the GPS fixes they span, bounded by the 60 s memory cache, the 300 s HTTP cache and the rate limit. A hide shows for visitors within the cache windows, not at once, and the docs say so.
- **Left in place:** a `public-passages` document written earlier may still sit in the container; nothing reads or writes it and `logbook verify` still knows its type.
- **Status:** Decided

<a id="decision-104"></a>

### 104. Public site values are served by one allow-listed anonymous read and cached on the client (stale-while-revalidate).

*2026-12-11*

Navin decided this (open item #72, phase 1). Text the public site shows from the settings (first the general plans of the season card) is no longer a copy in `content/site.ts`. One anonymous `GET /api/public/site` returns a fixed record with a field for each catalog row that publishes and is wired, plus a `version` hash. It is never a view of `GET /api/settings`, and a test pins the record to the catalog.
The browser keeps the last server answer in localStorage, shows it at once, and refreshes it in the background on every page, throttled; the built pages carry no value. Details and numbers: [public site values](../architecture/public-site-values.md).

- **Why:** an Owner-edited text must not need a site rebuild, and must show on the first paint of the next page without a visible wait. A fixed record keeps the public surface to a list a reviewer can read in one place.
- **Fail closed:** if the settings never loaded or cannot be read the read is an error, never the catalog default (a sample sentence). A text never saved is empty; an empty saved text is a valid answer.
- **Rejected options:** building the text into the page (needs a deploy per edit and puts it in crawlers and previews); exposing `GET /api/settings` or a key list parameter (a caller could ask for any key); ETag or 304 for change detection (the static web app may not pass conditional headers); a `version` the client must trust over the text (it is only a change signal).
- **Left for later:** the cruising region (item #70) and the other published rows stay unwired until each is added through the steps in the doc.
- **Status:** Decided

<a id="decision-105"></a>

### 105. Alarms go out by Pushover with a key per person from the URL-based subscription; the application token is a secret in Key Vault (a local table in development), written through a custom set-secret-only role; the Owner can send a test alarm.

*2026-12-11*

Navin decided this (open item #40). Each person subscribes from their own Account page through Pushover's URL-based subscription, which returns a key specific to our application; the key is stored on the person's record and never leaves the server. The group-based subscription was dropped: matching a key to a person would depend on what the person typed. The Pushover application token is a secret in an `ISecretStore`: Key Vault `svnasha-kv` in Test and Prod, a `secrets` table in the local SQLite database in development, memory in tests. The function app reads it with `Key Vault Secrets User` and writes it (the admin page saves it) with a **custom role that holds only the set-secret data action**. The Owner can send a **test alarm** to everyone on the list: every key is checked first (nothing is sent), a dead key is cleared and named, everyone is rung at emergency priority at once, and the receipts are followed until all are acknowledged or the time runs out. Details: [alarm delivery](../architecture/alarm-delivery.md).

- **Why:** a person's key is theirs to give and to take back; a shared group would make the server guess who is who. A secret belongs in the secret store the platform already provides, and a role that can only set a secret cannot be used to read or delete one.
- **Fail loudly:** an unset or unreadable token, a dead key, a bad token, an outage, a 429 and a failed email are each a visible failure with Pushover's own text and the key and token removed; a test with nobody to ring is a failure, never "all acknowledged"; a test whose audit entry cannot be written is not sent.
- **Not built:** real alarm sources, the escalation's wiring (the state machine and its tests exist), the delivery-failed email fallback, and the configurable weekly test timer.
- **Rejected options:** a Pushover group (see above); the token in an app setting or in the database (a secret stored in Cosmos or in settings would be readable by anything that reads them); the built-in `Key Vault Secrets Officer` role (it can also delete and purge); reading receipts only from a timer (the page's own asks keep the status current).
- **Status:** Decided

<a id="decision-106"></a>

### 106. Public location privacy as built: the delay has no 24-hour floor, the rules are listed once, and delay 0 still honours a hidden passage; documents were brought into line with the code.

*2026-12-11*

Navin's instruction: the code is right, so the documents change. This entry states what is true now and replaces the following text of earlier entries; it changes no code.
It supersedes the rule list of [#94](#decision-94) where it says "a delay of at least 24 hours" and "the open segment never published", and the sentence of [#98](#decision-98) that says "everything the owner records is public" when the delay is 0.

- **The delay** is any whole number of minutes from 0 to 72 hours (`Nasha:Public:DelayMinutes`); the default and range live in the settings reference, not here. There is no 24-hour floor (#98 already removed it; #94 still lists it).
- **With the delay above 0** every rule applies: the newest Leg and any open Leg are never public, a Leg ends at or before now minus the delay, a Leg within the hold-back distance of the boat's position is held back, zones are trimmed out with real GPS fixes, and with no zone saved the answer is empty. The one list of rules is [GPS fix processing §6.2](../architecture/gps-fix-processing.md#62-the-rules-in-the-order-the-builder-applies-them).
- **With the delay at 0** (`PublicTrackingOptions.RulesOff`) there is no delay cutoff, hold-back or zone, and the newest and open Leg are public. Still in force: a passage the Owner hid (#100) stays hidden, a GPS fix dated more than `PublicPassagesBuilder.FutureTolerance` ahead of the clock is left out, the jump cuts, the point caps and the rounding apply, and the answer is served `no-store`.
- **The public answer's cache** is a memory window per host plus a browser and edge window; their values are in [GPS fix processing §10](../architecture/gps-fix-processing.md#10-constants-in-code). The known limits that #94 points to in `public-passages.md` are now in [§11](../architecture/gps-fix-processing.md#11-known-limits-and-what-this-protects).
- **Requirements** S3, S4 and S9 were reworded to match (the newest and open Leg rule, no zone means nothing is published, the public season is grouped in UTC).

- **Why:** a reader of #94 or #98 alone would believe the delay cannot go below 24 hours and that delay 0 publishes literally everything.
- **Status:** Decided

<a id="decision-107"></a>

### 107. Public Stays go through the Leg rules, in the same order; each Stay has a kind (Anchor, Mooring, Marina) that is public, and its own eye.

*2026-12-12*

Navin decided this (open item #75). **Nothing about the location-privacy rules changed**: no rule, number or order of the Leg path is different, and the Leg output is pinned byte for byte by SHA-256 fingerprints recorded before the change (`PublicPassagesNoChangeFacts`).

- **A Stay is public** under the same rules as a Leg, applied in the same order by the same builder, reusing the Leg code paths: the delay cutoff, the newest and open exclusions (the Stay the boat is at and an open Stay are always withheld, also with the rules off), the hold-back measured from the Stay's centre against the same references, the Owner's flag, privacy zones with the margin plus the Stay's own radius (a Stay whose circle touches a zone plus margin is dropped), the delay-0 mode and the untrusted-time handling. The table is [GPS fix processing §6.10](../architecture/gps-fix-processing.md#610-stays-in-the-public-answer).
- **What leaves** is a start, an end (whole seconds, UTC), one position rounded to four decimals and the kind. No radius, counts, speeds, version, flag, id or source. The kind is public on purpose; so is where the boat stayed, but only after the same delay and only if it passes the same rules as the passage that left it.
- **The kind** is Anchor, Mooring or Marina; Marina until someone says otherwise. `StayKindDetector.Guess` is the only place a guess is made and its version is part of the splitter version. An Owner's choice (source Owner) is never overwritten by a run, an upsert or a rebuild; a rebuild carries it by Stay id and by overlap, with the warning and confirmation hidden Legs have.
- **A Stay has its own eye** (the same `PublicVisible` field and route as a Leg). Hiding a Leg does not hide the Stay at its ends, and hiding a Stay does not hide a Leg (Navin's rule).
- **Where a Leg rule could not apply as it stands** and what was done (conservative in each case): the Leg is cut at the start date and a Stay is a place, so a Stay starting before it is withheld whole; a Leg's newest and open exclusions do not apply with the rules off but a Stay's do; a Stay is dropped whole at a zone where a Leg is trimmed; the newest Stays are capped at the same number as the passages.
- **Not built:** the season timelapse stays Legs only. The detector that guesses anything but Marina.
- **Why:** the site shows where the boat stayed and for how many nights by kind; the same rules mean no new way to learn where the boat is or was too recently.
- **Status:** Decided

<a id="decision-108"></a>

### 108. The night counters count the stored Stays by kind, live, like the miles.

*2026-12-12*

Navin accepted that the nights are live with no delay, like the miles and the passages (decision #98).

- **A night** is a local midnight in the boat time zone inside a Stay's closed span, start to end, found with the splitter's own midnight rule (`LegStaySplitter.LocalMidnightsBetween`), so daylight saving and a skipped midnight behave alike. A Stay spanning three midnights is three nights; a Stay ending or starting exactly at 00:00 counts that midnight.
- **Every stored Stay** that starts at or after `Nasha:Stats:Since` counts: the open one, a hidden one and one inside a privacy zone too. They are summed by kind into nights at anchor, on a mooring and in a marina; a Stay with no kind is a Marina. The source of the three counters is `stored-stays-1`; countries visited stays 0 and `pending`.
- **A change of kind** asks for a processing run through the process-request queue (the mechanism new positions use); its second step recounts. Step 2 refuses segments of another splitter version, Legs or Stays.
- **Why:** the counters were `pending` zeros; the Stays and their kinds are the only honest source, and the public record of them is the lifetime numbers, not a place.
- **Amended 2026-12-12 (Navin, from the stay privacy review):** (a) the lifetime stats answer is cached for 60 seconds (`StatsApi.CacheControl`) for every counter, miles and passages included, so a visitor who polls it can read how the miles change within about 6 minutes (the 60 s cache plus the batching wait for new GPS fixes); accepted, like the live miles in decision #98. A kind change asks for its recount at once, without the batching wait. (b) The night counters stay as they are: they include the open Stay, hidden Stays and Stays inside privacy zones, with no delay, so a visitor can tell the kind of the place the boat is in now, and, by comparing with the public Stays, how many nights were in hidden or zoned Stays; accepted.
- **Status:** Decided

<a id="decision-109"></a>

### 109. The crew and public Where we are views share one set of components and differ only by the data they get and the role signed in.

*2026-12-12*

Open item #75. The crew page and the public page had grown two copies of the same view (`WhereCrew` and `WherePublic`), and Stays would have meant building the list rows, the map wiring and the selection twice more.

- **One view:** `WhereView` (`Webs/NashaSite/src/components/where/WhereView.tsx`) draws the Map, Passages and Play cards for both audiences, from one data shape (`where-data.ts`). Only the loader differs: the crew loader reads the segments and the last GPS fix after sign-in, the public loader reads `GET /api/public/passages`. The Live card, the boat marker and the Follow button exist only where the data has a last GPS fix.
- **The list holds Legs and Stays in time order**, and a Stay row is picked, highlighted and zoomed to exactly as a Leg row is.
- **What the public lacks is decided by the data and by who is signed in**, never by a separate layout: the server leaves out what the public may not see (no radius, no nights, no Owner flag), and the Owner's eye and kind choice appear only on a Leg or Stay that carries the Owner-only `publicVisible` flag. The page makes no privacy decision of its own and renders what it is sent.
- **Why:** one set of components cannot drift between the two views, and a rule that the page enforces by hiding things in the UI is not access control (A5); the server stays the only authority.
- **Status:** Decided

<a id="decision-110"></a>

### 110. A rule change applies forward only: no stored segment is stale because of its splitter version, and the public guards accept older versions.

*2026-12-12*

Open item #87 and #86. Supersedes the rebuild-on-version-change rule in [#91](#decision-91), [#103](#decision-103) (the fail-closed answer for another version) and [#108](#decision-108) (step 2 refusing another version); the rest of those decisions stands.

- **Forward only.** A changed threshold, a changed Stay kind guess or a new rules version applies to the segments a run builds from then on. No stored segment is marked stale, and none is re-judged, because of its version. **No rule-version field is added.** The stored `SplitterVersion` stays on every segment as information.
- **The guards** (`PublicPassageSource` for Legs and Stays, `LifetimeStatsProcessor`) accept a rules number from 1 up to the current `LegStaySplitter.RulesVersion` (`SplitterVersions.IsAccepted`). A stamp that is empty, malformed or from a newer build still fails closed: an empty answer for the Legs, a withheld Stay, a refused recount. This is a public-filter change, so it is reviewed on its own; no privacy rule (delay, zones, hold-back, the newest and open exclusions, the Owner's eye) changed.
- **Deploy.** The release that takes the zone out of the version string changes the string. Because the guards are relaxed in the same release, the segments stamped with the earlier string (`3;...;tz=...`) stay valid and no rebuild is needed; a test loads exactly that string.
- **Who re-derives.** Only the Owner: `--rebuild` (and a full run on the Process button) re-split everything with the current rules.
- **Why:** a rebuild after every deploy made the public answer empty until Navin ran it, and a changed setting re-judged all history, which the Owner never asked for.
- **Rejected options:** a rule-version field on each segment to mark which rules judged it (more state, and nothing reads it); keeping the all-or-nothing version guard (it caused the empty answer after a deploy).
- **Status:** Decided

<a id="decision-111"></a>

### 111. Passage log runs are incremental: GPS fixes already analysed are read again only on the Owner's ask, and a Stay kind change reads none.

*2026-12-12*

Open items #85 and #86. Detail: [GPS fix processing §3.5](../architecture/gps-fix-processing.md#35-the-two-ways-to-run-the-queue-budget-and-the-late-signal).

- **Three modes.** Incremental (the queue, after new GPS fixes), Full (the Process button, `NashaApp tracking process`, `--rebuild`, dry runs) and Stats only (a Stay kind change). Full history is read only on demand.
- **The dirty time** is kept on the run record (`DirtyFrom`, merged by min, cleared only by a run that covered it; `InFlightFrom` while a run holds it); the queue message stays vessel-id-only. A late or out-of-order GPS fix sets it too.
- **The restart** is the start of the latest stored segment at or before the dirty time less `MovingSpan` plus `Gap`, with the end of the segment before it as context. The result equals a full run's (segments, ids, kinds, hidden flags, zones); a property test over every cut of made-up trips is the gate. Where no restart can be found the run is a full one.
- **The stats step stays a full recount of the stored segments** (small data, so it cannot drift). A stats-only run reads no GPS fix; if a stats-only request is pending and a GPS-triggered one arrives, both steps run; a failing passage log step cannot block a recount asked for alone.
- **Why:** every run re-read and re-split every stored GPS fix, and a Stay kind change, which only needs a recount, paid for all of it.
- **Rejected options:** making the stats incremental (it could drift for a few rows of savings); carrying the dirty time in the queue message (a lost or duplicated message would lose it); a restart with no context fix (the cleaner and the first speed depend on the GPS fix before).
- **Status:** Decided

<a id="decision-112"></a>

### 112. The time zone of a Leg or Stay comes from its position, is stored on it and is never judged again by a run.

*2026-12-12*

Open item #87. Supersedes the "one zone for the whole log" part of [#91](#decision-91) and [#108](#decision-108): the splitter's midnight test and the night counters no longer read `Nasha:Logbook:BoatTimeZone`.

- **From the position.** The splitter takes the zone at a Stay candidate's centre for the midnight test, and stores `StartTimeZone` and `EndTimeZone` (IANA ids) on every Leg (at its first and last position) and Stay (its centre, both the same). The lookup is the GeoTimeZone NuGet package (MIT, pinned 7.0.0), an offline lookup, behind `IPositionZones`.
- **Fallback.** `Nasha:Logbook:BoatTimeZone` is used by the splitter only when the lookup cannot answer. It stays the zone the site shows times in.
- **Stored once.** A run keeps the stored zones of a segment with an unchanged id, as it keeps the Owner's choices; a stored id this machine does not know counts as absent. Only `--rebuild` derives them again, so a package upgrade or a changed setting never changes a stored segment or a counter. A segment with no zone (the ones stored before this) is read with the zone derived from its position.
- **Nights** are local midnights between a Stay's stored start and end in its stored `StartTimeZone` (no separate nights field), by kind.
- **Never public, never in an API response.** A zone id is coarse location: it is on neither `PublicStay` nor `PublicPassageFeature`, and no response carries it (no OpenAPI or generated-client change).
- **Reserved for the country (open item #88).** The same schema change adds `StartCountry` and `EndCountry` (ISO 3166-1 alpha-2) to every segment. Nothing fills them: no lookup, package or counter change. They are stored, read tolerantly (anything but two upper-case letters is null), kept by an ordinary run and internal, like the zones.
- **Why:** the boat crosses zones, and one setting re-judged all history whenever it changed or any recount ran.
- **Rejected options:** a zone per vessel setting read at every recount (the problem); storing a nights count (derivable, and it could drift); showing the zone in the where-we-are views (not wanted).
- **Status:** Decided

<a id="decision-113"></a>

### 113. Two ways to run the passage log (Process positions and Rebuild), unprocessed derived from the data, the queue stops a margin before its budget, and late GPS fixes are loud.

*2026-12-12*

Open items #85, #86, #87 (follow-up round). Supersedes the "Full" run, the `DirtyFrom` and `InFlightFrom` fields and the restart margin of [#111](#decision-111); the rest of #111 stands. Detail: [GPS fix processing §3.5](../architecture/gps-fix-processing.md#35-the-two-ways-to-run-the-queue-budget-and-the-late-signal).

- **Two ways only.** Process positions (the queue, the button and `NashaApp tracking process` without `--rebuild`, one code path) processes what is unprocessed. Rebuild purges and recomputes everything, with the Owner-choice carry-over and its confirmation unchanged. A "full run that is not a rebuild" is removed: the list-all, compare and delete-what-is-not-produced pass, the `Source != Queue` rule and the old-request special case are gone.
- **Unprocessed is derived, not stored.** It is any GPS fix newer than the end of the newest stored segment. `DirtyFrom`, `InFlightFrom` and the merge-by-min write with its give-back after a failure are removed; the run record keeps `Requested`, `PositionsPending` and `StatsPending` (which steps are owed) and `LateGpsFixes` (a count).
- **Restart = the start of the current segment.** The current segment is the newest one, still being built; what is behind it is fixed. The previous segment's last GPS fix is only context for the cleaner and the first speed. No margin is kept as insurance: the equivalence gate (author cases plus 100 seeded random tracks, whole and chunked) shows Process positions equals a Rebuild on the same GPS fixes and rules. It assumes a bounded current segment; for a long passage a checkpoint inside the open segment will replace this restart (the same method, `FindRestartAsync`). A long open Stay restarts at its own start: a month at anchor is about 4,300 GPS fixes per run at a 10 minute interval.
- **Late GPS fixes** (older than the end of the newest segment) are never reprocessed silently: the ingest counts them, audits the count, the run record keeps it, the Process card shows it ("run Rebuild") and the import prints it. A Rebuild is the explicit, confirmed way, and clears the count it saw.
- **The queue time budget.** The loop works in chunks (each written before the next) and stops `Nasha:Tracking:Process:QueueStopMarginSeconds` (default 10) before the run budget. The queue requeues the rest (a throw on failure, so the queue retries and in the end poisons the message); the button stops and says to press again; the CLI loops by itself, each loop taking and releasing the lease, and a rebuild renews its lease because it cannot stop part way. The run budget's lowest value is now 15 seconds, so the margin always fits.
- **Why:** the earlier modes and the time stored on the run record were more state than the data already holds, a full run that is not a rebuild had no use, and a stopped queue run lost its owed work.
- **Rejected options:** keeping a margin in the restart (Navin: keep it simple; the gate decides); reprocessing late GPS fixes automatically (it would re-judge history without the Owner asking); a chunked rebuild (its carry-over data lives in one process and a crash would lose it).
- **Status:** Decided

<a id="decision-114"></a>

### 114. Nights on passage: a fourth night counter, the local midnights inside every stored Leg, live and public like the miles.

*2026-12-12*

Navin: the Atlantic and the Pacific are nights too, so the nights are counted on passage as well as at anchor, on a mooring and in a marina. Detail: [GPS fix processing §7.1](../architecture/gps-fix-processing.md#71-what-is-counted), [lifetime stats guide](../guides/lifetime-stats.md).

- **Definition.** For every stored Leg that starts at or after `Nasha:Stats:Since`, closed, open and hidden alike, the number of local midnights between its start and its end, in the Leg's stored `StartTimeZone` (`LegStaySplitter.LocalMidnightsBetween`, the Stay nights' own rule, so a daylight saving change and a skipped midnight behave alike). A Leg with no stored zone is read with the zone derived from its start position.
- **Approximate by design.** Through several zones the count is off by at most one night per zone change, and the ship's clocks are not modelled.
- **Where.** `NightsOnPassage` on `LifetimeStats`, in the stored record, `LifetimeCounters.All` (`nightsOnPassage`), the public stats response and the generated client, the stats audit entry (counter names only) and the `tracking stats` output. Its source label is `stored-legs-3`: the number after "legs" is the version of what the stored Legs are read for, and the miles and passages stay `stored-legs-2`. The public page does not show it yet (no component changed).
- **Exposure.** The same live, no-delay public exposure as the miles and the Stay nights that Navin accepted in decisions #98 and #108: it is a count, with no time or place. A record stored before the counter reads 0 until the next processing run or `tracking stats --apply` writes it.
- **Status:** Decided

<a id="decision-115"></a>

### 115. An open Leg keeps an internal checkpoint of its running totals at a settled GPS fix, so a long passage is not read again at every run.

*2026-12-12*

Navin crosses oceans: a 30 to 45 day open Leg is 6,500 to 32,000 GPS fixes. Detail: [GPS fix processing §3.6](../architecture/gps-fix-processing.md#36-the-checkpoint-in-an-open-leg). Replaces the "bounded open segment" assumption in [#113](#decision-113); the start-of-the-current-segment restart stays for everything else.

- **What and where.** `Segment.Checkpoint` (`SegmentCheckpoint`) on a Leg that ends at the end of the data (the open Leg, or the last Leg of a chunk): the time and position of a settled GPS fix, the splitter version it was built under and the additive totals through it. A closed segment keeps none. It is a field of the segment's own document, so both are written together.
- **Settled.** The latest GPS fix that is labelled moving with no stop pending, has no gap after it, is not the last, and is at least `MovingSpan` plus `Gap` older than the last. The margin Navin removed from the restart rule lives here: the restart rule reads from a fixed point and needs none, but a checkpoint must hold only final state, so nothing a later GPS fix can still relabel is baked into it.
- **Exact.** Carrying on adds to the stored totals in the order a Rebuild adds them; the gate (random tracks up to 45 days, 10 and 2 minute intervals, many steps) shows the stored result equals a Rebuild's after every step.
- **Rules change.** The checkpoint keeps the splitter version it was built under; a different one is ignored and the current Leg is judged afresh from its start, so a threshold change applies forward only. A checkpoint that is malformed, or whose GPS fix is not the first one read, is ignored the same way and never fails a run.
- **Open Leg only.** A Stay is not checkpointed: its candidate tests every new GPS fix against every earlier one, so a resumed Stay needs the whole set. A long open Stay restarts at its own start; a month at anchor is about 4,300 GPS fixes per run at a 10 minute interval, which Navin accepted for now.
- **Internal.** In no API response, public type, log line, audit entry or run summary; a Rebuild drops them and writes fresh ones.
- **Why:** re-reading 6,481 GPS fixes (45 days at 10 minutes) for three new ones is the cost to avoid; with the checkpoint a run reads 11.
- **Rejected options:** a checkpoint in a separate document (two writes could disagree after a crash); a checkpoint inside a Stay (not compact); settling at the newest GPS fix (a later gap or a confirmed stop can relabel it).
- **Status:** Decided

<a id="decision-116"></a>

### 116. A run restarts at the latest segment that began a moving span before the end of the stored data, because a boundary inside that span is provisional.

*2026-12-12*

Open item #94 (independent review 3). Supersedes the restart rule of [#113](#decision-113) ("the start of the current segment, no margin"); the rest of #113 and [#115](#decision-115) stand. Detail: [GPS fix processing §3.5](../architecture/gps-fix-processing.md#35-the-two-ways-to-run-the-queue-budget-and-the-late-signal).

- **The problem.** The splitter confirms a move or a stop only `MovingSpan` after its first GPS fix and then backdates the label to that first GPS fix. Until confirmed, the tail is stored as the other state, so a Stay ends and a Leg starts too late; when the confirming GPS fixes arrive, a Rebuild moves both back into the segment before the current one. The old restart began at the current segment and treated the one before as fixed, so the boundary stayed wrong and only a Rebuild repaired it. About 0.6% of random tracks differed from a Rebuild (one departure cut 7 to 10 GPS fixes in gave a Stay end and a Leg start 5 minutes late, a Leg id different from a Rebuild's, and so a hide choice keyed to another id).
- **The rule.** A run restarts at the start of the latest stored segment whose start is at or before (the end of the stored data minus `MovingSpan`), with the segment before it as context. A boundary older than `MovingSpan` has already resolved (a candidate that old was confirmed or cancelled), so the splitter's starting state there (stopped, no candidate) is exact; everything from the restart on is rebuilt and rewritten by the existing machinery. The same method serves the chunk loop (each chunk end is a stored end) and the open Leg's checkpoint, which is a further `Gap` older than the margin, so it is never inside the rewritten window.
- **A Stay that vanishes.** A gap judged after the last GPS fix can turn that GPS fix from stopped to moving (the splitter's gap rule relabels the GPS fix before the gap), so a Stay made of the last GPS fixes may stop being one and the Leg before it merges with what follows. A run whose rebuilt tail does not begin with a Stay at the restart, with a Leg before the restart, writes nothing and restarts one segment earlier. The same change makes a Leg that is closed from its checkpoint alone obey `MinLegGpsFixes` like any Leg (it was kept at 2 GPS fixes under a minimum of 4).
- **Owner choices.** A rewritten segment that changes its id (a Stay end or a Leg start moving back) keeps the choices the way any run does: a Stay keeps its flag and kind by id, then by overlap; a Leg over a hidden Leg's time is hidden (hidden wins), and the old id counts as a lost hidden Leg, as it does when a Rebuild changes an id.
- **Settings.** The rule depends only on `MovingSpan`. A Stay exists only inside a confirmed stop, and a stay point whose run has ended cannot change, so the Stay minimum (5 to 720 minutes, which can be below the moving span of 1 to 60) needs no validator rule; the tests run it below and above.
- **Cost.** In the normal case the restart is the current segment, as before. Within `MovingSpan` of a flip it is the segment before, so a Stay is read once more for the first minutes of a departure (a month at anchor, 4,300 GPS fixes at 10 minute intervals).
- **Why:** an incremental run must equal a Rebuild (decision #113's gate); a margin on the restart is the smallest change that makes the gate true for every cut.
- **Rejected options:** storing the candidate in the stored segment (a second state to keep in step); a settled Stay end (the same margin, spread over the splitter).
- **Status:** Decided

<a id="decision-117"></a>

### 117. Logbook search (P7) reads note text, matches every word across a project, its tasks and its notes, never reads Money, and returns every match.

*2026-12-12*

Navin's decisions of 2026-12-12 (backend only; the search box on the site comes later). Supersedes the last line of [#68](#decision-68), "No other code reads note text": search now does. Requirements: P7, A5. Detail: [architecture §8, Search](../architecture/architecture.md#search-p7-decision-117).

- **What is searched:** a project's title, description, blocked reason and category; a task's name and notes; a note's text and its link titles. Not photos, PDFs, file names, captions or link addresses, and not people's names. The ship's log (P6) has no stored type yet, so it is not searched; adding it later is one more source.
- **Money never:** a budget, a currency, a note's `cost` and the totals are never searched and never leave in a way a search could probe, for any role, because only Editor and Owner may see Money (decision #36): Editor and Crew get the same matches, and an answer is exactly the projects list's item with `money` null below Editor.
- **Match rule:** as the settings page search: trimmed, lowercased, split on whitespace, every word a substring, any order, no accent folding or fuzziness, no ranking. A project matches when every word is found somewhere in its combined text, tasks and notes (words may match in different places); `matchedIn` names the parts, never text.
- **Every match, no paging:** all matching projects, Completed and Cancelled included, latest update first with the id breaking ties. Only a sanity ceiling stops a runaway answer (`truncated` says so). Query length and word count are limited, and the route has its own rate limit (the values are in architecture §8).
- **How:** one read of the vessel's text and matching in memory, the same code for Cosmos, SQLite and in-memory stores. No query text ever reaches a database query, a log line, an audit entry or an error message.
- **Why:** at this boat's size (hundreds of projects, thousands of notes) it is the simplest thing that is certainly the same in every store; a `CONTAINS` query per word would scan the same documents and need its own Cosmos-only test.
- **Rejected options:** per-word Cosmos `CONTAINS` queries with an intersection in memory (more code, same scan, store-specific results); a search index now (more to run for a few thousand notes); searching Money so Editors can find "$400" (a probe for Crew-hidden data, and Money search was not asked for).
- **Status:** Decided

<a id="decision-118"></a>

### 118. Active development: a live passage-log run may be a few minutes off near a stop or start until a Rebuild; no restart margin, version guard or lease heartbeat; the checkpoint is an optimisation.

*2026-12-12*

Navin's decision of 2026-12-12 (open items #85 to #94 simplified). Supersedes the claim of [#113](#decision-113) that Process positions equals a Rebuild, the exactness of the checkpoint of [#115](#decision-115), the whole of [#116](#decision-116) (restart margin and step-back) and the version guard of [#110](#decision-110) (`SplitterVersions.IsAccepted`). Detail: [GPS fix processing §3.5 and §3.6](../architecture/gps-fix-processing.md#35-the-two-ways-to-run-the-queue-budget-and-the-late-signal).

- **Restart.** A run restarts at the start of the newest stored segment, with the one before it as context; with no segment stored it reads from the first GPS fix.
- **Known limit.** The hysteresis moves a stop or start label back once confirmed, so a live run whose data ends within `MovingSpan` of a flip can leave a Stay end and a Leg start a few minutes late (with another Leg id; the Owner's choices carry over as before). A Rebuild gives the correct result and is the repair.
- **Checkpoint.** An open Leg still keeps one, at a moving GPS fix at least `MovingSpan` older than the last; it is unused for a Stay and when the rules stamp differs. It is no exactness guarantee.
- **Deleted.** The version guard (the stamp stays on segments so the checkpoint can see a rules change), the restart margin, the step-back, the lease heartbeat (a Rebuild reads only what Cosmos holds and takes seconds to a minute; if it outlives `RunLease`, raise the setting), the equality proofs and soak, and the read tolerance for a malformed stored checkpoint or zone.
- **Data retention.** The planned archive's Cosmos TTL will be 90 days, so live processing must never need GPS fixes older than the TTL, and the TTL must exceed the longest passage (45 days) ([position data §4](../architecture/position-data.md#4-index-and-ttl)).
- **Why.** Active development: data is rebuilt after every major decision, so version skew, rollbacks, hand-edited documents and exactness proofs cost more code than they protect.
- **Rejected options:** keeping the margin and step-back (about 200 lines and a soak gate for a few minutes of error a Rebuild fixes); a daily or weekly recent-data rebuild (not needed yet).
- **Status:** Decided

<a id="decision-119"></a>

### 119. Days sailed: the distinct local calendar dates on which any Leg was underway, a fifth counter, API only.

*2026-12-12*

Navin's decision of 2026-12-12 (his option 1). Built like nights on passage ([#114](#decision-114)). Detail: [lifetime stats](../guides/lifetime-stats.md), [GPS fix processing §7.1](../architecture/gps-fix-processing.md#71-what-is-counted).

- **Definition.** For every stored Leg at or after `Nasha:Stats:Since` (closed, open and hidden), every local date from the date of its start to the date of its end inclusive, in the Leg's stored `StartTimeZone` (the fallback of nights on passage); the count of distinct dates (yyyy-MM-dd, compared as plain dates across zones). A one-night passage touches 2 dates, a 45-day passage 46; two Legs on one day count once.
- **Where.** `LifetimeCounters.DaysSailed` (`daysSailed`), source `stored-legs-4`, a new init property on `LifetimeStats` (an old record reads 0 until the next recount), the public stats response and its pending answer, the audit counter names, the `tracking stats` output. No site UI yet.
- **Rejected options:** counting only the days with a Leg's GPS fixes (needs the position log, which the stats step never reads).
- **Status:** Decided

<a id="decision-120"></a>

### 120. The country of a segment comes from Natural Earth polygons with a 22.2 km sea rule and is stored like the zone; countries visited counts the distinct stored countries.

*2026-12-12*

Navin's decision of 2026-12-12 (open item #88, the outcome of [Trial 7](../plan/trials.md#trial-7-place-names-from-our-own-map-tiles) question 5). Detail: [GPS fix processing §3.5](../architecture/gps-fix-processing.md#35-the-two-ways-to-run-the-queue-budget-and-the-late-signal) and [§7.1](../architecture/gps-fix-processing.md#71-what-is-counted), [lifetime stats](../guides/lifetime-stats.md).

- **The country.** `IPositionCountries.CountryAt(latitude, longitude)` gives an ISO 3166-1 alpha-2 code: the Natural Earth 10 m Admin 0 Countries polygon that contains the point; if none, the nearest polygon within 22.2 km (12 nautical miles, because anchorages are in the sea); otherwise null. A territory is its own country (Puerto Rico, the British Virgin Islands, Turks and Caicos). The splitter stores it in `StartCountry` and `EndCountry` the way it stores the zones (a Leg at its first and last position, a Stay at its centre) and `LegStaySplitter.RulesVersion` becomes 5. It stays internal: in no API response and never in the public answer.
- **The file.** One `countries-<yyyymmdd>.geojson` in the private `basemap` container (the newest, read with the managed identity), or `Nasha:Countries:File` on a local host; parsed once per process when the first segment is built. If it cannot be read the country is null, one warning is logged and the run succeeds. NetTopologySuite reads and indexes it.
- **The counter.** Countries visited is the number of distinct non-null stored countries over every stored Stay and the start and end of every stored Leg from `Nasha:Stats:Since` (open Leg and hidden segments included), source `stored-countries-1`. A segment with no stored country counts for nothing until a Rebuild fills it; nothing derives it for an old segment.
- **Rejected options:** map-tile place labels (they carry no ISO code), the time zone's country (a zone serves several), a hosted geocoder (a third party would see every position), counting countries a Leg only crosses (the polygons would have to be walked along the track).
- **Status:** Decided

<a id="decision-121"></a>

### 121. One private, git-ignored working folder, `<repo root>/.nasha-data/`; the local database moves to `.nasha-data/localdb/`.
- **Decided (Navin, 2026-12-13).** The repository is public, so everything private lives in one folder at its root that git ignores: the local SQLite file, raw payloads and media (`.nasha-data/localdb/`, replacing `.local/` from decision #48), the basemap and Natural Earth files (`.nasha-data/basemap/`, replacing `~/.nasha-data/basemap`), and settings exports (`.nasha-data/settings-<env>.json`). Relative defaults resolve under the repository root (`NashaDataFolder`), found by the folder with `global.json`.
- **The settings-export guard.** `settings export` and `import` still refuse any path inside the repository (decision #101) with one exception: a path whose typed form and real path (every link followed) are both under `<repo root>/.nasha-data/`, and where `.nasha-data` is not itself a link. A sibling such as `.nasha-data-x/`, `docs/`, a `..` climb, a link into or out of the folder, or a different letter case is still refused. The exception is safe only because `.gitignore` carries `.nasha-data/`; a test checks that line.
- **Git worktrees.** Each agent worktree has its own `.nasha-data/` and so its own database. The basemap and countries files are not shared unless `Nasha:Basemap:Directory` and `Nasha:Countries:File` (existing options) point at the main checkout; no new setting was added.
- **No migration code.** Navin moves the old files by hand; data is rebuilt at each major decision.
- **Supersedes** the `.local/` path in decision #48 and the `~/.nasha-data` locations named in the basemap and settings-export docs; the old bodies are unchanged.
- **Status:** Decided

<a id="decision-122"></a>

### 122. The settings export and import have no "inside the repository" path guard; the default folder is `<repo root>/.nasha-data/`.
- **Decided (Navin, 2026-12-13): "we do not want to plan for user stupidity with features like export guard".** `settings export` and `import` accept any path given with `--file`. The default stays `<repo root>/.nasha-data/settings-<env>.json`, git-ignored, and the export still prints that the file holds personal data.
- **Supersedes** the rule in decision #101 that the verbs refuse a file inside the repository (link resolution included), and the narrowed form of it in decision #121. Everything else in #101 and #121 stands: owner-only file mode, dry run unless `--apply`, `--confirm`, `--replace`, the audit, the prod sign-in.
- **Kept:** a test fails if `.gitignore` loses the `.nasha-data/` line.
- **Status:** Decided

<a id="decision-123"></a>

### 123. The CLI has no second confirmation: `--confirm`, `--replace` and `--yes` are removed, and `--apply` alone confirms.
- **Decided (Navin, 2026-12-13): drop the double confirm, remove replace and yes.** `settings set`, `settings reset`, `settings import` and `tracking process --rebuild` lose `--confirm`; `settings import` loses `--replace` (an import writes only the keys in the file); the `users` verbs lose `--yes` and their typed `yes` prompt.
- **What the dry run prints instead.** `settings set` and `reset` say when a change loosens an alarm or privacy setting; `settings import` marks each such line "loosens an alarm or privacy setting" and counts them; `tracking process --rebuild` prints the WARNING with the count of Owner-hidden Legs and Stays and Owner-set Stay kinds that would be lost. `--apply` then saves it. A file exported from another environment still prints its warning, and `--apply` goes ahead.
- **Kept.** `--env prod`, the typed `prod` and the owner sign-in (`ProductionGuard`); `users remove`'s typed exact email; the HTTP API's `confirm` flags and the Rebuild button's second confirmation (`ProcessRunRequest.ConfirmHiddenLoss`, `SettingsEdit.Confirm`), which the CLI now sets itself.
- **Supersedes** the `--confirm` and `--replace` rules in decisions #52, #53 and #101 and the typed `yes` in the users runbook; old bodies are unchanged.
- **Status:** Decided

<a id="decision-124"></a>

### 124. The Process positions and Rebuild buttons queue the work and answer 202; the queue handler is the only caller of `ProcessRunner` except the command line.
- **Decided (Navin, 2026-12-13): "both button presses, Process and Rebuild, should put a message on the queue and let the user know that it has been triggered; there is no need for the user to wait on the processing; the Rebuild should have the same warning as before."** `POST /api/tracking/process` checks the role, the `confirm` and the hidden-loss warning (`confirmHidden`) as before, records the request on the run record and sends ONE message, then answers 202 `queued`. It never runs the processing in the request.
- **The one rule.** `ProcessRequestHandler` is the only caller of `ProcessRunner.RunAsync`; the command line (`tracking process`, `tracking stats`) keeps running its own steps in process through `RunHandStepAsync`.
- **Where the request lives.** On the run record, not the message (which stays `{ vessel }`): `RebuildRequested`, `RebuildConfirmHidden` and `RequestedBy` beside `PositionsPending` and `StatsPending`. The handler's lock-taking write reads them, so a Rebuild runs as the pressing Owner with their answer to the S5 warning, and a failed Rebuild keeps the flag so the retry rebuilds again. A press while a run holds the lock queues and is put back by the handler; there is no 409 for a press.
- **The card** says "Triggered" and follows the run by reading `GET /api/tracking/process/last` about every 5 seconds (about 3 minutes at most).
- **Supersedes** the line of [#108](#decision-108) and [#113](#decision-113) that says the button runs the same service in the request and answers with the summary, and the "Busy while a run is live" answer of the button; old bodies are unchanged.
- **Status:** Decided

<a id="decision-125"></a>

### 125. A button press sends its own message at once; a failed Rebuild is aborted (no retry, alert at once) and shown once to the Owner, then acknowledged.
- **Decided (Navin, 2026-12-13).** (a) A Process or Rebuild press must run at once, so it sends its OWN queue message even when the delayed batching message is waiting; a `PressRequested` flag on the run record keeps two quick presses to one press message (their flags merge). New GPS fixes still batch behind the delay. The press message and the delayed one never do the work twice: the lock and the flags decide, and the second finds nothing owed.
- (b) A failed Rebuild is **aborted, not left owed**. The run clears `RebuildRequested` when it ends, finished or not, and records `RebuildFailure` (short plain message, who asked, when). The handler raises the `ProcessRequestPoisoned` alert line at once and returns normally, which deletes the message, so the queue does **no** retry of the Rebuild; if the runner throws instead, the request is already cleared and the queue's retries run an incremental run. A stale request can never rebuild on the next GPS fix.
- The Process card shows the failure as an error, in words that promise nothing about what was left (after a purge the passages may be incomplete), then calls `POST /api/tracking/process/failure/acknowledge` (Owner only, role first, matching the failure's time). `GET last` never writes; once acknowledged no browser shows it again.
- **Supersedes** the lines of [#124](#decision-124) that say the Rebuild flag stays set after a failure so the retry rebuilds again, and that a press sends no message when one is queued; old bodies are unchanged.
- **Status:** Decided

<a id="decision-126"></a>

### 126. A Leg starts at the previous Stay's last GPS fix and ends at the next Stay's first: the boundary GPS fix is in two segments (splitter rules version 7).
- **Decided (Navin, 2026-12-13, after reading the code).** Until now every accepted GPS fix was in exactly one Segment, so the step between a Stay's last GPS fix and the Leg's first was in no segment: its distance, time and map line were missing, and the Leg began one GPS fix after the real departure. A Leg that follows a Stay now starts at the Stay's last GPS fix, and a Leg that is followed by a Stay ends at that Stay's first, so that one GPS fix is in two adjacent segments. The Stay itself never changes (its count, centre, radius, first and last are what `MarkStays` decided).
- **Only inside the gap setting.** A boundary GPS fix is shared only when the time between the two GPS fixes either side of it is not longer than the gap setting; across a longer gap nothing is shared, because the boat may have sat still with the tracker off. The first Leg of a window and a Leg after a dropped Leg have nothing to share. A dropped short Leg is judged on its own GPS fixes (the minimum is unchanged) and its neighbouring Stays share nothing.
- **The numbers.** The Leg's start and end time, position, zone and country come from the shared GPS fixes; its distance includes the departure and arrival steps, and both count as moving time; its `GpsFixes` counts every GPS fix in its range. Miles grow by those two steps per Leg; passages and nights are unchanged in meaning, so the stats source names stay. The public line of a Leg is its cleaned GPS fixes from start to end, so it now includes the Stay's last GPS fix; Stays are published as their own item under the same delay, hold-back and zone rules, and the Leg line goes through the zone trimmer, so no privacy rule changes.
- **Rules version 7.** Stored segments are rebuilt (pre-production, no migration). A Leg's id is made from its start, so it changes; an Owner-hidden Leg stays hidden by the overlap rule (Leg against Leg).
- **Supersedes** the sentence "every accepted GPS fix is in exactly one Segment, except the GPS fixes of dropped short Legs" and "the step between two Segments belongs to neither" in [GPS fix processing §5.3](../architecture/gps-fix-processing.md#53-the-splitter-legstaysplitter); old bodies are unchanged.
- **Status:** Decided

<a id="decision-127"></a>

### 127. There is no splitter version: a rule change is applied by a Rebuild.
- **Decided (Navin, 2026-12-13): "there should be no reason to track the rules version anywhere in the code."** Pre-production, the data is rebuilt after every rule change, so nothing needs to tell which rules built a segment.
- **Removed.** `LegStaySplitter.RulesVersion`, `SplitRules.SplitterVersion`, `SegmentOptions.ThresholdVersion` and `StayKindDetector.Version` (they were used for nothing but that string), `Segment.SplitterVersion` and its checks in `ISegmentStore` and `CosmosSegmentStore`, `SegmentCheckpoint.Rules` and the checkpoint test in `PassageLogProcessor` and the splitter (an open Leg's checkpoint is used whenever its time and position fit the first accepted GPS fix), `SegmentResponse.splitterVersion` in the API, `SegmentsRun.SplitterVersion` and the CLI line "Splitter version:".
- **Kept.** A checkpoint that does not match the GPS fixes is still refused (`ResumeRejected`); that is a data check, not a version check.
- **Supersedes** the version-stamp parts of [#110](#decision-110) (the stamp stays on every segment as information) and [#118](#decision-118) (the checkpoint is ignored for another rules version), and the line of [#126](#decision-126) that bumps the rules version to 7: there is no version to bump, and the shared boundary GPS fix of #126 is applied by the next Rebuild. Old bodies are unchanged.
- **Status:** Decided

<a id="decision-128"></a>

### 128. The Functions timeout is 10 minutes, and one Process run may use up to 9.
- **Decided (Navin, 2026-12-13, open item #108 option (a): "lets start by increasing our function timeout").** `Webs/NashaFn/host.json` `functionTimeout` goes from 60 s to `00:10:00`: a fixed bound (never -1), well under the 60 minute scale-in grace, with room for a Rebuild. It is app-wide because the isolated worker has no per-function timeout; HTTP functions are still cut at 230 s by the load balancer.
- **Process settings follow.** The run budget range is 15 to 540 seconds, default 240; the run lease default is 12 minutes; start-up validation refuses a lease that is not longer than the budget plus the stop margin. The values are owned by the [settings reference](../guides/settings-reference.md).
- **Not changed.** The chunk and requeue design, `maxDequeueCount` 3, the Rebuild (still one pass that cannot stop part way; chunking it is the rest of #108).
- **Supersedes** the 60 s function timeout part (point 2) of [#70](#decision-70) and the "Functions timeout 60 s" line of the budget text; the Cosmos limits of #70 stay; old bodies are unchanged.
- **Status:** Decided

<a id="decision-129"></a>

### 129. A sat-still gap belongs to the Stay: the Stay's time runs to the first GPS fix after the gap.
- **Decided (Navin, 2026-12-13): "make the fix".** Since the gap fix of [#126](#decision-126)/[#127](#decision-127) era the GPS fix after a gap is judged on its own speed, so a tracker that sends one arrival report and one departure report with hours of silence between left a one-GPS-fix stop with no duration: the Stay test failed and three real Stays vanished (their Legs merged).
- **Rule.** When a stopped stretch ends at a gap longer than the gap setting whose average speed is not above the moving speed, the Stay candidate lasts until the first GPS fix after the gap (the usual "leaving time" of stay point detection). That time is used for the stay-minutes test, the midnight test and the Stay's `End`. The GPS fix is **not a member** (it keeps being judged on its own speed and starts the Leg), so members, count, centre, radius and `EndPosition` are unchanged, and nothing is shared at that boundary. Under-way gaps, diameter breaks, ordinary movement and the end of the data are unchanged.
- **Applied** by the next Rebuild (no version, [#127](#decision-127)).
- **Status:** Decided

<a id="decision-130"></a>

### 130. GeoNames replaces Natural Earth for a segment's country and place name.
- **Decided (Navin, 2026-12-13, open item #90).** A segment's country and place name will come from the GeoNames `allCountries` dump instead of Natural Earth. The index is built by library code started by a queue message in Azure. The index format is decided in a later entry. Natural Earth (`Libs/NashaLib/Tracking/Countries/`) is removed when the splitter switches over.
- **Done so far.** The place kind table, the row rules and the distance function are in `Libs/NashaLib/Mapping/GeoNames/Domain/` ([Place index](../guides/place-index.md)).
- **Status:** Decided

<a id="decision-131"></a>

### 131. The country of a segment is the country of the nearest GeoNames place within 3 km, else within 12 nautical miles, read by range from the GeoNames PMTiles file.
- **Decided (Navin, 2026-12-14, open items #90 and #111).** The country of a Stay (at its centre) or of a Leg end is the ISO 3166-1 alpha-2 country of the **nearest GeoNames place that has a country**, within 3,000 m; if there is none, within 22,224 m (12 nautical miles); otherwise null (open ocean). Places that GeoNames gives no country (mostly undersea) are skipped. The file is `allCountries.pmtiles` (vector tiles, zoom 11, layer `places`, built from `allCountries.zip`; [Place index](../guides/place-index.md)), read by byte range: the newest `geonames-<yyyymmdd>.pmtiles` in the private `basemap` container with the host's managed identity, or `Nasha:Places:File` on a local host. The counter only needs the code; no country name is stored.
- **What changes from [#120](#decision-120).** The source (GeoNames places, not Natural Earth polygons) and the rule (nearest place, two radii, not point-in-polygon then 22.2 km). Stored and not changed: `StartCountry` and `EndCountry` on the segment, the internal-only rule, the counter and its source `stored-countries-1`, "an ordinary run keeps a stored country, a Leg's end country moves with its end, only a Rebuild derives them again", and a file that cannot be read gives null with one warning.
- **Where it runs.** The splitter stays pure and no longer looks a country up; `PassageLogProcessor` sets `StartCountry` and `EndCountry` after the split, async (the rule is async all the way down), a Stay at its centre and a Leg at its start and end.
- **Reader.** `PmTilesReader` and `MvtPointReader` in `Libs/NashaLib/Mapping/GeoNames/` are our own (about 300 lines): no maintained package reads a private blob by range with the host's identity and decodes one layer without bringing NetTopologySuite and protobuf-net 2.4.0. NetTopologySuite and NetTopologySuite.IO.GeoJSON4STJ are removed (nothing else used them).
- **Status:** Decided

<a id="decision-132"></a>

### 132. The basemap and GeoNames files are chosen by the Owner from the dated files in the container; there is no fallback.
- **Decided (Navin, 2026-12-14).** The Owner chooses the map file (`Nasha:Basemap:TilesFile`, "Basemap file in use") from the files named `maptiles-<yyyymmdd>.pmtiles`, and the GeoNames places file (`Nasha:Places:GeoNamesFile`, "GeoNames file in use") from the files named `geonames-<yyyymmdd>.pmtiles`, both at the root of the private `basemap` container (eight digits, not a checked date; one shared pattern in `DatedFiles`). A name that does not match is refused on save, and a stored one that no longer matches is refused when read.
- **No fallback, no guess.** `current.json` is removed, Azure has no default file (`tiles.pmtiles` is Local only, where the host serves the local folder) and nothing is chosen automatically, even with one file in the container. With no valid choice the token call answers 404 with a plain message and logs one warning per cache lifetime, the map shows "The map is not set up yet.", the country lookup answers null for every point with one warning (Process and Rebuild carry on), and the Owner's row shows a warning in the same words. The listing of the container is cached for 5 minutes (`BasemapApi.ListingCacheLifetime`) so no request makes a call to storage.
- **Removed.** The "Refresh basemap" action row (it did nothing), the `current.json` read, its cache and its tests. The host-start warm-up stays for both files: the map one reads the chosen file, checks the listing and signs the first token; the GeoNames one reads the chosen file's header and root directory in the background.
- **Settings page.** The unit text of a number (minutes, hours) moves under the number box, centred, so the minus, number and plus keep one line on a phone.
- **Status:** Decided
