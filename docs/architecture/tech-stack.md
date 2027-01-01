# SV Nasha: technology, tools and dev setup

> Feature: [Hosting and cost](../features.md#hosting-and-cost), [Ways of working](../features.md#ways-of-working).
> Last updated: 2027-01-01 (the GitHub repository is renamed `svnasha`; earlier: 2026-12-31 (the site's address is `www.svnasha.com`, the second name `sailingnasha.com`; SV is Sailing Vessel; earlier: 2026-12-21 (the role order Public, Crew, Lookout, Editor, Owner; earlier: the float plan overdue alarm is dropped; earlier: 2026-12-20 (the `@tiptap/extension-heading` dependency for the post blocks; Tests/Scripts; earlier: 2026-12-17; the photo carousel; earlier: 2026-12-14 §10 trials list; 2026-12-11: §3 map data is self-hosted PMTiles, §5 telemetry has no TTL; 2026-12-08: §6 names: the availability test).)
> It goes with [features](../features.md).
> Each row is marked as one of:
> - **Decided**: agreed in discussion.
> - **Proposed**: my recommendation, waiting for your approval.
> - **Trial**: to be proven with a small experiment before we depend on it.

**Name and address:** **SV** stands for **Sailing Vessel**, and the site's address is `www.svnasha.com`; `sailingnasha.com` is a second name that also serves the same site.

## 1. Language and runtime

| Item | Choice | Status | Why |
|---|---|---|---|
| Back-end language | **C# on .NET 11**, Azure Functions **isolated worker model** | Decided (2026-12-07) | Navin's main language, and he already runs a C# Functions app (`paisa`, on .NET 11). More in the list below the table. |
| Front-end language | **TypeScript** (strict) | Decided | Astro and React (§3). API types are **generated from the back end's OpenAPI spec**, so the two sides can't drift apart. |
| Node runtime | **Node.js 24 LTS** for the front end and build tools | Decided (2026-12-07) | Node 20 is past end-of-life. Homebrew's Node 26 can stay installed for other tools. |
| .NET SDK | **.NET 11 SDK** (11.0.100 is installed) | Decided | Pinned with `global.json`. |
| Package managers | **pnpm workspaces** for the front end (through `corepack`), **NuGet with Central Package Management** (`Directory.Packages.props`) for .NET | Proposed | Each package version is defined once. |

More on the back-end language row:

- .NET has built-in certificate-chain checking (`X509Chain` with a custom trust store and revocation) for the boat link, and the most mature Durable Functions support.
- .NET 11 is supported until **14 Nov 2028**, the same date as .NET 10.
- Projects need `Azure.Functions.Sdk` 1.0.1 or later as the project SDK, plus an explicit `Microsoft.Azure.Functions.Worker` reference.

## 2. Repository layout

Same structure as `~/projects/paisa`.
**All logic lives in libraries. Thin hosts wrap them: one in Azure, one local, and a CLI.**

```text
Apps/
  NashaApp/            Console CLI (System.CommandLine): Program.cs only supplies the DI
                       factory for the parsed --env and invokes NashaCli; every verb lives in NashaLib/<Feature>/Commands (shared plumbing in Common/Cli)
  NashaWeb/            Local ASP.NET Core host: serves the built site and /api in one process (port 7180;
                       7080 is held by Claude Code). Apis/ maps NashaApi routes; Helpers/ serves dist/
Libs/
  NashaLib/            All logic, ONE FOLDER PER FEATURE (Logbook/, Tracking/, People/, Boat/) plus
                       Common/ for what several features share. Inside a feature: Domain/, Storage/,
                       Sources/<System>/, Commands/ and only the other folders it needs. The rule, the
                       vocabulary and a "where does this go?" table: guides/code-layout.md
  NashaApi/            API operations, independent of the host: no Functions SDK. Same feature
                       folders (Logbook/, People/, Boat/, Diagnostics/) plus Common/ (Auth, Diagnostics, Http)
Webs/
  NashaFn/             Azure Functions (.NET 11 isolated, Flex): HTTP triggers that dispatch into
                       NashaApi, plus Timer and Durable orchestrations (Azure only)
  NashaSite/           Astro + React islands front end (TypeScript). Vitest unit tests sit next to
                       the code (Tests/NashaSite.Tests/unit/**/*.test.ts); checks over the built pages in dist-tests/; Playwright end-to-end
                       tests in e2e/. dist/ is what Static Web Apps
                       deploys and what NashaWeb serves. Also staticwebapp.config.json.
Tests/
  Scripts/             Throwaway and operator scripts (PowerShell, bash, Python) for trying things
                       against local or production data; not run by CI. The deploy and site scripts stay in scripts/
  NashaLib.Tests/      xUnit tests ("…Facts.cs") for the libraries, the API and the check-in contract
Infra/                 Bicep templates, one parameter file per environment
Build/                 Build output (bin/, obj/), set by Common.targets. Gitignored.
docs/                  Project docs; start at docs/README.md
.claude/               CLAUDE.md (project rules for Claude Code) and skills
Nasha.sln  global.json  Common.targets  Directory.Packages.props  swa-cli.config.json
```

**Hosts and how they relate:**

| Host | Runs | Used for |
|---|---|---|
| **NashaFn** | NashaApi over Functions HTTP triggers, plus **timers and Durable workflows**: watchdog, alarm escalation, public-location publishing | Production in Azure (a test environment can be added later) |
| **NashaWeb** | NashaApi over ASP.NET Core minimal APIs, and the built `NashaSite/dist` from the same process. **No timers**, so a local run and Azure never both run scheduled jobs (the same rule as PaisaWeb). | Local development: `http://localhost:7180` |
| **NashaApp** | NashaLib verbs | Utilities (examples in the list below the table) |

Examples of NashaApp verbs:

- `seed` (sample data)
- `device issue/revoke` (a device's Entra registration and certificate credential)
- `simulate` (replay recorded Signal K to a check-in endpoint)
- `alarm test`
- `job run <name>` (run a timer job once, locally)
- `export`/`backup`
- `import photos`
- `site rebuild`
- `users` (the site's people in Entra: sign-up window, roles, remove; [operations](people/people.md#4-operations-the-owners-step-by-step))

**Local development:**

- **Front-end work:** run `pnpm dev` (Astro, port 4321, hot reload). It forwards `/api` to NashaWeb on 7180.
- **Production-like run:** `dotnet run` NashaWeb, which serves the built `dist/` and `/api` together.
- **Signing in locally:**
  - NashaWeb has a **development-only** sign-in with sample users for each role (Public, Crew, Lookout, Editor, Owner; a Guest is the one with no role): `/.auth/login/dev?user=owner`.
  - It's **registered only when `Nasha:Environment` is Local** (in any build configuration, since CI tests Release builds), so Test has no such route, and NashaWeb drops any `x-ms-client-principal` the browser sends.
  - It mimics `/.auth/me` and the `x-ms-client-principal` header that Static Web Apps sends ([people §5](people/people.md#5-sign-in-and-how-roles-reach-the-api)).
- **Boat check-ins locally:**
  - The boat authenticates with an Entra access token, checked by NashaApi's `BoatTokenValidator`, so the same check runs under NashaWeb and NashaFn.
  - Local check-ins use a token for the same `svnasha-api` registration; see [dev-setup §5b](../guides/dev-setup.md#5b-boat-sign-in-the-entra-registrations-and-settings).

**Conventions carried over from paisa:**

- `net11.0` everywhere. `global.json` pins `"msbuild-sdks": { "Azure.Functions.Sdk": "1.1.0" }`.
- `Common.targets` sends output to `Build/bin/<Project>/<Config>` and `Build/obj/…`.
- `Directory.Packages.props` manages package versions centrally, with transitive pinning.
- **Build versions come from the build time, as in paisa:**
  - `Common.targets` stamps every assembly with `Version` `0.yy.MMdd.HHmm` and a `BuildDate` assembly metadata attribute (`yyyy-MM-dd HH:mm:ss UTC`), both from one UTC clock read.
  - Paisa leads with `2` and mixes local and UTC time; Nasha leads with `0` and uses UTC throughout.
  - The SDK's `+commit` suffix is turned off (`IncludeSourceRevisionInInformationalVersion`), as paisa effectively shows none.
  - `Libs/NashaLib/Common/ServiceIdentity.cs` reads both values.
  - `NashaApp version` prints them, and `/api/health` reports only the version, never the build date.
- The standard file header (Module Name / Abstract / Author), kept short.
- Comments are one or two lines and explain *why*. Loop variables get real names, never `i` or `j`.
- Test classes are named `*Facts.cs`. `.vscode/` has build tasks and launch configurations for NashaFn, NashaWeb and NashaApp.
- **One deliberate difference: `<Nullable>enable</Nullable>`** on NashaLib, NashaApi and the hosts.
  - This code is safety-critical (alarms, commands to the boat), so the compiler flags null mistakes.

**Design rules specific to SV Nasha**:
1. **Safety logic is plain, testable state machines in `NashaLib/Domain`.**
   - This covers alarm escalation, command expiry, the watchdog, anchor watch, passage and stay detection, and public-location publishing.
   - Each takes *(state, event, time)* and returns the next actions.
   - NashaFn's Durable orchestrations and timers only drive them.
   - The xUnit tests, `NashaApp job run` and `NashaApp simulate` run the same code with a test clock.
2. **Safeguards on each environment:**
   - NashaWeb **refuses to start unless `Nasha:Environment` is explicitly `Local` or `Test`**, whatever else is configured (`Libs/NashaLib/Common/Domain/EnvironmentGuard.cs`).
     - A missing or unknown value also refuses: `NashaEnvironment` has no zero value and is parsed by name only.
   - NashaApp commands that touch production need `--env prod`, Navin's own Azure sign-in with Azure permissions (no keys), and an interactive confirmation.
     - The confirmation is `Libs/NashaLib/Common/Cli/ProductionGuard.cs`, and redirected input is refused.
     - A verb registered with `writes: true` (for example `logbook migrate-statuses`, only with `--apply`) also checks, on Prod, after the typed prompt, that the Azure sign-in's `oid` equals `NASHA_OWNER_OBJECT_ID` (a local sanity check, never printed; Azure RBAC is the real authorization; see [logbook maintenance](../guides/logbook-maintenance.md)).
     - Roles are Entra app roles held in Entra; `NashaApp users` is only a front end to Entra for them, never a store of its own.
     - Its verbs name no `--env`: they act on the real svnasha tenant with the Owner's own Azure CLI sign-in in a separate profile folder.
   - **How every verb gets the guard:**
     - A verb's `Command` gets its action only through `NashaCli.SetVerbAction<TVerb>`, which wraps it in `GuardedVerbAction` (`Libs/NashaLib/Common/Cli/`).
     - That action builds the services from the parsed `--env` (the host's factory is the only source of `Nasha:Environment`; no environment variable or config file is read), checks the built `NashaOptions.Environment` matches, runs the guard, then resolves the verb from DI.
     - `NashaCli.InvokeAsync` throws if a command's action is anything else, and `Tests/NashaLib.Tests/Common/Cli/NashaCliFacts.cs` walks the real command tree to prove every command, option and directive is guarded or only prints.
   - **`--env` parsing:**
     - It is a recursive option, so it goes before or after the verb.
     - Values are `local`, `test` or `prod`, case-insensitive, by name only (`3` is refused).
     - A missing, empty, unknown or repeated `--env` is a usage error, even when the repeats agree.
     - The option name itself is case-sensitive (`--ENV` is an unknown token).
     - Response files (`@file.rsp`) are on, as the CLI design lists; `--env prod` inside one still needs the typed confirmation.
   - **Exit codes** (`ExitCodes` in `NashaCli.cs`):
     - 0 success (including `-h`/`--help`).
     - 1 the verb failed or production was refused.
     - 2 a usage error (any parse error, an unknown verb, or no verb, which also prints help).
     - Ctrl+C and SIGTERM cancel the verb's `CancellationToken` through System.CommandLine's process-termination handling.
3. **Event-driven processing lives in NashaLib.**
   - Examples are thumbnails, HEIC conversion and removing photo location data.
   - **In Azure, NashaFn uses a blob trigger.**
     - On Flex Consumption that must be the **Event Grid source** (`Source = BlobTriggerSource.EventGrid`): the storage account's "blob created" events go through an **Event Grid system topic and subscription** (created in Bicep) to the function app's blob endpoint.
     - That starts within seconds and stays within Event Grid's free allowance.
     - Polling blob triggers, as on paisa's Y1 plan, aren't supported on Flex.
   - **Locally**, NashaWeb calls the same NashaLib code straight after an upload, because an Event Grid trigger can't receive events from Azurite without a tunnel.
   - The real trigger is tested in Azure (production for now).
   - **Project-note photos no longer use a blob trigger:** the browser shrinks and re-encodes them and the API checks the upload on `complete`; this pattern is for other event-driven work.
4. **NashaApi doesn't depend on any host.** Boats call the same linked `/api` as the website, so no separate boat host is planned; if one were ever needed it would be just another thin host.
5. **NashaLib folders:** `Domain/` (pure rules, no I/O), `Storage/` (shared contracts, with `Cosmos/`, `Sqlite/`, `InMemory/` and `Blob/` implementation folders), `Notify/` (Pushover, web push, email), `Boat/` (check-in contract, certificates, Signal K), `Commands/` (CLI verbs). All I/O goes through interfaces.

## 3. Front end

| Item | Choice | Status | Why |
|---|---|---|---|
| Framework | **Astro** with **static output**, plus **React islands** for the interactive parts | Proposed | Astro is excellent for beautiful, fast, search-friendly content pages (landing page, blog, recipes, RSS, sitemap, structured data). React islands cover the signed-in parts (dashboard, editors, maps). **Constraint:** see below the table. |
| Publishing blog posts | **No rebuild** (Navin, 2026-12-16): posts are read from the API and rendered in the browser, as the public passages on Where we are are. Public answers are cacheable. | Proposed | One way of building the site. The price: public posts are not pre-built pages, so search engines and social link previews cannot see them ([posts](content/posts.md), sections 1 and 10). |
| Styling | **Tailwind CSS**, using design tokens taken from page 4 (navy, teal, the gradients) | Proposed | Quick to build with, and the tokens keep the brand consistent. |
| Components | **shadcn/ui** (built on Radix) for the app screens | Proposed | Accessible by default, and easy to restyle to the brand. |
| Maps | **MapLibre GL JS** 6.22.0 (BSD-3-Clause), behind the one `TrackMap` interface; **pmtiles** 4.5.0 (BSD-3-Clause) reads the tile file; **@protomaps/basemaps** 5.7.2 (BSD-3-Clause) supplies the light and dark styles; **@openwaters/seamap** 0.3.2 (MIT) supplies the Seamap seamark layers and sprite sheet ([basemap guide](mapping/basemap-and-places.md)). Versions are pinned exactly. | Chosen (2026-12-10, iteration 1 crew-only) | Open source, with no per-map-load licence fees. Azure Maps or Google can be added later behind the same interface: [map component guide](site/where-we-are.md). |
| Map data | **Protomaps PMTiles** (OpenStreetMap data, ODbL; attribution "© OpenStreetMap contributors" and "Protomaps" is shown on every map), self-hosted: one file in the private `basemap` container of `svnashastorage`, read with a short-lived read-only token from NashaApi; NashaWeb serves it locally from `/basemap`. Nautical overlays: OpenSeaMap seamarks, NOAA charts. | Chosen | A single file on Blob keeps map hosting nearly free, and the private container stops hot-linking. MapTiler and Azure Maps were not taken; they stay a possible second `TrackMap` implementation. Upload and refresh: [basemap guide](mapping/basemap-and-places.md). |
| Timelapse | **MapLibre line layers and a playhead** driven by the season timelapse island, on the same `TrackMap` map (no deck.gl) | Chosen (built) | Animates the season's passages over time without another rendering library: [map component guide](site/where-we-are.md). |
| Charts | **uPlot**, or ECharts, for time-series data | Proposed | Fast with long sensor histories. |
| Photo carousel | **Swiper** 14.5.0 (MIT), React components with the EffectCoverflow, Autoplay, Pagination, Keyboard and A11y modules | Built | The Our story coverflow ([public files, site side](site/public-files-site.md#3-the-carousel)); loaded on that page only, about 32 KB of script gzipped. |
| Rich-text editor | **TipTap**, built on ProseMirror, with its standard extensions (starter kit, image, YouTube, link, highlight, text align, task lists, and the heading extension on its own so the layout blocks can extend it; others), and TipTap's **Simple Editor template** copied into `src/components/tiptap/` (Radix, floating-ui, base-ui, Sass) | Built | Used for the blog, journal and recipes. Its JSON document is stored as one text field that the server never parses; readers draw it with TipTap's static renderer ([posts](content/posts.md), [post editor](site/post-editor.md)). |
| Fonts | Variable web fonts, **trimmed to the characters needed** for Devanagari, Cyrillic and Arabic script | Proposed | |

Notes on the rows above:

- **Framework constraint.**
  - Static Web Apps can't run its own managed functions and a linked Functions app at the same time.
  - We need the linked app for timers and the boat link, so server-rendering adapters for Static Web Apps are out.
- **Publishing blog posts.** No page is built from a post: every post is fetched through the API and rendered in the browser; non-public posts only after sign-in.

## 4. Back end

| Item | Choice | Status | Why |
|---|---|---|---|
| Compute | **Azure Functions, Flex Consumption**, **.NET 11 isolated worker**, with ASP.NET Core integration for HTTP. **Capped at 1 instance** per function group: a few visitors a day plus the boat's check-ins. **2 GB per instance:** 512 MB did not work for us (Navin, 2026-12-31), so do not try it again; the run-time charge at 2 GB is about a dollar a month. | Decided | HTTP API, boat check-ins, scheduled jobs, blob events. |
| Boat authentication | **OAuth 2.0 client credentials against Entra ID** (replacing mutual TLS). Boats call `https://www.svnasha.com/api/boat/...`. Details in the list below the table. | Trial 1 | Whether the token survives the Static Web Apps proxy, the Bicep for Entra, and token lifetime: [boat check-in §2](boat/boat-checkin.md#2-how-the-boats-token-is-checked-and-renewed). |
| Long-running workflows | **Durable Functions** (.NET isolated) for alarm escalation (wait for acknowledgement, otherwise alert the next person), command expiry, and camera auto-off | Proposed | Flex supports Durable Functions with the Azure Storage or Durable Task Scheduler back ends. |
| Validation and API contract | C# request and response records with **System.Text.Json** and validation. An **OpenAPI** document is generated at build time, and the TypeScript API client in `Webs/NashaSite/src/api/` is generated from it (for example with `openapi-typescript`). | Proposed | One contract for the front end, the boat's check-in, and later the AI connector. |
| Azure SDKs | `Microsoft.Azure.Cosmos`, `Azure.Storage.Blobs` (user-delegation SAS: the media links and the basemap token), `Azure.Identity` (**managed identity, no keys in code**), `Azure.Communication.Email`, plus Key Vault references for secrets. **`Microsoft.Data.Sqlite`** for the Local-only SQLite store (plain SQL, no EF) | Proposed | |
| Images | **Magick.NET** for thumbnails, AVIF/WebP and **HEIC** (iPhone photos), and for stripping photo location data. **Not used for project-note photos:** see below the table | Trial, on hold | Check that the native library runs on Flex Consumption (Linux), and check its size and cold-start effect. Fallback: SkiaSharp, with a separate HEIC decoder. |
| PDFs | **QuestPDF** (free Community licence, for organisations under the revenue limit): signed crew documents, season logbook and history package | Proposed | |
| Time zone of a position | **GeoTimeZone** (NuGet, MIT, pinned 7.0.0): an offline lookup of the IANA zone at a latitude and longitude, used by the leg and stay splitter and, for a segment stored without one, by the readers (`IPositionZones`); resolves with `TimeZoneInfo` on macOS and Linux (Flex) | Decided | Open sea answers a fixed-offset `Etc/GMT` zone; a position it cannot resolve falls back to `Nasha:Logbook:BoatTimeZone`, which the system itself sets from the last GPS fix a process run handled |
| Country, place name and region of a position | **GeoNames** `allCountries` (CC BY 4.0) as a zoom 11 **PMTiles** vector-tile file in the private `basemap` container (`geonames-<yyyymmdd>.pmtiles`, [basemap operations](../guides/basemap-refresh.md)), read by byte range with our own `PmTilesReader` and `MvtPointReader` (no new package; [place index](mapping/basemap-and-places.md)): the country of the nearest place that has one, within two radii, else none (`IPositionCountries`), the place name of a Stay by kind priority and radius, and the region (admin1) of the last public GPS fix (`GeoNamesCountries`, `PlaceNameRules`, `Libs/NashaLib/Mapping/GeoNames/`); English country names from a committed table (`CountryNames`, from `countryInfo.txt`), not `RegionInfo`, which depends on the host's ICU data | Decided | Header and directories cached per process, a few 145 KB tiles per lookup at most; if the file cannot be read the country stays empty and one warning is logged. NetTopologySuite and NetTopologySuite.IO.GeoJSON4STJ are removed |
| Notifications | Pushover (HTTPS API), the `WebPush` NuGet package for browser notifications, Azure Communication Services Email | Decided / Proposed | |
| Signal K | Our own C# types for the Signal K delta format and the paths we use, tested against recorded data | Proposed | The server only parses JSON, so no Signal K library is needed. |
| Observability | **Application Insights** through OpenTelemetry (`Azure.Monitor.OpenTelemetry.Exporter`) | Proposed | |

Notes on the rows above:

- **Boat authentication:**
  - One app registration per device with a certificate credential (the private key stays on the boat).
  - An app role `Boat.CheckIn` on `svnasha-api`.
  - Tokens are checked in NashaApi with Microsoft.IdentityModel (`JsonWebTokenHandler` and a `ConfigurationManager` over the tenant's OpenID Connect metadata, in `BoatTokenValidator`).
  - That's Microsoft's standard token library, the one Microsoft.Identity.Web is built on; we use it directly because NashaApi must stay independent of its host (no ASP.NET Core authentication pipeline in Functions isolated) and so tests can inject the clock.
  - Only app-only tokens count: no `scp` claim, and `idtyp` must be `app`, an optional claim `svnasha-api` requests ([optional claims reference](https://learn.microsoft.com/entra/identity-platform/optional-claims-reference#v10-and-v20-optional-claims-set)).
- **Images, project-note photos:** the browser shrinks and re-encodes them, so there is no server image processing there.

## 5. Data and storage

| Item | Choice | Status |
|---|---|---|
| Database | **Cosmos DB for NoSQL, free tier**, with one shared-throughput database (1000 RU/s). Partition key is `vesselId`. Telemetry uses a hierarchical key (`vesselId`, day) with **no TTL** until the archive tier exists ([architecture §3.1](architecture.md)). | Decided |
| Search | Cosmos DB full-text search if it's available on the free tier; otherwise plain filtered queries | Trial |
| Files | **Blob Storage**: the private `media` container for project-note photos and PDFs, written and read through short-lived user-delegation SAS links (originals are not kept), plus the other containers in [storage §2](common/storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only) | Decided |
| Secrets and keys | **Key Vault**: Pushover, YouTube stream key, web push keys | Decided |
| Device CA | **Not needed**: each device's Entra certificate credential is its own self-signed certificate, and its private key stays on the boat. | Superseded |

## 6. Azure layout

| Item | Choice | Status | Why |
|---|---|---|---|
| **Subscriptions** | **Every resource in `sub-free`** (Visual Studio/MSDN, with a spending limit): **one resource group for every SV Nasha resource: `svnasha-rg`**. **Only the domain and its Azure DNS zone stay in `sub-paid`.** | Decided (2026-12-07) |  |
| **Resource names** | **Decided by Navin:** every name is `svnasha-<type>`, except storage, which can't have hyphens. The full list, and the `environment` parameter, are in the list below the table. | Decided |  |
| DNS across subscriptions | The Bicep writes the records into the zone in `sub-paid` through modules scoped to that subscription (`dnsCname`, `dnsApexTxt`, `dnsApexAlias`, `emailDns`; the `svnasha.com` zone is in the same group and uses the first three). They're applied by **Navin's own sign-in**, which has access to both subscriptions; the GitHub identity has no DNS rights, because CI never deploys Bicep. | Decided (in place) |  |
| Cosmos DB free tier | Only **one free-tier account per subscription**, so it goes to **production**. If a test environment is added later, it uses a **serverless** account, billed per request at pennies a month. | Decided (production) |  |
| Spending limit | The monthly credit is **$150**. Navin's usage over the last 4 years has been **about $30 a month or less**, and this project is estimated at about $10–35 a month, so there's plenty of headroom. If the credit ever runs out, Azure disables the resources and the alarms stop. As inexpensive safeguards: see the list below the table. | Decided (2026-12-07): keep the limit on |  |
| Subscription for production | **Stays in `sub-free`**. The project is in development and testing; Navin alone decides if and when anything moves to another subscription. | Settled |  |
| Region | **East US 2** | Proposed | Close to where the boat is now. |
| Infrastructure as code | **Bicep**, using **Azure Verified Modules** where they fit. Install with `az bicep install`. | Decided |  |
| DNS | **Azure DNS** zones for `svnasha.com` and `sailingnasha.com` (a second name, same site), with records managed in Bicep | Decided |  |

Notes on the rows above:

- **Resource names.** The names are:
  - `svnasha-rg`
  - `svnasha-swa` (Static Web Apps, Standard)
  - `svnasha-fn` (Functions app)
  - `svnasha-plan` (Flex plan)
  - `svnashastorage`
  - `svnasha-log`
  - `svnasha-appi`
  - `svnasha-kv`
  - `svnasha-id-github` (deploy identity)
  - `svnasha-budget`
  - `svnasha-alerts` (action group)
  - `svnasha-webtest` (availability test) and `svnasha-webtest-alert`
  - `svnasha-egress-alert` (storage egress metric alert)
  - `svnasha-cosmos`
  - `svnasha-evgt` (Event Grid system topic)
  - `svnasha-acs`
  - `svnasha-email`
  - the Entra External ID tenant `svnasha`
  - and, only if trial 1 needs it, `svnasha-boat`
- The globally unique names (`svnashastorage`, `svnasha-kv`, `svnasha-cosmos`, `svnasha-fn`, `svnasha-acs`) were free on 2026-12-07.
- **Production only for now**:
  - The Bicep takes an `environment` parameter (`prod` by default); `prod` gives exactly these names, and any other value adds a suffix (for example `svnasha-fn-test`, `svnashastoragetest`), so test resources can be added later without changing the templates.
  - Every resource carries an `env` tag (`prod`, later `test`).
  - Trials run on the real resources.
- **Spending limit safeguards:**
  - budget alerts at 50%, 75% and 90% of the credit
  - an outside uptime check that warns by Pushover if the site goes down

## 7. CI/CD and code quality

| Item | Choice | Status |  |
|---|---|---|  |
| Hosting the code | GitHub: `painavin/svnasha` (private) | Decided |  |
| Pipelines | **GitHub Actions**, signing in to Azure through **OIDC as `svnasha-id-github`, so GitHub stores no secrets** (it holds only the client, tenant and subscription IDs as variables). Details in the list below the table. | Decided (in place for the site, 2026-12-07) |  |
| Dependencies and security | **Dependabot** (free on private repos), `pnpm audit`, **gitleaks** for leaked secrets. CodeQL isn't available because it needs GitHub Advanced Security on a private repo. Details in the list below the table. | Decided (in place) |  |
| Lint and format | .NET: CSharpier at a width of 80 (layout; `dotnet csharpier check .`), and `dotnet format style` and `analyzers` (rules), with `TreatWarningsAsErrors` and nullable reference types on. Front end: ESLint (typescript-eslint) and Prettier at a width of 80 (the site and its tests). | Decided (in place: `.github/workflows/ci.yml`) |  |
| Tests | **xUnit** for the .NET back end, with an HTTP-level test project. **Vitest** for front-end units. **Playwright** for end-to-end tests, using the installed Edge through `channel: 'msedge'`. **axe-core** for accessibility. Lighthouse CI for speed. Contract tests for check-ins, run against the **boat simulator**. | Proposed (Playwright and axe-core in `Tests/NashaSite.Tests/e2e/`, run by CI's `site` job and by `scripts/check.sh` since Phase 1; [dev-setup §4](../guides/dev-setup.md#4-tests-and-checks)) |  |

Notes on the rows above:

- **Pipelines:**
  - The identity is trusted only for pushes to `main`, and its roles are Contributor on `svnasha-swa` and Website Contributor on `svnasha-fn`.
  - **Every push to `main` that passes CI publishes the site and the API** (the independent, parallel `publish-site` and `publish-fn` jobs, then `verify-live` once both are live; [mixed-version rule](../guides/dev-setup.md#5a-publishing-the-site-and-the-api)).
  - `scripts/publish.sh` publishes either or both on demand.
  - **Bicep changes are run by hand after Navin approves a `what-if` preview**.
  - When a test environment is added, `main` deploys to test and production moves to tagged releases.
  - See [dev-setup §5a](../guides/dev-setup.md#5a-publishing-the-site-and-the-api).
- **Dependencies and security:**
  - **In place (Phase 0a):** `.github/dependabot.yml` (NuGet, npm, Actions; weekly, grouped) and gitleaks in CI with `.gitleaks.toml`.
  - `pnpm audit` is still to add.
  - Code changes also get a security review with Claude Code's `/security-review`.

## 8. Local development

| Tool | Status on this Mac | Action |  |
|---|---|---|  |
| .NET 11 SDK | 11.0.100 ✅ | Pin it with `global.json` |  |
| Node 24 | 24.23.0 ✅ (nvm, pinned in `.nvmrc`). Node 20 is still the nvm default, and Homebrew's Node 26 is used by the Azure MCP server. | — |  |
| pnpm | 12.26.0 ✅ (corepack, Node 24) | Pin the version through `packageManager` in the site's `package.json` |  |
| Azure CLI | 2.90 ✅ | — |  |
| Bicep | 0.49.2 ✅ (`~/.azure/bin/bicep`) | — |  |
| Functions Core Tools | 4.x ✅ | — |  |
| SWA CLI | 2.1 ✅ | Optional: to check `staticwebapp.config.json` routing and roles against the real Static Web Apps behaviour. Day-to-day development uses NashaWeb. |  |
| GitHub CLI | 2.105 ✅ | — |  |
| Storage emulator | — | **Azurite**, installed through npm. No Docker needed. |  |
| Cosmos DB locally | No Docker | **Decided:** Local uses a **local store** behind the same `ILogbookDocuments` seam as Cosmos DB (details in the list below the table). See [dev-setup §3](../guides/dev-setup.md#local-data-in-sqlite). |  |
| VS Code | 1.149 ✅ | Recommended extensions: C# Dev Kit, Azure Functions, Bicep, Astro, ESLint, Prettier, Tailwind |  |

Notes on the rows above:

- **Cosmos DB locally:**
  - Local uses a **local store**: in memory by default, or a **SQLite file** (`Microsoft.Data.Sqlite`, `.nasha-data/localdb/nasha.db`, gitignored) shared by NashaWeb and NashaApp, running the same store logic; Azurite for blobs.
  - There's no test environment to borrow, and NashaWeb must never use production data.
  - The Cosmos emulator isn't used: it needs Docker and isn't supported in the sandbox.

## 9. Claude Code setup

| Item | Choice | Status |  |
|---|---|---|  |
| `CLAUDE.md` | [`.claude/CLAUDE.md`](../../.claude/CLAUDE.md) (in the same place as paisa's). Adapted from paisa's rules (docs first, docs kept in step, thoroughness, comment style, `dotnet build -m:1`, commits are Navin's call). Paisa's architecture backlog becomes rules from day one (dependency injection, async with cancellation, `Result<T>`, `IOptions`, records). Adds sections on safety-critical code, privacy and security, and the front end. | Done (2026-12-07) |  |
| Plugins already enabled | `typescript-lsp`, `frontend-design` (landing page), `code-review`, `pr-review-toolkit`, `security-review`, `simplify`, `commit-commands`, `feature-dev`, `dataviz` (charts) | ✅ |  |
| **MCP connectors** to add | Microsoft Learn MCP, Azure MCP Server and Playwright MCP (list below the table). GitHub work goes through the `gh` CLI, which is already installed. | Proposed |  |
| Project skills (later) | `deploy`, `simulate-boat` and `privacy-check` (list below the table). Made with `skill-creator` once the workflows exist. | Proposed |  |
| Hooks (optional) | Type-check and lint after edits, and a secret scan before commits | Proposed |  |
| Network allowlist (Claude Code) | **You** add domains as they're needed, through the dashboard's **Domains** tab. Needed for this project: see the list below the table. | Your action |  |

Notes on the rows above:

- **MCP connectors** to add:
  - **Microsoft Learn MCP**: up-to-date Azure documentation, which avoids the doc lookups that failed during requirements.
  - **Azure MCP Server**: inspect resources, Cosmos DB and logs.
  - **Playwright MCP**: drive the browser for UI checks and screenshots.
- **Project skills (later):**
  - `deploy`: test and production steps
  - `simulate-boat`: run simulator scenarios such as anchor drag, bilge or going silent
  - `privacy-check`: review a change for visibility or location leaks
- **Network allowlist, domains needed for this project:**
  - `github.com`, `api.github.com`
  - `azurestaticapps.net`, `azurewebsites.net`, `documents.azure.com`, `blob.core.windows.net`, `vault.azure.net`, `azure.com`
  - `learn.microsoft.com`, which `microsoft.com` already covers
  - `api.pushover.net`
  - `googleapis.com` for YouTube
  - the map provider
- **Note on the allowlist:** the project's allowlist currently holds entries copied from another project (finance and stock sites, `pai-financials`).
  - This project doesn't need them, so remove them to keep access narrow.

## 10. Trials to run first

A **trial** is a short experiment that proves a risky technical assumption before we build on it. Only trials not yet closed are kept, in one place: [instructions/trials.md](../instructions/trials.md) (the questions and their status). What each decides is in [trials, where each open trial's result lands](../instructions/trials.md#where-each-open-trials-result-lands).
