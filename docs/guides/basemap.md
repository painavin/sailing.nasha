# Basemap: the map's tiles, fonts and sprites

> Status: **DRAFT** (2026-12-10). Decision: maps use MapLibre GL JS with OpenStreetMap data as one PMTiles file (Protomaps build); to be logged as decision #86 by the main session.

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

## In Azure (later)

The same three URLs will be served from a private blob container behind short-lived tokens instead of NashaWeb's folder, so the site's map code does not change. Nothing in `Infra/` exists for this yet.
