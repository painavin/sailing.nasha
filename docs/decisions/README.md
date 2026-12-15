# Decision log

> Status: live. **Add new decisions at the bottom.** Never edit an old decision. If it changes, add a new entry and mark the old one **Superseded by #N**.
> A decision big enough to need more than a few lines gets its own file, `NNNN-short-title.md`, linked from its entry here.

| # | Date | Decision | Status |
|---|---|---|---|
| 1 | 2026-12-06 | [Visual identity comes from page 4 of Shannon's concept PDF.](#decision-1) | Accepted |
| 2 | 2026-12-06 | [Hosted on Azure](#decision-2) | Accepted |
| 3 | 2026-12-06 | [No IoT Hub.](#decision-3) | Accepted |
| 4 | 2026-12-06 | [All connections start from the boat, and nothing on the boat accepts connections from the internet](#decision-4) | Accepted |
| 5 | 2026-12-06 | [Pushover for alarms and for Navin's and Shannon's routine updates.](#decision-5) | Accepted |
| 6 | 2026-12-06 | [Two independent alarm paths: the boat may alert phones directly, and the server raises the alarms only it can see, such as "boat gone silent"](#decision-6) | Accepted |
| 7 | 2026-12-06 | [Public location shown as regions](#decision-7) | Accepted |
| 9 | 2026-12-06 | [Named-storm watch](#decision-9) | Accepted |
| 10 | 2026-12-07 | [No blog comments at launch](#decision-10) | Accepted |
| 11 | 2026-12-07 | [YouTube Live for Public camera streams.](#decision-11) | Accepted |
| 12 | 2026-12-07 | [Domain is sailingnasha.com, which is in `sub-paid` with Azure DNS.](#decision-12) | Accepted |
| 13 | 2026-12-07 | [All resources go in `sub-free`.](#decision-13) | Accepted |
| 14 | 2026-12-07 | [Docs live in `docs/` with an index (`docs/README.md`), folders by type, and this decision log](#decision-14) | Accepted |
| 15 | 2026-12-07 | [Keep the spending limit on `sub-free`.](#decision-15) | Accepted |
| 16 | 2026-12-07 | [MCP connectors:](#decision-16) | Accepted |
| 17 | 2026-12-07 | [Node.js 24 LTS for the front end, build tools and any Node code](#decision-17) | Accepted |
| 18 | 2026-12-07 | [Astro with React islands for the front end, built as static pages and rebuilt when something is published](#decision-18) | Accepted |
| 19 | 2026-12-07 | [Back end in C# on .NET 11](#decision-19) | Accepted |
| 20 | 2026-12-07 | [Repo structure follows `paisa`:](#decision-20) | Accepted |
| 21 | 2026-12-07 | [`<Nullable>enable</Nullable>`](#decision-21) | Accepted |
| 22 | 2026-12-07 | [Commit directly to `main` until the code matures.](#decision-22) | Accepted |
| 23 | 2026-12-07 | [Phase order: logbook before the boat link and alarms.](#decision-23) | Accepted |
| 25 | 2026-12-07 | [The website supports both light and dark themes on every page.](#decision-25) | Accepted |
| 26 | 2026-12-07 | [Production only, no test environment in Azure for now.](#decision-26) | Accepted |
| 27 | 2026-12-07 | [NashaApp parses its command line with `System.CommandLine`: nested verbs (`device issue`, `job run <name>`), generated help, tab completion, `@file.rsp` response files, and a `CancellationToken` for every verb's action.](#decision-27) | Accepted |
| 28 | 2026-12-07 | [Everything stays in `sub-free`. The subscription question is closed.](#decision-28) | Accepted |
| 29 | 2026-12-07 | [One resource group, `svnasha-rg`, in `sub-free` for all SV Nasha resources; names follow `svnasha-<type>` and storage is `svnashastorage` (no hyphens allowed).](#decision-29) | Accepted |
| 30 | 2026-12-07 | [Scale assumption: a small personal site, a few visitors a day, for its whole life.](#decision-30) | Accepted |
| 31 | 2026-12-07 | [Phase 1 (public face) runs in parallel with the end of Phase 0.](#decision-31) | Accepted |
| 32 | 2026-12-07 | [The boat authenticates with OAuth 2.0 client credentials (Entra ID), not mutual TLS.](#decision-32) | Accepted |
| 33 | 2026-12-07 | [Sign-in and roles.](#decision-33) | Accepted |
| 34 | 2026-12-07 | [No second sign-in factor.](#decision-34) | Accepted |
| 35 | 2026-12-07 | [Roles are Entra app roles](#decision-35) | Accepted |
| 36 | 2026-12-07 | [Visibility is by area and role, not per item.](#decision-36) | Accepted |
| 37 | 2026-12-07 | [Project tracking comes next, before publishing.](#decision-37) | Accepted |
| 38 | 2026-12-07 | [The audit log is write-once blob storage, not a Cosmos container.](#decision-38) | Accepted |
| 39 | 2026-12-08 | [A project held up by anything is "Blocked", with a reason.](#decision-39) | Accepted |
| 40 | 2026-12-08 | [Project notes are a dated log of entries, not one text box.](#decision-40) | Accepted |
| 41 | 2026-12-08 | [Designs approved for the build.](#decision-41) | Accepted |
| 43 | 2026-12-08 | [The logbook's people list is built from sign-ins, not read from Entra.](#decision-43) | Accepted |
| 45 | 2026-12-08 | [The Our Story cards show a full sentence per language, in the order Slavic, Hindi and Sanskrit, Persian, Arabic.](#decision-45) | Accepted |
| 46 | 2026-12-09 | [The logbook landing page is one list pane with seven count tiles, paged by the server with exact totals and an opaque cursor.](#decision-46) | Accepted |
| 47 | 2026-12-09 | [Logs may carry the signed-in person's name, email and object id.](#decision-47) | Accepted |
| 48 | 2026-12-09 | [Local can keep its data in a SQLite file.](#decision-48) | Accepted |
| 49 | 2026-12-09 | [A project has an owner, new projects and tasks default to the signed-in person, and a task's mark is a checkbox.](#decision-49) | Accepted |
| 50 | 2026-12-09 | [Cached roles only decide which tabs are drawn; the server enforces access.](#decision-50) | Accepted |
| 51 | 2026-12-09 | [The logbook's HTML may be revalidated instead of never stored, and the logbook remembers its list in the tab.](#decision-51) | Accepted |
| 52 | 2026-12-09 | [A note can carry a cost, an edit changes the text and the cost, and what a project spent is the sum of its notes' costs, computed on read.](#decision-52) | Accepted |
| 54 | 2026-12-09 | [Testing is not a project status, `InProgress` is called `Active`, and every store reads a stored status strictly.](#decision-54) | Accepted |
| 55 | 2026-12-09 | [People are managed by `NashaApp users`, not by a script: it uses the Owner's own `az` login and a thin typed Graph client.](#decision-55) | Accepted |
| 57 | 2026-12-09 | [A project note can carry web links; they are https only, never fetched by the server, and YouTube plays only after a click.](#decision-57) | Accepted |
| 58 | 2026-12-09 | [Photos and PDFs on project notes: the browser shrinks photos, the server stores only that file, the separate capture data (where and when a photo was taken) is for Owner and Editors only, and a note holds up to 1000 attachments.](#decision-58) | Accepted |
| 60 | 2026-12-09 | [Note attachments in the site: one Attach control, photos shrunk in the browser, one upload at a time, photo grid below the text, autolinked https addresses.](#decision-60) | Accepted |
| 61 | 2026-12-09 | [Guest is the effective role of anyone signed in with no app role; the person ashore keeping an eye out for the boat holds the role `Lookout`; "assignment required" is turned off after the code is live.](#decision-61) | Accepted |
| 62 | 2026-12-09 | [One human with two sign-in identities is merged by a command, `NashaApp logbook reassign-person`, not automatically.](#decision-62) | Accepted |
| 63 | 2026-12-09 | [Retention and erasure of people: names and emails are kept so history stays correct; "former" marks who left; erasure is an explicit Owner command that keeps ids and assignments.](#decision-63) | Accepted |
| 64 | 2026-12-09 | [`NashaApp` prints email addresses and display names in full; API responses and audit entries stay email-free.](#decision-64) | Accepted |
| 65 | 2026-12-09 | [A signed-in Guest lands on the home page after sign-in; the account page stays reachable from the menu.](#decision-65) | Accepted |
| 66 | 2026-12-09 | [`NashaApp users remove` also retires the person in the logbook, in the same run, after the Entra account is deleted.](#decision-66) | Accepted |
| 67 | 2026-12-09 | [The CSP allows our own media container for uploads and previews.](#decision-67) | Accepted |
| 68 | 2026-12-09 | [A project note's text may be empty when the note has an attachment.](#decision-68) | Accepted |
| 69 | 2026-12-09 | [The footer health badge keeps the Functions HTTP instance warm: it re-checks `/api/health` periodically from the browser.](#decision-69) | Accepted |
| 70 | 2026-12-10 | [Logbook reads time out and retry once on the site; the server states its own timeouts.](#decision-70) | Accepted |
| 71 | 2026-12-09 | [Every API call is timed, and Cosmos and Blob calls are recorded as Application Insights dependencies.](#decision-71) | Accepted |
| 72 | 2026-12-10 | [Media files that no note owns are found and removed by `NashaApp logbook clean-orphans`, run by Navin, not by a timer.](#decision-72) | Accepted |
| 73 | 2026-12-09 | [Failures can be diagnosed from the logs: a trace reference in every error, structured server lines, and a first-party endpoint the browser reports its own failures to.](#decision-73) | Accepted |
| 74 | 2026-12-09 | [`NashaApp logbook verify` check 7 does not treat a Complete project with no `completedDate` as a problem.](#decision-74) | Accepted |
| 75 | 2026-12-10 | [Logbook note photos keep their EXIF, GPS included, when uploaded; every other photo path strips it.](#decision-75) | Accepted |
| 76 | 2026-12-09 | [`logbook reassign-person --merge` removes the old person record when one human merges two of their own sign-ins; it is the one exception to #63's "person records are never deleted".](#decision-76) | Accepted |
| 77 | 2026-12-09 | [The header shows the signed-in account as soon as `/.auth/me` answers, times out its two calls at 10 s, and never flashes "Sign in" at a returning signed-in visitor.](#decision-77) | Accepted |
| 78 | 2026-12-10 | [A page load keeps its concurrent /api calls to 3 or fewer.](#decision-78) | Accepted |
| 79 | 2026-12-10 | [The header remembers the signed-in person's display name and initial, and draws a same-size placeholder chip at first paint.](#decision-79) | Accepted |
| 80 | 2026-12-10 | [Anchor watch runs on the boat. The server shows its state and, later, runs its own independent check that also alerts the phones, labelled as from the server.](#decision-80) | Accepted |
| 82 | 2026-12-10 | [Position fixes go in the Cosmos `telemetry` container with a deterministic id, a hierarchical partition by the fix's own UTC day, a trimmed index, no TTL, and nothing about the device.](#decision-82) | Accepted |
| 83 | 2026-12-10 | [Every stored date is UTC epoch milliseconds (a JSON integer, int64) and readers accept nothing else; the API stays ISO; `migrate-dates` is the repair tool.](#decision-83) | Accepted |
| 84 | 2026-12-10 | [One ingest core for every position door; raw payloads are content-addressed, compressed and write-once; dedupe, validation and audit live only in the core.](#decision-84) | Accepted |
| 85 | 2026-12-10 | [Code is organised by feature, not by technical layer: one folder per feature (`Logbook/`, `Tracking/`, `People/`, `Boat/`) and `Common/` for what several share, with a fixed sub-folder vocabulary (`Domain/`, `Storage/`, `Sources/<System>/`, `Commands/`, and other folders only when needed); the same feature names in every project, test folder and doc.](#decision-85) | Accepted |
| 86 | 2026-12-10 | [Maps use MapLibre GL JS behind one narrow `TrackMap` interface; the basemap is OpenStreetMap data as PMTiles (Protomaps build) in a private blob container, read with short-lived read-only tokens from NashaApi; first region Florida and the Bahamas; the public delay after departure is a setting; every past passage is public by default until the Owner hides it.](#decision-86) | Decided |
| 87 | 2026-12-10 | [Lifetime stats are computed on the server, stored as one derived `lifetime-stats:<vessel>` document in the `logbook` container, served by the anonymous `GET /api/stats/lifetime` and fetched in the browser.](#decision-87) | Decided |
| 88 | 2026-12-10 | [Owner settings live in the `logbook` Cosmos container, one document per area (`type: "setting"`), saved immediately per row, validated by the existing options validators, audited and ETag-checked; the admin page shows every setting we have thought of, wired or not; the basemap and GeoNames file names are settings in this store.](#decision-88) | Decided |
| 90 | 2026-12-10 | [The Lookout sees location as Crew does, in real time and always.](#decision-90) | Decided |
| 91 | 2026-12-10 | [A Stay needs a local midnight; a silent gap never ends a segment; the stay limit is a diameter; every threshold is a setting.](#decision-91) | Decided |
| 92 | 2026-12-10 | [Positions are processed when new fixes arrive, not on a timer: the ingest door asks for a run, a delayed queue message starts it.](#decision-92) | Decided |
| 94 | 2026-12-11 | [Location privacy is best effort: the boat's AIS is public, so the public passages use one simple zone rule.](#decision-94) | Decided |
| 95 | 2026-12-11 | [One shared per-client rate limiter for every anonymous or signed-in route that needs one; the client address is the last forwarded entry.](#decision-95) | Decided |
| 96 | 2026-12-11 | [Only the Owner can press Process positions or ask for a rebuild.](#decision-96) | Decided |
| 97 | 2026-12-11 | [The site's own pages may ask the browser for its location; only the new-zone map does.](#decision-97) | Decided |
| 98 | 2026-12-11 | [The public delay is in minutes and 0 switches the public privacy rules off; the lifetime stats are live.](#decision-98) | Decided |
| 99 | 2026-12-11 | [The lifetime Passages counter counts Legs: a passage is one Leg.](#decision-99) | Decided |
| 100 | 2026-12-11 | [The Owner can hide a single passage from the public; the choice is a field on the Leg, carried over a rebuild by Leg id.](#decision-100) | Decided |
| 101 | 2026-12-11 | [Settings can be exported to and imported from a JSON file by the CLI; import is a dry run with a diff, validates everything first, and writes only the keys in the file.](#decision-101) | Decided |
| 102 | 2026-12-11 | [The season timelapse is a card on the stats page: one calendar year, played from two role-picked endpoints.](#decision-102) | Decided |
| 103 | 2026-12-11 | [Public passages are computed at request time from the stored Legs by the same builder, through one narrow source; there is no stored public record, stamp or processing step for them.](#decision-103) | Decided |
| 104 | 2026-12-11 | [Public site values are served by one allow-listed anonymous read and cached on the client (stale-while-revalidate).](#decision-104) | Decided |
| 105 | 2026-12-11 | [Alarms go out by Pushover with a key per person from the URL-based subscription; the application token is a secret in Key Vault (a local table in development), written through a custom set-secret-only role; the Owner can send a test alarm.](#decision-105) | Decided |
| 107 | 2026-12-12 | [Public Stays go through the Leg rules, in the same order; each Stay has a kind (Anchor, Mooring, Marina) that is public, and its own eye.](#decision-107) | Decided |
| 108 | 2026-12-12 | [The night counters count the stored Stays by kind, live, like the miles.](#decision-108) | Decided |
| 109 | 2026-12-12 | [The crew and public Where we are views share one set of components and differ only by the data they get and the role signed in.](#decision-109) | Decided |
| 112 | 2026-12-12 | [The time zone of a Leg or Stay comes from its position, is stored on it and is never judged again by a run.](#decision-112) | Decided |
| 114 | 2026-12-12 | [Nights on passage: a fourth night counter, the local midnights inside every stored Leg, live and public like the miles.](#decision-114) | Decided |
| 117 | 2026-12-12 | [Logbook search (P7) reads note text, matches every word across a project, its tasks and its notes, never reads Money, and returns every match.](#decision-117) | Decided |
| 118 | 2026-12-12 | [Passage log runs: two ways (Process positions and Rebuild), the unprocessed GPS fixes derived from the data, a restart at the newest segment, and a live run that may be a few minutes off near a stop or start until a Rebuild.](#decision-118) | Decided |
| 119 | 2026-12-12 | [Days sailed: the distinct local calendar dates on which any Leg was underway, a fifth counter, API only.](#decision-119) | Decided |
| 121 | 2026-12-13 | [One private, git-ignored working folder, `<repo root>/.nasha-data/`; the local database lives in `.nasha-data/localdb/`.](#decision-121) | Decided |
| 123 | 2026-12-13 | [The CLI has no second confirmation: `--apply` alone confirms, and there is no `--confirm`, `--replace` or `--yes`.](#decision-123) | Decided |
| 125 | 2026-12-13 | [The Process positions and Rebuild buttons queue the work and answer 202; a press sends its own message at once; a failed Rebuild is aborted (no retry, alert at once) and shown once to the Owner, then acknowledged.](#decision-125) | Decided |
| 126 | 2026-12-13 | [A Leg starts at the previous Stay's last GPS fix and ends at the next Stay's first: the boundary GPS fix is in two segments (splitter rules version 7).](#decision-126) | Decided |
| 128 | 2026-12-13 | [The Functions timeout is 10 minutes, and one Process run may use up to 9.](#decision-128) | Decided |
| 129 | 2026-12-13 | [A sat-still gap belongs to the Stay: the Stay's time runs to the first GPS fix after the gap.](#decision-129) | Decided |
| 131 | 2026-12-14 | [The country of a segment is the country of the nearest GeoNames place within 3 km, else within 12 nautical miles, read by range from the GeoNames PMTiles file; countries visited counts the distinct stored countries.](#decision-131) | Decided |
| 132 | 2026-12-14 | [The basemap and GeoNames files are chosen by the Owner from the dated files in the container; there is no fallback.](#decision-132) | Decided |
| 133 | 2026-12-14 | [A Stay's country and place name are derived from the GeoNames file and stored on Stays only; the place is public with the Stay, the region text is computed from the last public GPS fix; the map layers (GeoNames places, Seamap seamarks) are display switches chosen by the Owner.](#decision-133) | Decided |
| 134 | 2026-12-14 | [A Leg is titled from the places of the Stays around it, derived when read; the public title is built on the server from public Stays only.](#decision-134) | Decided |
| 135 | 2026-12-14 | [Points and headlands are a place kind: `point` (T.PT, T.PTS, T.CAPE), ranked after island and before town, 3,000 m.](#decision-135) | Decided |
| 136 | 2026-12-14 | [A fourth Stay kind, Laid up, is detected from the Stay's nights, hidden until the Owner shows it, and counts in no night counter.](#decision-136) | Decided |
| 137 | 2026-12-14 | [No rule, detector, formula or source version is tracked anywhere; after a change that destabilises derived data a Rebuild is always run.](#decision-137) | Decided |
| 138 | 2026-12-14 | [The cruising region is an Owner setting served by the public site answer; the Where we are heading uses the computed region of the last public GPS fix.](#decision-138) | Decided |
| 139 | 2026-12-15 | [The boat time zone is derived from the last GPS fix a process run handled and stored by the system, not set by the Owner.](#decision-139) | Decided |
| 140 | 2026-12-15 | [svnasha.com serves the same site from the same static web app, with no redirect; the canonical host stays www.sailingnasha.com.](#decision-140) | Decided |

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

Static Web Apps (Standard), Functions (Flex Consumption), Cosmos DB (free tier), Blob Storage, Key Vault, Bicep, GitHub Actions.

- **Why:** Low cost; Navin's preference for Azure
- **Rejected options:** —

- **Status:** Accepted

<a id="decision-3"></a>

### 3. No IoT Hub.

*2026-12-06*

The boat checks in with **HTTPS every few seconds**, authenticated with an Entra token (decision #32), and commands come back in the reply.

- **Why:** The boat side will do whatever the server requires, so judge only on server simplicity and cost. Saves about $25/month.
- **Rejected options:** IoT Hub, our own MQTT broker, Event Grid MQTT

- **Status:** Accepted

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
- **Status:** Accepted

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
Project tracking, the first logbook slice, comes before publishing (decision #37).
**Until live boat data arrives, screens use placeholder values**, labelled "Sample data", from a single source that never feeds alarms, maintenance due dates or exports.

- **Why:** Navin wants projects and maintenance tracked early, and the screens built before the boat link exists. Until Phase 5 the boat's own alarms on board are the only alarm path.
- **Rejected options:** Alarms before the logbook. Hiding boat-data screens until real data exists.
- **Status:** Accepted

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
The separate test setup of Q12 waits until a test environment is wanted.

- **Why:** Navin's choice: the code is young, and a second set of resources isn't worth it yet
- **Rejected options:** A test environment from the start
- **Status:** Accepted

<a id="decision-27"></a>

### 27. NashaApp parses its command line with `System.CommandLine`: nested verbs (`device issue`, `job run <name>`), generated help, tab completion, `@file.rsp` response files, and a `CancellationToken` for every verb's action.

*2026-12-07*

Verb classes live in `NashaLib/Commands` and are created through DI.
The `--env` production safeguard stays in force for every verb.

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

### 29. One resource group, `svnasha-rg`, in `sub-free` for all SV Nasha resources; names follow `svnasha-<type>` and storage is `svnashastorage` (no hyphens allowed).

*2026-12-07*

The static web app is **`svnasha-swa`**, the Functions app **`svnasha-fn`**; the full list is in [tech-stack §6](../architecture/tech-stack.md#6-azure-layout).
The domain and its DNS stay in `sub-paid` (decision #13).
**Navin confirms before any Azure resource is created.**

- **Why:** Navin's choice
- **Rejected options:** Separate groups for production, test and spikes; `<type>-sailing-nasha` names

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
NashaApi validates the token with Microsoft.IdentityModel's `JsonWebTokenHandler` and the tenant's OpenID Connect metadata (`BoatTokenValidator`): issuer, audience, expiry, the `Boat.CheckIn` role and an allowed client id.

Revoking a device = removing its credential or client id.
Check-ins come every few seconds with commands in the reply (decision #3); requirements T3 and T9 follow this decision.

- **Why:** Navin: use standards and standard libraries as much as possible. Works through the existing route (Static Web Apps drops client certificates), no CA of our own, and the same mechanism serves the AI connector later (LP10). The boat refreshes tokens early, so a short Entra outage doesn't stop check-ins.
- **Rejected options:** Mutual TLS with our own CA (needs a separate route and a CA); signed requests (RFC 9421; fewer standard libraries); shared secrets and function keys (too weak); a tunnel, a device broker or Azure Arc (cost or complexity)
- **Status:** Accepted

<a id="decision-33"></a>

### 33. Sign-in and roles.

*2026-12-07*

The External ID tenant is `svnasha` (svnasha.onmicrosoft.com).
Sign-in is **email one-time passcode only** for now; social providers can be added later.
Roles are Entra app roles (decision #35).

Navin is the Owner.
Shannon will be an Editor and the custodian of the sealed backup Owner account (A9); she's added later.
No email addresses are committed.

- **Why:** Navin's choice: simplest sign-in that works for everyone, free
- **Rejected options:** Google/Apple/Microsoft sign-in at launch (Apple needs a $99/year developer account)

- **Status:** Accepted

<a id="decision-34"></a>

### 34. No second sign-in factor.

*2026-12-07*

Everyone, editors and the Owner included, signs in with the **email one-time code** only, through **one** custom OpenID Connect provider and one app registration (`svnasha-web`).
The website is the boat's management portal: the Owner manages alarm recipients and (later) boat commands there.

Every request is checked on the server, and role changes, alarm-recipient changes and boat commands are audited (X4).
Requirements: A7, A9, T6, C2.

Trial 2's findings are in [trials.md](../plan/trials.md).

- **Why:** Navin's call: the email account already has its own two-factor sign-in, and remote compromise of it is hard. External ID can't use the email code as a second factor, and Conditional Access there targets apps, not groups, so a second factor for editors alone would mean two sign-ins, two app registrations and an authenticator app.
- **Rejected options:** A second factor (authenticator app or SMS) for editors and the Owner through a second sign-in; a second factor for everyone; keeping risky actions out of the portal
- **Status:** Accepted

<a id="decision-35"></a>

### 35. Roles are Entra app roles

*2026-12-07*

(Owner, Editor, Crew, Lookout) on the `svnasha-web` app registration, assigned in the Entra admin center.
The sign-in token carries them; the roles function only passes them to Static Web Apps, and NashaApi checks the roles Static Web Apps sets on every request.
NashaApp stores no roles.

A role change takes effect at the person's next sign-in.
Crew access for a trip (CR3) is removed by the Owner afterwards rather than expiring by itself, and roles aren't per vessel.

**Standing rule:** use standard libraries, packages and platform offerings instead of rolling our own; build our own only when a stated requirement needs it.

- **Why:** Navin's call: the standard Microsoft pattern, far less of our own security code to keep correct (a custom role store produced a high-severity review finding). At a handful of people, removing crew by hand is fine.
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

Location privacy (S2–S6) and photo location stripping (S7) are separate rules.
Requirements: A5, B1, B2, P1, P7, F1.

- **Why:** Navin's call: far simpler and harder to get wrong. Lists, search and the dashboard need no per-item filtering, and route rules gate whole areas.
- **Rejected options:** Per-item Public/Crew/Private (A5 as written); one role list for the whole logbook, which would show Crew the money and documents
- **Status:** Accepted

<a id="decision-37"></a>

### 37. Project tracking comes next, before publishing.

*2026-12-07*

The first logbook slice is projects, tasks and the dashboard's project panels (P1 without attachments, P2, part of P3), with area role checks, the audit log (X4), the Cosmos `logbook` and `audit` containers, and a generated API client (OpenAPI from NashaWeb via `Microsoft.AspNetCore.OpenApi`, types via `openapi-typescript`, calls via `openapi-fetch`, with a drift check).
Attachments and photos are the next slice.
Tasks are assigned to the people listed from sign-ins (decision #43).
Project categories are placeholders for Navin to edit, kept in settings.

- **Why:** Navin's choice: the logbook is what he needs first, and sign-in and roles were its only real prerequisite.
- **Rejected options:** Blog and publishing first; reading assignees from the tenant's role assignments (needs Graph read permission)

- **Status:** Accepted

<a id="decision-38"></a>

### 38. The audit log is write-once blob storage, not a Cosmos container.

*2026-12-07*

Container `audit` in `svnashastorage`, with a **time-based immutability policy and protected append writes**: one append blob per day of JSON lines, written through one NashaApi helper, so entries can be added but never changed or deleted, even by `svnasha-fn`.

Role changes are recorded by **Entra's own audit log** (kept 7 days on the free tier; exporting it through Azure Monitor diagnostic settings is a later choice).
The policy stays **unlocked** while the code is young; locking it, and its retention period, are Navin's call later, because a locked policy can't be shortened.

- **Why:** Navin's choice, from the standard-offerings review: a platform guarantee that history can't be rewritten, at storage cost only
- **Rejected options:** A Cosmos `audit` container, append-only by convention; the Cosmos change feed
- **Status:** Accepted

<a id="decision-39"></a>

### 39. A project held up by anything is "Blocked", with a reason.

*2026-12-08*

A project can be held up by parts, a rigger, the weather or anything else; `blockedReason` says what, is required when the status is Blocked and empty otherwise.
The dashboard's panel is "Blocked".
Task statuses are To do, In progress, Blocked, Done.

Requirements: P1, P3.

- **Why:** Navin's call: waiting for parts is only one way a project gets stuck; a reason field is clearer than inferring it from notes (prototype review)
- **Rejected options:** Keeping "Waiting for Parts"; a separate "waiting for" field alongside it
- **Status:** Accepted

<a id="decision-40"></a>

### 40. Project notes are a dated log of entries, not one text box.

*2026-12-08*

Each entry records its date and time automatically (set by the server, never changed), its author and its text, and the log shows newest first; editing changes the text and the cost (decision #52).
An entry can carry **photos, PDF documents and links** (receipts, invoices, manuals; decisions #57 and #58).

These attachments belong to the project's log, so they're in the **Logbook** area (Crew can see them), except **receipts and invoices**, which are marked as money and are in the **Money** area (Editor and Owner only), left out of responses for everyone else.

The author is shown by name from the logbook's people list (decision #43); an author not in it shows as "Owner" or "Editor".
Task notes stay a single short field.
Requirements: P1.

- **Why:** Navin's call (prototype review): a project's history reads as a series of dated entries, and receipts and manuals belong next to the entry they explain. Marking receipts as money keeps prices from Crew without hiding ordinary photos and manuals.
- **Rejected options:** One notes text box per project; every note attachment in the Documents area (would hide ordinary photos and manuals from Crew)

- **Status:** Accepted

<a id="decision-41"></a>

### 41. Designs approved for the build.

*2026-12-08*

1. **Project tracking follows prototype D** as approved: A's count panels and sortable list, the Everyone/Navin/Shannon filter, a full-width detail page, the dated notes log with photos and PDFs.
2. **Notes can be edited and deleted** by Editor and Owner, each change audited (X4); the prototype's append-only log is not used.
3. **Crew see everything in the logbook except prices**: tasks, notes, photos, manuals and other documents on notes; only the Money area (budget, cost, and receipts and invoices, which carry prices) is hidden, confirming #40.
4. **The site is tabbed** per the approved site-tabs prototype: Home, Journal, Where we are, Stats, The boat, Our story, then Logbook (Crew and up) and Admin (Owner), with Sign in and an account menu (Account, Sign out) in the header.

- **Why:** Navin's review of the prototypes
- **Rejected options:** Prototypes A, B and C; append-only notes; a single long landing page
- **Status:** Accepted

<a id="decision-43"></a>

### 43. The logbook's people list is built from sign-ins, not read from Entra.

*2026-12-08*

Each time someone signs in, the roles function (`RolesApi`, where the name and email claims arrive; the API's `x-ms-client-principal` header carries only the object id) records a `person:{objectId}` document in the `logbook` container's Nasha partition: display name, app roles, **email** (lower case, trimmed), and `lastSeen`.

It writes only when the name, email or roles changed or `lastSeen` is over a day old.
The display name is the sign-in's name claim, else the part of the email before the `@`, else the role's name; never hard-coded.
Anyone whose recorded roles include an assignable role (`Nasha:Logbook:AssignableRoles`, default Owner, Editor and Crew) appears in "Tasks for".

Tasks and projects store the assignee's object id.
The site only ever sees an opaque **person key** derived from it on the server (one-way, no secret; architecture §8), so object ids never leave the server.
Someone no longer listed shows as "Former member" on their tasks, and their notes fall back to "Owner" or "Editor".

Roles are as fresh as the person's last sign-in.
**The email is stored for the Owner's own tracking of who has signed in and is in no API response, audit entry or public page**; logs may carry it (decision #47), and the people list is readable only through logbook-area calls.
Recording failure never stops a sign-in, but logs a warning.
Users editing their own display name is a later feature.

- **Why:** Reading role assignments through Graph from a Functions app needs app-only Graph access in the external tenant, which needs a premium add-on, and Navin takes no premium add-ons (cf. #28)
- **Rejected options:** Graph with Application.Read.All; keeping people in settings

- **Status:** Accepted

<a id="decision-45"></a>

### 45. The Our Story cards show a full sentence per language, in the order Slavic, Hindi and Sanskrit, Persian, Arabic.

*2026-12-08*

1. Each card shows a sentence about the word, without outer quotation marks, instead of a one-word gloss.
2. The fourth card shows नशा (Devanagari) once, labelled "Hindi and Sanskrit"; there is no Urdu word and no Nastaliq font.
3. The order is Slavic, Hindi and Sanskrit, Persian, Arabic.

Requirements L4 and L12 follow this entry.

- **Why:** Navin's choice
- **Rejected options:** Keeping the one-word glosses; keeping Urdu on the Hindi card; Hindi last

- **Status:** Accepted

<a id="decision-46"></a>

### 46. The logbook landing page is one list pane with seven count tiles, paged by the server with exact totals and an opaque cursor.

*2026-12-09*

The landing page follows prototype D (decision #41).

1. **One pane.** The count tiles filter it (a tile is `aria-pressed`; a second press clears it); with no tile pressed the list is `Open`, every open project.
   There is no Show select.
   The row order is Active, Planned, Blocked, High priority, Overdue tasks, Completed, Cancelled; Cancelled is muted, not an alert.
   The Tasks for switch, sorting, the filter note and the URL state (`tile`, `who`, `sort`, `dir`) work as approved.
2. **The server pages each pane.**
   `GET projects` takes a `view` query beside `section`: `Open`, `All`, and the tile and status sets (`Active`, `Planned`, `Blocked`, `HighPriority`, `Completed`, `Overdue`, `Cancelled`).
   The site uses `Open` and the tile views; `All` stays in the API so a toggle can come back.
   A view is a *filter*, not a partition, so a Blocked High project is in both Blocked and High priority.

   The tile views use the dashboard panels' own filters, so a tile's count and its list's total are the same number by construction (Overdue tasks counts tasks; its list is their projects, counted as the tile's sub-line says).

   `Open` and `All` list every Blocked, Active and High-priority project first, then Planned by priority, then (for `All`) closed work, one cursor over the whole order, so the default pane is every open project with only a page of Planned loaded.
   Totals are exact `COUNT` queries (Overdue: the dashboard's own count).
3. **Cancelled.** The dashboard has a `Cancelled` panel (`DashboardPanel.Cancelled`) that is a **count only** (read with `Limit` 0, so `projects` is empty); its `total` and the `Cancelled` view's `total` are the same `COUNT`, and a test checks it.
   Cancelled projects stay out of the money totals, the overdue count and the other panels.
4. **Paging.** The client loads more of the list with an opaque cursor (`GET projects?section=&cursor=&limit=`), by endless scroll and a visible **Load more** button.
   Order: Planned by priority then latest update, Completed by completion date (the last update when none), the rest by latest update, the id breaking ties.
5. **The cursor is a position, not authority:** base64url JSON naming the vessel, the section or view and the last project shown.
   A malformed cursor, or one issued for another vessel, section or view, is a 400; the vessel and role are checked on every request, so a forged position can only move the page.
   It is not signed, because there is nothing in it to protect (standard-first: no hand-rolled crypto).
6. **Cosmos reads per page do not depend on the number of projects shown.**
   Ordering reads only the matching rows' sort fields (no documents, **no composite index**), then one read for the page's documents; tasks of all shown projects come in one query and note and attachment tallies in one more.
   Views reuse the existing filter, count and page reads (one order, `OpenFirst`).
   Stored counters were rejected: a task or note create and a delete touch the project document only in a second write, so the counters could drift, whereas a query is always exact at this size.
   The dashboard uses the same counts, a paged read per panel, and one query for overdue tasks.
7. Tasks for narrows only the loaded rows and says so; the tiles and counts stay whole-vessel.
   The default sort is the server's order (not "next task"), because re-sorting pages as they arrive would shuffle rows the person already saw.
8. Old links keep working: `show=Planned`, `Blocked`, `Complete` and `Cancelled` open the same-named tile, `InProgress` and `Testing` the Active tile, `open`, `all` and anything unknown the default; `tile=` wins over `show=`; a saved list-return that holds a `show` is read the same way; `show=` is not written.

Where: [site-design §8](../architecture/site-design.md), [architecture §8](../architecture/architecture.md).

- **Why:** Navin asked that 92 imported projects, and many more completed ones, not all load every time, with accurate counts and endless scroll; the approved design is one list with tiles, one way to pick a set, and Cancelled work has a tile of its own.
- **Rejected options:** A stacked layout of sections (it removed the tile filter that was approved); a single list with a status filter that loads everything; keyset paging on `ORDER BY` with composite indexes (breaks until the index is deployed, and can't order by "completed date, else updated"); counters on the project document (can drift between two writes); a server-side person filter (needs a task-to-project join the store doesn't have); one request per section merged in the browser (no single cursor, so no exact total); a Show select beside the tiles (two controls for one choice); adding Cancelled projects to the Completed tile (it would change that count and the Completed list); listing Cancelled projects on the dashboard (nothing uses them)

- **Status:** Accepted

<a id="decision-47"></a>

### 47. Logs may carry the signed-in person's name, email and object id.

*2026-12-09*

The site is for friends and family, so each sign-in logs one line (`Signed in: <name> <email> <oid> roles=… recorded=true|false|updated`), and a failed recording's warning names the person next to the Cosmos status codes.
Values go through `UntrustedText.ForLog` (log injection).
**Never logged:** tokens, secrets, client secrets, the raw request body, the full claim set (claim types only) or an exception's message.

**The email is in no API response, audit entry or public page** (`StoredEmailStaysPrivateFacts`).

- **Why:** The failed sign-in recording couldn't be diagnosed without knowing whose it was, and a log that names who signed in is useful for a household-sized site
- **Rejected options:** Keeping logs anonymous
- **Status:** Accepted

<a id="decision-48"></a>

### 48. Local can keep its data in a SQLite file.

*2026-12-09*

`Nasha:Storage:Provider` is `Memory`, `Sqlite` or `Cosmos`; Local defaults to `Memory` (nothing changes unless asked), Test and Prod to `Cosmos`.
`Sqlite` is accepted **only in Local** (refused at startup elsewhere, and its services are registered only on the Local path), so it can't be selected for Test or Prod.

`SqliteLogbookDocuments` implements the existing `ILogbookDocuments` seam with `Microsoft.Data.Sqlite` and plain SQL, so `CosmosLogbookStore` and `CosmosPeopleStore` run unchanged; `SqliteAuditLog` keeps the audit in the same file.
The file is `.nasha-data/localdb/nasha.db` under the repo root (gitignored, decision #121), shared by NashaWeb and NashaApp, so `NashaApp import projects --env local --apply` seeds what NashaWeb shows.

It can't prove RU charges, throttling, indexing or Cosmos's ETag format; the live Cosmos facts still cover those.
It is the "Cosmos DB locally" row of tech-stack §8.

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

- **Status:** Accepted

<a id="decision-50"></a>

### 50. Cached roles only decide which tabs are drawn; the server enforces access.

*2026-12-09*

The header remembers the last role list in `sessionStorage` (`nasha.roles`: role names, a time, and the signed-in person's display name and initial as `who`; never an email or an id) and a small inline script draws Logbook and Admin from it at first paint, so they stop flickering in on each page.
The first answer from `/.auth/me` also draws them at once, and `/api/me` then wins and corrects them.

A forged, stale or unknown entry can reveal a tab at most; the route rules, NashaApi's area and role checks and every request's token decide access (A5, decision #36).
The entry expires, is ignored if malformed or naming an unknown role, and is removed whole on sign-out and on a signed-out answer.
The name is the person's own, in their own tab's `sessionStorage` (decision #79).

Rejected: Astro view transitions (a larger change to every page, not chosen), a cookie (sent with every request and readable by the server as if it were proof).
Why: Navin saw the private tabs pop in after a slow `/api/me` (about a second, seconds on a cold start).
Where: [site-design §7.3](../architecture/site-design.md), [site-plumbing §3](../architecture/site-plumbing.md).

- **Status:** Accepted

<a id="decision-51"></a>

### 51. The logbook's HTML may be revalidated instead of never stored, and the logbook remembers its list in the tab.

*2026-12-09*

1. `/logbook*` is `Cache-Control: private, no-cache`: the pages are a static shell with no private data (everything comes from `/api` after sign-in, decision #36), so the browser may keep them, must revalidate each time, and may restore them from the back/forward cache; shared caches may not keep them.
   `/api/*`, `/account*`, `/admin*` and `/documents*` stay `no-store`.

   NashaWeb sends the same header for `/logbook`.
2. The landing page keeps its last answer (a **snapshot**) and the settings in `sessionStorage`, scoped to the role set, cleared with the roles cache on sign-out, dropped after any change and after a refused refresh, and replaced quietly by the real answer; a page restored from the back/forward cache re-checks the session and revalidates.

Nothing is cached server-side and the server sends nothing different.
Why: Navin measured Back to `/logbook/` as slow because the HTML, settings, dashboard and list were fetched again each time.
Where: [site-design §8](../architecture/site-design.md), [site-plumbing §3](../architecture/site-plumbing.md).

- **Status:** Accepted

<a id="decision-52"></a>

### 52. A note can carry a cost, an edit changes the text and the cost, and what a project spent is the sum of its notes' costs, computed on read.

*2026-12-09*

1. `ProjectNote.Cost` (decimal, optional, not negative, in the project's currency; older notes read as no cost) is Money-area data: only Editor and Owner receive it or may set it, and every other response carries none.
2. `PUT` on a note changes its text **and** its cost (null clears it); `recordedAt`, the author and the attachments never change, and the audit entry names `text` and/or `cost`.
3. The stored project **has no actual cost**: `ProjectMoney` is budget and currency.

   The responses carry `money.spent`, the sum of all the project's notes' costs (null when no note has a cost), computed on read from one notes projection (`NoteTally.Cost`) that the list, the detail and the dashboard already make; the dashboard's money tile sums the same figure over open projects.

   A client can't send it: `actualCost` or `spent` in a request is ignored.
4. `NashaApp logbook carry-over-costs` (dry run, then `--apply`) turns a legacy stored actual cost above zero into one note per project (cost = the old amount, by the Import actor, id derived from the project id so a rerun adds nothing) and rewrites the project without the legacy field, keeping its updated stamp; a legacy cost is hidden until it runs.

Why: Navin wants each cost recorded where it happened and the total always agreeing with the log; one typed total could drift from the notes.
Where: [architecture §4 and §8](../architecture/architecture.md), [site-design §8](../architecture/site-design.md), [import-projects](../guides/import-projects.md).

- **Status:** Accepted

<a id="decision-54"></a>

### 54. Testing is not a project status, `InProgress` is called `Active`, and every store reads a stored status strictly.

*2026-12-09*

1. Testing is a task, not a project state: the project's creator completes the project when its testing task is done, and no testing task is added anywhere.
   `ProjectStatus` is `Planned`, `Active`, `Blocked`, `Complete`, `Cancelled` (stored and sent as names; the enum's numbers are never stored, and 3 is left unused).

   `Active` is the word in the domain, API, OpenAPI types, site, importer (sheet "In progress" maps to `Active`; its ids hash the vessel, task name and row, never the status) and docs; the `Active` view, section, panel and tile are the status of the same name.

   A client that sends `InProgress` or `Testing` as a `status` or a `view` gets a 400; old site links with `show=InProgress` or `show=Testing` open the Active tile (decision #46).
   Task statuses are To do, In progress, Blocked, Done (a task can be `InProgress`).
2. Every store reads a stored project status strictly: `InProgress`, `Testing` or any unknown name fails loudly on read instead of showing as `Active`.
3. `NashaApp logbook migrate-statuses [--apply]` rewrites a legacy project as `Active` from its raw document (If-Match, updated stamp unchanged, one audit entry per project with `status`), dry run by default and idempotent; it stays for local databases and restores, as does `carry-over-costs` (decision #52).
   `logbook verify` check 1 reports the retired and unknown names.

Where: [architecture §8](../architecture/architecture.md), [import guide](../guides/import-projects.md).

- **Why:** Navin decided: a testing task, not a project state; and one word, Active, everywhere. Production had nothing left to migrate (0 `InProgress`, 0 `Testing`, 7 `Active`), so a tolerance for the old names would only hide bad data and cost a query clause on every count.
- **Rejected options:** Keeping Testing as a status (it duplicated Active in every count and view); a compatibility window that reads the old names as `Active` (it silently turns any stale document into Active); accepting the old words from old cached clients (stored data is checked, requests are refused); a Cosmos change-feed migration (a one-off command is enough at this size)

- **Status:** Accepted

<a id="decision-55"></a>

### 55. People are managed by `NashaApp users`, not by a script: it uses the Owner's own `az` login and a thin typed Graph client.

*2026-12-14*

1. **Where:** verbs in NashaApp (`Libs/NashaLib/People/Commands/Users*.cs`, logic in `Libs/NashaLib/People/`), because they are testable against a fake `IEntraDirectory`, use the same dry-run, `--apply` and guard pattern as `import projects`, and leave the roles themselves in Entra (decision #35: NashaApp stores nothing).
2. **Credential:** Navin's own sign-in through `Azure.Identity`'s `AzureCliCredential` (Standard First), in a **separate profile folder** (`~/.azure-svnasha`, `AZURE_CONFIG_DIR`, set only while the token is fetched, under a lock, by `ProfileCredential`) so the svnasha tenant login never disturbs the `sub-free` login.

   **Never an app secret, key or certificate**, and no app permission is granted to any application; the token's `tid` must equal the tenant named by `--tenant` or `NASHA_ENTRA_TENANT_ID` (never committed), and Graph's own organization id is checked too.

   The verbs have no `--env`; they only ever act on the real tenant, show its name and the signed-in admin's name, and `users remove` needs the person's exact email typed (decision #123).
3. **Graph approach:** a thin typed `HttpClient` client (`GraphEntraDirectory`) behind `IEntraDirectory`, not the Microsoft Graph SDK:

   - about a dozen calls are needed
   - sign-up toggling lives only on the **beta** `authenticationEventsFlows` endpoint (the v1.0 SDK doesn't have it, and the Beta SDK is a second large package)
   - and a plain client keeps the retry rule (429 and 503, four tries, `Retry-After`), paging (`@odata.nextLink`) and JSON (System.Text.Json) in view and testable with a fake `HttpMessageHandler`.

   Users are listed in full and filtered here (a small tenant), which avoids Graph's advanced-query headers.
4. **Adding a person:** sign-up on `svnasha-signin` is OFF and is opened only to add someone. `users open-window --apply` turns it ON and reads it back; the person signs up at the site (the Owner tells them the sign-up link; nothing is emailed); `users assign` (or `users set-role`) gives the role; `users close-window --apply` turns sign-up OFF and reads it back.

   Nothing closes the window automatically, so forgetting is the risk and `users status` is the guard: it warns loudly while sign-up is ON and names `close-window`, and `open-window` reminds the Owner to close it again.
5. **The window is the only proven way to make a code account:** an account made by `users create` is not found by the sign-in flow ("We couldn't find an account with this email address"), so `users create`, which tries to make a code-shaped account without the window, is **experimental** and unproven.

Details: [users runbook](../runbooks/users.md).

- **Why:** The person may take hours to sign up and the role can be given later, so nothing waits in a terminal; opening and closing sign-up are two plain verbs that each read the tenant back, nothing is emailed, and only the one tenant login is needed.
- **Rejected options:** A timer in NashaFn that closes the window: it needs an app registration in the svnasha tenant, an Entra change that needs a security review; revisit if forgetting becomes a real problem. Closing the window automatically from `open-window` itself: it would close before the person signed up.
- **Status:** Accepted

<a id="decision-57"></a>

### 57. A project note can carry web links; they are https only, never fetched by the server, and YouTube plays only after a click.

*2026-12-09*

1. A link is another **note attachment kind** (`Link`, or `YouTube` when the host is `youtube.com`, `www.youtube.com`, `m.youtube.com` or `youtu.be` with a valid video id, which is stored); it shares the one attachment list and limit with photos and PDFs, and has no blob, size or content type and is never money.

   The server sets the kind; the client sends only `url` and an optional `title`.
2. The address must be `https://` (no `http`, `javascript:`, `data:`, `file:`, or user name and password in the URL), within the length limits in [architecture §8](../architecture/architecture.md), parsed by `System.Uri`.
3. **The server never fetches a link** (no previews, titles or thumbnails, so no SSRF); the title is what the person typed.
4. Links are Logbook-area data, shown to everyone who can read the note.
5. On the page a link is an anchor with `rel="noopener noreferrer nofollow"` and `target="_blank"`; a YouTube link has a **Play video** button, and **nothing is requested from YouTube until it is pressed**, then a sandboxed iframe loads `https://www.youtube-nocookie.com/embed/<id>`.
6. **CSP change:** `frame-src https://www.youtube-nocookie.com` is added to both halves (the Static Web Apps header and Astro's meta policy), the narrowest value that lets the player load; `default-src 'self'` would otherwise block every frame.

This is the only third-party origin the site allows.
Why: Navin wants to keep how-to videos and manuals next to the work they explain, without uploads and without tracking visitors who never press Play.
Where: [architecture §8](../architecture/architecture.md), [site-design §8](../architecture/site-design.md), [site-plumbing §3](../architecture/site-plumbing.md).

- **Status:** Accepted

<a id="decision-58"></a>

### 58. Photos and PDFs on project notes: the browser shrinks photos, the server stores only that file, the separate capture data (where and when a photo was taken) is for Owner and Editors only, and a note holds up to 1000 attachments.

*2026-12-09*

1. **Originals are dropped.**
   The browser (built with the site job) resizes each photo to under 1 MB and re-encodes it as JPEG or WebP; only that file is uploaded and stored.
   There is **no server image processing**, no imaging library and no Event Grid trigger.

   F7's "the originals are kept" and S7's "optionally keep the original privately" do not apply, and there is no blob trigger for HEIC conversion, renditions or location stripping ([architecture §2](../architecture/architecture.md) step 5): one private `media` container holds the files, and HEIC and HEVC conversion happen in the browser.

   S7 stands for every photo outside the Logbook: nothing Public or Crew is served with GPS or EXIF there. The Logbook's own note photos keep their EXIF (decision #75).
2. **Capture data** (`capture`: `capturedAt`, `latitude`, `longitude`, read by the browser before it strips the photo) is stored on the attachment and sent **only to Owner and Editors**: left out of every response for Crew, Shore contacts and anyone else, on every route that returns a note, and never logged or put in the audit log (S2, decision #36's pattern).

   A caller who can't see it can't send it either (400); today only Editors and the Owner can upload at all.
3. **The per-note limit is 1000** attachments, files and links together, with a size budget so a note document stays under Cosmos's 2 MB item limit even at the longest names and captions.
   The values are owned by [architecture §8](../architecture/architecture.md#8-logbook-api-p1p3-decision-37) and [§3.2](../architecture/architecture.md#32-blob-storage-svnashastorage-keys-disabled-entra-only).
4. **The flow:** the API creates the attachment `Pending` and returns a short-lived **write-only user-delegation SAS** for one blob whose name the server chose (`<vessel>/<note>/<attachment>`); the browser uploads straight to the blob (block upload, resumable); `complete` checks the blob exists, has the announced size and starts with the right magic number (JPEG, WebP, PDF), else deletes it and the attachment; only then is it `Ready`.

Reads are a short-lived read-only SAS after the area and Money checks, `Cache-Control: private, no-store`, never a public address.
The signing key is an Entra-issued user-delegation key (account keys are off), which `svnasha-fn`'s existing Storage Blob Data Owner already allows, so **no role changes**; the only infrastructure changes are the `media` container and the blob CORS rule.

Pending uploads older than a day are removed by `NashaApp logbook clean-pending` (dry run by default), not by a timer.
Locally, `Nasha:Storage:Provider` picks memory or files under `.nasha-data/localdb/media`, and NashaWeb's Local-only, signed `/api/local-media` route stands in for the SAS endpoints.

Why: Navin wants the simplest thing that keeps the originals out of the site, with no image-processing service to run or pay for on the Flex free grant, and a boat's photos for one refit are far fewer than a few hundred a note.

Rejected: server-side processing with Event Grid (cost, a library, a failure path to watch), keeping originals (location risk and storage for little use), a limit of 10 (a refit's before-and-after photos exceed it), account-key SAS (keys are off).
Where: [architecture §2, §3.2, §8](../architecture/architecture.md), [deploy runbook §4.1](../runbooks/deploy.md), [dev-setup, photos and PDFs locally](../guides/dev-setup.md#photos-and-pdfs-locally-decision-58).

- **Why:** Photos stay small, the server does no image work, and the capture data the site stores is a field only Owner and Editors can read
- **Rejected options:** Server processing and renditions, keeping originals, a 10-attachment limit
- **Status:** Accepted

<a id="decision-60"></a>

### 60. Note attachments in the site: one Attach control, photos shrunk in the browser, one upload at a time, photo grid below the text, autolinked https addresses.

*2026-12-09*

Navin approved these from a prototype.

1. **One Attach button**: a menu of **Photo or camera**, **PDF or document** and **Link**, all in one list under the note field with Remove before saving; a link is an attachment of kind `Link` or `YouTube` on the server.

   The file picker uses `accept="image/*"` with no `capture` attribute, so phones offer both camera and library.
   Crew never see it.
2. **The browser pipeline** reads capture time and GPS with `exifr` first, decodes with the camera's rotation applied, scales to a 2048 px long edge, encodes JPEG stepping quality from 0.85 to 0.5 and then the long edge down to 1024 px until the photo is under the server's limit, and **always re-encodes** (the original bytes are never uploaded; the EXIF the file keeps is decision #75's); a photo the browser can't decode is refused in plain words, never uploaded as it was.
3. **Files go up after the note exists and one at a time**, because each upload request rewrites the note's document (parallel uploads would race and fail with 412s); PDFs over one block use `@azure/storage-blob` block upload with retry of failed blocks and resume; a Pending link that expired is renewed.
4. **A note as shown:** the photo grid below the text with a larger view (layout A of the prototype), PDF rows with Open PDF, links with an external mark; photos, then PDFs, then links; the first 12 show and the rest fold behind Show all.

   Owner and Editor alone see the capture date, "Photo location is saved." and Money badges (the API already omits them for Crew, and the page says nothing about hidden items).
5. **Plain https addresses in a note's text become links** when shown (https only, host plus a trimmed path, trailing punctuation outside, drawn as React nodes, never HTML); a pasted YouTube address stays a plain link.

The tunable values are owned by [site-design §8](../architecture/site-design.md) and [architecture §8](../architecture/architecture.md#8-logbook-api-p1p3-decision-37).
Why: one place to attach anything is what Navin and Shannon asked for, and shrinking in the browser keeps the original out of the store (decision #58).

Rejected: a separate Links section beside Attach; parallel uploads; uploading the original when the browser can't decode it (it would carry GPS); a server-side image library (decision #58).

- **Why:** One control for every kind of attachment, files sent sequentially and safely, no location in any stored photo
- **Rejected options:** Separate sections for links and files, parallel uploads, falling back to the original photo
- **Status:** Accepted

<a id="decision-61"></a>

### 61. Guest is the effective role of anyone signed in with no app role; the person ashore keeping an eye out for the boat holds the role `Lookout`; "assignment required" is turned off after the code is live.

*2026-12-09*

1. **Guest.**
   A person who signs in (so is recorded in the people list, decision #43) but holds no app role is a **Guest**: the same rights as the public (A1), no private area, no extra page, no money, no documents.

   It is **not an Entra app role and is never assigned by hand**: the roles function (`RolesApi`, the Static Web Apps `rolesSource`) answers `["guest"]` when there is no recognised app role, and `NashaPrincipal` derives `Guest` the same way from the header, so a header that merely says `guest` grants nothing.
   Any real role replaces it.

   An unknown or retired role value in a token (`shorecontact`, `admin`) is ignored, so a person holding only one is a Guest.

   Every area check stays closed to Guest exactly as for an anonymous caller (`RoleRules.Satisfies` has no case for it); `NashaApp users` shows Guest instead of NO ROLE, counts them in `status`, lists Guest as implicit in `roles`, and refuses `guest` in `assign`, `set-role` and `create`.

   In the people list a Guest is never written as a role.
2. **Why not an Entra role that is assigned automatically.**
   Nothing in Entra gives every new sign-up a default app role (assignment is by hand, decision #35).
   Doing it ourselves would need custom code with a cross-tenant Graph write permission (app-only access to assignments, which decision #43 avoided) and a security review.

   Revisit later if the effective-role approach proves too limited; nothing here blocks it.
3. **"Assignment required" off.**
   `svnasha-web` has had it ON (architecture §4), which sends a no-role sign-up to Entra's AADSTS50105 error before the site sees them, so there would be no Guest.
   It is turned OFF with `Infra/entra/Set-AssignmentRequired.ps1` (dry run, `-Apply`; Navin runs it).

   **Deploy order: the code first, then the setting**, otherwise a role-less person could sign in before the Guest handling exists.
   The sign-up window stays closed except while the Owner opens it to add a person (decision #55), which is what keeps strangers out.
4. **The Lookout role.**
   The person ashore keeping an eye out for the boat holds **`Lookout`** (A8), one word (names considered: Watcher, Keeper); the app role value is `lookout`.
   `users` accepts `lookout`; the old `shorecontact` gets a clear "renamed to lookout" error, and it is not an app role value anywhere in the code.

Details: [architecture §4](../architecture/architecture.md#4-security-model), [users runbook](../runbooks/users.md), [site-design §7](../architecture/site-design.md).

- **Status:** Accepted

<a id="decision-62"></a>

### 62. One human with two sign-in identities is merged by a command, `NashaApp logbook reassign-person`, not automatically.

*2026-12-09*

1. **Assignments always move:** every project and task `assignedTo` equal to the old object id is set to the new one (a different assignee is never touched), the updated stamps are left as they are because a reassignment is not an edit by a person, and one audit entry per changed document names the fields only.
2. **Authorship moves only with `--include-authors`:** the stamps' `createdBy` and `updatedBy` on projects, tasks and notes (a note's author) go to the new id, `authorRole` stays as stored; without the flag history keeps who actually signed in.
3. **The old person document is retired** with `--retire-from` (the people list then shows one person), refused while anything in any vessel still points at the old id.
4. It is a dry run unless `--apply`, counts only in the report (email, display name, short id prefix), rerunnable, behind the production guard like every writing verb; people are found by email or object id, an email matching none or several people is an error.
5. `logbook verify` check 3 already flags an assignee with no person document, which is what a retire without a reassign would leave.

- **Why:** The same human signing in through a second provider is a second object id (decision #43 keys people by object id, #49 stores it in `assignedTo`); the old account is about to be removed from Entra, and its work must move first. A command run once by the Owner, with a dry run and an audit trail, is the smallest thing that cannot merge two different people by mistake.
- **Rejected options:** **Merge automatically on sign-in** (matching on email or name: a claimed email can't be verified across providers, and a wrong guess would silently hand one person's work and history to another, with no review). **Key people by email** (an email is not a stable key: it differs between providers, can change, and decision #43/#47 chose the object id because only that comes from Entra). Moving authorship always (it rewrites who wrote what; the Owner chooses).
- **Status:** Accepted

<a id="decision-63"></a>

### 63. Retention and erasure of people: names and emails are kept so history stays correct; "former" marks who left; erasure is an explicit Owner command that keeps ids and assignments.

*2026-12-09*

1. **Kept by default.**
   A `person:{objectId}` document (display name, email, roles, `lastSeen`) is never deleted (only `reassign-person --merge`, decision #76, removes one), and removing someone's Entra account (`users remove`, which stays Entra-only) doesn't touch it, so a task, project or note that was assigned to or written by them keeps their name.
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

- **Status:** Accepted

<a id="decision-64"></a>

### 64. `NashaApp` prints email addresses and display names in full; API responses and audit entries stay email-free.

*2026-12-09*

1. Every verb of `users` (list, status, open-window, close-window, assign, unassign, set-role, remove, create, roles) and `logbook reassign-person` prints the person's whole email, in plan lines, confirmation prompts, summaries and dry-run text.
   `--show-email` on `users list` is accepted and does nothing.

   Object ids show only as short prefixes, the sign-in-name shape stays masked (`MaskUpnShape`), and `logbook verify` prints ids-prefix and counts only.
2. **Never printed or stored elsewhere:** an email is in no API response (`StoredEmailStaysPrivateFacts`), no audit entry (`NoAuditEntryCarriesAnEmail`); logs keep the decision #47 rule (the sign-in line may carry the email; the CLI writes no logs).

Who can see what follows the area and role rules (decision #36).

- **Why:** The CLI runs on the Owner's own terminal on their own tenant, so masking only makes the output harder to use (which `n*****` is that?); the risk is in what the hosts publish or store, and the rules above cover that.
- **Rejected options:** Keeping masking behind `--show-email` (the flag would be the only way to be useful, so it would always be passed).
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
4. **The sign-up link.**
   The sign-up link target is `post_login_redirect_uri=/account/%3Ffrom%3Dsignin` (`UserRules.SignUpUrl`), so a new person lands on `/account/`, where a Guest reads the "Thanks for signing up" message.
5. **Deep link to a private page** (`/logbook/`): a signed-in person without the role gets the `403` response override, a 302 to `/`; no route is opened, no rule names `guest`, and only `/account*` admits every signed-in person.
6. The account menu shows a Guest the text line "Guest: private areas need a role from Navin."
7. **`NashaApp users`:** `list` shows `guest` in Roles (not "Guest (no role)"), `status` counts `guest`; an identity with issuer `login.live.com` is a `microsoft` account (address from `mail`); the tenant administrator (issuer exactly `MicrosoftAccount`) shows `admin (tenant)` and is counted on its own `admin` line, not as a Guest.

- **Why:** Navin's call (2026-12-09): a Guest can browse the whole public site, so the home page is the friendly first page; an error or a bare account page reads as a failure. Standard first: the existing `post_login_redirect_uri` and response overrides, plus a few lines in the header that already reads the roles.
- **Rejected options:** A server-side post-sign-in redirect (Static Web Apps offers no such hook); rewriting 403 to a Guest page (keeps the private URL in the bar and reads as an error); always redirecting `/account/` for a Guest (they could never see their own sign-out page).
- **Status:** Accepted

<a id="decision-66"></a>

### 66. `NashaApp users remove` also retires the person in the logbook, in the same run, after the Entra account is deleted.

*2026-12-09*

Navin's request; builds on #63 (former, not deleted) and #64.

1. **Order:** the person's object id and email are read before deleting; the Entra delete (and purge) comes first, and only a successful delete is followed by retiring, so a failed delete never leaves a retired person with a live account.
2. **Same code, same guard:** it runs `RetirePersonCommand` (not a copy) against production services behind the same typed `prod` prompt and owner-sign-in check as `--env prod`, via `ProductionPersonRetirer` in `Libs/NashaLib/People/Commands/UsersRemoveCommand.cs`.
   The `users` verbs have no `--env` (decision #55).
3. **Dry run** also previews the retire (and so also asks for `prod`, since it reads production).
4. **No person record:** said plainly, succeeds.
5. **Fails loudly:** if retiring fails or `prod` is declined after the delete, the run prints that the Entra account IS deleted but the person is NOT retired, with the exact `retire-person` command, and exits non-zero.
6. `--no-retire` removes from Entra only and prints that command.
7. **Only people with a site role are retired:** anyone holding a role in `UserRules.SiteRoles` (owner, editor, crew, lookout), read before the delete, can make entries or be assigned work.

A Guest (no recognised role) is skipped: no `prod` prompt, no logbook access, and the output says "Guest: nothing to retire."
(dry run too).
Requirements: A5, X4.

- **Status:** Accepted

<a id="decision-67"></a>

### 67. The CSP allows our own media container for uploads and previews.

*2026-12-09*

Photo and PDF uploads PUT straight from the browser to `https://svnashastorage.blob.core.windows.net` (decision #58), and photos show from there and from `blob:` previews, so both halves of the policy (the Static Web Apps header and Astro's meta policy) add that one host to `connect-src` and `img-src`, and `blob:` to `img-src`.
No other origin is added.
Why: with `connect-src 'self'` and `img-src 'self' data:` the first live upload failed with "The upload was interrupted" although the API had issued the upload address.

Where: [site-plumbing §3](../architecture/site-plumbing.md).

- **Status:** Accepted

<a id="decision-68"></a>

### 68. A project note's text may be empty when the note has an attachment.

*2026-12-09*

Navin's request.

1. **The rule:** text that is empty or only whitespace is allowed when the note has at least one attachment (photo, PDF, link or YouTube, `Pending` files included); a note with neither is a 400 on `text` ("A note needs some text or an attachment.").
   The limit is 4,000 characters.
2. **Create:** links are in the request, so they count at once.
   Files upload after the note exists, so the request carries `filesFollow: true` (set by the site when it has files to send and no text); without links or that flag a blank note is refused.
3. **No empty note is left behind:** removing a `Pending` file (the site's discard after a failed upload, or a failed `complete`), or the stale-pending clean-up job, deletes a note that would be left with no text and no attachment; the delete is audited.

   Removing a `Ready` file, or the last link by an edit, from a text-less note is refused (400) instead, so a person never loses a note by editing.
4. **Site:** the Save button stays enabled; with no text and nothing attached the error reads "Write the note or add a photo, PDF or link before saving."; on an edit with no text, new files go up before removed ones come off.

A text-less note shows no text paragraph, only its attachments and its "Note by ...
" label.
Search reads note text (decision #117); nothing else does.

Requirements: P1.

- **Status:** Accepted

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
2. **Server:** `host.json` `functionTimeout` (10 minutes, decision #128) and explicit Cosmos `RequestTimeout`, rate-limit retries and wait, owned by [architecture §3.1](../architecture/architecture.md).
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

1. **Dependencies:** `svnasha-fn` gets worker-side Application Insights (`Microsoft.Azure.Functions.Worker.ApplicationInsights` with `Microsoft.ApplicationInsights.WorkerService` 2.x, `ConfigureFunctionsApplicationInsights`), which sends Cosmos and Blob SDK calls as `AppDependencies`; the Cosmos client sets `DisableDistributedTracing = false` so each operation carries status and request charge. host.json sampling excludes `Request;Exception;Dependency`, and the worker's adaptive sampling is off, so a slow call's records are never dropped; the cost against the 0.2 GB daily workspace cap is in the [runbook](../runbooks/api-timing.md#3-what-each-piece-costs).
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

1. **The leak:** deleting a project or note deletes its data first and its files second (`LogbookApi.DeleteProjectAsync` / `DeleteNoteAsync`), so a blob stays in the private `media` container when (a) the file delete fails and is only logged, (b) the app is stopped between the two (a deploy, a function timeout), or (c) the note list could not be read before the project was deleted.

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

### 74. `NashaApp logbook verify` check 7 does not treat a Complete project with no `completedDate` as a problem.

*2026-12-09*

The 75 production projects imported from the spreadsheet carry no completion date, and the app reads the completion time as the date or else the last update (`ProjectSections.CompletedAt`).

Check 7 (label "Timestamps are UTC, created not after updated") fails on non-UTC or unparsable timestamps and `createdAt` later than `updatedAt`; the undated Complete projects are one `[INFO]` line ("Complete projects with no completed date: N (the app uses the last update)"), never counted as a problem.
Stored data is not changed.
Code: `Libs/NashaLib/Logbook/Domain/VerifyRules.cs`.

- **Status:** Accepted

<a id="decision-75"></a>

### 75. Logbook note photos keep their EXIF, GPS included, when uploaded; every other photo path strips it.

*2026-12-10*

Navin's informed choice, "for now".

1. **What is written.**

   The browser resizes each note photo under the size limit, then writes the original camera EXIF (all directories: GPS, date and time, camera make and model) into the re-encoded JPEG, with Orientation reset to 1 (the pixels are already upright) and the pixel width and height set to the new size; the embedded thumbnail and the MakerNote are always dropped, and the block stays inside one 64 KB APP1 segment.

   The output is always JPEG (the codec never makes WebP), so WebP and RIFF EXIF are not involved; a PNG, HEIC or any file with no EXIF block uploads stripped.

   If writing the EXIF fails for any reason the stripped photo is uploaded, the row shows a calm note, and the failure is reported as `photo.failed` step `exif` (decision #73).
   Code: `Webs/NashaSite/src/components/logbook/attach/photo-exif.ts` (a small, tested copy-and-patch of the TIFF block; no maintained npm package both writes and reads EXIF safely without a second imaging stack, and `exifr` only reads), `photo.ts`.
2. **Consequence, accepted.**
   Everyone who can open note photos in the Logbook (Owner, Editor, Crew and Lookout) can read the exact location from the file, by saving it and opening its properties.

   This is wider than the separate `capture` data, which stays Owner and Editor only (decision #58) and whose rules stand; Guests and the public get nothing (route and role rules apply).
   The server stores the file as it arrives and does not read the EXIF.
3. **Guardrail.**
   Photos that are Public or Crew-visible outside the Logbook must still have GPS and EXIF stripped (S7).
   `preparePhoto` strips unless the caller passes `metadata: 'keep'`; the one switch, named for note photos, is `NOTE_PHOTO_METADATA` in `photo.ts`, and a test fails if any other source file uses it.

   A future public photo feature must not pass it.
4. **Turning it off.**
   Set the switch to `'strip'`; photos already uploaded keep the EXIF they were uploaded with and would need `NashaApp` to rewrite them.
   The switch is described in [site-design §8](../architecture/site-design.md) only.
5. **Scope.** This is for Logbook note photos only; every other photo path strips EXIF and GPS (S7).

Rejected: server-side stripping on read (an imaging step decision #58 avoided), uploading the original bytes (size limit and decision #58's rule that the original is never stored), keeping only GPS and dropping the rest (Navin asked for the full data).

- **Why:** Navin keeps the full location and camera data on his boat's refit photos; the cost is that every Logbook role can read it, and S7 holds everywhere else
- **Rejected options:** Strip, keep GPS only, upload the original file, WebP output
- **Status:** Accepted

<a id="decision-76"></a>

### 76. `logbook reassign-person --merge` removes the old person record when one human merges two of their own sign-ins; it is the one exception to #63's "person records are never deleted".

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
3. While checking, a fresh roles cache hides the Sign in link (same size, `visibility: hidden`) via `data-account-hint`; no cache shows Sign in.
4. A Guest is redirected (decision #65) only from the server's answer on the return from sign-in, never from provisional roles.

No access control changes (A5).
Details: [site-design §7.3](../architecture/site-design.md).

- **Why:** The header must tell the truth the moment the browser knows it, and a slow Function must not decide that
- **Rejected options:** Waiting for `/api/me` with a spinner; a longer cache; showing the button only from the cache
- **Status:** Accepted

<a id="decision-78"></a>

### 78. A page load keeps its concurrent /api calls to 3 or fewer.

*2026-12-10*

Production HAR: a /logbook/ load fired five calls together (the header's /api/me, logbook settings, projects list, dashboard, footer /api/health); `svnasha-fn` (one instance, then 512 MB) took 4 at a time, so two waited 15-19 s before reaching our code.

1. The footer health check starts 3 s after load and waits for the page's other /api calls to settle (a shared in-flight count, capped wait), keeping its 45 s cadence and 3x15 s retries (decision #69).
2. `overview()` runs settings and the list together and the dashboard after the first of them answers.
3. The header follows decision #77 and the 20 s read timeout and retry follow decision #70.

The instance has 2048 MB (16 at a time); the page must still hold on a small one.
The number and details: [site-design, API calls](../architecture/site-design.md).

- **Why:** Slow first paint came from the platform queue, not from our code
- **Rejected options:** Raising the instance only; delaying the header's /api/me instead; a hard cap in a queueing fetch wrapper
- **Status:** Accepted

<a id="decision-79"></a>

### 79. The header remembers the signed-in person's display name and initial, and draws a same-size placeholder chip at first paint.

*2026-12-10*

1. **What is drawn.**
   The `nasha.roles` entry (decision #50) carries an optional `who` of `{ name, initial }`, written with the roles after `/.auth/me` and again after `/api/me`.

   The inline boot script fills a hidden chip in the header (same classes and size as the account button, `aria-hidden`, not focusable, text set with `textContent` only) and marks `<html>` with `data-account-who`; the chip replaces the hidden Sign in link until the real checks answer and draw the real button, so the theme toggle does not jump when the button pops in.
2. **What is kept.**
   The header name and initial only, never an email or an id; the lifetime, the ignore-if-malformed rules and the removal on sign-out or a signed-out answer are the entry's (the whole entry goes together).

   It is the person's own name, in their own tab's `sessionStorage`, and decides only what is drawn (A5, decision #36).
3. No remembered entry, or no `who` in it, behaves as decision #77 says.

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

N4's "anchor drag (server-side anchor watch)" is the server's own independent check, not the first alarm.

- **Why:** The boat's alarm must work without the internet; an independent server check covers a boat-side failure
- **Rejected options:** A server-only anchor watch (N4 as written); arming from the website
- **Status:** Accepted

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

### 83. Every stored date is UTC epoch milliseconds (a JSON integer, int64) and readers accept nothing else; the API stays ISO; `migrate-dates` is the repair tool.

*2026-12-10*

Navin's decision (only the storage layer changes; Q3, "all times are UTC, shown in the boat's local time zone", is the rule).

1. **Writes:** `UtcDateTimeOffsetConverter` (`Libs/NashaLib/Common/Storage/StorageJson.cs`) writes `ToUnixTimeMilliseconds()` for every `DateTimeOffset` in a Cosmos or SQLite document and every audit entry; the SQLite `updated_at` and audit `at` columns hold the same number as text.
2. **Reads accept only the integer.** `StorageJson`'s converter throws a `JsonException` for a JSON string where a date is expected, and the document mapping rethrows it as an `InvalidDataException` naming the document id and the path; `StoredInstant.ReadField` and the SQLite stores do the same for `dueDate`, `recordedAt`, a project row's dates, `documents.updated_at` and `audit_log.at`.
   The message for ISO text says to run `NashaApp logbook migrate-dates --apply`.
3. **Cosmos queries** compare dates as numbers (the due-date query has only the numeric branch); `ORDER BY` on a number is served by the composite index (`recordedAt` DESC, `id` DESC).
4. **Contract:** OpenAPI `format: date-time`, the generated client, the site and the e2e tests carry ISO; the mapping layer converts.
5. **Precision:** ticks below one millisecond are dropped, rounded down (also before 1970).
   Nothing depends on finer ticks: ETags are Cosmos's or a random GUID, never a time; a project cursor (`ProjectCursor`) carries ticks of a stored value, which is whole milliseconds.
6. **The repair tool:** `NashaApp logbook migrate-dates [--apply] [--vessel]` ([runbook](../runbooks/migrate-dates.md)): dry run by default, rewrites every fixed-format ISO value found anywhere in a document body (not the two SQLite columns), idempotent and resumable, one counts-only audit entry (`logbook.dates.migrate`) per vessel.
   `StoredInstant.IsoFormat`, `IsStoredIso` and `ParseIso` exist for `migrate-dates` and verify only.
7. **`logbook verify` check 7** reports a document holding ISO text anywhere in its body as a problem (a count, example ids and the fix), and a document the orphan scan cannot read is a problem line too, so verify never crashes or passes over it.
8. **Telemetry** (the `telemetry` container, T8) and any later store follow the same rule: dates are epoch milliseconds, and a field fixed to a machine's own clock keeps its raw value in a separate field.

**Risk accepted:** restoring an older Cosmos export, Cosmos backup or SQLite file puts ISO text back; it must be run through `migrate-dates --apply` before the app reads it ([runbook](../runbooks/migrate-dates.md) §6).
Code: `Libs/NashaLib/Common/Storage/StoredInstant.cs`, `StorageJson.cs`, `Libs/NashaLib/Logbook/Domain/VerifyRules.cs`.

- **Why:** Everything stored (production, its audit log and the local SQLite database) is epoch milliseconds, so a reader that also accepts ISO text costs code (two branches in every reader, two parameters in the Cosmos due-date query) and ambiguity (a store that silently works half-migrated).
- **Rejected options:** Readers that accept both forms

- **Status:** Accepted

<a id="decision-84"></a>

### 84. One ingest core for every position door; raw payloads are content-addressed, compressed and write-once; dedupe, validation and audit live only in the core.

*2026-12-10*

Builds on #82 and #83.

1. **One core.**
   `IFixIngest` / `FixIngest` takes a `FixIngestRequest` (source descriptor, parsed fixes, optional raw payload, dry run, a `requestedBy` label) and returns counts.
   `tracking import-garmin` only parses and prints; the check-in endpoint, the inReach poller and the simulator call the same code.

   No door reads stored fixes, skips, chunks or audits on its own.
2. **Pipeline:** validate (a bad fix refuses all), one range read bounded to the batch's own time span, write only new fixes in chunks, keep the raw payload, one audit entry, counts back.
   Late, repeated and racing delivery is harmless; a lost race is counted as a duplicate, not an error (T5).
3. **Raw payloads:** `IRawPayloadStore` keeps the received bytes gzip-compressed under `raw/{source}/{yyyy}/{MM}/{sha256-first-16}.{ext}.gz`, so the same file is stored once; each newly written fix gets `rawRef` = `{name}#{sourceFixId}`.
   A new private `raw` container in `svnashastorage` (declared, not deployed); locally, files under `.local/raw`.
4. **No immutability policy yet:** retention is open in the GPS plan and a locked policy cannot be undone, so write-once is enforced by the code until then.
5. **Audit:** `telemetry.import` for imports, new `telemetry.ingest` for pushes and polls, one entry per request that wrote, counts only.

Details and limits: [position-data §9](../architecture/position-data.md).

- **Status:** Accepted

<a id="decision-85"></a>

### 85. Code is organised by feature, not by technical layer: one folder per feature (`Logbook/`, `Tracking/`, `People/`, `Boat/`) and `Common/` for what several share, with a fixed sub-folder vocabulary (`Domain/`, `Storage/`, `Sources/<System>/`, `Commands/`, and other folders only when needed); the same feature names in every project, test folder and doc.

*2026-12-10*

Navin: easy to understand, no wondering which folder holds what, with alarms, cameras, blog, maintenance and crew still to come (a feature had spread over 11 to 16 folders).
`People/` (name approved by Navin) holds everything about accounts and roles, including the Entra side; the audit log, the shared storage plumbing and the CLI plumbing are in `Common/`.

Namespaces follow the folders: `NashaLib.Logbook`, `NashaLib.Tracking`, `NashaLib.People`, `NashaLib.Boat`, `NashaLib.Common`, with sub-namespaces only for outside-system adapters (`...Sources.Garmin`, `...Sources.Entra`, `...Sources.AzureEmail`).
`Tests/NashaLib.Tests/Common/DomainPurityFacts.cs` fails the build when `Domain/` code does I/O, reads the clock or names Storage/Sources types, with a short reasoned allow-list for existing exceptions.

Rule and table: [code-layout](../guides/code-layout.md).

- **Status:** Accepted

<a id="decision-86"></a>

### 86. Maps use MapLibre GL JS behind one narrow `TrackMap` interface; the basemap is OpenStreetMap data as PMTiles (Protomaps build) in a private blob container, read with short-lived read-only tokens from NashaApi; first region Florida and the Bahamas; the public delay after departure is a setting; every past passage is public by default until the Owner hides it.

*2026-12-10*

Navin's decisions (Q-9, Q-2).

1. **Interface:** GeoJSON and our own types in, no MapLibre types out; MapLibre is the only implementation for now.
2. **Hosting:** private `basemap` container, user-delegation SAS issued by NashaApi (rate-limited, also for the public view); the file is uploaded from the dev box and the Owner chooses the one in use in the settings (decision #132).
3. **Public tracks:** past passages only, after the delay (decision #98), privacy zones trimmed, and a passage in progress is never public (S2, S3, S4; decision #94).

Details in [gps-tracking.md](../plan/gps-tracking.md).

- **Why:** A public-read container would let anyone hotlink the file and we would pay the egress. A map that fits one provider's API would make a later switch a rewrite.
- **Rejected options:** Azure Maps and Google Maps: kept as a possible second implementation of the interface; a public-read container; a hard-coded delay.
- **Status:** Decided

<a id="decision-87"></a>

### 87. Lifetime stats are computed on the server, stored as one derived `lifetime-stats:<vessel>` document in the `logbook` container, served by the anonymous `GET /api/stats/lifetime` and fetched in the browser.

*2026-12-10*

Navin's decisions.

1. The stats are **live**: no delay, zones or hold-back, and nothing is cut off for the public (decision #98).
   `LifetimeStatsProcessor` reads only the stored Segments, never the public passages; "lifetime" starts at `Nasha:Stats:Since` (2025-01-01 UTC), no backfill.
2. A **night** is a local midnight in the boat's time zone spent in a stay; a **passage** is one Leg (decision #99), so a lunch stop at anchor does not split a journey.
3. All counters show at once; a counter whose detector does not exist yet reads 0 with source `pending`.
4. The anonymous endpoint ignores the query string and has a per-address rate limit (decision #95); the audit entry of `tracking stats --apply` names the real actor.

Details in [lifetime-stats.md](../guides/lifetime-stats.md).

- **Why:** The page is static, so figures baked in at build time would only change on a deploy; a stored record keeps the endpoint cheap and the numbers reproducible.
- **Rejected options:** Counting at request time; building the numbers into the page; showing made-up numbers beside real ones; a delay cutoff on the stats.

- **Status:** Decided

<a id="decision-88"></a>

### 88. Owner settings live in the `logbook` Cosmos container, one document per area (`type: "setting"`), saved immediately per row, validated by the existing options validators, audited and ETag-checked; the admin page shows every setting we have thought of, wired or not; the basemap and GeoNames file names are settings in this store.

*2026-12-10*

Navin's decisions.
Public text such as the cruising region and general plans publishes on save, with no Publish step.
Secrets, credentials and anything in Bicep stay out and appear read-only under About.

Plan: [admin-settings.md](../guides/admin-settings.md#the-page-design-choices-and-categories).

- **Why:** No new Azure resource, one place for every setting, per-field validation and our own audit log. Azure App Configuration was checked: its Free tier is for non-production evaluation (1,000 requests a day, no SLA) and the paid tiers charge daily, so it does not fit a handful of values (Standard First, decision #35).
- **Rejected options:** Azure App Configuration; settings in blob files such as `current.json`; a separate Cosmos container.
- **Status:** Decided

<a id="decision-90"></a>

### 90. The Lookout sees location as Crew does, in real time and always.

*2026-12-10*

Navin's decision.
The Lookout (the person ashore keeping an eye out for the boat) can read `tracking/latest` and `tracking/segments` and sees the crew view of Where we are, whether or not a passage is under way.

Reason: "during a passage" depends on float plans and passage detection that do not exist yet, and the Lookout is needed most when the boat is at anchor (a drag at night) or the tracker is off.
The role keeps no logbook, money, documents or settings, and still has the emergency page and float plans.

Privacy zones apply to the public only, so a Lookout sees the exact position inside one.
The Lookout is therefore a high-trust role: the Owner picks Lookouts the way crew are picked.
Requirements: A8 (not only "the position during passages"), S6.

- **Status:** Decided

<a id="decision-91"></a>

### 91. A Stay needs a local midnight; a silent gap never ends a segment; the stay limit is a diameter; every threshold is a setting.

*2026-12-10*

Navin's decisions, built in the passage log ([passage-log](../guides/passage-log.md)).

1. The tracker is often off, so a stop is a Stay only if it spans a local midnight in the time zone of the stop's position (decision #112); a stop without one is a pause inside the Leg.
2. A gap with no fixes never ends a segment: if the speed implied across it is at or below the moving speed and it spans a midnight, it is an overnight Stay whose position is approximate (its centre and radius come from the fixes either side); a faster gap keeps the Leg whole, and the straight line across it is not counted as distance.
3. A boat swinging on its chain stays one Stay: the limit is the largest distance between any two fixes (`StayDiameterM`, default 400 m, twice the anchor scope plus margin), not the distance from the first fix.
4. Stay size, moving speed and time, the gap, the speed gate, the minimum leg fixes and the time zone are validated options AND wired settings, never constants.

- **Status:** Decided

<a id="decision-92"></a>

### 92. Positions are processed when new fixes arrive, not on a timer: the ingest door asks for a run, a delayed queue message starts it.

*2026-12-10*

Navin's decision.

After `IFixIngest` writes at least one new fix it sets an ETag-checked "requested" flag on the run record and sends one queue message with a delay (`Nasha:Tracking:Process:DelayMinutes`, default 5, a setting); a queue-triggered function takes the run lock and runs the passage log and then the lifetime stats as the system, with 3 tries and a poison queue with an alert.

A busy feed therefore means about one run per delay.
The Process and Rebuild buttons on the settings page queue the work the same way (decision #125).
A queue run never requests a rebuild.

Safety alarms never depend on it (#80).
Azure: a storage queue and its poison queue (Bicep).

- **Status:** Decided

<a id="decision-94"></a>

### 94. Location privacy is best effort: the boat's AIS is public, so the public passages use one simple zone rule.

*2026-12-11*

Navin's decision.

The boat's AIS transmits its position publicly all the time, as the law requires, so anyone with a receiver can see where it is.
The site protects against casual lookup, not against a determined person who combines responses over time.
The code stays simple to read and to build on.

The rules (the one list is [GPS fix processing §6.2](../architecture/gps-fix-processing.md#62-the-rules-in-the-order-the-builder-applies-them)):
- The public sees past passages only, after the delay (decision #98).
- The newest Leg and any open Leg are never public, and a Leg ends at or before now minus the delay.
- A Leg is held back if it comes within the hold-back distance of the latest leg or the newest GPS fixes.
- Privacy zones are always trimmed out with real GPS fixes; with no zone saved the answer is empty.
- No jitter, positions rounded to 4 decimals, an exact list of fields.

The zone rule:
1. Drop every GPS fix inside a zone's radius plus a safety margin.
2. End the public piece at the last real GPS fix outside, and start the next at the first real GPS fix outside; no point is invented.
3. Split where a straight run between two kept GPS fixes passes through a zone.

The known limits are in [GPS fix processing §11](../architecture/gps-fix-processing.md#11-known-limits-and-what-this-protects).
Every change to the public builder needs a separate independent review before it is deployed.

- **Why:** An independent review found that a point invented at a zone's edge lay on the line to the first hidden GPS fix, so two legs could be used to find the berth, and that lifetime miles that included distance sailed inside zones showed it. Defending against that kind of inference is not worth the complexity when AIS is public.
- **Rejected options:** Defending against comparison of responses over time; keeping a published leg once it is out; checking straight runs of the latest leg against the hold-back; jitter (never).

- **Status:** Decided

<a id="decision-95"></a>

### 95. One shared per-client rate limiter for every anonymous or signed-in route that needs one; the client address is the last forwarded entry.

*2026-12-11*

Navin asked for one shared limiter; the design choices below were made while building it.

`IRateLimiter` in NashaApi takes a named policy per route (basemap token, public stats, public passages, client log).
Each route keeps its own limit and window.
The client address is the last `X-Forwarded-For` entry, the one the platform proxy adds, because the first entry can be set by the caller.
When the table of tracked clients is full, the oldest caller is dropped, so a flood of made-up addresses can neither grow memory nor lock out a real visitor.
The rules are in [rate-limiting.md](../architecture/rate-limiting.md).

- **Why:** There were four copies with different address rules and different full-table behaviour, and two of them could be dodged with a forged header.
- **Rejected options:** The standard .NET rate-limiting middleware (no injectable clock for tests, windows reset on its own timers, cannot take limits that change at run time); keeping separate limiters.
- **To confirm after the deploy:** the Static Web Apps proxy adds exactly one entry; if it adds more, every caller shares one key.
- **Status:** Decided

<a id="decision-96"></a>

### 96. Only the Owner can press Process positions or ask for a rebuild.

*2026-12-11*

Navin's decision.

`POST /api/tracking/process` and `GET /api/tracking/process/last` are Owner only on both hosts, and the role is checked before the body is read.
A rebuild needs a confirmation (a 400 without it), a press queues the work (decision #125), and a queue run never rebuilds.
The answer carries counts and fixed phrases only.

- **Why:** The button rewrites the stored passage log and then publishes passages and stats from it.
- **Rejected options:** Letting Editors press it; making the role a setting.
- **Status:** Decided

<a id="decision-97"></a>

### 97. The site's own pages may ask the browser for its location; only the new-zone map does.

*2026-12-11*

Navin approved the header change.

The `Permissions-Policy` header carries `geolocation=(self)`; every other feature in it stays blocked.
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

**The delay.** `Nasha:Public:DelayMinutes` is any whole number of minutes from 0 to 72 hours (the page has a slider in 5-minute steps and an hh:mm field); the default and range live in the settings reference, not here.
There is no 24-hour floor.
A delay of 0 switches the public privacy rules off (`PublicTrackingOptions.RulesOff`): no delay cutoff, hold-back or zone, and the newest and open Leg are public.
It is the owner's deliberate choice; saving 0 asks for a confirmation, the page shows a notice while it is 0, and the public answer says the rules are off.
A delay of 1 to 59 minutes keeps every rule on (decision #94).
With the rules off a passage the Owner hid (decision #100) stays hidden, a GPS fix dated more than `PublicPassagesBuilder.FutureTolerance` ahead of the clock is left out, the jump cuts, the point caps and the rounding apply, and the answer is served `no-store`.
The public answer's cache is a memory window per host plus a browser and edge window; their values are in [GPS fix processing §10](../architecture/gps-fix-processing.md#10-constants-in-code).

**The stats.** The lifetime stats show true live data and nothing is cut off for the public.
`LifetimeStatsProcessor` reads only the stored Segments, never the public passages: the miles are every Leg from `Nasha:Stats:Since`, the open Leg included, with no delay, zones or hold-back.
The record carries no cutoff time, and the source string is `stored-legs-2`.

- **Why:** The boat's AIS is public anyway (decision #94), so hiding the total adds nothing, and the home page should tick up while the boat sails. A delay of 0 is the owner's choice to drop the delay, hold-back and zones.
- **Rejected options:** A delay cutoff on the stats; a separate setting for the stats delay; a 24-hour floor.

- **Status:** Decided

<a id="decision-99"></a>

### 99. The lifetime Passages counter counts Legs: a passage is one Leg.

*2026-12-11*

Navin decided that each Leg is a passage.
The public `Passages` counter is the number of Leg segments that start at or after `Nasha:Stats:Since`, the open one included, counted exactly like the miles: Stays never count, and there is no delay, zone or hold-back (#98).
Its `Sources` entry is `stored-legs-2`, the same string as the miles.

- **Why:** With the midnight rule (#91) a Stay needs a local midnight, so a Leg is a journey with no night in between, and the where-we-are page already shows each Leg as a passage.
- **Rejected options:** A passage as a whole journey made of several Legs and Stays.
- **Status:** Decided

<a id="decision-100"></a>

### 100. The Owner can hide a single passage from the public; the choice is a field on the Leg, carried over a rebuild by Leg id.

*2026-12-11*

Navin decided that the Owner can hide any one passage (a Leg, #99) from the public, and show it again, with one click on an eye in the corner of its card (S5, the hide half; the override text is not built).
The choice is a field on the stored Leg, `Segment.PublicVisible`, default true. There is no separate store, no time span and no hash of the hidden set: the public builder removes every Leg whose flag is false, last of all, also with the rules off (#98) and without changing what the hold-back and newest-GPS-fix rules use as references.
The public passages read the flag live (#103), so a hide shows on the next uncached request, within the cache windows, and the list is never blank while it waits.
A normal run never changes a stored flag (the same Leg id keeps it as the Leg grows). A rebuild reads each stored segment's id and flag tolerantly before it purges, and writes the flag on the new Legs that have the same id. A hidden Leg whose id no longer exists is reported with a count in the dry run and the apply, and the Process button asks for a second confirmation when the count is above zero (the CLI prints the warning, decision #123). On every run, a Leg whose time range overlaps a Leg that was hidden before the run is written hidden too (a split, a shifted start, a merge; hidden wins), so a replacement is never public by accident; the Owner can show a Leg again with the eye.
The segments answer tells the Owner, and no one else, which Legs are hidden; it says "not hidden", not "the public can see it", because the delay, hold-back and zones still apply.

- **Why:** The flag is the simplest thing that works and uses the one document that already describes the passage. Because Leg ids come from the start time, a rebuild that keeps a Leg's start keeps its flag, and one that moves it is the case the warning and the confirmation exist for.
- **Rejected options:** A separate `passage-visibility` document hidden by time span (more moving parts: a sibling Leg could be published when one was shown again, an open Leg's span is a snapshot, a malformed entry fails open); a catalog setting holding a list (a setting is for a value); publishing straight after a toggle by running step 2 in the request (the existing queue and lock own processing).
- **Fail closed:** a stored `publicVisible` that is not a boolean is refused by the segment read, so the public path fails instead of publishing; the tolerant id-and-flag read for a rebuild counts it as hidden.
- **Known cost:** a rebuild that moves a hidden Leg's start loses the id match (the warned and confirmed case), but the overlapping new Leg is hidden by the overlap rule; hiding one passage hides that passage only, so the places it starts and ends can still show in its neighbours. A crash between the purge and the write of the new segments loses the flags too (open item #44).
- **Status:** Decided

<a id="decision-101"></a>

### 101. Settings can be exported to and imported from a JSON file by the CLI; import is a dry run with a diff, validates everything first, and writes only the keys in the file.

*2026-12-11*

Navin approved `NashaApp settings export` and `settings import` (open item 46).
The file is one JSON document of every wired, editable setting, in the order of the settings reference ([admin settings §11](../guides/admin-settings.md#11-export-and-import-decision-101)), by default `<repo root>/.nasha-data/settings-<env>.json` (git-ignored, decision #121); `--file` accepts any path, and the export prints that the file holds personal data.

Import is a dry run unless `--apply`; it refuses the whole file if any entry is invalid; every change keeps the `set` rules (ETag, audit); an import writes only the keys in the file, so an alarm or privacy setting changes only when the file names it, and the dry run marks each change that loosens one (decision #123).
The export is created owner-only.
On prod, export and the dry run need the owner sign-in like an apply.
A file exported from another environment prints its warning.
Tightening privacy changes are written before loosening ones.

- **Why:** A new site (or a restore) needs dozens of settings set in one reviewed step, not one `set` at a time. A dry run with a diff lets Navin read what will change, and refusing the whole file on one error means a typo never half-applies. Alarm and privacy settings are never reset as a side effect (CLAUDE.md).
- **Rejected options:** A file of defaults kept in the repository (it would drift from the catalog, which is the only source of defaults, and could end up holding personal data); an import with no dry run; skipping bad entries and applying the rest; a guard that refuses a path inside the repository (Navin: "we do not want to plan for user stupidity with features like export guard"); a `--replace` that resets absent settings to their defaults (it would remove zones and the delay for a key the file never mentioned).

- **Status:** Decided

<a id="decision-102"></a>

### 102. The season timelapse is a card on the stats page: one calendar year, played from two role-picked endpoints.

*2026-12-11*

Navin decided the season timelapse (S9) lives on the **stats page**, not the landing page (L8), and how it works.
A **season is a calendar year**, grouped on the server: in the boat's time zone (`Nasha:Logbook:BoatTimeZone`) for crew roles, in **UTC for the public**, because the boat's zone says roughly where she is. A Leg belongs to the year it started in. The public browser shows times in the visitor's own zone and says so (privacy review finding F6).
Two endpoints serve it: `GET /api/timelapse/years` (the years, newest first, that hold a passage the caller may see) and `GET /api/timelapse/years/{year}` (the year's Legs in time order as one `MultiLineString` with each GPS fix's real time and each Leg's id, span and distance, plus the year's total sailing time and distance).
The **server picks the source from the caller's role and the client never chooses it**: Crew, Lookout, Editor and Owner read the stored Legs the way `GET /api/tracking/segments` does, everyone else (anonymous and Guest) reads the public passages through one seam, `ITimelapsePublicLegs`, today the same call as `GET /api/public/passages`.
Stays are never in the answer for any role. No privacy rule is new and none is weakened: the public answer is exactly the public passages, so every point an anonymous caller gets is one `GET /api/public/passages` returns.
The answer is never HTTP-cached, because one URL answers differently by role. The card plays the Legs back to back with every Stay cut out, so the scrubber covers sailing time only.

- **Why:** A year is what a visitor means by "a season", and a role-picked source gives one card for every audience with no second privacy path to review. Playing only Legs makes a year of mostly anchoring watchable.
- **Rejected options:** Choosing the source in the URL or the query (the client could ask for the wrong one); a season as a date range or a sailing season (needs a rule that can disagree with the boat's calendar); a stored precomputed track per year (not needed until the measured payload says so); the landing page (the stats page already holds the voyage's numbers).

- **Status:** Decided

<a id="decision-103"></a>

### 103. Public passages are computed at request time from the stored Legs by the same builder, through one narrow source; there is no stored public record, stamp or processing step for them.

*2026-12-11*

Navin decided this.
The legs, pauses and stays are decided once in the passage log, so the public rules read the stored segments and have no splitter of their own; `GapLegDetector` and `GET /api/tracking/tracks` do not exist.
The anonymous `GET /api/public/passages` asks one interface, `IPublicPassageSource`.
Its implementation reads the stored Leg segments (with the Owner's public flag, #100), each Leg's cleaned line, the newest GPS fix and the settings, runs the same pure `PublicPassagesBuilder`, and returns only the builder's output type (`PublicPassageSet`: the allow-listed `PublicPassage` records and the rules-off flag).
The API holds no segment store and no GPS fix store, and no raw segment type can reach it (tests walk the types).
The answer is kept in memory for one cache window (`PublicPassagesApi.CacheLifetime`) with the HTTP cache window in front of it; the toggle clears the memory copy on its own host.
Every change to the public builder needs a separate independent review before it is deployed.

- **Why:** The anonymous endpoint applies the rules itself on each request, so a new closed Leg or a settings change never blanks the public list, and the hold-back is read at request time. With visibility a field on the Leg (#100), no stored public record or stamp is needed.
- **Fail closed:** with the rules on and no zone saved, the answer is empty; an unreadable Leg, a flag that is not a boolean, a store failure or settings that never loaded give an error, never an unchecked answer. Logs carry fixed words only.
- **Cost, accepted:** each uncached request reads the Legs and the GPS fixes they span, bounded by the 60 s memory cache, the 300 s HTTP cache and the rate limit. A hide shows for visitors within the cache windows, not at once, and the docs say so.

- **Status:** Decided

<a id="decision-104"></a>

### 104. Public site values are served by one allow-listed anonymous read and cached on the client (stale-while-revalidate).

*2026-12-11*

Navin decided this (open item #72, phase 1). Text the public site shows from the settings (first the general plans of the season card) is not a copy in `content/site.ts`. One anonymous `GET /api/public/site` returns a fixed record with a field for each catalog row that publishes and is wired, plus a `version` hash. It is never a view of `GET /api/settings`, and a test pins the record to the catalog.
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

<a id="decision-107"></a>

### 107. Public Stays go through the Leg rules, in the same order; each Stay has a kind (Anchor, Mooring, Marina) that is public, and its own eye.

*2026-12-12*

Navin decided this (open item #75). **The Leg rules, their numbers and their order are the ones in force**, and the Leg output is pinned byte for byte by SHA-256 fingerprints recorded before the change (`PublicPassagesNoChangeFacts`).

- **A Stay is public** under the same rules as a Leg, applied in the same order by the same builder, reusing the Leg code paths: the delay cutoff, the newest and open exclusions (the Stay the boat is at and an open Stay are always withheld, also with the rules off), the hold-back measured from the Stay's centre against the same references, the Owner's flag, privacy zones with the margin plus the Stay's own radius (a Stay whose circle touches a zone plus margin is dropped), the delay-0 mode and the untrusted-time handling. The table is [GPS fix processing §6.10](../architecture/gps-fix-processing.md#610-stays-in-the-public-answer).
- **What leaves** is a start, an end (whole seconds, UTC), one position rounded to four decimals and the kind. No radius, counts, speeds, version, flag, id or source. The kind is public on purpose; so is where the boat stayed, but only after the same delay and only if it passes the same rules as the passage that left it.
- **The kind** is Anchor, Mooring or Marina; Marina until someone says otherwise. `StayKindDetector.Guess` is the only place a guess is made. An Owner's choice (source Owner) is never overwritten by a run, an upsert or a rebuild; a rebuild carries it by Stay id and by overlap, with the warning and confirmation hidden Legs have.
- **A Stay has its own eye** (the same `PublicVisible` field and route as a Leg). Hiding a Leg does not hide the Stay at its ends, and hiding a Stay does not hide a Leg (Navin's rule).
- **Where a Leg rule could not apply as it stands** and what was done (conservative in each case): the Leg is cut at the start date and a Stay is a place, so a Stay starting before it is withheld whole; a Leg's newest and open exclusions do not apply with the rules off but a Stay's do; a Stay is dropped whole at a zone where a Leg is trimmed; the newest Stays are capped at the same number as the passages.
- **Not built:** the season timelapse stays Legs only. The detector that guesses anything but Marina.
- **Why:** the site shows where the boat stayed and for how many nights by kind; the same rules mean no new way to learn where the boat is or was too recently.
- **Status:** Decided

<a id="decision-108"></a>

### 108. The night counters count the stored Stays by kind, live, like the miles.

*2026-12-12*

Navin accepted that the nights are live with no delay, like the miles and the passages (decision #98).

- **A night** is a local midnight in the Stay's stored time zone (decision #112) inside its closed span, start to end, found with the splitter's own midnight rule (`LegStaySplitter.LocalMidnightsBetween`), so daylight saving and a skipped midnight behave alike. A Stay spanning three midnights is three nights; a Stay ending or starting exactly at 00:00 counts that midnight.
- **Every stored Stay** that starts at or after `Nasha:Stats:Since` counts: the open one, a hidden one and one inside a privacy zone too. They are summed by kind into nights at anchor, on a mooring and in a marina; a Stay with no kind is a Marina. The source of the three counters is `stored-stays-1`; 
- **A change of kind** asks for a stats-only run through the process-request queue (the mechanism new positions use), which recounts (decision #118).
- **Why:** the Stays and their kinds are the only honest source for the night counters, and the public record of them is the lifetime numbers, not a place.
- **Privacy review (Navin, from the stay privacy review):** (a) the lifetime stats answer is cached for 60 seconds (`StatsApi.CacheControl`) for every counter, miles and passages included, so a visitor who polls it can read how the miles change within about 6 minutes (the 60 s cache plus the batching wait for new GPS fixes); accepted, like the live miles in decision #98. A kind change asks for its recount at once, without the batching wait. (b) The night counters stay as they are: they include the open Stay, hidden Stays and Stays inside privacy zones, with no delay, so a visitor can tell the kind of the place the boat is in now, and, by comparing with the public Stays, how many nights were in hidden or zoned Stays; accepted.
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

<a id="decision-112"></a>

### 112. The time zone of a Leg or Stay comes from its position, is stored on it and is never judged again by a run.

*2026-12-12*

Open item #87. The splitter's midnight test and the night counters do not read `Nasha:Logbook:BoatTimeZone`; they read the zone stored on the segment.

- **From the position.** The splitter takes the zone at a Stay candidate's centre for the midnight test, and stores `StartTimeZone` and `EndTimeZone` (IANA ids) on every Leg (at its first and last position) and Stay (its centre, both the same). The lookup is the GeoTimeZone NuGet package (MIT, pinned 7.0.0), an offline lookup, behind `IPositionZones`.
- **Fallback.** `Nasha:Logbook:BoatTimeZone` is used by the splitter only when the lookup cannot answer. It stays the zone the site shows times in.
- **Stored once.** A run keeps the stored zones of a segment with an unchanged id, as it keeps the Owner's choices; a stored id this machine does not know counts as absent. Only `--rebuild` derives them again, so a package upgrade or a changed setting never changes a stored segment or a counter. A segment with no stored zone is read with the zone derived from its position.
- **Nights** are local midnights between a Stay's stored start and end in its stored `StartTimeZone` (no separate nights field), by kind.
- **Never public, never in an API response.** A zone id is coarse location: it is on neither `PublicStay` nor `PublicPassageFeature`, and no response carries it (no OpenAPI or generated-client change).
- **Country.** `StartCountry` and `EndCountry` (ISO 3166-1 alpha-2, decision #131) are stored on every segment the same way as the zones, kept by an ordinary run and internal.
- **Why:** the boat crosses zones, and one setting re-judged all history whenever it changed or any recount ran.
- **Rejected options:** a zone per vessel setting read at every recount (the problem); storing a nights count (derivable, and it could drift); showing the zone in the where-we-are views (not wanted).
- **Status:** Decided

<a id="decision-114"></a>

### 114. Nights on passage: a fourth night counter, the local midnights inside every stored Leg, live and public like the miles.

*2026-12-12*

Navin: the Atlantic and the Pacific are nights too, so the nights are counted on passage as well as at anchor, on a mooring and in a marina. Detail: [GPS fix processing §7.1](../architecture/gps-fix-processing.md#71-what-is-counted), [lifetime stats guide](../guides/lifetime-stats.md).

- **Definition.** For every stored Leg that starts at or after `Nasha:Stats:Since`, closed, open and hidden alike, the number of local midnights between its start and its end, in the Leg's stored `StartTimeZone` (`LegStaySplitter.LocalMidnightsBetween`, the Stay nights' own rule, so a daylight saving change and a skipped midnight behave alike). A Leg with no stored zone is read with the zone derived from its start position.
- **Approximate by design.** Through several zones the count is off by at most one night per zone change, and the ship's clocks are not modelled.
- **Where.** `NightsOnPassage` on `LifetimeStats`, in the stored record, `LifetimeCounters.All` (`nightsOnPassage`), the public stats response and the generated client, the stats audit entry (counter names only) and the `tracking stats` output. Its source label is `stored-legs-3`: the number after "legs" is the version of what the stored Legs are read for, and the miles and passages stay `stored-legs-2`. The public page does not show it yet (no component changed).
- **Exposure.** The same live, no-delay public exposure as the miles and the Stay nights that Navin accepted in decisions #98 and #108: it is a count, with no time or place. A record without the counter reads 0 until the next processing run or `tracking stats --apply` writes it.
- **Status:** Decided

<a id="decision-117"></a>

### 117. Logbook search (P7) reads note text, matches every word across a project, its tasks and its notes, never reads Money, and returns every match.

*2026-12-12*

Navin's decisions of 2026-12-12 (backend only; the search box on the site comes later). Requirements: P7, A5. Detail: [architecture §8, Search](../architecture/architecture.md#search-p7-decision-117).

- **What is searched:** a project's title, description, blocked reason and category; a task's name and notes; a note's text and its link titles. Not photos, PDFs, file names, captions or link addresses, and not people's names. The ship's log (P6) has no stored type yet, so it is not searched; adding it later is one more source.
- **Money never:** a budget, a currency, a note's `cost` and the totals are never searched and never leave in a way a search could probe, for any role, because only Editor and Owner may see Money (decision #36): Editor and Crew get the same matches, and an answer is exactly the projects list's item with `money` null below Editor.
- **Match rule:** as the settings page search: trimmed, lowercased, split on whitespace, every word a substring, any order, no accent folding or fuzziness, no ranking. A project matches when every word is found somewhere in its combined text, tasks and notes (words may match in different places); `matchedIn` names the parts, never text.
- **Every match, no paging:** all matching projects, Completed and Cancelled included, latest update first with the id breaking ties. Only a sanity ceiling stops a runaway answer (`truncated` says so). Query length and word count are limited, and the route has its own rate limit (the values are in architecture §8).
- **How:** one read of the vessel's text and matching in memory, the same code for Cosmos, SQLite and in-memory stores. No query text ever reaches a database query, a log line, an audit entry or an error message.
- **Why:** at this boat's size (hundreds of projects, thousands of notes) it is the simplest thing that is certainly the same in every store; a `CONTAINS` query per word would scan the same documents and need its own Cosmos-only test.
- **Rejected options:** per-word Cosmos `CONTAINS` queries with an intersection in memory (more code, same scan, store-specific results); a search index now (more to run for a few thousand notes); searching Money so Editors can find "$400" (a probe for Crew-hidden data, and Money search was not asked for).
- **Status:** Decided

<a id="decision-118"></a>

### 118. Passage log runs: two ways (Process positions and Rebuild), the unprocessed GPS fixes derived from the data, a restart at the newest segment, and a live run that may be a few minutes off near a stop or start until a Rebuild.

*2026-12-12*

Navin's decisions of 2026-12-12 (open items #85 to #94).
Detail: [GPS fix processing §3.5 and §3.6](../architecture/gps-fix-processing.md#35-the-two-ways-to-run-the-queue-budget-and-the-late-signal).

- **Two ways only.** Process positions (the queue, the button and `NashaApp tracking process` without `--rebuild`, one code path) processes what is unprocessed. Rebuild purges and recomputes everything, with the Owner-choice carry-over and its warning.
- **Unprocessed is derived, not stored:** any GPS fix newer than the end of the newest stored segment. The run record keeps `Requested`, `PositionsPending` and `StatsPending` (which steps are owed) and `LateGpsFixes` (a count).
- **Restart.** A run restarts at the start of the newest stored segment, with the one before it as context for the cleaner and the first speed; with no segment stored it reads from the first GPS fix. There is no restart margin, step-back, version guard or lease heartbeat (a Rebuild reads only what Cosmos holds and takes seconds to a minute; if it outlives `RunLease`, raise the setting).
- **Known limit.** The hysteresis moves a stop or start label back once confirmed, so a live run whose data ends within `MovingSpan` of a flip can leave a Stay end and a Leg start a few minutes late (with another Leg id; the Owner's choices carry over). A Rebuild gives the correct result and is the repair.
- **Checkpoint.** An open Leg keeps `Segment.Checkpoint` (`SegmentCheckpoint`): the time and position of a settled GPS fix (the latest moving one, with no stop pending and no gap after it, at least `MovingSpan` plus `Gap` older than the last) and the additive totals through it, so a 30 to 45 day passage (6,500 to 32,000 GPS fixes) is not read again at every run. It is an optimisation, not an exactness guarantee; a checkpoint that does not match the GPS fixes is refused (`ResumeRejected`). A Stay has none: a long open Stay restarts at its own start (a month at anchor is about 4,300 GPS fixes per run at a 10 minute interval, accepted). It is in no API response, public type, log line, audit entry or run summary, and a Rebuild writes a fresh one.
- **Late GPS fixes** (older than the end of the newest segment) are never reprocessed silently: the ingest counts them, audits the count, the run record keeps it, the Process card shows it ("run Rebuild") and the import prints it. A Rebuild is the explicit way, and clears the count it saw.
- **A Stay kind change** asks for a stats-only run that reads no GPS fix. The stats step is a full recount of the stored segments (small data, so it cannot drift); if a stats-only request is pending and a GPS-triggered one arrives, both steps run, and a failing passage log step cannot block a recount asked for alone.
- **The queue time budget.** The loop works in chunks (each written before the next) and stops `Nasha:Tracking:Process:QueueStopMarginSeconds` (default 10) before the run budget. The queue requeues the rest (a throw on failure, so the queue retries and in the end poisons the message); the button stops and says to press again; the CLI loops by itself, each loop taking and releasing the lease, and a rebuild renews its lease because it cannot stop part way. The run budget's lowest value is 15 seconds, so the margin always fits.
- **Data retention.** The planned archive's Cosmos TTL will be 90 days, so live processing must never need GPS fixes older than the TTL, and the TTL must exceed the longest passage (45 days) ([position data §4](../architecture/position-data.md#4-index-and-ttl)).
- **Why.** Active development: data is rebuilt after every major decision, so version skew, rollbacks, hand-edited documents and exactness proofs cost more code than they protect. Re-reading every stored GPS fix at every run, and paying for all of it on a Stay kind change, is the cost to avoid.
- **Rejected options:** a margin and step-back on the restart (about 200 lines and a soak gate for a few minutes of error a Rebuild fixes); a dirty time stored on the run record or carried in the queue message (more state than the data already holds, and a lost message would lose it); reprocessing late GPS fixes automatically (it would re-judge history without the Owner asking); a chunked rebuild (its carry-over data lives in one process and a crash would lose it); incremental stats (they could drift for a few rows of savings); a checkpoint in a separate document (two writes could disagree after a crash); a daily or weekly recent-data rebuild (not needed yet).

- **Status:** Decided

<a id="decision-119"></a>

### 119. Days sailed: the distinct local calendar dates on which any Leg was underway, a fifth counter, API only.

*2026-12-12*

Navin's decision of 2026-12-12 (his option 1). Built like nights on passage ([#114](#decision-114)). Detail: [lifetime stats](../guides/lifetime-stats.md), [GPS fix processing §7.1](../architecture/gps-fix-processing.md#71-what-is-counted).

- **Definition.** For every stored Leg at or after `Nasha:Stats:Since` (closed, open and hidden), every local date from the date of its start to the date of its end inclusive, in the Leg's stored `StartTimeZone` (the fallback of nights on passage); the count of distinct dates (yyyy-MM-dd, compared as plain dates across zones). A one-night passage touches 2 dates, a 45-day passage 46; two Legs on one day count once.
- **Where.** `LifetimeCounters.DaysSailed` (`daysSailed`), source `stored-legs-4`, a new init property on `LifetimeStats` (a record without it reads 0 until the next recount), the public stats response and its pending answer, the audit counter names, the `tracking stats` output. No site UI yet.
- **Rejected options:** counting only the days with a Leg's GPS fixes (needs the position log, which the stats step never reads).
- **Status:** Decided

<a id="decision-121"></a>

### 121. One private, git-ignored working folder, `<repo root>/.nasha-data/`; the local database lives in `.nasha-data/localdb/`.

*2026-12-13*

- **Decided (Navin, 2026-12-13).** The repository is public, so everything private lives in one folder at its root that git ignores: the local SQLite file, raw payloads and media (`.nasha-data/localdb/`), the basemap files (`.nasha-data/basemap/`), and settings exports (`.nasha-data/settings-<env>.json`). Relative defaults resolve under the repository root (`NashaDataFolder`), found by the folder with `global.json`. A test fails if `.gitignore` loses the `.nasha-data/` line.
- **Git worktrees.** Each agent worktree has its own `.nasha-data/` and so its own database. The basemap and places files are not shared unless `Nasha:Basemap:Directory` and `Nasha:Places:File` point at the main checkout.
- **No migration code.** Data is rebuilt at each major decision.

- **Status:** Decided

<a id="decision-123"></a>

### 123. The CLI has no second confirmation: `--apply` alone confirms, and there is no `--confirm`, `--replace` or `--yes`.

*2026-12-13*

- **Decided (Navin, 2026-12-13): drop the double confirm, remove replace and yes.** `--apply` alone confirms: `settings set`, `settings reset`, `settings import` and `tracking process --rebuild` take no `--confirm`; `settings import` takes no `--replace` (an import writes only the keys in the file); the `users` verbs take no `--yes` and have no typed `yes` prompt.
- **What the dry run prints.** `settings set` and `reset` say when a change loosens an alarm or privacy setting; `settings import` marks each such line "loosens an alarm or privacy setting" and counts them; `tracking process --rebuild` prints the WARNING with the count of Owner-hidden Legs and Stays and Owner-set Stay kinds that would be lost. `--apply` then saves it. A file exported from another environment prints its warning, and `--apply` goes ahead.
- **Kept.** `--env prod`, the typed `prod` and the owner sign-in (`ProductionGuard`); `users remove`'s typed exact email; the HTTP API's `confirm` flags and the Rebuild button's second confirmation (`ProcessRunRequest.ConfirmHiddenLoss`, `SettingsEdit.Confirm`), which the CLI sets itself.

- **Status:** Decided

<a id="decision-125"></a>

### 125. The Process positions and Rebuild buttons queue the work and answer 202; a press sends its own message at once; a failed Rebuild is aborted (no retry, alert at once) and shown once to the Owner, then acknowledged.

*2026-12-13*

- **Decided (Navin, 2026-12-13): "both button presses, Process and Rebuild, should put a message on the queue and let the user know that it has been triggered; there is no need for the user to wait on the processing; the Rebuild should have the same warning as before."** `POST /api/tracking/process` checks the role, the `confirm` and the hidden-loss warning (`confirmHidden`), records the request on the run record and sends ONE message, then answers 202 `queued`. It never runs the processing in the request.
- **The one rule.** `ProcessRequestHandler` is the only caller of `ProcessRunner.RunAsync`; the command line (`tracking process`, `tracking stats`) runs its own steps in process through `RunHandStepAsync`.
- **Where the request lives.** On the run record, not the message (which stays `{ vessel }`): `RebuildRequested`, `RebuildConfirmHidden` and `RequestedBy` beside `PositionsPending` and `StatsPending`. The handler's lock-taking write reads them, so a Rebuild runs as the pressing Owner with their answer to the S5 warning. A press while a run holds the lock queues and is put back by the handler; there is no 409 for a press.
- **A press sends its own message at once,** even when the delayed batching message is waiting; a `PressRequested` flag on the run record keeps two quick presses to one press message (their flags merge). New GPS fixes still batch behind the delay. The press message and the delayed one never do the work twice: the lock and the flags decide, and the second finds nothing owed.
- **A failed Rebuild is aborted, not left owed.** The run clears `RebuildRequested` when it ends, finished or not, and records `RebuildFailure` (short plain message, who asked, when). The handler raises the `ProcessRequestPoisoned` alert line at once and returns normally, which deletes the message, so the queue does **no** retry of the Rebuild; if the runner throws instead, the request is already cleared and the queue's retries run an incremental run. A stale request can never rebuild on the next GPS fix.
- **The card** says "Triggered" and follows the run by reading `GET /api/tracking/process/last` about every 5 seconds (about 3 minutes at most). It shows a failure as an error, in words that promise nothing about what was left (after a purge the passages may be incomplete), then calls `POST /api/tracking/process/failure/acknowledge` (Owner only, role first, matching the failure's time). `GET last` never writes; once acknowledged no browser shows it again.

- **Status:** Decided

<a id="decision-126"></a>

### 126. A Leg starts at the previous Stay's last GPS fix and ends at the next Stay's first: the boundary GPS fix is in two segments (splitter rules version 7).

*2026-12-13*

- **Decided (Navin, 2026-12-13, after reading the code).** A Leg that follows a Stay starts at the Stay's last GPS fix, and a Leg that is followed by a Stay ends at that Stay's first, so that one GPS fix is in two adjacent segments: the step between a Stay's last GPS fix and the Leg's first is in the Leg, with its distance, time and map line. The Stay itself is what `MarkStays` decided (its count, centre, radius, first and last). Every other accepted GPS fix is in exactly one segment, except the GPS fixes of dropped short Legs.
- **Only inside the gap setting.** A boundary GPS fix is shared only when the time between the two GPS fixes either side of it is not longer than the gap setting; across a longer gap nothing is shared, because the boat may have sat still with the tracker off (decision #129). The first Leg of a window and a Leg after a dropped Leg have nothing to share. A dropped short Leg is judged on its own GPS fixes (the minimum is unchanged) and its neighbouring Stays share nothing.
- **The numbers.** The Leg's start and end time, position, zone and country come from the shared GPS fixes; its distance includes the departure and arrival steps, and both count as moving time; its `GpsFixes` counts every GPS fix in its range. Passages and nights mean what they meant; the stats source names are unchanged. The public line of a Leg is its cleaned GPS fixes from start to end, so it includes the Stay's last GPS fix; Stays are published as their own item under the same delay, hold-back and zone rules, and the Leg line goes through the zone trimmer, so no privacy rule differs.
- **Applied by a Rebuild.** A Leg's id is made from its start; an Owner-hidden Leg stays hidden by the overlap rule (Leg against Leg).

- **Status:** Decided

<a id="decision-128"></a>

### 128. The Functions timeout is 10 minutes, and one Process run may use up to 9.

*2026-12-13*

- **Decided (Navin, 2026-12-13, open item #108 option (a): "lets start by increasing our function timeout").** `Webs/NashaFn/host.json` `functionTimeout` is `00:10:00`: a fixed bound (never -1), well under the 60 minute scale-in grace, with room for a Rebuild. It is app-wide because the isolated worker has no per-function timeout; HTTP functions are still cut at 230 s by the load balancer.
- **Process settings follow.** The run budget range is 15 to 540 seconds, default 240; the run lease default is 12 minutes; start-up validation refuses a lease that is not longer than the budget plus the stop margin. The values are owned by the [settings reference](../guides/settings-reference.md).
- **Also.** The chunk and requeue design and `maxDequeueCount` 3 stand; the Rebuild is one pass that cannot stop part way (chunking it is the rest of open item #108).
- **Status:** Decided

<a id="decision-129"></a>

### 129. A sat-still gap belongs to the Stay: the Stay's time runs to the first GPS fix after the gap.

*2026-12-13*

- **Decided (Navin, 2026-12-13): "make the fix".** The GPS fix after a gap is judged on its own speed, so a tracker that sends one arrival report and one departure report with hours of silence between would leave a one-GPS-fix stop with no duration: the Stay test would fail and a real Stay would vanish (its Legs merge).
- **Rule.** When a stopped stretch ends at a gap longer than the gap setting whose average speed is not above the moving speed, the Stay candidate lasts until the first GPS fix after the gap (the usual "leaving time" of stay point detection). That time is used for the stay-minutes test, the midnight test and the Stay's `End`. The GPS fix is **not a member** (it keeps being judged on its own speed and starts the Leg), so members, count, centre, radius and `EndPosition` are unchanged, and nothing is shared at that boundary. Under-way gaps, diameter breaks, ordinary movement and the end of the data are unchanged.
- **Applied** by the next Rebuild (decision #127).
- **Status:** Decided

<a id="decision-131"></a>

### 131. The country of a segment is the country of the nearest GeoNames place within 3 km, else within 12 nautical miles, read by range from the GeoNames PMTiles file; countries visited counts the distinct stored countries.

*2026-12-14*

- **Decided (Navin, 2026-12-14, open items #88, #90 and #111; [Trial 7](../plan/trials.md#trial-7-place-names-from-our-own-map-tiles) question 5).** The country of a Stay (at its centre) or of a Leg end is the ISO 3166-1 alpha-2 country of the **nearest GeoNames place that has a country**, within 3,000 m; if there is none, within 22,224 m (12 nautical miles, because anchorages are in the sea); otherwise null (open ocean). Places that GeoNames gives no country (mostly undersea) are skipped. A territory is its own country (Puerto Rico, the British Virgin Islands, Turks and Caicos). The counter only needs the code; no country name is stored.
- **Stored like the zone.** `StartCountry` and `EndCountry` on the segment (a Leg at its first and last position, a Stay at its centre) are internal: in no API response and never in the public answer. An ordinary run keeps a stored country, a Leg's end country moves with its end, and only a Rebuild derives them again. A file that cannot be read gives null with one warning, and the run succeeds.
- **The file.** `allCountries.pmtiles` (vector tiles, zoom 11, layer `places`, built from `allCountries.zip`; [Place index](../guides/place-index.md)), read by byte range: the file the Owner chose (`Nasha:Places:GeoNamesFile`, decision #132) in the private `basemap` container with the host's managed identity, or `Nasha:Places:File` on a local host. The same file will serve a segment's place name; that is not built yet.
- **Where it runs.** The splitter stays pure and does no lookup; `PassageLogProcessor` sets `StartCountry` and `EndCountry` after the split, async (the rule is async all the way down).
- **Reader.** `PmTilesReader` and `MvtPointReader` in `Libs/NashaLib/Mapping/GeoNames/` are our own (about 300 lines): no maintained package reads a private blob by range with the host's identity and decodes one layer without bringing NetTopologySuite and protobuf-net 2.4.0.
- **The counter.** Countries visited is the number of distinct non-null stored countries over every stored Stay and the start and end of every stored Leg from `Nasha:Stats:Since` (open Leg and hidden segments included), source `stored-countries-1`. A segment with no stored country counts for nothing until a Rebuild fills it.
- **Rejected options:** Natural Earth polygons with a point-in-polygon test (a GeoNames index serves the country and the place name from one file); map-tile place labels (they carry no ISO code); the time zone's country (a zone serves several); a hosted geocoder (a third party would see every position); counting countries a Leg only crosses (the polygons would have to be walked along the track).

- **Status:** Decided

<a id="decision-132"></a>

### 132. The basemap and GeoNames files are chosen by the Owner from the dated files in the container; there is no fallback.

*2026-12-14*

- **Decided (Navin, 2026-12-14).** The Owner chooses the map file (`Nasha:Basemap:TilesFile`, "Basemap file in use") from the files named `maptiles-<yyyymmdd>.pmtiles`, and the GeoNames places file (`Nasha:Places:GeoNamesFile`, "GeoNames file in use") from the files named `geonames-<yyyymmdd>.pmtiles`, both at the root of the private `basemap` container (eight digits, not a checked date; one shared pattern in `DatedFiles`). A name that does not match is refused on save, and a stored one that no longer matches is refused when read.
- **No fallback, no guess.** `current.json` is removed, Azure has no default file (`tiles.pmtiles` is Local only, where the host serves the local folder) and nothing is chosen automatically, even with one file in the container. With no valid choice the token call answers 404 with a plain message and logs one warning per cache lifetime, the map shows "The map is not set up yet.", the country lookup answers null for every point with one warning (Process and Rebuild carry on), and the Owner's row shows a warning in the same words. The listing of the container is cached for 5 minutes (`BasemapApi.ListingCacheLifetime`) so no request makes a call to storage.
- **Removed.** The "Refresh basemap" action row (it did nothing), the `current.json` read, its cache and its tests. The host-start warm-up stays for both files: the map one reads the chosen file, checks the listing and signs the first token; the GeoNames one reads the chosen file's header and root directory in the background.
- **Settings page.** The unit text of a number (minutes, hours) moves under the number box, centred, so the minus, number and plus keep one line on a phone.
- **Status:** Decided

<a id="decision-133"></a>

### 133. A Stay's country and place name are derived from the GeoNames file and stored on Stays only; the place is public with the Stay, the region text is computed from the last public GPS fix; the map layers (GeoNames places, Seamap seamarks) are display switches chosen by the Owner.

*2026-12-14*

- **Decided (Navin, 2026-12-14, open items #90 and #70 (first half), #112).** Names are **derived** from the GeoNames PMTiles file ([place index](../guides/place-index.md)), never typed in; a Rebuild with a newer file refreshes them. This narrows decision #131 (which stays as written): the country is no longer on a Leg.
- **Country and place on Stays only.** A Stay stores `Country` (the ISO code from its centre, the same nearest-place rule and two radii as #131, internal, never public) and `Place` with `PlaceSource` (the name from its centre; the source is the shared enum `ValueSource`: Default, Detected, Owner, renamed from `StayKindSource`). A Leg stores neither: its start and end can lie inside a privacy zone the public view trims, and a name from the untrimmed end could name a place the zone hides. The Countries visited counter counts distinct Stay countries and nothing else, so it reads 0 until the production Rebuild. `SegmentBuiltEvent` loses its two always-null country fields (open item #112).
- **The place name.** The first kind in this order that has a place within its radius wins, and its nearest place gives the name: marina (300 m), anchorage (1,000 m), harbour (1,000 m), bay (3,000 m), island (3,000 m), town (5,000 m); a town counts at a population of at least 1,000 or within 1,000 m. Nothing in range gives none. The numbers are fixed limits in code (`PlaceNameRules`), listed in the settings reference. The name is the GeoNames `name` column, trimmed, at most 120 characters.
- **It follows the Stay kind.** An `Owner` place and source are never overwritten by an ordinary run, an upsert or a Rebuild, and a Rebuild carries them to the new Stay by id and by overlap with the same warning and confirmation as the kind; a `Detected` one is replaced by a newer lookup and a null lookup clears it. Editing by hand is not built; the source and its protection are, and are tested by writing an `Owner` value directly.
- **Who sees it.** The place is public exactly when the Stay is public: it is a field of the same public Stay record, so the delay, privacy zones, hold-back, the hidden flag and a zero delay act on it as on the position, with no second rule or code path. `PlaceSource` and `Country` are in no public type. The Owner, Editor, Crew and Lookout get the place and its source with the kind on the segments answer. The site uses the name as the Stay's title wherever it has one (the word "Stay" only when there is no name).
- **The region text.** `GET /api/public/site` gets a computed `region`: the region name (GeoNames `admin1`, a tile property added in the convert step), else the English country name (a committed table, `CountryNames`; `RegionInfo` depends on the host's ICU data), at the **last public GPS fix** taken from the public passages source, so it can never name a place the public cannot see. It is not stored. The record is the catalog-backed fields plus a named list of computed fields, pinned by a test. Showing it on the site is a later change. It needs the one independent location review (open item #118).
- **Map layers.** The Owner chooses a Seamap file like the others ("Seamap file in use", `seamap-<yyyymmdd>.pmtiles`, no fallback; the local option is `LocalSeamapFile`), and four published display switches (GeoNames and Seamap, public and private map, off by default) say whether each layer is drawn. They hide and protect nothing: the map token already reads the whole container. The chart's sprites and fonts come from our container, never openwaters.io. The Default map view setting is removed (it had no reader).
- **Rejected options:** a Leg start and end name (a privacy-zone leak); a stored region (it would have to be recomputed for every public rule change); `RegionInfo` for country names; an online geocoder (a third party would see positions); a crew route for the switches (they are not sensitive).
- **Status:** Decided

<a id="decision-134"></a>

### 134. A Leg is titled from the places of the Stays around it, derived when read; the public title is built on the server from public Stays only.

*2026-12-14*

- **Decided (Navin, 2026-12-14, open item #122).** A Leg sits between two Stays. Its title is derived whenever it is read, never stored: "X to Y" (place of the Stay before, place of the Stay after), "From X" (an open Leg, or the Stay after has no usable name), "To Y" (the Stay before has none, or the first Leg of a history), "Round trip from X" (the same name at both ends), else "Leg N". A whitespace-only name counts as none. A Leg never guesses a destination.
- **Public.** The public title is built by `PublicPassagesBuilder` and sent as `Title`, only from Stays the public may see (the same list that gives the public Stays: not hidden, not in a privacy zone, past the delay and the hold-back, not open, not the newest). A neighbour that is not public gives no name and the search never steps over it. A Leg that is public before its next Stay is gives "From X". A zero delay follows the existing rules. The Owner and crew titles use every Stay, built in the site from the segments answer.
- **This narrows decision #133**, which rejected a Leg start and end name because a name taken from a Leg's own end could lie in a zone the public view trims. A name taken from a public Stay's record cannot, so no new leak path exists, and the leak test pins it.
- **Rejected options:** a stored title or a new setting (derived instead; hand editing is open item #120 and will flow through); building the public title in the browser (the browser would hold names of Stays the public must not see).
- **Status:** Decided

<a id="decision-135"></a>

### 135. Points and headlands are a place kind: `point` (T.PT, T.PTS, T.CAPE), ranked after island and before town, 3,000 m.

*2026-12-14*

- **Decided (Navin, 2026-12-14, open item #122 follow-up).** A new `PlaceKind.Point` maps the GeoNames codes T.PT (point), T.PTS (points) and T.CAPE (cape); no H. or S. code maps to it. In the order of decision #133 it ranks after island and before town, with the radius `PlaceNameRules.PointMetres` (3,000 m). The other radii and the town cut-off are unchanged. Reason: a Stay beside a headland had no name, because the nearest named features were an unmapped headland, a settlement just outside the small-town rule and an island outside its radius.
- **Everywhere the table lives:** the C# `PlaceKinds`, the site's `place-kinds.ts` (a colour, a checkbox in the analyzer and the map filter), [place-index.md](../guides/place-index.md) and the settings reference.
- **Rejected options:** loosening the small-town rule or the island radius (they would name neighbours); ranking a point above a bay or an island (those are larger, steadier names).
- **Status:** Decided

<a id="decision-136"></a>

### 136. A fourth Stay kind, Laid up, is detected from the Stay's nights, hidden until the Owner shows it, and counts in no night counter.

*2026-12-14*

- **Decided (Navin, 2026-12-14, open item #123).** A boat that sits in a marina for a year, tracker on or off, must not read "Stay, 400 nights" or add about 400 to the marina nights. `StayKind` gets `LaidUp` (stored and wire name `stayKind`, label "Laid up"). `StayKindDetector.Guess` returns (LaidUp, Detected) when the Stay's nights reach the setting `Nasha:Tracking:Segments:LaidUpNights` (default 60, 1 to 3,650, Owner editable), counted as the lifetime counters count them (local midnights in the Stay's own zone; an open Stay on its span so far); every other Stay is Marina (Default) as before. The threshold reaches the splitter through `SegmentOptions`, so the splitter stays pure. No other detection is built (open item #100 stays a later idea).
- **Hidden by default.** A Stay the detector marks Laid up is created with `PublicVisible = false`; the Owner shows it with the eye. No new stored field: the detector always hides a Laid up (Detected) Stay, so a stored visible one can only be the Owner's show. A Rebuild carries that show by id, a normal run keeps the stored flag, a Stay that turns Laid up in a run is hidden at once (fail closed), a Rebuild that moves a Stay's start forgets the show (hidden), and "hidden wins" (by id and by overlap) is unchanged. An Owner-set kind is never overwritten, as before.
- **Counters.** A Laid up Stay's nights count in none of the three night counters and there is no new counter; the nights' source id is `stored-stays-2`.
- **Display.** The title stays the place name; the kind reads "laid up"; the row and card show its dates and no night count. A hidden Stay names no public Leg, so the public Leg beside it reads "From X"; the Owner and crew Leg titles still use it (decision #134).
- **Rejected options:** a separate counter for laid up nights (not wanted); detecting by tracker gaps (the tracker may be on); a stored source for the visibility (the inference above is enough and fails closed).
- **Status:** Decided

<a id="decision-137"></a>

### 137. No rule, detector, formula or source version is tracked anywhere; after a change that destabilises derived data a Rebuild is always run.

*2026-12-14*

- **Decided (Navin, 2026-12-14).** Rebuild is cheap right now and never drives a decision. We track no rule, detector, formula or source version on any segment, stored record or API answer, and nothing checks for old or newer data: a stored record says what it holds, not which rules or formula produced it.
- **What a change asks for.** After any change that destabilises derived data (the rules, the thresholds, the Stay kinds, a formula, or the source of a derived number) a Rebuild is always run. An ordinary run builds only what is new from the current rules; only a Rebuild re-derives everything.
- **Why:** Pre-production, the data is rebuilt after every major decision, and a version stamp has no reader: nothing refuses, marks or branches on it, so it only adds state to keep in step.
- **Rejected options:** a rule-version field on each record (more state, and nothing reads it); an all-or-nothing version guard (it left the public answer empty until a Rebuild ran); a stale marker per segment (it needs a reader and a way to clear it, for data a Rebuild replaces anyway).
- **Status:** Decided

<a id="decision-138"></a>

### 138. The cruising region is an Owner setting served by the public site answer; the Where we are heading uses the computed region of the last public GPS fix.

*2026-12-14*

- **Decided (Navin, 2026-12-14).** The cruising region (`Nasha:General:CruisingRegion`, Settings, General, Season card) is an Owner setting. It is served as `cruisingRegion` by the anonymous public site answer (`GET /api/public/site`, [decision #104](#decision-104)) and shown verbatim on the landing page, the boat intro, the Explore card and the Where we are season card. Pages are built static, so each text comes from the browser's fetch of that answer; until it arrives, or when it fails or is empty, the page shows its empty form (no cruising clause, "Being planned.", or "Where we are").
- **The Where we are heading** uses the computed `region` of the last public GPS fix ([decision #46](#decision-46)), never the setting. The region text is the state name for a US place and the country name everywhere else; the first-level name is not used outside the United States, because it can be a district or an island group.
- **Why:** The Owner wants to say what the season is ("Florida and Bahamas") without it being tied to the last public GPS fix, while the heading stays tied to where the public data actually is.
- **Rejected options:** the setting as the heading (it would say a region the public track does not show); a built-in constant on the site (it was never the Owner's text and went stale).
- **Status:** Decided

<a id="decision-139"></a>

### 139. The boat time zone is derived from the last GPS fix a process run handled and stored by the system, not set by the Owner.

*2026-12-15*

- **Decided (Navin, 2026-12-15).** `Nasha:Logbook:BoatTimeZone` is written by the system, never by a person. At the end of a process run (and of a Rebuild) that handled new GPS fixes, the server takes the last valid GPS fix the run handled, makes one lookup of its zone (`IPositionZones`, the lookup the splitter already uses), and stores the result in the settings store only when it differs from the stored one. Many GPS fixes in one run cause one lookup and at most one write; a run with no new GPS fix writes nothing; a Rebuild re-derives it from the newest GPS fix. When the lookup cannot answer (open sea) the stored zone is kept, and when none was ever stored `LogbookOptions.DefaultBoatTimeZone` applies. Every reader gets it through the settings reader as before, and it stays crew-only.
- **Unchanged:** the splitter's per-segment zone (the zone stored on each Leg and Stay from its own position, [decision #112](#decision-112)) and the public UTC rule: no public answer carries the zone.
- **Why:** the boat moves, so a zone typed in once is wrong after the first long passage, and nobody should have to remember to change it.
- **Rejected options:** a lookup of the newest stored GPS fix on every read (a store read per request for a value that changes a few times a year); a lookup per GPS fix while processing (thousands of lookups for one answer); keeping the Owner's dropdown with the system value as a default (two writers for one value).
- **Status:** Decided

<a id="decision-140"></a>

### 140. svnasha.com serves the same site from the same static web app, with no redirect; the canonical host stays www.sailingnasha.com.

*2026-12-15*

- **Decided (Navin, 2026-12-15).** `svnasha.com` and `www.svnasha.com` are custom domains of `svnasha-swa` (Standard allows five), with their records in the `svnasha.com` Azure DNS zone (`sub-paid` / `rg-sub-paid`), written by the existing modules from `main.bicep` ([deploy §5.4a](../runbooks/deploy.md#54a-the-second-domain-svnashacom)). They show the same pages and the same `/api` as `sailingnasha.com`; no domain redirects to another.
- **Canonical host unchanged:** every canonical link, `og:url` and the sitemap are built from the fixed `SITE_URL` (`https://www.sailingnasha.com`), not from the request host, so search engines and link previews still treat `www.sailingnasha.com` as the one address ([site-plumbing §1](../architecture/site-plumbing.md#1-canonical-addresses)).
- **Consequence:** Static Web Apps redirects every other domain to the app's *default* domain when one is set. The default (`www.sailingnasha.com`, deploy §5.4 step 6) must therefore be unset, which also ends the bare `sailingnasha.com` to `www` redirect: it serves the same pages too.
- **Why:** both names are the boat's; visitors who type either get the site without a hop.
- **Rejected options:** a redirect from `svnasha.com` to `www.sailingnasha.com` (not wanted); a second static web app (a second deploy target for the same content).
- **Status:** Decided
