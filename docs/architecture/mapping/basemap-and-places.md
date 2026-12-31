# Basemap: the map's tiles, fonts and sprites

> Feature: [Basemap and place names](../../features.md#basemap-and-place-names).
> Last updated: 2026-12-31 (the place's kind also guesses a Stay's kind; earlier: 2026-12-30 (the CORS origins list `svnasha.com` first; earlier: 2026-12-20 (a chosen file missing from the cached listing is looked for with one more listing; earlier: 2026-12-19 (a new choice can 404 for the listing cache time; 2026-12-16: the token flow, options and warm-up moved to the public files route; 2026-12-15 (the basemap-refresh runbook folded in as the Operations section; 2026-12-11; production section: private container, token, upload; dated tile files; warm-up). Decision: maps use MapLibre GL JS with OpenStreetMap data as one PMTiles file (Protomaps build).)

The site's map draws a public OpenStreetMap basemap.
It is **public map data only**: it holds no Nasha positions, and nothing Nasha records is ever written into its folder.

## What the files are

| What | File | Made by |
| --- | --- | --- |
| Vector tiles, BVI to Florida via the Bahamas (bbox `-81.5,17.5,-63.5,27.5`, zoom 0 to 15, about 530 MB) | `bvi-fll.pmtiles` | [`scripts/basemap-extract.ps1`](../../../scripts/basemap-extract.ps1) (local development only) |
| Glyphs (fonts): Noto Sans Regular, Medium, Italic and Devanagari Regular v1, 256 ranges each | `fonts/<font>/<start>-<end>.pbf` | [`scripts/basemap-fetch-assets.ps1`](../../../scripts/basemap-fetch-assets.ps1) (local development only) |
| Sprites for the `light` and `dark` flavors, 1x and `@2x` | `sprites/light.json`, `light.png`, `light@2x.json`, `light@2x.png`, same for `dark` | the same download |

They live in `<repo root>/.nasha-data/basemap` (the private, git-ignored working folder, never committed). A git worktree has its own `.nasha-data/`; point `Nasha__Basemap__Directory` and `Nasha__Countries__File` at the main checkout to share the files.
The folder and file name are the `Nasha:Basemap` options ([`BasemapOptions`](../../../Libs/NashaLib/Mapping/Basemap/BasemapOptions.cs): `Directory`, default `.nasha-data/basemap` under the repository root, `~` expanded; `File`, default `bvi-fll.pmtiles`), validated at startup.
Override with `Nasha__Basemap__Directory` and `Nasha__Basemap__File`.

## Refreshing

These two scripts are **for local development only**: the files they write are only what NashaWeb serves in Local mode. Production's map is the world build copied in Azure, and its fonts and sprites were written from Azure Cloud Shell ([operations](../../guides/basemap-refresh.md)).

```powershell
brew install pmtiles                      # once
./scripts/basemap-extract.ps1 -DryRun     # shows the size before downloading
./scripts/basemap-extract.ps1 -Force      # yesterday's build; -Day yyyyMMdd, -Bbox, -MaxZoom, -Name
./scripts/basemap-fetch-assets.ps1        # fonts and sprites; skips files already there, -Force to refetch
```

The extract writes `<name>.partial` and renames it when finished, and refuses to replace an existing file without `-Force`.
It reads `https://build.protomaps.com/<day>.pmtiles` (daily builds, kept for a limited time, so use a recent day); the assets come from `https://protomaps.github.io/basemaps-assets/`.
Both hosts must be reachable from the shell you run them in.

## URL contract (same origin, served by NashaWeb)

Code: [`BasemapEndpoints`](../../../Apps/NashaWeb/Apis/Basemap/BasemapEndpoints.cs) maps the routes and [`BasemapFiles`](../../../Libs/NashaLib/Mapping/Basemap/BasemapFiles.cs) decides which file a request may reach.

| Route | Answer |
| --- | --- |
| `GET`/`HEAD /basemap/tiles.pmtiles` | The file, `application/octet-stream`, with `Range` (206, `Content-Range`, `Accept-Ranges: bytes`), `ETag`, `Last-Modified` and `Cache-Control: public, max-age=86400, must-revalidate`. 404 problem if missing, naming the folder it looked in and this guide. |
| `GET`/`HEAD /basemap/fonts/{fontstack}/{start}-{end}.pbf` | A glyph range, `application/x-protobuf`, for example `Noto Sans Regular/0-255.pbf`. |
| `GET`/`HEAD /basemap/sprites/{name}` | `light.json`, `light.png`, `light@2x.json`, `light@2x.png`, same for `dark`; `application/json` or `image/png`. |

Nothing else under `/basemap` exists: no directory listing, and a name that does not match its pattern (lower-case sprite name with an optional `@2x` and a `.json` or `.png`; a font stack of letters, digits, spaces, hyphens and commas; a numeric glyph range) is a 404 before the disk is touched.
Traversal (`..`, encoded `%2F`, `%5C`, absolute paths) fails the patterns, and the resolved path must also stay inside the folder.
Tests: [`BasemapHostFacts`](../../../Tests/NashaLib.Tests/Mapping/Basemap/BasemapHostFacts.cs).

## In Azure (production)

The same files, in the same relative paths, live in a **private blob container `basemap`** on `svnashastorage` (declared in [`Infra/modules/storage.bicep`](../../../Infra/modules/storage.bicep), `publicAccess: None`).
The site's map reads them straight from blob storage with a short-lived, read-only token; NashaWeb's `/basemap` routes are Local only.

The container also holds the **non-map GeoNames files**: `geonames-<yyyymmdd>.pmtiles` (the places file the country lookup reads by byte range, the one the Owner chose) and the source `geonames-<yyyymmdd>.zip`.

The map never reads them and the token does not need them: the passage-log run reads the chosen `geonames-<yyyymmdd>.pmtiles` with the Function's managed identity to set the country of each Leg and Stay ([place index](basemap-and-places.md)). Locally it is the file `Nasha:Places:File` (default `.nasha-data/geonames/allCountries.pmtiles` under the repository root). How to upload it: [the GeoNames PMTiles steps](../../guides/basemap-refresh.md#4-geonames-place-names-mac).

There is no countries file any more.

| Blob | Same as local |
| --- | --- |
| `tiles.pmtiles` | `/basemap/tiles.pmtiles` (the file `bvi-fll.pmtiles`) |
| `fonts/<font>/<start>-<end>.pbf` | `/basemap/fonts/...` |
| `sprites/<name>` | `/basemap/sprites/...` |

### The token flow

1. The Map card (public) and the crew track panel call **`GET /api/public-files/token?container=basemap`**, anonymous, before creating the map. The route, the signing, the caches, the rate limit and the Local answer are the shared public files service ([public files](../site/public-files.md), [server side](../site/public-files-api.md)); this document owns only the basemap's choices.
   The answer is `{ baseUrl, token, expiresAt, files, selected }`, `no-store`; `files` is `[]` for the map, and `selected.tiles` is the archive to read under `baseUrl` (see [Dated map files](#dated-map-files)), `selected.geoNames` the second archive (see [The GeoNames file](#the-geonames-file-the-second-archive)) and `selected.seamap` the Seamap file; the last two are absent when none applies.
2. In Azure, `svnasha-fn` signs a **container-scoped, read-only (`sp=r`), https-only user-delegation SAS** with its managed identity (`DefaultAzureCredential`, no account key; shared keys are off).
   - It has no list, write, create or delete permission, and no IP, blob or response-header overrides. The start time is 5 minutes in the past for clock skew. `baseUrl` is the container URL (`https://svnashastorage.blob.core.windows.net/basemap`).
3. The user-delegation key and the token are cached in the instance and reused until less than the renewal margin remains, so most calls sign nothing.
   The site asks again 10 minutes before `expiresAt`, and the map picks the new token up without a reload.
4. In the browser, [`MapLibreTrackMap`](../../../Webs/NashaSite/src/components/map/MapLibreTrackMap.tsx) adds the token with MapLibre's `transformRequest` to glyph and sprite requests under `baseUrl` (MapLibre appends `.json` and `.png` to the sprite URL, so the token can't ride on the base URL), and [`TokenisedSource`](../../../Webs/NashaSite/src/components/map/basemap-access.ts) adds it to the PMTiles range requests.
   - The `pmtiles://` protocol bypasses `transformRequest`, which is why tiles use their own source; its key is the plain URL (`baseUrl/selected.tiles`), so the library's header cache survives a renewal.
   - The archives live in [`pmtiles-registry.ts`](../../../Webs/NashaSite/src/components/map/pmtiles-registry.ts), shared by the early warm-up and the map.
5. **Local** (`Nasha:Environment=Local`) answers `{ baseUrl: "/basemap", token: "", expiresAt: <now + lifetime>, files: [], selected: { tiles: "tiles.pmtiles", geoNames: "geonames.pmtiles" (only when the file exists), seamap: "seamap.pmtiles" (only when it exists) } }` and touches no Azure client or blob, so development is unchanged.

Options: `Nasha:PublicFiles:Containers:basemap:` `TokenLifetimeMinutes`, `RenewalMarginMinutes` and `RateLimitPerMinute` (Owner settings, [settings guide](../settings/settings.md)), and `Nasha:PublicFiles:ListingCacheMinutes`; the values and their meaning are owned by [public files](../site/public-files.md#3-the-route). A saved value replaces the configured one within 30 seconds, with no restart; a token already cached keeps the lifetime it was signed with.

The blob endpoint is `Nasha:Storage:BlobEndpoint` (already set for the media container).
**Rate limit:** best effort and per instance, using the shared limiter and the caller's address as the key.
Over the limit the answer is a 429 problem.
The window, the table bound and how the address is read are in [rate limiting](../common/rate-limiting.md).

**Permissions.** `svnasha-fn` holds `Storage Blob Delegator` (named explicitly in [`functionAppRoles.bicep`](../../../Infra/modules/functionAppRoles.bicep); Storage Blob Data Owner on the account already implies the delegation key).
The Owner holds `Storage Blob Data Contributor` on the `basemap` container only, to upload.

**CORS.** The account's one blob CORS rule (shared with the media uploads) already allows GET and HEAD from `https://www.svnasha.com`, `https://svnasha.com` and the second name's `https://www.sailingnasha.com` and `https://sailingnasha.com`, allows the `range`, `if-match` and `if-none-match` request headers and exposes `Content-Range`, `Accept-Ranges`, `Content-Length` and `ETag`, which is what PMTiles range reads need.
The CSP already allows `connect-src` and `img-src` for `https://svnashastorage.blob.core.windows.net`.

### The GeoNames file (the second archive)

The token answer also names the GeoNames place file the country lookup uses, so the Owner's analyzer page can draw its places ([splitter analyzer](../../guides/splitter-analyzer.md)). Nothing public reads it.
- **Azure:** `selected.geoNames` is the Owner's choice in Settings (`Nasha:Places:GeoNamesFile`, the same one `ChosenGeoNamesFile` reads), and only when the name matches `geonames-<yyyymmdd>.pmtiles` and the file is in the container (the same cached listing rule as the map file, kept per prefix). Otherwise it is absent and the page says no file is chosen; the map is not affected.
- **Local:** `selected.geoNames` is `geonames.pmtiles` when the configured `Nasha:Places:File` exists, and NashaWeb serves that file at `/basemap/geonames.pmtiles` with byte ranges ([`BasemapEndpoints`](../../../Apps/NashaWeb/Apis/Basemap/BasemapEndpoints.cs)); absent when the file is missing.
- **The token needs no change:** it is a read-only SAS on the whole `basemap` container, so it already reads `geonames-*.pmtiles` and no permission or role changes. The browser registers the file with the same registry ([`pmtiles-registry.ts`](../../../Webs/NashaSite/src/components/map/pmtiles-registry.ts)), keyed by its own URL and sharing the base's token, so a renewal serves both archives.

### The Seamap seamark file

The Open Waters Seamap seamarks (buoys, beacons, lights, hazards) are one more vector PMTiles file for our area, drawn with the npm package [`@openwaters/seamap`](https://github.com/openwatersio/seamap/blob/main/style/README.md) (MIT; version pinned in `Webs/NashaSite/package.json`). The token answer names it in `selected.seamap`.
- **Azure:** the Owner's choice in Settings ("Seamap file in use", `Nasha:Basemap:SeamapFile`), a file named `seamap-<yyyymmdd>.pmtiles` that is in the container (the same rules and cached listing as the GeoNames file; no fallback; none chosen or a missing file leaves `selected.seamap` out, the layer is simply not available and nobody sees an error).
  - The host's warm-up is the token call, which checks it with the others.
- **Local:** `seamap.pmtiles` when the file named by `Nasha:Basemap:LocalSeamapFile` (default `seamap-bvi-fll.pmtiles`, a vector PMTiles with the layers land, light, sea_area and seamark, made by `Tests/Scripts/seamap-extract.ps1`) exists in the basemap folder, else absent; NashaWeb serves it at `/basemap/seamap.pmtiles` with byte ranges. The local option is named `LocalSeamapFile` so it does not clash with the Owner's setting `SeamapFile`, as `Nasha:Basemap:File` is beside `TilesFile`.
- **The sprite sheet and glyphs are ours:** the chart's sprite sheet is served from `sprites/freenauticalchart.{json,png}` (and `@2x`) under the same base as the map's sprites, uploaded by [the Seamap operations steps](../../guides/basemap-refresh.md#5-seamap-seamarks-cloud-shell-then-your-mac); the glyphs are the container's Noto Sans Regular, Italic and Medium, and the chart's Medium Italic (hazard depths) is drawn in Italic.
  - **A visitor's browser never asks openwaters.io.** The Owner's local analyzer page serves the same sheet from the package at build time.
- **Credit:** the source carries "© Open Waters: Seamap", so a map's attribution shows it while the layer is on; OpenStreetMap is credited once, by the basemap.

### Drawing the layers on the site's maps

Four published switches in the Basemap settings group (shown on the settings page as two labelled switches, public map and private map, inside the row of their file choice: [admin settings](../settings/settings.md)) decide whether the GeoNames places and the Seamap seamarks are drawn on the **public** map and on the **private** (crew and Owner) map: `Nasha:Basemap:GeoNamesPublic`, `GeoNamesPrivate`, `SeamapPublic`, `SeamapPrivate`, all off by default.

They reach the browser in `GET /api/public/site` ([public site values](../site/public-site-values.md)). They are **display switches only**: the map token is anonymous and already reads the whole container, so nothing is hidden by a switch and "this layer is on" tells nobody anything sensitive.

A switch does nothing until its file is chosen (`chosenOverlays` in [`map-overlays.ts`](../../../Webs/NashaSite/src/components/map/map-overlays.ts)); a switch that cannot be read, or is missing, is off.
- **Which maps:** `TrackMap` (the MapLibre implementation) takes an `overlays` prop. Where we are uses the public switches for visitors and the private ones for the crew and Owner view; the season timelapse on the public stats page uses the public ones. The Owner's zone picker on the settings page is a placement tool and draws neither.
- **How:** the browser reads the files by byte range with the same token ([`pmtiles-registry.ts`](../../../Webs/NashaSite/src/components/map/pmtiles-registry.ts) registers each file under its own URL).
  - GeoNames: dots coloured by kind from zoom 11 and names from zoom 13 ([`place-layers.ts`](../../../Webs/NashaSite/src/components/map/place-layers.ts), kinds in [`place-kinds.ts`](../../../Webs/NashaSite/src/components/map/place-kinds.ts), a port of `PlaceKinds` checked by a test). Seamap: [`seamap-layers.ts`](../../../Webs/NashaSite/src/components/map/seamap-layers.ts). Both go under the Stays and tracks, in both themes.
  - [`apply-overlays.ts`](../../../Webs/NashaSite/src/components/map/apply-overlays.ts) adds and removes them and is tested with a recording fake map.
- **Privacy:** a layer shows only what its file holds around the part of the world in view. It never draws the boat's position, never reads a segment and never changes what the public passages show.
- **Credits:** "Place names: GeoNames, CC BY 4.0" and "© Open Waters: Seamap" are in the map's attribution only while their layer is on; the GeoNames credit is also in the site footer.

### Dated map files

The map reads `selected.tiles` from the token response, not a fixed name, so a newer build can go live (and an older one come back) without a deploy. The files are `maptiles-<yyyymmdd>.pmtiles` in the root of the `basemap` container (eight digits, not a checked calendar date; [`DatedFiles`](../../../Libs/NashaLib/Mapping/DatedFiles.cs) holds the one pattern, shared with `geonames-<yyyymmdd>.pmtiles`).

The Owner's setting `Nasha:Basemap:TilesFile` ("Basemap file in use") says which one is live. **There is no fallback**: no `current.json`, no default file in Azure, no automatic choice, even when only one file exists.

- The setting's list is exactly the files matching the pattern, newest first ([`DatedFileChoiceSource`](../../../Libs/NashaApi/Basemap/DatedFileChoiceSource.cs)); a name that does not match is refused on save with a plain message, and the token call refuses a stored name that no longer matches.
- **Nothing chosen, or the chosen file is not in the container:** the token call answers 404 with "No basemap file is chosen." or "The chosen basemap file is not in the container.", logs one warning per cache lifetime (not per request), and the map shows "The map is not set up yet." in its existing failure state.
  - The Owner's row shows a warning in the same words. An empty container shows a disabled menu with "No map files in the basemap container yet. Copy one in first (see the Operations section)." and nothing is saved.
- **How the file is known to exist:** the server checks the chosen name against the container listing, cached for `Nasha:PublicFiles:ListingCacheMinutes` (5 minutes by default, on the injected clock; a clock jump backwards counts as stale). No blob is ever read, only listed.
  The token itself is cached separately and not re-signed when only the file name changes.
- **How long a switch takes:** the listing cache, plus the browser's side. A new page load asks for the token at once and so sees it at once.
  - An open map asks again 10 minutes before its token expires, so it picks up a switch or rollback at its next renewal, at most about an hour plus the 5 minutes; when the answer names another file the map restyles onto it (a brief redraw) and the old file's cache is simply no longer used.
- Each dated name is a different URL, so the day of `Cache-Control` on the blobs never serves a stale archive after a switch.
- **Local** is a different environment, not a fallback: it has no container, the list is empty, the row says "Local reads the file in the Nasha:Basemap folder", and the host serves `tiles.pmtiles` from that folder (`LocalPublicFiles.TilesFile`).
- Procedure: [Keep dated copies and choose one in Settings](../../guides/basemap-refresh.md#2-choose-a-file-in-settings-owner).
  **Not verified against Azure:** the container listing and the identity's permission to list it (the Functions identity holds `Storage Blob Data Owner` on the account, which covers it) are tested with a fake container only; check them on the first real choice.

The GeoNames places file is chosen the same way (`Nasha:Places:GeoNamesFile`, "GeoNames file in use", `geonames-<yyyymmdd>.pmtiles`): see [place index](basemap-and-places.md).

### Warming the first map load

Both halves exist so the first map does not pay for connection setup and first-call costs.

- **Server, at host start** (Azure only; Local does nothing): [`PublicFilesWarmUpService`](../../../Libs/NashaApi/PublicFiles/PublicFilesWarmUpService.cs) calls `PublicFilesApi.WarmUpAsync`, which for the basemap reads the Owner's chosen file, checks it is in the container listing and signs the first container SAS (fetching the user-delegation key), so the first `GET /api/public-files/token` is a cache hit.
  - It follows [`StorageWarmUpService`](../../../Libs/NashaApi/Common/StorageWarmUpService.cs): it yields first and never stops the host. No choice or a missing file is one warning in the log and the host carries on.
- **Server, GeoNames** (Azure only): [`GeoNamesWarmUpService`](../../../Libs/NashaApi/Basemap/GeoNamesWarmUpService.cs) reads the header and root directory of the chosen GeoNames file through the lookup's own reader, so the first Process or Reprocess is not cold.
  - It runs in the background in every host that registers the lookup (`AddNashaApi`: NashaFn, which runs Process and Reprocess, and NashaWeb), catches the expected failures (no choice, blob missing, unreadable) with one log line and respects the cancellation token.
- **Browser, crew only:** the early start is crew only. (A signed-out visitor now does load the basemap for the public passages map, but only once the page has fetched at least one public passage, and without a preconnect or an early header read.) There is no static `<link rel="preconnect">` in any page (a dist test checks).
  - [`startEarlyBasemap`](../../../Webs/NashaSite/src/components/map/basemap-warm.ts) runs from a small script on `/where-we-are` and waits until the crew cards are shown (the roles cache shows them before first paint; a real roles check shows them a moment later).
  - Then, without waiting for the map island to hydrate, it:
  - adds `<link rel="preconnect" href="https://svnashastorage.blob.core.windows.net" crossorigin>`;
  - starts the one token request;
  - and when the token arrives reads the PMTiles header and root directory.

  The island's own call goes to the same in-flight promise, so there is one token request, and its map reuses the same `PMTiles` instance, so the header is not fetched twice.
- **Why the preconnect uses a constant host:** the host is already in the CSP (`BASEMAP_PRECONNECT_ORIGIN`, which `swa-config.test.ts` keeps equal to the CSP), so the connection can start while the token request is still in flight; waiting for `baseUrl` would only start it when the header read starts.
  - If the token ever names a different host, that host is preconnected too. Nothing is preconnected from a local host or the same origin.
- **What was measured (Local only):** with NashaWeb in Local mode (same-origin files, no TLS or DNS to Azure) and a crew sign-in, over 4 loads each:
  - the token request started 25 to 71 ms after navigation either way;
  - the PMTiles header read moved from about 365 to 405 ms to about 28 to 57 ms;
  - and the first tile reads from about 393 to 440 ms to about 378 to 420 ms (map code load and the tracks call still gate them).

  **Not measured:** any Azure latency (TLS and DNS to the blob host, cold token signing, the delegation key); no improvement there is claimed.

### Uploading

The tiles, fonts and sprites are written from Azure Cloud Shell with the Azure CLI, following [the operations section](../../guides/basemap-refresh.md); nothing is uploaded from a dev box.
Files keep the content types `.pbf` `application/x-protobuf`, `.json` `application/json`, `.png` `image/png` and PMTiles `application/octet-stream`, with a day of `Cache-Control`.
The container, role, alert and first upload are in [deploy section 4.2](../../guides/deploy.md#42-the-basemap-container-role-alert-and-upload).

### What the token does and does not protect

- It stops **casual hot-linking of the raw blob URL**: without a current token the container returns 403.
- It does **not** stop a determined caller: the token endpoint is anonymous on purpose (the public Map card needs it), so anyone can fetch a token and use it for an hour.
  The map data is public OpenStreetMap data, so nothing private is exposed; the risk is cost.
- The real backstops are the **egress alert** `svnasha-egress-alert` (a metric alert on the account's `Egress`, total over one day, above `egressAlertGb` (default 20 GB), sent through `svnasha-alerts`; it counts media traffic too) and the monthly budget `svnasha-budget`.
  One full pass over the tiles file is about 530 MB, and a normal map view reads a few megabytes.
- Nothing Nasha records is in this container: it holds only public map data, so leaking a token never leaks a position.

## Place index: the GeoNames source, kinds and row rules

A Stay's country and place name, and the public region text, come from the GeoNames `allCountries` dump (about 13.5 million places); Natural Earth is gone.
This guide covers reading the source rows, the place kinds, the distance function and the lookups over the PMTiles file.
Every row is kept; the kinds are only a label, so a reader can choose any GeoNames class and code.

### Source and licence

`allCountries.zip` from `https://download.geonames.org/export/dump/` (about 400 MB; one UTF-8 text file `allCountries.txt`, tab separated, no header, 19 columns). The code reads column 0 (geonameid), 1 (name), 4 and 5 (latitude, longitude), 6 and 7 (feature class and code), 8 (country code) and 14 (population) ([`GeoNamesRowParser`](../../../Libs/NashaLib/Mapping/GeoNames/Domain/GeoNamesRowParser.cs)).

The class and code meanings were checked against the data itself (a count of every code), because the GeoNames codes page could not be fetched from the agent sandbox. GeoNames is CC BY 4.0: any page that shows a name from it must credit it.

The site's footer says "Place names: GeoNames, CC BY 4.0" once, on every page, and a map that draws the GeoNames layer adds the same words to its attribution while the layer is on. The English country names come from `countryInfo.txt` of the same download ([`CountryNames`](../../../Libs/NashaLib/Mapping/GeoNames/CountryNames.cs)).

In Azure the zip is the private `basemap` container's `geonames-<yyyymmdd>.zip` ([GeoNames, the whole world](../../guides/basemap-refresh.md#4-geonames-place-names-mac)).

### Row rules

A row is malformed, and skipped (never a failure), when it has other than 19 columns, an id, latitude, longitude or population that does not parse, a latitude outside -90 to 90, a longitude outside -180 to 180, or an empty name. An empty population is 0, an empty country is none. A tab cannot be inside a name (it is the column separator, so such a row has too many columns).

### Kinds

The mapping is one table in code, [`PlaceKinds`](../../../Libs/NashaLib/Mapping/GeoNames/Domain/PlaceKind.cs). Anything not listed is `other` and keeps its class and code.

| Kind | GeoNames class.code |
| --- | --- |
| `marina` | S.MAR |
| `anchorage` | H.ANCH, H.RDST (roadstead) |
| `harbour` | H.HBR, H.HBRX |
| `bay` | H.BAY, H.BAYS, H.BGHT, H.COVE, H.GULF, H.INLT |
| `island` | T.ISL, T.ISLS, T.ISLET, T.ISLF, T.ISLM, T.ISLT, T.ISLX, T.ATOL, T.RK, T.RKS (rocks), H.RF, H.RFC, H.RFX (reefs) |
| `point` | T.PT (point), T.PTS (points), T.CAPE (cape): points and headlands; never an H. or S. code |
| `town` | every class P code except PPLH (historical), PPLQ (abandoned) and PPLW (destroyed) |
| `region` | A.ADM1 |
| `other` | everything else, for example T.HLL, S.CSTL, H.MOOR, H.DCK |

There is no GeoNames "cay" code; cays are islets, islands or rocks. Moorings (H.MOOR) and docks (H.DCK) are not marinas and stay `other`.

### Distance

`GeoDistance.HaversineMetres` gives the great-circle distance in metres (mean earth radius 6,371,008.8 m); `GeoDistance.IsPoint` checks a latitude and longitude are finite and in range.

### Measured on the world file (for the record)

A throwaway streaming build over the whole 2026-12-13 file read 13,485,011 rows, 2 malformed, in 18.8 s, at about 450 MB resident. By kind: marina 1,790, anchorage 1,525, harbour 6,252, bay 133,086, island 243,227, town 5,173,600, region 3,865, other 7,921,664.

### Index format and the country lookup

The index is a PMTiles v3 file of vector tiles (MVT), **zoom 11 only**, layer `places`, built from `allCountries.zip` with tippecanoe: 13,485,011 places in 507,041 tiles, 417 MB, gzip for directories and tiles, the largest tile 145 KB gzipped.

Each feature is a Point with `id`, `name`, `class`, `code`, `country` (ISO 3166-1 alpha-2, empty for places GeoNames gives no country, mostly undersea) and `population`. A tile carries a border of its neighbours' points, so the same place can be in two tiles (the lookup dedupes by `id`).

The file is built outside the code and uploaded as `geonames-<yyyymmdd>.pmtiles` ([the GeoNames PMTiles steps](../../guides/basemap-refresh.md#4-geonames-place-names-mac)); locally it is `.nasha-data/geonames/allCountries.pmtiles` (`Nasha:Places:File`). In Azure the Owner chooses the file in Settings ("GeoNames file in use", `Nasha:Places:GeoNamesFile`, the `geonames-<yyyymmdd>.pmtiles` files in the container); with none chosen, or a chosen one that is gone, the lookup answers null with one warning and a Reprocess leaves the countries empty.

At host start the header and root directory of the chosen file are read in the background ([basemap guide](basemap-and-places.md#warming-the-first-map-load)).

#### Reading the file

**Reading.** [`IRangeSource`](../../../Libs/NashaLib/Mapping/GeoNames/RangeSource.cs) reads `length` bytes at `offset` (`LocalRangeSource` for a file; `BlobRangeSource` for the one blob `ChosenGeoNamesFile` names, in the `basemap` container, with the host's managed identity and the same `BlobServiceClient` as the basemap).

[`PmTilesReader`](../../../Libs/NashaLib/Mapping/GeoNames/PmTilesReader.cs) reads the 127-byte header and the root directory in one 16 KiB read, leaf directories on demand (Hilbert tile id, varints, gzip) and then one tile; the header and directories are kept for the life of the process and the file is never read whole. [`MvtPointReader`](../../../Libs/NashaLib/Mapping/GeoNames/MvtPointReader.cs) decodes the points of one layer.

Both are our own, about 300 lines together: of the NuGet candidates (see below) none read a private blob by range with the host's identity, and the one MVT decoder that is maintained brings NetTopologySuite and protobuf-net 2.4.0 for one layer.

| Candidate | Version, licence, last release | Why not used |
| --- | --- | --- |
| `PMTiles.NET` | 0.1.2, MIT, 2024-12-21, 2.4 thousand downloads, one maintainer | No authenticated range source for a private blob, no cache bound, no async cancellation; its README says "not fully tested". Its tile bytes matched our reader in Trial 7. |
| `NetTopologySuite.IO.VectorTiles.Mapbox` | 1.1.0, MIT, 2024-08-14, 433 thousand downloads, NTS team | Pulls NetTopologySuite, `NetTopologySuite.IO.VectorTiles` and protobuf-net 2.4.0, and builds a geometry object for every place, to read one point layer. |
| `VexTile.Mapbox.VectorTile.*` | 1.0.6, 12 thousand downloads | Several packages for a rendering stack; unneeded. |

#### The country lookup

**The lookup** ([`GeoNamesCountries`](../../../Libs/NashaLib/Mapping/GeoNames/GeoNamesCountries.cs), `IPositionCountries.CountryAtAsync`): the country of the **nearest place that has a country**, within `NearMetres`, else within `FarMetres` (12 nautical miles), else null (open ocean); the two radii are fixed limits in code ([settings reference](../../guides/settings-reference.md)). Places with an empty country are skipped, duplicates by `id` dropped, distance is `GeoDistance.HaversineMetres`.

Only the tiles the circle touches are read (Web Mercator tile x and y at zoom 11, longitude wrapped at the antimeridian; a latitude beyond the Web Mercator limit has no tile and gives null); the far step reads only when the near one found nothing.

Decoded tiles are kept in a first-in first-out cache of 64. Because the nearest place within the near radius is also the nearest within the far one, the two steps give the same answer as one search at the far radius; the near step only avoids reading the outer tiles.

If the file or a tile cannot be read the answer is null, one warning is logged per process and the run goes on.

**The tile properties.** Each place is a point in the layer `places` with `id`, `name`, `class`, `code`, `country`, `region` and `population`. `region` is the name of the first-level administrative area (GeoNames `admin1`, for example the state), taken from the class `A` code `ADM1` rows by `<country>.<admin1 code>`; it is empty when the place has none.

The convert step reads the text file twice for this ([the GeoNames PMTiles steps](../../guides/basemap-refresh.md#4-geonames-place-names-mac)). The language is the GeoNames `name` column.

**The region.** `RegionAtAsync` gives the `region` of the nearest place that has a non-empty one, with the country rule's two radii (`NearMetres`, then `FarMetres`); none gives null.

`RegionTextAtAsync` is the public region text: the state name for a place in the United States, the English country name for any other country (`CountryNames`, a committed table of about 250 rows, because.NET's `RegionInfo` depends on the host's ICU data and the Functions host may run in invariant mode), else null.

**The place name.** `PlaceNameAtAsync` names a Stay from its centre: the **first kind in this order that has a place within its radius wins**, and its nearest place gives the name: marina, anchorage, harbour, bay, island, point, town ([`PlaceNameRules`](../../../Libs/NashaLib/Mapping/GeoNames/PlaceNameRules.cs); the kinds are `PlaceKinds`).

A town counts when its population is at least `TownMinPopulation`, or when it lies within `SmallTownMetres` (class P includes hamlets). A place with a blank name is skipped, and nothing in any radius gives null (open water).

The radii are fixed limits in code, like the country radii, and are listed in the [settings reference](../../guides/settings-reference.md) (they are tuned from the real file, not by the Owner).

**A style check without real coordinates.** Run a Reprocess locally, then count: how many of the 13 Stays and the Leg ends get a country, how many stay empty, and whether any country differs from what you expect for a known marina; the counter should still read the number of distinct codes. Never copy a coordinate or a stored country into a doc, test or commit.

**What the segment stores.** A **Stay only** (a Leg stores nothing): `Country` (the code from its centre, internal, never public), `Place` (the name, trimmed, at most 120 characters, an empty one reads as none) and `PlaceSource` (`Detected` for a lookup, `Owner` for a name the Owner set by hand later, like the Stay kind). The lookup also gives the kind of the place it picked (`PlaceMatch`, `IPositionCountries.PlaceAtAsync`): a marina or harbour guesses a Marina Stay, an anchorage an Anchor ([processing section 5.3](../tracking/gps-fix-processing.md#53-the-splitter-legstaysplitter)).

`PassageLogProcessor` sets them after the split; see [GPS fix processing §5.3 item 6](../tracking/gps-fix-processing.md#53-the-splitter-legstaysplitter). An ordinary run keeps a stored value and only a Reprocess derives it again; an `Owner` place is never overwritten and is carried by id and by overlap with the same warning and confirmation as the kind.

**Who sees it:** the place travels in the public Stay record exactly when the Stay is public (so the delay, zones, hold-back, the hidden flag and a zero delay act on it as on the position), and the Owner, Editor, Crew and Lookout get it with the kind on the segments answer; `PlaceSource` and `Country` are never public.

The public region text is computed from the last public GPS fix, not stored ([public site values](../site/public-site-values.md)).

## Operations: refreshing the basemap and the GeoNames and Seamap files

The commands, in order, with what to check after each step, are in the guide [refreshing the basemap, GeoNames and Seamap files](../../guides/basemap-refresh.md); they live only there. The deploy side (container, role, alert) is in [deploy section 4.2](../../guides/deploy.md#42-the-basemap-container-role-alert-and-upload). What the guide rests on:

- **Azure copies the big files.** Storage copies a URL into the container on its own side (`az rest` with `x-ms-copy-source`, because `az storage blob copy start` rejects a source that is not a blob), so the 130 GiB world build (checked 2026-12-10, zoom 0 to 15, about $2.60 a month in hot storage, rate from memory) and the 30 GB Seamap archive never pass through a dev box or the Cloud Shell disk, and the copy carries on if the session closes.
  - The egress alert `svnasha-egress-alert` watches the reads.
- **Every file goes in under a dated name** (`maptiles-<yyyymmdd>.pmtiles`, `geonames-<yyyymmdd>.pmtiles`, `seamap-<yyyymmdd>.pmtiles`) and is never overwritten, so the file the map reads is never touched while a new one copies and a rollback is choosing the old name again; choosing is the Owner's act in Settings ([Dated map files](#dated-map-files)).
  - There is deliberately no fallback file, so a wrong or missing choice shows "The map is not set up yet." instead of silently drawing something else.
  - A running app holds a file's header until it restarts, which is the other reason never to overwrite.
- **A new choice is found at once.** The route checks the chosen file against a cached listing of the container ([listing cache time](../site/public-files.md)); when the file is not in it, the route lists the container once more (at most once per 15 seconds, `ContainerReadToken.MinRelistInterval`) before it answers "not set up", so a file chosen just after its upload works. A file absent from that second listing is still refused (fail closed).
- **GeoNames is converted on a Mac.** tippecanoe is a C++ tool with no ready-made Linux download, Cloud Shell has no root and about 5 GB of home against several GB of temporary files, and only the finished 430 MB file goes up, so the "nothing through a dev box" rule written for the world build does not apply to it.
  - The build is one zoom (11), nothing dropped, with the `region` property; a file built before `region` existed has none and must be replaced and chosen, then a Reprocess run, so the Stays get their country and place name ([Index format](#index-format-and-the-country-lookup)).
  - A build started by a queue message is the later phase that replaces the by-hand route.
- **Licences.** GeoNames is CC BY 4.0 and Seamap is CC BY 4.0 on top of OpenStreetMap's ODbL, so a page that shows a name or a seamark credits "© Open Waters: Seamap" and GeoNames, beside the basemap's "© OpenStreetMap contributors" (shown once).
- **Seamap needs its own sprite sheet and a `User-Agent`.** The chart's sprite sheet comes from the npm package `@openwaters/seamap` (never from openwaters.io), and its version must match the layers; Open Waters requires requests to name the project, and when the copy service's own `User-Agent` is refused, the fallback is a regional file cut locally.
- **A regional file** is the route when only an area is wanted: `pmtiles extract` with a box, uploaded under a dated name. It fits Cloud Shell's disk only for regions.
- **Local development** files (`scripts/basemap-extract.ps1`, `scripts/basemap-fetch-assets.ps1`) are separate from production's; see [Refreshing](#refreshing).
