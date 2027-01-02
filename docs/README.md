# SV Nasha documentation

> Last updated: 2027-01-02 (the Money card is built; earlier: settings set by hand in a new site; earlier: nobody is forgotten: accounts are disabled, never deleted; earlier: the one-file archive is integrated: audit part, people map, reminders; earlier: a caption or a link's title is changed from the site and by the assistant with `update_attachment`; every attachment, a link included, works the same; earlier: 2027-01-01, Tools in Inventory built on `demo/tools`: a kind, a price, links and files; earlier: 2026-12-31, fifteen connector write tools of exposure levels 1 to 3 built, not yet deployed; earlier: the email move is finished and its stages are removed from the deploy script and runbook; earlier: 2026-12-30 (Spares and inventory is built and merged on the `demo/inventory` branch: the store, the API, the page, tests, `/logbook/inventory/` in the visit allow-list; Bicep sets the alarm email settings; the email domain is svnasha.com, staged deploy documented; the code and tests use `www.svnasha.com` as the canonical address; the docs review: statuses of built features, the site's address `www.svnasha.com`, the architecture map; earlier: 2026-12-30, the AI assistant connector's read tools; earlier: 2026-12-29)

This is the table of contents for every project document. **Add new documents here** when you create them.

The flow: a **feature** in [features](features.md) says what we build and why; an **architecture document** under [`architecture/`](architecture/) says how it is built; the **code and tests** cite the architecture document and section in the `Reference` block of their file header (`docs/architecture/tracking/gps-fix-privacy.md section 9`, one path per line).

## The project in brief

SV Nasha (Sailing Vessel Nasha, www.svnasha.com) is the website, logbook and boat-monitoring system for a 2020 Lagoon 42 catamaran. Its hailing port is Seattle, WA, and she is currently in Florida. The name comes from **Na**vin and **Sha**nnon. The system carries alarms and remote commands for a real boat and publishes information about real people, so safety and privacy outrank convenience. The boat side (gateway, Signal K, Victron Cerbo GX) is out of scope here: the server defines the contract ([boat check-in](architecture/boat/boat-checkin.md)) and the boat devices meet it, so server options are judged without regard to boat-side effort. Signal K data arrives as JSON deltas in metric (SI) units.

## Current status and next steps

Settings set by hand (2027-01-02, built on `agent/settings-by-hand`, not yet merged): the alert recipients and the three map-file choices are flagged in the catalog, left out of settings export and import, and named at the end of the dry run, so a restore into a new site is no longer refused for them ([settings section 11](architecture/settings/settings.md#settings-set-by-hand-in-a-new-site)).

Nobody is forgotten (2027-01-02, built on `agent/never-forget`, not yet merged or tried against a real tenant): an Entra account is disabled, never deleted, so `users remove` is replaced by `users disable` and `users enable` (roles kept; the person document mirrors the account in `disabledAt`, which keeps a disabled person out of the assignee picker and the alert recipients), and the former-person concept, `logbook retire-person` and erasure are gone, with the "(former)" label and the `assignedToFormer` and `authorFormer` fields. `NashaApp import` on production creates a disabled, uninvited account for every person in the archive before it writes (a tenant write with its own typed confirmation; a person with no stored email stops it). The Graph create of a disabled account is written and unproven: the trial is in [people](architecture/people/people.md#trial-disabled-accounts-with-no-invitation). The archive review's corrections (2027-01-02): a sign-in never clears the disabled mark; the import refuses a document row that contradicts its body or the manifest, checks each file's SHA-256 as it uploads and caps file size ([the SQLite archive, section 7.5](architecture/export/sqlite-archive.md#75-what-the-import-refuses-before-it-writes)); `--as-vessel sim` into prod still asks the typed yes.

Every attachment works the same (2027-01-02): a file, a photo or a link is added through the note's or the item's one attachment route, read, retitled and removed by its own id; the `links` field of notes and items is gone and saving a note or an item never touches its attachments; the assistant adds any of them with `create_attachment` ([photos and attachments](architecture/logbook/photos-and-attachments.md#3-the-rules-for-attachments)).

The Money card (2027-01-02, built on `agent/money-integration` from three streams, not yet merged or deployed): one card on Projects, Maintenance and Inventory for Editor and Owner, with a period (Last 12 months by default) and a group (Total, Year, Month, Category; Series on Maintenance; Kind on Inventory), read from one new route `money`; everything is USD, so the project `currency` field, the dashboard's `money` and Inventory's Tools spent and Equipment spent are gone ([money card](architecture/logbook/money-card.md)).

Tools in Inventory (2027-01-01, built on `demo/tools`, not yet merged or deployed): an item is a Spare or a Tool, a Tool has a price and purchase date (Money area) and what they cost is on the Money card; every item can carry files, photos and links, with the assistant tools taking the new fields and item attachments ([inventory](architecture/inventory/inventory.md)).

AI assistant write tools (2026-12-31, built on `agent/mcp-write-tools`, not yet deployed or tried): fifteen tools of exposure levels 1 to 3 (creates of notes, tasks, spares and projects; readings; edits of tasks, notes, spares, projects, reading series and the latest reading; the spare count; a Stay's kind; the end of a Leg; the Reprocess failure notice) each forward to one existing write route as the caller, with no idempotency key (the API has none); nothing above level 3 and no delete ([the tools §9](architecture/common/mcp-tools.md#9-the-write-tools-built)).

Address and email (2026-12-30): the site is `https://www.svnasha.com` (the canonical URL, `SiteOptions.DefaultPublicUrl`, the sign-up and account links, the sitemap, CI and the publish checks), `sailingnasha.com` is a second name that serves the same site, and mail is sent from `svnasha.com`; the alarm email's sender and endpoint are function app settings set by Bicep, so a deploy keeps them ([deploy §5.3a](guides/deploy.md#53a-checking-the-email-domain), [domain and email](architecture/site/domain-and-email.md)).

The site, the logbook, the passage log, the people and settings administration and the Pushover test alarm are built; each feature's Status line in [features](features.md) says what is built, partial or planned, and open items say what is deployed.

Spares and inventory (2026-12-30, built, on the `demo/inventory` branch, not in `main`): spares are `spare` documents in the `logbook` container with dates as epoch milliseconds, five routes under `inventory` (Crew, Lookout, Editor and Owner read; only Editor and Owner write, including the count; everything else 404; NashaWeb refuses a caller before binding the body), and the Inventory page under the Logbook tab; export, import and `logbook verify` carry them. See [inventory](architecture/inventory/inventory.md).

Posts: the body is TipTap's JSON kept as one text the server never parses; the posts API, the stores, the photo routes and the pages (reader by TipTap's static renderer, TipTap editor, no preview pane) are built and in `main`. The editor has no photo description dialog (the image node keeps TipTap's own `alt` and `title`); photos resize with TipTap's Image `resize` option and align with the toolbar's align buttons ([post editor](architecture/site/post-editor.md)).

The Captain's Locker (2026-12-21, built, merged and deployed): the post kind `guide`, PDFs on posts with a seventh block `file`, the Locker list (`/locker/`) and the sheet page with the site's first print styles, a Boat page card, and `excludeKind` on the Journal route so the Journal never lists guides ([locker](architecture/site/locker.md)).

Maintenance (2026-12-21, built): a job is a project of a second kind, with repeat rules by days and by a meter, the next job written in one write with the completed one, overdue and due soon, the Maintenance page with the same cards, list and search as projects, and an Add reading button; a job's meter is a counter series of Readings and follows that series' audience, and a series has at most one open job; renewals (insurance, passports, the life raft) are jobs with one flag, a new date on completion and a Renewals due card on the Maintenance page (2026-12-30) ([maintenance](architecture/logbook/maintenance.md)).

Processing (2026-12-19, review R-002, R-009, C-001 and C-002): the run lock is a 60 second lease that the run renews after every successful operation (no timer, no setting), a lost lease stops the run, and the hide, the Stay kind and a run-read setting save take the same lock ([processing](architecture/tracking/gps-fix-processing.md));  a Reprocess is the ordinary chunked Process started at the oldest GPS fix, writing with `RefreshDerived`: it refreshes what a run derives and never overwrites the Owner's hide, Stay kind or place, and removes the stale ids once, at the end, so a failure, a host death or a late hide never empties the store, publishes a hidden Leg or loses an Owner choice ([matrix](architecture/tracking/reprocess-failure-matrix.md)); a run pins its end to the newest GPS fix time and goes to the end (no time budget); hide, Stay kind and the settings a run reads are refused while a run holds the lock ([processing](architecture/tracking/gps-fix-processing.md)). On 2026-12-20 a Reprocess also deletes a stored document with no readable span (review R-010 fixed; a hidden one is counted in the loss warning).

AI assistant connector (2026-12-29 to 2026-12-30, in `main`; the first five tools are deployed and confirmed by Navin in Claude.ai, the 14 read tools were deployed and tested under their earlier names; `list_spares`, the renamed tools and the new ones are built, not yet deployed): the official C# MCP SDK serves twenty-five read tools and, since 2026-12-31, fifteen write tools (exposure levels 1 to 3, built, not yet deployed or tried; the recorded rule is unchanged) on NashaFn (an HTTP trigger) and NashaWeb (`MapMcp`), each forwarding to the site's API class as the caller. Its server is `svnasha-web` in the `svnasha` tenant, so a token carries the site's roles; the Public caller is served, every tool is gated by the caller's roles, every call is audited, and the one scope is `mcp.access` ([connector](architecture/common/mcp-connector.md), [tools](architecture/common/mcp-tools.md)).

Export and import (2027-01-02, built on branch `agent/sqlite-archive-integration`, not merged): `NashaApp export [part]`, `verify <file>` and `import [part] <file>` write and read **one SQLite archive file** (dry run unless `--apply`, `--overwrite` replaces differing documents, files and GPS fixes but keeps the target's person fields, `--as-vessel`, `--person-map` overriding the map the import builds itself from the people who signed in, `--source-name`, `import people-map`, `logbook reassign-people`) over the parts documents, files, settings and audit (imported last, under `imported/`, never removable for the retention), on Local (SQLite or memory) and prod (Cosmos and Blob, Owner sign-in, the Owner's Reader role is in `storage.bicep`). Proved by unit tests, and on Local by a real-file round trip between two SQLite sites (every document, file and audit entry compared); **not run against real Cosmos or Blob**, and the audit append blobs under the immutability policy are untried. Design: [the SQLite archive](architecture/export/sqlite-archive.md), [export and backups](architecture/export/export-and-backups.md).

Planned and not built: the boat link (check-in, Signal K data, remote commands), real alarm sources and escalation, cameras and the equipment register. What is open, and who each item waits on, is the numbered list in [instructions/open-items.md](instructions/open-items.md): start every session there. The dated history of changes is in git.

Update this section at the end of each working session: one short paragraph, not a log.

## How the docs are organised

| Folder | What goes in it |
|---|---|
| [`features.md`](features.md) | **What** we're building and why: one entry per feature with its status, reasoning and rejected options (at the docs root) |
| [`architecture/`](architecture/) | **How** it's built: technology, components, data model, security, contracts with the boat. `architecture.md` (the overview and the map of every document) and `tech-stack.md` sit at the top; every other document is in a sub-folder named for the code area it describes (`tracking/`, `logbook/`, `content/`, `readings/`, `people/`, `settings/`, `mapping/`, `notify/`, `boat/`, `export/`, `common/`), plus `site/` for the website |
| [`instructions/`](instructions/) | **How we work and what is open**: open items, parallel work with agents, and trials not yet closed |
| [`guides/`](guides/) | **How to work on it**: developer setup, conventions, testing, the deploy procedure, the generated settings reference (the operations of every other area are in that area's architecture document) |
| [`site-design/`](site-design/) | **How the site looks** (its visual design, not an architecture document): brand, concepts (Shannon's concept PDF) and photos: the interim brand marks and the source photos (assets, not documents) |

**Conventions**
- Every document starts with a **Last updated** line with the date it was last changed. Every architecture document links back to its feature on its second line.
- Code, tests and docs cite the **architecture document and section** (a stable heading), never a requirement or a decision number. Code and tests cite it once, in the `Reference` block of the file header, not in comments. A change of a recorded reason goes into the feature as a dated note.
- Link between documents with relative links, so the links work on GitHub and in VS Code.

## Documents

| Document | Summary |
|---|---|
| [Features](features.md) | Every feature: status, who sees it, what it does, why (with the rejected options) and where it is designed |
| [Architecture](architecture/architecture.md) | The 30,000-foot view: components, the main request flows, the Azure resources at a glance, and a map of every architecture document |
| [Audit search](architecture/common/audit-search.md) | How the audit log is read back: the filter and cursor, the Cosmos copy for search, the command-line reindex, the Owner route and the assistant tool, and what is not recorded |
| [Storage](architecture/common/storage.md) | The data model: Cosmos containers and Blob containers, clients, timeouts, the media and audit containers |
| [Security model](architecture/common/security.md) | Roles and visibility by area, Azure access, deploys, local development and environments |
| [Boat check-in contract](architecture/boat/boat-checkin.md) | The check-in request and response, how the boat's token is checked and renewed, device credentials |
| [Technology and tools](architecture/tech-stack.md) | The technology stack, repo layout, Azure layout, CI/CD, local development tools, Claude Code setup, trials to run first |
| [Logbook](architecture/logbook/logbook.md) | The logbook API: routes, rules every operation follows, project notes and money, statuses, lists and paging, search, dashboard, limits, the generated client, storage |
| [People](architecture/people/people.md) | The people list built from sign-ins, person keys, `NashaApp users`, leaving, merging and erasing, the Owner's step-by-step for the Entra tenant and the people, and sign-in and how roles reach the API |
| [Readings](architecture/readings/readings.md) | Series of counters, gauges and events with their 90-day history, one writer for three sources, the boat's Signal K path as a feed, the audience and category of each series, the On board today tiles and the Add reading dialog; phases 2 and 3 built (maintenance follows a counter series) |
| [Spares and inventory](architecture/inventory/inventory.md) | The inventory design: spares with a count, a minimum and a location, Low stock, To buy and Recently used, the five routes, who may change a count and who edits items, and the Tool kind with its price, links and files (built) |
| [Maintenance](architecture/logbook/maintenance.md) | The maintenance design (built): a job is a project of a second kind, one per time it comes due, with the same cards, list and search as projects; repeat rules, meters, the due rules and the starting list |
| [Money card](architecture/logbook/money-card.md) | One Money card on Projects, Maintenance and Inventory: a period and a group, one route, everything in USD; the design and what is built |
| [Photos and PDF attachments](architecture/logbook/photos-and-attachments.md) | The upload flow, the browser pipeline, the attachment rules and where photo location lives, and removing orphan files |
| [Posts: the blog and the journal](architecture/content/posts.md) | The post schema (draft and published copies, audience), who may read and write, the API, the flow charts and the privacy rules |
| [Posts API: read, save, delete](architecture/content/post-api.md) | Routes 1 to 3 of posts: the public journal read with its cache rules, the save with its ETag, delete, and the audit actions |
| [Post storage](architecture/content/post-storage.md) | How posts are stored in the Cosmos `content` container, listed with a cursor and updated (last write wins, with an internal retry); the indexing policy and the local stand-ins |
| [Post photos: upload routes, browser helper, media code move](architecture/content/post-media.md) | Routes 4 and 5 of posts, the `uploadPostPhoto` browser helper, and the move of the shared media code from Logbook to `Common/Media` |
| [Settings](architecture/settings/settings.md) | How the settings system works: catalog, storage, saving, the API, the page, export and import |
| [Alarm delivery](architecture/notify/alarm-delivery.md) | Pushover, who is alerted, subscribing, the test alarm, escalation timing |
| [Alarms](architecture/notify/alarms.md) | The planned alarm state machine, types, the server's own alarms, and what must not happen |
| [GPS fix intake](architecture/tracking/position-data.md) | The GPS fix, the telemetry document, the Garmin mapping, the ingest core and raw payloads |
| [GPS fix processing](architecture/tracking/gps-fix-processing.md) | How a stored GPS fix becomes Legs, Stays and counters, and what to do when processing is stuck |
| [GPS fix privacy](architecture/tracking/gps-fix-privacy.md) | What may leave: the allow-list, the delay, zones, the rule order, hiding a passage, the leak checklist |
| [Reprocess failure matrix](architecture/tracking/reprocess-failure-matrix.md) | What a failed or killed Reprocess shows the public and the Owner, and the tests that prove it (with the purge-first history) |
| [GPS fix serving](architecture/tracking/gps-fix-serving.md) | The crew segments API, the latest GPS fix, the anonymous passages and stats routes |
| [Season timelapse](architecture/tracking/timelapse.md) | The season card on the stats page and its two endpoints |
| [Where we are](architecture/site/where-we-are.md) | The page, its cards, how the audience is decided, and the `TrackMap` component contract |
| [Basemap and places](architecture/mapping/basemap-and-places.md) | The PMTiles basemap, the token flow, dated files, and the GeoNames place index, and refreshing the map, GeoNames and Seamap files |
| [Public site values](architecture/site/public-site-values.md) | The one anonymous read `GET /api/public/site`, its caches and how to add a value |
| [Rate limiting](architecture/common/rate-limiting.md) | The one shared rate limiter and how the caller's address is read |
| [Observability](architecture/common/observability.md) | Trace references, timing, health, timeouts, the outside availability test, spending alerts, diagnosing a failure and reading timing (Kusto queries) |
| [AI assistant connector](architecture/common/mcp-connector.md) | The MCP server on the official C# SDK: stateless HTTP on NashaFn and NashaWeb, the tools and the role gate, the Entra registrations, the one scope `mcp.access`, the token check; first five tools deployed, the read tools in `main` |
| [Time and dates](architecture/common/time-and-dates.md) | Epoch milliseconds stored, ISO on the wire, the boat's time zone |
| [Vessels](architecture/boat/vessels.md) | Vessel ids, boat and personal content, environments, the simulator |
| [Export and backups](architecture/export/export-and-backups.md) | Backups; the data export, verify and import by CLI (the parts, the commands, the classifier, privacy; built, not yet run against real Cosmos or Blob); printable documents and the off-Azure copy (planned) |
| [The SQLite archive](architecture/export/sqlite-archive.md) | The one-file archive: its schema, manifest and integrity, the import into another site, the people map, the audit part and `reassign-people` (built; the Azure append blobs for the audit are untried) |
| [Domain and email](architecture/site/domain-and-email.md) | The addresses, DNS across subscriptions, how mail is sent |
| [Accessibility and performance](architecture/site/accessibility-and-performance.md) | WCAG 2.2 AA checks, phones, speed |
| [Site design](architecture/site/site-design.md) | Colour tokens, type, the theme switch, photos, the header, tabs and pages, the logbook pages |
| [Journal pages](architecture/site/journal-design.md) | The Journal index, the post view and the editor: URLs, wireframes, lazy loading, the editor save queue (last write wins), the TipTap editor and its static-renderer reader, accessibility and contrast |
| [Post editor](architecture/site/post-editor.md) | The editor as one page like TipTap's Simple Editor: Title and Summary worked out from the document, the toolbar and its commands, the photo flow, the extensions and packages, the reader, the tests |
| [Public files](architecture/site/public-files.md) | One anonymous token route for every container the public pages read straight from blob storage (the basemap moves onto it; a new `site` container holds page photos and the site's documentation), the Our story carousel, changed in Storage Explorer |
| [Captain's Locker](architecture/site/locker.md) | (built and deployed) A public page of cards (`/locker/`) opened from the Boat page: each card is a post of the kind `guide` (the Radio emergency protocol and the Safety briefing first), drawn on a sheet page with a print layout; a PDF, a link and a video are guides too |
| [Post blocks](architecture/content/post-blocks.md) | Seven TipTap blocks (callout, columns and card, section heading, blank, label, page break, and a PDF file) that let a post look like a printed reference sheet; built, in `main` |
| [Visit telemetry](architecture/common/visit-telemetry.md) | Page views recorded as page, time spent, city, region and country and a bot flag, with no IP address, id or browser storage kept, through a first-party beacon into Application Insights, read by the Owner on a Stats card, detail kept 90 days and lifetime totals per region and page in the settings store |
| [Public files, server side](architecture/site/public-files-api.md) | How the server stream builds the public files route: the shared token service, the profiles, the removal of `BasemapApi`, the per-container settings, the Local answers and Bicep |
| [Public files, site side](architecture/site/public-files-site.md) | The client `lib/public-files.ts`, the map moved onto it, the Our story carousel, the guide and the tests |
| [Site plumbing](architecture/site/site-plumbing.md) | Canonical addresses, link previews, the Static Web Apps config (CSP, caching, 404), analytics, the privacy policy |
| [Settings reference](guides/settings-reference.md) | **Generated** (`NashaApp settings docs`): every setting with its default, range, unit, who may edit it and its design reference |
| [Code layout](guides/code-layout.md) | One folder per feature, the sub-folder vocabulary, the Domain purity guard |
| [Developer setup](guides/dev-setup.md) | Setting up a Mac, running NashaWeb, the site, NashaFn and the tests, and what CI checks |
| [Splitter analyzer](guides/splitter-analyzer.md) | Local-only tool to inspect the Leg and Stay splitter |
| [Writing end-to-end specs](guides/e2e-specs.md) | Rules for Playwright specs, the shared helpers and `spec-impact.sh` |
| [Logbook maintenance verbs](guides/logbook-maintenance.md) | The `NashaApp logbook` verbs: verify, migrations, cleanups, retiring and merging people |
| [Public files guide](guides/public-files.md) | How the Owner adds, replaces and deletes site photos and documents, and strips location from a photo first |
| [Deploying and publishing](guides/deploy.md) | Routine Bicep deploys, rebuilding from nothing, DNS, rollback |
| [Refreshing the basemap, GeoNames and Seamap files](guides/basemap-refresh.md) | The recurring chore as a checklist: commands in order, what to check, choosing the file in Settings |
| [Reading the visit data in the Azure portal](guides/visit-telemetry-portal.md) | Logs queries for the visit events in Application Insights, and the checks that no address or id is stored |
| [Parallel work with agents](instructions/parallel-work.md) | The rules for splitting work between agents; the procedure is the agent-orchestration skill |
| [Trials](instructions/trials.md) | Only the trials not yet closed |
| [Open items](instructions/open-items.md) | The numbered list of what is open and who each item waits on. Start every session here |
| [Closed items](instructions/closed-items.md) | What was closed, one row per item, newest first |

## Source material

- [Shannon's design concepts](site-design/concepts/50%20Nasha%20Exterior%20Graphics.pdf): **page 4 is the chosen design**. Pages 6 and 7 must never be used.
- [`site-design/`](site-design/): the site's visual design assets. **Still needed:** Shannon's original vector files and full-resolution photos, in `docs/site-design/brand/` and `docs/site-design/photos/`.
