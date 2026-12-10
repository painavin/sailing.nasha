# Basemap: the map's tiles, fonts and sprites

> Status: **DRAFT** (2026-12-10; production section: private container, token, upload). Decision: maps use MapLibre GL JS with OpenStreetMap data as one PMTiles file (Protomaps build); to be logged as decision #86 by the main session.

The site's map draws a public OpenStreetMap basemap. It is **public map data only**: it holds no Nasha positions, and nothing Nasha records is ever written into its folder.

## What the files are

| What | File | Made by |
| --- | --- | --- |
| Vector tiles, BVI to Florida via the Bahamas (bbox `-81.5,17.5,-63.5,27.5`, zoom 0 to 15, about 530 MB) | `bvi-fll.pmtiles` | [`scripts/basemap-extract.ps1`](../../scripts/basemap-extract.ps1) |
| Glyphs (fonts): Noto Sans Regular, Medium, Italic and Devanagari Regular v1, 256 ranges each | `fonts/<font>/<start>-<end>.pbf` | [`scripts/basemap-fetch-assets.ps1`](../../scripts/basemap-fetch-assets.ps1) |
| Sprites for the `light` and `dark` flavors, 1x and `@2x` | `sprites/light.json`, `light.png`, `light@2x.json`, `light@2x.png`, same for `dark` | the same script |

They live in `~/.nasha-data/basemap` (outside the repo, never committed). The folder and file name are the `Nasha:Basemap` options ([`BasemapOptions`](../../Libs/NashaLib/Basemap/BasemapOptions.cs): `Directory`, default `~/.nasha-data/basemap`, `~` expanded; `File`, default `bvi-fll.pmtiles`), validated at startup. Override with `Nasha__Basemap__Directory` and `Nasha__Basemap__File`.

## Refreshing

```powershell
brew install pmtiles                      # once
./scripts/basemap-extract.ps1 -DryRun     # shows the size before downloading
./scripts/basemap-extract.ps1 -Force      # yesterday's build; -Day yyyyMMdd, -Bbox, -MaxZoom, -Name
./scripts/basemap-fetch-assets.ps1        # fonts and sprites; skips files already there, -Force to refetch
```

The extract writes `<name>.partial` and renames it when finished, and refuses to replace an existing file without `-Force`. It reads `https://build.protomaps.com/<day>.pmtiles` (daily builds, kept for a limited time, so use a recent day); the assets come from `https://protomaps.github.io/basemaps-assets/`. Both hosts must be reachable from the shell you run them in.

## URL contract (same origin, served by NashaWeb)

Code: [`BasemapEndpoints`](../../Apps/NashaWeb/Apis/Basemap/BasemapEndpoints.cs) maps the routes and [`BasemapFiles`](../../Libs/NashaLib/Basemap/BasemapFiles.cs) decides which file a request may reach.

| Route | Answer |
| --- | --- |
| `GET`/`HEAD /basemap/tiles.pmtiles` | The file, `application/octet-stream`, with `Range` (206, `Content-Range`, `Accept-Ranges: bytes`), `ETag`, `Last-Modified` and `Cache-Control: public, max-age=86400, must-revalidate`. 404 problem if missing, naming the folder it looked in and this guide. |
| `GET`/`HEAD /basemap/fonts/{fontstack}/{start}-{end}.pbf` | A glyph range, `application/x-protobuf`, for example `Noto Sans Regular/0-255.pbf`. |
| `GET`/`HEAD /basemap/sprites/{name}` | `light.json`, `light.png`, `light@2x.json`, `light@2x.png`, same for `dark`; `application/json` or `image/png`. |

Nothing else under `/basemap` exists: no directory listing, and a name that does not match its pattern (lower-case sprite name with an optional `@2x` and a `.json` or `.png`; a font stack of letters, digits, spaces, hyphens and commas; a numeric glyph range) is a 404 before the disk is touched. Traversal (`..`, encoded `%2F`, `%5C`, absolute paths) fails the patterns, and the resolved path must also stay inside the folder. Tests: [`BasemapHostFacts`](../../Tests/NashaLib.Tests/Basemap/BasemapHostFacts.cs).

## In Azure (production)

The same files, in the same relative paths, live in a **private blob container `basemap`** on `svnashastorage` (declared in [`Infra/modules/storage.bicep`](../../Infra/modules/storage.bicep), `publicAccess: None`). The site's map reads them straight from blob storage with a short-lived, read-only token; NashaWeb's `/basemap` routes are Local only.

| Blob | Same as local |
| --- | --- |
| `tiles.pmtiles` | `/basemap/tiles.pmtiles` (the file `bvi-fll.pmtiles`) |
| `fonts/<font>/<start>-<end>.pbf` | `/basemap/fonts/...` |
| `sprites/<name>` | `/basemap/sprites/...` |

### The token flow

1. The Map card (public) and the crew track panel call **`GET /api/basemap/token`**, anonymous, before creating the map ([`BasemapApi`](../../Libs/NashaApi/Basemap/BasemapApi.cs); hosts: [`BasemapTokenEndpoints`](../../Apps/NashaWeb/Apis/Basemap/BasemapTokenEndpoints.cs), [`GetBasemapToken`](../../Webs/NashaFn/Apis/Http/Basemap/GetBasemapToken.cs)). The answer is `{ baseUrl, token, expiresAt }`, `no-store`.
2. In Azure, `svnasha-fn` signs a **container-scoped, read-only (`sp=r`), https-only user-delegation SAS** with its managed identity (`DefaultAzureCredential`, no account key; shared keys are off). It has no list, write, create or delete permission, and no IP, blob or response-header overrides. The start time is 5 minutes in the past for clock skew. `baseUrl` is the container URL (`https://svnashastorage.blob.core.windows.net/basemap`).
3. The user-delegation key and the token are cached in the instance and reused until less than the renewal margin remains, so most calls sign nothing. The site asks again 10 minutes before `expiresAt`, and the map picks the new token up without a reload.
4. In the browser, [`MapLibreTrackMap`](../../Webs/NashaSite/src/components/map/MapLibreTrackMap.tsx) adds the token with MapLibre's `transformRequest` to glyph and sprite requests under `baseUrl` (MapLibre appends `.json` and `.png` to the sprite URL, so the token can't ride on the base URL), and [`TokenisedSource`](../../Webs/NashaSite/src/components/map/basemap-access.ts) adds it to the PMTiles range requests. The `pmtiles://` protocol bypasses `transformRequest`, which is why tiles use their own source; its key is the plain URL, so the library's header cache survives a renewal.
5. **Local** (`Nasha:Environment=Local`) answers `{ baseUrl: "/basemap", token: "", expiresAt: <now + lifetime> }` and touches no Azure client, so development is unchanged.

Options (`Nasha:Basemap:`, [`BasemapTokenOptions`](../../Libs/NashaApi/Basemap/BasemapTokenOptions.cs), validated at startup; this section owns the values):

| Option | Default | Meaning |
| --- | --- | --- |
| `ContainerName` | `basemap` | The container the token covers. |
| `TokenLifetimeMinutes` | 60 | How long a token (and its delegation key) is valid. |
| `RenewalMarginMinutes` | 15 | A cached token is reused until less than this remains. |
| `RateLimitPerMinute` | 60 | Token calls per client address per minute. |

The blob endpoint is `Nasha:Storage:BlobEndpoint` (already set for the media container). **Rate limit:** best effort and per instance, in memory, keyed on the first `X-Forwarded-For` address (else the socket address; never logged). Over the limit the answer is a 429 problem; past 10,000 distinct callers in one minute new callers are refused rather than growing memory. Several instances each count separately, so it is a brake on a runaway client, not a guarantee.

**Permissions.** `svnasha-fn` holds `Storage Blob Delegator` (named explicitly in [`functionAppRoles.bicep`](../../Infra/modules/functionAppRoles.bicep); Storage Blob Data Owner on the account already implies the delegation key). The Owner holds `Storage Blob Data Contributor` on the `basemap` container only, to upload.

**CORS.** The account's one blob CORS rule (shared with the media uploads) already allows GET and HEAD from `https://www.sailingnasha.com` and `https://sailingnasha.com`, allows the `range`, `if-match` and `if-none-match` request headers and exposes `Content-Range`, `Accept-Ranges`, `Content-Length` and `ETag`, which is what PMTiles range reads need. The CSP already allows `connect-src` and `img-src` for `https://svnashastorage.blob.core.windows.net`.

### Uploading

[`scripts/basemap-upload.ps1`](../../scripts/basemap-upload.ps1) (PowerShell 7, Azure CLI, your own `az login`): dry run by default, `-Apply` uploads `~/.nasha-data/basemap/` as `tiles.pmtiles`, `fonts/`, `sprites/` with the right content types (`.pbf` `application/x-protobuf`, `.json` `application/json`, `.png` `image/png`, PMTiles `application/octet-stream`) and a day of `Cache-Control`. A blob whose size already matches is skipped, so a re-run sends only what changed (a refreshed tiles file nearly always differs in size; if one ever does not, delete the blob first). Order of work: [deploy runbook §4.2](../runbooks/deploy.md#42-the-basemap-container-role-alert-and-upload).

### What the token does and does not protect

- It stops **casual hot-linking of the raw blob URL**: without a current token the container returns 403.
- It does **not** stop a determined caller: the token endpoint is anonymous on purpose (the public Map card needs it), so anyone can fetch a token and use it for an hour. The map data is public OpenStreetMap data, so nothing private is exposed; the risk is cost.
- The real backstops are the **egress alert** `svnasha-egress-alert` (a metric alert on the account's `Egress`, total over one day, above `egressAlertGb` (default 20 GB), sent through `svnasha-alerts`; it counts media traffic too) and the monthly budget `svnasha-budget`. One full pass over the tiles file is about 530 MB, and a normal map view reads a few megabytes.
- Nothing Nasha records is in this container: it holds only public map data, so leaking a token never leaks a position.
