# Basemap: the map's tiles, fonts and sprites

> Status: **DRAFT** (2026-12-11; production section: private container, token, upload; dated tile files; warm-up). Decision: maps use MapLibre GL JS with OpenStreetMap data as one PMTiles file (Protomaps build); logged as decision #86.

The site's map draws a public OpenStreetMap basemap.
It is **public map data only**: it holds no Nasha positions, and nothing Nasha records is ever written into its folder.

## What the files are

| What | File | Made by |
| --- | --- | --- |
| Vector tiles, BVI to Florida via the Bahamas (bbox `-81.5,17.5,-63.5,27.5`, zoom 0 to 15, about 530 MB) | `bvi-fll.pmtiles` | [`scripts/basemap-extract.ps1`](../../scripts/basemap-extract.ps1) (local development only) |
| Glyphs (fonts): Noto Sans Regular, Medium, Italic and Devanagari Regular v1, 256 ranges each | `fonts/<font>/<start>-<end>.pbf` | [`scripts/basemap-fetch-assets.ps1`](../../scripts/basemap-fetch-assets.ps1) (local development only) |
| Sprites for the `light` and `dark` flavors, 1x and `@2x` | `sprites/light.json`, `light.png`, `light@2x.json`, `light@2x.png`, same for `dark` | the same download |

They live in `<repo root>/.nasha-data/basemap` (the private, git-ignored working folder, never committed; decision #121). A git worktree has its own `.nasha-data/`; point `Nasha__Basemap__Directory` and `Nasha__Countries__File` at the main checkout to share the files.
The folder and file name are the `Nasha:Basemap` options ([`BasemapOptions`](../../Libs/NashaLib/Mapping/Basemap/BasemapOptions.cs): `Directory`, default `.nasha-data/basemap` under the repository root, `~` expanded; `File`, default `bvi-fll.pmtiles`), validated at startup.
Override with `Nasha__Basemap__Directory` and `Nasha__Basemap__File`.

## Refreshing

These two scripts are **for local development only**: the files they write are only what NashaWeb serves in Local mode. Production's map is the world build copied in Azure, and its fonts and sprites were written from Azure Cloud Shell ([refresh runbook](../runbooks/basemap-refresh.md)).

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

Code: [`BasemapEndpoints`](../../Apps/NashaWeb/Apis/Basemap/BasemapEndpoints.cs) maps the routes and [`BasemapFiles`](../../Libs/NashaLib/Mapping/Basemap/BasemapFiles.cs) decides which file a request may reach.

| Route | Answer |
| --- | --- |
| `GET`/`HEAD /basemap/tiles.pmtiles` | The file, `application/octet-stream`, with `Range` (206, `Content-Range`, `Accept-Ranges: bytes`), `ETag`, `Last-Modified` and `Cache-Control: public, max-age=86400, must-revalidate`. 404 problem if missing, naming the folder it looked in and this guide. |
| `GET`/`HEAD /basemap/fonts/{fontstack}/{start}-{end}.pbf` | A glyph range, `application/x-protobuf`, for example `Noto Sans Regular/0-255.pbf`. |
| `GET`/`HEAD /basemap/sprites/{name}` | `light.json`, `light.png`, `light@2x.json`, `light@2x.png`, same for `dark`; `application/json` or `image/png`. |

Nothing else under `/basemap` exists: no directory listing, and a name that does not match its pattern (lower-case sprite name with an optional `@2x` and a `.json` or `.png`; a font stack of letters, digits, spaces, hyphens and commas; a numeric glyph range) is a 404 before the disk is touched.
Traversal (`..`, encoded `%2F`, `%5C`, absolute paths) fails the patterns, and the resolved path must also stay inside the folder.
Tests: [`BasemapHostFacts`](../../Tests/NashaLib.Tests/Mapping/Basemap/BasemapHostFacts.cs).

## In Azure (production)

The same files, in the same relative paths, live in a **private blob container `basemap`** on `svnashastorage` (declared in [`Infra/modules/storage.bicep`](../../Infra/modules/storage.bicep), `publicAccess: None`).
The site's map reads them straight from blob storage with a short-lived, read-only token; NashaWeb's `/basemap` routes are Local only.

The container also holds the **non-map GeoNames files**: `geonames-<yyyymmdd>.pmtiles` (the places file the country lookup reads by byte range, the one the Owner chose) and the source `geonames-<yyyymmdd>.zip`. The map never reads them and the token does not need them: the passage-log run reads the chosen `geonames-<yyyymmdd>.pmtiles` with the Function's managed identity to set the country of each Leg and Stay ([place index](place-index.md), decision [#131](../decisions/README.md#decision-131)). Locally it is the file `Nasha:Places:File` (default `.nasha-data/geonames/allCountries.pmtiles` under the repository root). How to upload it: [basemap runbook §3d](../runbooks/basemap-refresh.md). There is no countries file any more.

| Blob | Same as local |
| --- | --- |
| `tiles.pmtiles` | `/basemap/tiles.pmtiles` (the file `bvi-fll.pmtiles`) |
| `fonts/<font>/<start>-<end>.pbf` | `/basemap/fonts/...` |
| `sprites/<name>` | `/basemap/sprites/...` |

### The token flow

1. The Map card (public) and the crew track panel call **`GET /api/basemap/token`**, anonymous, before creating the map ([`BasemapApi`](../../Libs/NashaApi/Basemap/BasemapApi.cs); hosts: [`BasemapTokenEndpoints`](../../Apps/NashaWeb/Apis/Basemap/BasemapTokenEndpoints.cs), [`GetBasemapToken`](../../Webs/NashaFn/Apis/Http/Basemap/GetBasemapToken.cs)).
   The answer is `{ baseUrl, token, expiresAt, tilesFile, geoNamesFile, seamapFile }`, `no-store`; `tilesFile` is the archive to read under `baseUrl` (see [Dated map files](#dated-map-files)), and `geoNamesFile` is the second archive (see [The GeoNames file](#the-geonames-file-the-second-archive)).
2. In Azure, `svnasha-fn` signs a **container-scoped, read-only (`sp=r`), https-only user-delegation SAS** with its managed identity (`DefaultAzureCredential`, no account key; shared keys are off).
   It has no list, write, create or delete permission, and no IP, blob or response-header overrides.
   The start time is 5 minutes in the past for clock skew.
   `baseUrl` is the container URL (`https://svnashastorage.blob.core.windows.net/basemap`).
3. The user-delegation key and the token are cached in the instance and reused until less than the renewal margin remains, so most calls sign nothing.
   The site asks again 10 minutes before `expiresAt`, and the map picks the new token up without a reload.
4. In the browser, [`MapLibreTrackMap`](../../Webs/NashaSite/src/components/map/MapLibreTrackMap.tsx) adds the token with MapLibre's `transformRequest` to glyph and sprite requests under `baseUrl` (MapLibre appends `.json` and `.png` to the sprite URL, so the token can't ride on the base URL), and [`TokenisedSource`](../../Webs/NashaSite/src/components/map/basemap-access.ts) adds it to the PMTiles range requests.
   The `pmtiles://` protocol bypasses `transformRequest`, which is why tiles use their own source; its key is the plain URL (`baseUrl/tilesFile`), so the library's header cache survives a renewal.
   The archives live in [`pmtiles-registry.ts`](../../Webs/NashaSite/src/components/map/pmtiles-registry.ts), shared by the early warm-up and the map.
5. **Local** (`Nasha:Environment=Local`) answers `{ baseUrl: "/basemap", token: "", expiresAt: <now + lifetime>, tilesFile: "tiles.pmtiles", geoNamesFile: "geonames.pmtiles" or null, seamapFile: "seamap.pmtiles" or null }` and touches no Azure client or blob, so development is unchanged.

Options (`Nasha:Basemap:`, [`BasemapTokenOptions`](../../Libs/NashaApi/Basemap/BasemapTokenOptions.cs), validated at startup; this section owns the values):

| Option | Default | Meaning |
| --- | --- | --- |
| `ContainerName` | `basemap` | The container the token covers. |
| `TokenLifetimeMinutes` | 60 | How long a token (and its delegation key) is valid. |
| `RenewalMarginMinutes` | 15 | A cached token is reused until less than this remains. |
| `RateLimitPerMinute` | 60 | Token calls per client address per minute. |

The last three are owner settings ([settings guide](admin-settings.md)): a saved value replaces the configured one within 30 seconds, with no restart.
A token already cached keeps the lifetime it was signed with; the next one uses the new value.

The blob endpoint is `Nasha:Storage:BlobEndpoint` (already set for the media container).
**Rate limit:** best effort and per instance, using the shared limiter and the caller's address as the key.
Over the limit the answer is a 429 problem.
The window, the table bound and how the address is read are in [rate limiting](../architecture/rate-limiting.md).

**Permissions.** `svnasha-fn` holds `Storage Blob Delegator` (named explicitly in [`functionAppRoles.bicep`](../../Infra/modules/functionAppRoles.bicep); Storage Blob Data Owner on the account already implies the delegation key).
The Owner holds `Storage Blob Data Contributor` on the `basemap` container only, to upload.

**CORS.** The account's one blob CORS rule (shared with the media uploads) already allows GET and HEAD from `https://www.sailingnasha.com` and `https://sailingnasha.com`, allows the `range`, `if-match` and `if-none-match` request headers and exposes `Content-Range`, `Accept-Ranges`, `Content-Length` and `ETag`, which is what PMTiles range reads need.
The CSP already allows `connect-src` and `img-src` for `https://svnashastorage.blob.core.windows.net`.

### The GeoNames file (the second archive)

The token answer also names the GeoNames place file the country lookup uses, so the Owner's analyzer page can draw its places ([splitter analyzer](splitter-analyzer.md)). Nothing public reads it.
- **Azure:** `geoNamesFile` is the Owner's choice in Settings (`Nasha:Places:GeoNamesFile`, the same one `ChosenGeoNamesFile` reads), and only when the name matches `geonames-<yyyymmdd>.pmtiles` and the file is in the container (the same cached listing rule as the map file, kept per prefix). Otherwise it is null and the page says no file is chosen; the map is not affected.
- **Local:** `geoNamesFile` is `geonames.pmtiles` when the configured `Nasha:Places:File` exists, and NashaWeb serves that file at `/basemap/geonames.pmtiles` with byte ranges ([`BasemapEndpoints`](../../Apps/NashaWeb/Apis/Basemap/BasemapEndpoints.cs)); null when the file is missing.
- **The token needs no change:** it is a read-only SAS on the whole `basemap` container, so it already reads `geonames-*.pmtiles` and no permission or role changes. The browser registers the file with the same registry ([`pmtiles-registry.ts`](../../Webs/NashaSite/src/components/map/pmtiles-registry.ts)), keyed by its own URL and sharing the base's token, so a renewal serves both archives.

### The Seamap seamark file

The Open Waters Seamap seamarks (buoys, beacons, lights, hazards) are one more vector PMTiles file for our area, drawn with the npm package [`@openwaters/seamap`](https://github.com/openwatersio/seamap/blob/main/style/README.md) (MIT; version pinned in `Webs/NashaSite/package.json`). The token answer names it in `seamapFile`.
- **Azure:** the Owner's choice in Settings ("Seamap file in use", `Nasha:Basemap:SeamapFile`), a file named `seamap-<yyyymmdd>.pmtiles` that is in the container (the same rules and cached listing as the GeoNames file, decision #132; no fallback; none chosen or a missing file gives null, the layer is simply not available and nobody sees an error). The host's warm-up is the token call, which checks it with the others.
- **Local:** `seamap.pmtiles` when the file named by `Nasha:Basemap:LocalSeamapFile` (default `seamap-bvi-fll.pmtiles`, a vector PMTiles with the layers land, light, sea_area and seamark, made by `.nasha-data/seamap-extract.ps1`) exists in the basemap folder, else null; NashaWeb serves it at `/basemap/seamap.pmtiles` with byte ranges. The local option is named `LocalSeamapFile` so it does not clash with the Owner's setting `SeamapFile`, as `Nasha:Basemap:File` is beside `TilesFile`.
- **The sprite sheet and glyphs are ours:** the chart's sprite sheet is served from `sprites/freenauticalchart.{json,png}` (and `@2x`) under the same base as the map's sprites, uploaded by the runbook ([section 3e](../runbooks/basemap-refresh.md)); the glyphs are the container's Noto Sans Regular, Italic and Medium, and the chart's Medium Italic (hazard depths) is drawn in Italic. **A visitor's browser never asks openwaters.io.** The Owner's local analyzer page serves the same sheet from the package at build time.
- **Credit:** the source carries "© Open Waters: Seamap, © OpenStreetMap contributors", so a map's attribution shows it while the layer is on.

### Drawing the layers on the site's maps

Four published switches in the Basemap settings group (shown on the settings page as two labelled switches, public map and private map, inside the row of their file choice: [admin settings](admin-settings.md)) decide whether the GeoNames places and the Seamap seamarks are drawn on the **public** map and on the **private** (crew and Owner) map: `Nasha:Basemap:GeoNamesPublic`, `GeoNamesPrivate`, `SeamapPublic`, `SeamapPrivate`, all off by default. They reach the browser in `GET /api/public/site` ([public site values](../architecture/public-site-values.md)). They are **display switches only**: the map token is anonymous and already reads the whole container, so nothing is hidden by a switch and "this layer is on" tells nobody anything sensitive. A switch does nothing until its file is chosen (`chosenOverlays` in [`map-overlays.ts`](../../Webs/NashaSite/src/components/map/map-overlays.ts)); a switch that cannot be read, or is missing, is off.
- **Which maps:** `TrackMap` (the MapLibre implementation) takes an `overlays` prop. Where we are uses the public switches for visitors and the private ones for the crew and Owner view; the season timelapse on the public stats page uses the public ones. The Owner's zone picker on the settings page is a placement tool and draws neither.
- **How:** the browser reads the files by byte range with the same token ([`pmtiles-registry.ts`](../../Webs/NashaSite/src/components/map/pmtiles-registry.ts) registers each file under its own URL). GeoNames: dots coloured by kind from zoom 11 and names from zoom 13 ([`place-layers.ts`](../../Webs/NashaSite/src/components/map/place-layers.ts), kinds in [`place-kinds.ts`](../../Webs/NashaSite/src/components/map/place-kinds.ts), a port of `PlaceKinds` checked by a test). Seamap: [`seamap-layers.ts`](../../Webs/NashaSite/src/components/map/seamap-layers.ts). Both go under the Stays and tracks, in both themes. [`apply-overlays.ts`](../../Webs/NashaSite/src/components/map/apply-overlays.ts) adds and removes them and is tested with a recording fake map.
- **Privacy:** a layer shows only what its file holds around the part of the world in view. It never draws the boat's position, never reads a segment and never changes what the public passages show.
- **Credits:** "Place names: GeoNames, CC BY 4.0" and "© Open Waters: Seamap, © OpenStreetMap contributors" are in the map's attribution only while their layer is on; the GeoNames credit is also in the site footer.

### Dated map files

The map reads `tilesFile` from the token response, not a fixed name, so a newer build can go live (and an older one come back) without a deploy.
The files are `maptiles-<yyyymmdd>.pmtiles` in the root of the `basemap` container (eight digits, not a checked calendar date; [`DatedFiles`](../../Libs/NashaLib/Mapping/DatedFiles.cs) holds the one pattern, shared with `geonames-<yyyymmdd>.pmtiles`).
The Owner's setting `Nasha:Basemap:TilesFile` ("Basemap file in use") says which one is live. **There is no fallback** (decision #132): no `current.json`, no default file in Azure, no automatic choice, even when only one file exists.

- The setting's list is exactly the files matching the pattern, newest first ([`DatedFileChoiceSource`](../../Libs/NashaApi/Basemap/DatedFileChoiceSource.cs)); a name that does not match is refused on save with a plain message, and the token call refuses a stored name that no longer matches.
- **Nothing chosen, or the chosen file is not in the container:** the token call answers 404 with "No basemap file is chosen." or "The chosen basemap file is not in the container.", logs one warning per cache lifetime (not per request), and the map shows "The map is not set up yet." in its existing failure state. The Owner's row shows a warning in the same words.
  An empty container shows a disabled menu with "No map files in the basemap container yet. Copy one in first (runbook: basemap refresh)." and nothing is saved.
- **How the file is known to exist:** the server checks the chosen name against the container listing, cached for `BasemapApi.ListingCacheLifetime` (5 minutes, on the injected clock; a clock jump backwards counts as stale). No blob is ever read, only listed.
  The token itself is cached separately and not re-signed when only the file name changes.
- **How long a switch takes:** the listing cache, plus the browser's side.
  A new page load asks for the token at once and so sees it within 5 minutes.
  An open map asks again 10 minutes before its token expires, so it picks up a switch or rollback at its next renewal, at most about an hour plus the 5 minutes; when the answer names another file the map restyles onto it (a brief redraw) and the old file's cache is simply no longer used.
- Each dated name is a different URL, so the day of `Cache-Control` on the blobs never serves a stale archive after a switch.
- **Local** is a different environment, not a fallback: it has no container, the list is empty, the row says "Local reads the file in the Nasha:Basemap folder", and the host serves `tiles.pmtiles` from that folder (`BasemapApi.DefaultTilesFile`).
- Procedure: [basemap refresh runbook](../runbooks/basemap-refresh.md).
  **Not verified against Azure:** the container listing and the identity's permission to list it (the Functions identity holds `Storage Blob Data Owner` on the account, which covers it) are tested with a fake container only; check them on the first real choice.

The GeoNames places file is chosen the same way (`Nasha:Places:GeoNamesFile`, "GeoNames file in use", `geonames-<yyyymmdd>.pmtiles`): see [place index](place-index.md).

### Warming the first map load

Both halves exist so the first map does not pay for connection setup and first-call costs.

- **Server, at host start** (Azure only; Local does nothing): [`BasemapWarmUpService`](../../Libs/NashaApi/Basemap/BasemapWarmUpService.cs) calls `BasemapApi.WarmUpAsync`, which reads the Owner's chosen file, checks it is in the container listing and signs the first container SAS (fetching the user-delegation key), so the first `GET /api/basemap/token` is a cache hit.
  It follows [`StorageWarmUpService`](../../Libs/NashaApi/Common/StorageWarmUpService.cs): it yields first and never stops the host. No choice or a missing file is one warning in the log and the host carries on.
- **Server, GeoNames** (Azure only): [`GeoNamesWarmUpService`](../../Libs/NashaApi/Basemap/GeoNamesWarmUpService.cs) reads the header and root directory of the chosen GeoNames file through the lookup's own reader, so the first Process or Rebuild is not cold. It runs in the background in every host that registers the lookup (`AddNashaApi`: NashaFn, which runs Process and Rebuild, and NashaWeb), catches the expected failures (no choice, blob missing, unreadable) with one log line and respects the cancellation token.
- **Browser, crew only:** the early start is crew only.
  (A signed-out visitor now does load the basemap for the public passages map, but only once the page has fetched at least one public passage, and without a preconnect or an early header read.)
  There is no static `<link rel="preconnect">` in any page (a dist test checks).
  [`startEarlyBasemap`](../../Webs/NashaSite/src/components/map/basemap-warm.ts) runs from a small script on `/where-we-are` and waits until the crew cards are shown (the roles cache shows them before first paint; a real roles check shows them a moment later).
  Then, without waiting for the map island to hydrate, it:
  - adds `<link rel="preconnect" href="https://svnashastorage.blob.core.windows.net" crossorigin>`;
  - starts the one token request;
  - and when the token arrives reads the PMTiles header and root directory.

  The island's own call goes to the same in-flight promise, so there is one token request, and its map reuses the same `PMTiles` instance, so the header is not fetched twice.
- **Why the preconnect uses a constant host:** the host is already in the CSP (`BASEMAP_PRECONNECT_ORIGIN`, which `swa-config.test.ts` keeps equal to the CSP), so the connection can start while the token request is still in flight; waiting for `baseUrl` would only start it when the header read starts.
  If the token ever names a different host, that host is preconnected too.
  Nothing is preconnected from a local host or the same origin.
- **What was measured (Local only):** with NashaWeb in Local mode (same-origin files, no TLS or DNS to Azure) and a crew sign-in, over 4 loads each:
  - the token request started 25 to 71 ms after navigation either way;
  - the PMTiles header read moved from about 365 to 405 ms to about 28 to 57 ms;
  - and the first tile reads from about 393 to 440 ms to about 378 to 420 ms (map code load and the tracks call still gate them).

  **Not measured:** any Azure latency (TLS and DNS to the blob host, cold token signing, the delegation key); no improvement there is claimed.

### Uploading

The tiles, fonts and sprites are written from Azure Cloud Shell with the Azure CLI, following [refreshing the basemap](../runbooks/basemap-refresh.md); nothing is uploaded from a dev box.
Files keep the content types `.pbf` `application/x-protobuf`, `.json` `application/json`, `.png` `image/png` and PMTiles `application/octet-stream`, with a day of `Cache-Control`.
\1 [deploy runbook §4.2](../runbooks/deploy.md#42-the-basemap-container-role-alert-and-upload).

### What the token does and does not protect

- It stops **casual hot-linking of the raw blob URL**: without a current token the container returns 403.
- It does **not** stop a determined caller: the token endpoint is anonymous on purpose (the public Map card needs it), so anyone can fetch a token and use it for an hour.
  The map data is public OpenStreetMap data, so nothing private is exposed; the risk is cost.
- The real backstops are the **egress alert** `svnasha-egress-alert` (a metric alert on the account's `Egress`, total over one day, above `egressAlertGb` (default 20 GB), sent through `svnasha-alerts`; it counts media traffic too) and the monthly budget `svnasha-budget`.
  One full pass over the tiles file is about 530 MB, and a normal map view reads a few megabytes.
- Nothing Nasha records is in this container: it holds only public map data, so leaking a token never leaks a position.
