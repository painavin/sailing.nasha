# Refreshing the basemap, GeoNames and Seamap files

> Last updated: 2027-01-01 (the Tests/Scripts helpers are grouped into four scripts with an action argument). Earlier: 2026-12-30 (the runbook user agent names `svnasha.com`; earlier: 2026-12-20, the .nasha-data paths follow its folder layout). A checklist for the recurring chore. The reasons, the URL contract and the file formats are in [basemap and places](../architecture/mapping/basemap-and-places.md); this guide has the commands and nothing else.

Do it when a newer map, place-name or seamark file is wanted. All three go into the private `basemap` container of `svnashastorage`, under a **dated name**, and the Owner chooses the file in Settings. Nothing changes in Bicep.

**Where each part runs**
- **Azure Cloud Shell** (Bash, <https://shell.azure.com>): the map tiles, the fonts and sprites, the Seamap copy. Azure copies the big files itself, so nothing goes through your Mac.
- **Your Mac**, in a terminal signed in with `az login`, from the project root: GeoNames (it needs tippecanoe) and the Seamap sprite sheet.

Before any part, in the shell you use: `az account set --subscription sub-free`. You need Storage Blob Data Contributor on the account (you hold it).

## 1. Map tiles (Cloud Shell)

1. Pick the build day (yesterday, UTC):
   ```bash
   day=$(date -u -d yesterday +%Y%m%d)
   ```
2. Check the build exists and its size (a 404 means take a date from the Protomaps builds page and set `day` by hand):
   ```bash
   curl -sI "https://build.protomaps.com/$day.pmtiles" | grep -i -E "^HTTP|content-length"
   ```
   Expect `200` and about 130 GiB.
3. Start the copy under the dated name (use `az rest`, not `az storage blob copy start`; it returns at once with no output):
   ```bash
   az rest --method put --url "https://svnashastorage.blob.core.windows.net/basemap/maptiles-$day.pmtiles" --resource "https://storage.azure.com/" --headers "x-ms-version=2023-11-03" "x-ms-copy-source=https://build.protomaps.com/$day.pmtiles" "Content-Length=0"
   ```
4. Watch it until `status` is `success` (`progress` is bytes copied over total; read it twice a minute apart for a rate):
   ```bash
   az storage blob show --account-name svnashastorage --auth-mode login -c basemap -n "maptiles-$day.pmtiles" --query "properties.copy.{status:status,progress:progress,reason:statusDescription}" -o json
   ```
5. Choose it (section 2), then check the map.

## 2. Choose a file in Settings (Owner)

Do this after any of sections 1, 4 and 5. The save is immediate and needs no deploy.

1. Open Settings, **Map and tracking**, group **Basemap**.
2. Pick the new file: "Basemap file in use" (`maptiles-<yyyymmdd>.pmtiles`), "GeoNames file in use" (`geonames-<yyyymmdd>.pmtiles`) or "Seamap file in use" (`seamap-<yyyymmdd>.pmtiles`), and save. Only dated names are offered, newest first.
3. Check the map at `/where-we-are/` signed in as crew: a fresh page load shows the new file within about 5 minutes, open maps at their next token renewal (about an hour at most).
4. For GeoNames, then run a **Reprocess** so the Stays get their country and place name from the new file.
5. Keep the previous dated file for rollback (choosing it again is the rollback). Delete a file only when no setting names it, because each is large:
   ```bash
   az storage blob delete --auth-mode login --account-name svnashastorage -c basemap -n maptiles-<old>.pmtiles
   ```

## 3. Fonts and sprites (Cloud Shell, rarely)

Only when Protomaps changes them. About 20 MB, 1,032 files.

1. Download them (the whole block is one step; it is the same text each time):
   ```bash
   base=https://protomaps.github.io/basemaps-assets
   work=$(mktemp -d)
   for font in "Noto Sans Regular" "Noto Sans Medium" "Noto Sans Italic" "Noto Sans Devanagari Regular v1"; do
     mkdir -p "$work/fonts/$font"
     for n in $(seq 0 255); do echo "$((n*256))-$((n*256+255))"; done | xargs -P 8 -I{} curl -sfL "$base/fonts/${font// /%20}/{}.pbf" -o "$work/fonts/$font/{}.pbf"
   done
   mkdir -p "$work/sprites"
   for f in light dark light@2x dark@2x; do for e in json png; do curl -sfL "$base/sprites/v4/$f.$e" -o "$work/sprites/$f.$e"; done; done
   ```
2. Check the count: `find "$work" -type f | wc -l` must print **1032**. If it is short, a `curl` failed: run step 1 again (it overwrites).
3. Upload the fonts:
   ```bash
   az storage blob upload-batch --account-name svnashastorage --auth-mode login -d basemap -s "$work/fonts" --destination-path fonts --overwrite --content-cache-control "public, max-age=86400"
   ```
4. Upload the sprites:
   ```bash
   az storage blob upload-batch --account-name svnashastorage --auth-mode login -d basemap -s "$work/sprites" --destination-path sprites --overwrite --content-cache-control "public, max-age=86400"
   ```
5. Check: `az storage blob list --account-name svnashastorage --auth-mode login -c basemap --prefix fonts/ --query "length(@)" -o tsv` must print **1024**. The same with `--prefix sprites/` must print **8** (12 once the Seamap sprite sheet of section 5 is in).

## 4. GeoNames place names (Mac)

The script downloads the world file, converts it to a zoom 11 PMTiles file and checks it. The conversion needs your Mac (tippecanoe).

1. Install the tools once:
   ```bash
   brew install tippecanoe pmtiles
   ```
2. Build the file without uploading it (it stops if the result is over 600 MB):
   ```powershell
   Tests/Scripts/basemap.ps1 geonames-pmtiles -SkipUpload
   ```
   Add `-SkipDownload` to reuse the zip already in `.nasha-data/geonames`, or `-Day yyyymmdd` to name the date. It takes about 5 to 10 minutes.
3. Check the result:
   - The script prints the line count: about **13.5 million** lines (it grows by a few thousand a month).
   - `ls -l .nasha-data/geonames/allCountries.pmtiles` shows about **430 MB**.
   - `pmtiles show .nasha-data/geonames/allCountries.pmtiles` says tile type `mvt`, min zoom 11, max zoom 11, about 507,000 tiles.
4. Preview the upload (changes nothing; it also checks that the file has the **`region`** property and refuses it if not):
   ```powershell
   Tests/Scripts/basemap.ps1 geonames-upload -File .nasha-data/geonames/allCountries.pmtiles -WhatIf
   ```
5. Upload it under today's date (it asks you to type the blob name, then reads the size back):
   ```powershell
   Tests/Scripts/basemap.ps1 geonames-upload -File .nasha-data/geonames/allCountries.pmtiles
   ```
   The read-back byte count must equal the local file size. Use a new dated name rather than overwriting; add `-BlobName geonames-yyyymmdd.pmtiles` to set it.
6. Choose it and run a Reprocess (section 2, steps 1 to 4, "GeoNames file in use").
7. When the old file is no longer chosen, delete it (section 2, step 5, with `geonames-<old>.pmtiles`). The local `allCountries.geojsonl` (2.5 GB) can be deleted too.

Optional: `-AlsoZip` on step 2's script, or the Cloud Shell command below, keeps the source zip in the container as `geonames-<yyyymmdd>.zip` (about 420 MB, nothing reads it):
```bash
az rest --method put --url "https://svnashastorage.blob.core.windows.net/basemap/geonames-$(date -u +%Y%m%d).zip" --resource "https://storage.azure.com/" --headers "x-ms-version=2023-11-03" "x-ms-copy-source=https://download.geonames.org/export/dump/allCountries.zip" "Content-Length=0"
```

GeoNames is CC BY 4.0: any page that shows a name from the file must credit GeoNames (the site footer and a map's attribution already do).

## 5. Seamap seamarks (Cloud Shell, then your Mac)

1. Find the latest build day (`description` in `https://tiles.openwaters.io/seamap/tiles.json`), then set it and the blob name:
   ```bash
   src=2026-12-07
   name="seamap-${src//-/}.pmtiles"
   ```
2. Check it exists and its size (the `User-Agent` is required by Open Waters); expect `200`, `accept-ranges` and about 30 GB:
   ```bash
   curl -sIL -A "svnasha-runbook/1.0 (https://svnasha.com)" "https://tiles.openwaters.io/seamap/$src.pmtiles" | grep -i -E "^HTTP|content-length|accept-ranges"
   ```
3. Start the copy (returns at once):
   ```bash
   az rest --method put --url "https://svnashastorage.blob.core.windows.net/basemap/$name" --resource "https://storage.azure.com/" --headers "x-ms-version=2023-11-03" "x-ms-copy-source=https://tiles.openwaters.io/seamap/$src.pmtiles" "Content-Length=0"
   ```
4. Watch it until `status` is `success` (30 GB takes a while):
   ```bash
   az storage blob show --account-name svnashastorage --auth-mode login -c basemap -n "$name" --query "properties.copy.{status:status,progress:progress,reason:statusDescription}" -o json
   ```
5. Read it back; the length must equal the one from step 2:
   ```bash
   az storage blob show --account-name svnashastorage --auth-mode login -c basemap -n "$name" --query "properties.contentLength"
   ```
6. Choose it (section 2, "Seamap file in use"), then switch on "Draw Seamap seamarks on the public map" and/or "on the private map".
7. Delete the old file once nothing names it (section 2, step 5, with `seamap-<old>.pmtiles`). Each is 30 GB, so keep one.
8. Only when the `@openwaters/seamap` version in `Webs/NashaSite/package.json` changed, on your Mac from the project root, after `pnpm install` in `Webs/NashaSite`: upload the chart's sprite sheet (the layers and the sheet must be the same version):
   ```bash
   az storage blob upload-batch --account-name svnashastorage --auth-mode login -d basemap -s Webs/NashaSite/node_modules/@openwaters/seamap/sprites/dist --pattern "freenauticalchart*" --destination-path sprites --overwrite --content-cache-control "public, max-age=86400"
   ```
   Check: the `--prefix sprites/` count of section 3, step 5, now prints **12**.

Credit shown while the layer is on: "© Open Waters: Seamap, © OpenStreetMap contributors".

## 6. A smaller regional file instead of the world (Cloud Shell)

Only for a region, because Cloud Shell's home holds about 5 GB.

1. Check the size first (the BVI to Florida box is about 532 MB at zoom 15):
   ```bash
   pmtiles extract "https://build.protomaps.com/$day.pmtiles" region.pmtiles --bbox="-81.5,17.5,-63.5,27.5" --maxzoom=15 --dry-run
   ```
2. Cut it (the same command without `--dry-run`).
3. Upload it under the dated name, then choose it (section 2):
   ```bash
   az storage blob upload --auth-mode login --overwrite -f region.pmtiles -c basemap -n "maptiles-$day.pmtiles" --account-name svnashastorage
   ```

## 7. Files for local development (your Mac)

Only what NashaWeb serves in Local mode; production is not touched.

1. Once: `brew install pmtiles`.
2. Check the size first: `./scripts/basemap-extract.ps1 -DryRun`.
3. Cut the local map (yesterday's build; `-Day yyyyMMdd`, `-Bbox`, `-MaxZoom`, `-Name` change it; `-Force` replaces an existing file):
   ```bash
   ./scripts/basemap-extract.ps1 -Force
   ```
4. Fetch the fonts and sprites (skips files already there; `-Force` refetches):
   ```bash
   ./scripts/basemap-fetch-assets.ps1
   ```
5. Optional, the Seamap seamarks for the same area (78 MB for BVI to Florida; `-DryRun` first, `-Day yyyy-MM-dd`):
   ```powershell
   Tests/Scripts/seamap-extract.ps1
   ```

## If it does not work

| Symptom | Fix |
|---|---|
| `az rest` says 403 | You lack Storage Blob Data Contributor on the account; check with `az role assignment list`. |
| 400 about `x-ms-version` | Try an older version such as `2021-08-06`. |
| `status` stays `pending` with no progress | Wait a few minutes and read it again; if still 0, cancel with `az storage blob copy cancel` and start again. |
| `failed` or `aborted` | Read `reason` (`statusDescription`) and start again. A 4xx from `openwaters.io` usually means the `User-Agent` rule: cut a regional file instead (`Tests/Scripts/seamap-extract.ps1`, then upload it as in section 6). |
| "The map is not set up yet." | No `maptiles-<yyyymmdd>.pmtiles` is chosen, or the chosen one is not in the container; the Basemap row in Settings says which. Copy one in (section 1) and choose it (section 2). |
| The map is blank after a good copy | Check the container CORS and the token endpoint ([in Azure](../architecture/mapping/basemap-and-places.md#in-azure-production)). |
| The upload script refuses the file | It has no `region` property, or the blob already exists. Rebuild it with section 4, step 2, or use a new `-BlobName`. |
| The country or place name is empty after a refresh | No GeoNames file is chosen, or no Reprocess was run after choosing (section 2, step 4). |
