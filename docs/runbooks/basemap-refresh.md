# Runbook: refreshing the basemap and the Natural Earth countries from the Azure portal

> Status: **DRAFT** (2026-12-14: section 3d, the GeoNames PMTiles file: built with tippecanoe on a Mac and measured, then uploaded; the upload not yet run; 2026-12-13: section 3c, the GeoNames world file, not yet run; 2026-12-12: section 3b, the Natural Earth countries file, run in production; 2026-12-11; the world copy, the fonts and sprites upload counts and the same-account dated copy are verified in production; the setting is set to the dated file in the 2026-12-11 export, `current.json` is absent so the fallback is never used, 2026-12-12). How to put a new Protomaps basemap, and the Natural Earth countries file that gives a segment its country, into the private `basemap` container without downloading them to a dev box. Background and the URL contract: [Basemap](../guides/basemap.md). Decision [#86](../decisions/README.md).

## 1. What this does and why

The map reads one PMTiles file from the private `basemap` container in `svnashastorage` (read with a short-lived token from `GET /api/basemap/token`; the file name is the response's `tilesFile`, set by the Owner's setting `Nasha:Basemap:TilesFile`, else by the fallback `current.json`, else `tiles.pmtiles`: see [Dated tile files](../guides/basemap.md#dated-tile-files)).
Protomaps publishes a whole-world build every day at `https://build.protomaps.com/<yyyymmdd>.pmtiles`.
**Azure Storage can copy that file into our container by itself**, on Azure's side, so nothing goes through a dev box or the Cloud Shell disk, and the copy carries on if you close the session.

Use **Azure Cloud Shell** (portal toolbar, or <https://shell.azure.com>, **Bash**).
You are already signed in as yourself; you hold Storage Blob Data Contributor on the account, which is all it needs.
Nothing here changes Bicep or any Azure resource: it only writes one blob.

Last checked sizes (2026-12-10): the world build is **130.7 GiB** (140,306,028,883 bytes), zoom 0 to 15; hot storage costs about $2.60 a month (rate from memory).
The egress alert (`svnasha-egress-alert`) watches the reads.

## 2. Refresh the tiles

1. Pick the build and check it exists and its size (the build date is yesterday in UTC):
   ```
   day=$(date -u -d yesterday +%Y%m%d)
   curl -sI "https://build.protomaps.com/$day.pmtiles" | grep -i -E "^HTTP|content-length"
   ```
   If it is a 404, take a date from the Protomaps builds page instead.
2. Optional, to see what is inside: install the CLI once (`pmtiles` from the `protomaps/go-pmtiles` GitHub releases, Linux x86_64, into `~/bin`) and run `pmtiles show "https://build.protomaps.com/$day.pmtiles"`.
   The placeholder text `<yyyymmdd>` must be replaced by a real date, or the URL 404s.
3. Start the copy.
   **Use `az rest`, not `az storage blob copy start`**: that command rejects a source that is not a blob in a container ("Invalid URL. Provide a blob_url with a valid blob and container name"), although the storage service itself accepts any URL that answers GET.
   ```
   az account set --subscription sub-free
   az rest --method put --url "https://svnashastorage.blob.core.windows.net/basemap/tiles.pmtiles" --resource "https://storage.azure.com/" --headers "x-ms-version=2023-11-03" "x-ms-copy-source=https://build.protomaps.com/$day.pmtiles" "Content-Length=0"
   ```
   It returns at once with no output.
   **Copy to a dated name** (the example above, with `tiles-$day.pmtiles` as the blob name instead of `tiles.pmtiles`) so the live file is never touched; step 6 switches to it.
   **Not verified:** whether a copy over the live `tiles.pmtiles` leaves it serving while it is `pending`; the dated name avoids the question.
4. Watch it (any time, from any Cloud Shell):
   ```
   az storage blob show --account-name svnashastorage --auth-mode login -c basemap -n tiles.pmtiles --query "properties.copy.{status:status,progress:progress}" -o json
   ```
   `progress` is bytes copied over total bytes; `status` goes `pending` to `success`.
   `failed` or `aborted`: read `properties.copy.statusDescription` and start again.
   To get a rate, read `progress` twice a minute apart.
5. Check the map: open `/where-we-are/` signed in as crew; the basemap should draw with labels.

## 2b. Keep dated copies and switch with the Owner's setting

The map reads the file named by the Owner's setting **`Nasha:Basemap:TilesFile`** ("Basemap file in use", Map and tracking, section Basemap; [contract](../guides/basemap.md#dated-tile-files)).
- The setting lists the dated `.pmtiles` files in the container; when it is set, it wins.
- **`current.json` is only a fallback** for one release: it is read only while the setting is empty, and absent means `tiles.pmtiles`.
- You no longer write `current.json` to switch files.

**Not verified in Azure yet:** this whole section has been exercised only against a fake blob client in tests; do the first switch while watching the map.

1. **First time only, if the live file is still plain `tiles.pmtiles`:** keep it as a dated copy with a same-account copy, so the setting has a dated file to name:
   ```
   az storage blob copy start --auth-mode login --account-name svnashastorage --destination-container basemap --destination-blob tiles-20261209.pmtiles --source-container basemap --source-blob tiles.pmtiles
   ```
   Check `properties.copy.status` is `success` as in step 4 above (use the new name).
   **Verified 2026-12-10:** the same-account copy of the 130.7 GiB blob returned `success` at once with the full byte count, so it takes seconds, not hours.
   With the setting empty and no `current.json` the map still reads `tiles.pmtiles`, so nothing changes yet.
2. **Copy the new build to its dated name** with the `az rest` command in step 3 (`.../basemap/tiles-$day.pmtiles`), and wait for `success`.
3. **Choose the file as Owner:** open Settings, Map and tracking, Basemap, pick the new dated file in "Basemap file in use" and save.
   The save is immediate and needs no deploy.
4. **Check the map.** A fresh page load shows the new file at once; open maps switch at their next token renewal (about an hour at most).
   Check `/where-we-are/` signed in as crew, and the browser's network tab for the new file name.
5. **Keep the previous dated file** for rollback, and delete older ones later (`az storage blob delete --auth-mode login --account-name svnashastorage -c basemap -n tiles-<old>.pmtiles`); each file is large.
   Only delete a file the setting (or the fallback `current.json`) no longer names.
6. **Rollback** is choosing the previous dated file in the same setting (step 3); it takes effect on the same timing.
   Emptying the setting hands the choice back to `current.json`, or to `tiles.pmtiles` if there is none.

If a `current.json` still exists and the setting is empty, a wrong `current.json` makes the token call fail loudly (500) rather than fall back; fix or delete the blob.

## 3. Fonts and sprites (Cloud Shell, nothing from a dev box)

They rarely change and are small (about 20 MB, 1,032 files: 4 fonts × 256 glyph ranges, and 8 sprite files).
Download them straight from Protomaps in Cloud Shell and write them to the container with the Azure CLI.

```
az account set --subscription sub-free
base=https://protomaps.github.io/basemaps-assets
work=$(mktemp -d)
for font in "Noto Sans Regular" "Noto Sans Medium" "Noto Sans Italic" "Noto Sans Devanagari Regular v1"; do
  mkdir -p "$work/fonts/$font"
  for n in $(seq 0 255); do echo "$((n*256))-$((n*256+255))"; done | xargs -P 8 -I{} curl -sfL "$base/fonts/${font// /%20}/{}.pbf" -o "$work/fonts/$font/{}.pbf"
done
mkdir -p "$work/sprites"
for f in light dark light@2x dark@2x; do for e in json png; do curl -sfL "$base/sprites/v4/$f.$e" -o "$work/sprites/$f.$e"; done; done
find "$work" -type f | wc -l          # expect 1032
az storage blob upload-batch --account-name svnashastorage --auth-mode login -d basemap -s "$work/fonts" --destination-path fonts --overwrite --content-cache-control "public, max-age=86400"
az storage blob upload-batch --account-name svnashastorage --auth-mode login -d basemap -s "$work/sprites" --destination-path sprites --overwrite --content-cache-control "public, max-age=86400"
```

Check the result:

- `az storage blob list --account-name svnashastorage --auth-mode login -c basemap --prefix fonts/ --query "length(@)" -o tsv` should print 1024.
- The same with `--prefix sprites/` should print 8.

If a `curl` fails the file is missing and the count is short: re-run the loop (it overwrites).
The font names and the `sprites/v4` path are the ones `@protomaps/basemaps` 5.x uses; if Protomaps changes them, update `scripts/basemap-fetch-assets.ps1` (local development only) and this block together.

## 3b. Natural Earth countries (the country of a segment)

The country of a Stay or a Leg end comes from Natural Earth country polygons with the nearest-polygon-within-22-km rule (open item #88; [Trial 7](../plan/trials.md#trial-7-place-names-from-our-own-map-tiles)), not from the tiles, which hold no country shapes.
The file is public domain, one GeoJSON of 13,287,234 bytes (release v5.1.2, the 1:10 m "Admin 0 - Countries" layer, 258 polygons), so the copy takes seconds.
It goes in the same private `basemap` container at the root, named like the tiles: `countries-<yyyymmdd>.geojson` (the date of the copy; the release, v5.1.2, is written here, not in the name).
Nothing reads it yet: the lookup that uses it is not built, so this step changes no behaviour.

1. Check the pinned release exists (v5.1.2, the file the trial measured, same size):
   ```
   ver=5.1.2
   day=$(date -u +%Y%m%d)
   curl -sI "https://raw.githubusercontent.com/nvkelso/natural-earth-vector/v$ver/geojson/ne_10m_admin_0_countries.geojson" | grep -i -E "^HTTP|content-length"
   ```
   It should say 200 and `content-length: 13287234`.
2. Copy it on Azure's side, with `az rest` for the same reason as step 3 of section 2:
   ```
   az account set --subscription sub-free
   az rest --method put --url "https://svnashastorage.blob.core.windows.net/basemap/countries-$day.geojson" --resource "https://storage.azure.com/" --headers "x-ms-version=2023-11-03" "x-ms-copy-source=https://raw.githubusercontent.com/nvkelso/natural-earth-vector/v$ver/geojson/ne_10m_admin_0_countries.geojson" "Content-Length=0"
   ```
3. Check it (expect `success` and 13287234):
   ```
   az storage blob show --account-name svnashastorage --auth-mode login -c basemap -n "countries-$day.geojson" --query "{status:properties.copy.status,bytes:properties.contentLength}" -o json
   ```
4. A newer release gets a new dated name; keep the old file until the code names the new one. Delete an old one with `az storage blob delete --auth-mode login --account-name svnashastorage -c basemap -n countries-<old>.geojson`.

The finer "map units" file gave the same answers on all 39 trial points and all 13 Stays, so it is not copied.

## 3c. GeoNames, the whole world (place names)

GeoNames (geonames.org, CC BY 4.0, so the site must credit it when it shows a name from it) is a gazetteer of about 12 million named places: islands and cays, bays, harbours, anchorages, marinas and towns, with coordinates and a country code.
It is the recommended second source for place names beside our tiles (open item #90; [Trial 7](../plan/trials.md#trial-7-place-names-from-our-own-map-tiles)); Trial 8 measures how good it is for our 39 points.
The whole-world file `allCountries.zip` is **422,598,535 bytes** (checked 2026-12-12; it is rebuilt daily, so the size changes) and holds one tab-separated text file of about 1.5 GB.
It goes in the same private `basemap` container at the root, named like the tiles: `geonames-<yyyymmdd>.zip` (the date of the copy), stored as downloaded, so nothing is unpacked or changed on the way.
Nothing reads it yet.
The cruising countries alone (the US excepted) are about 2.8 MB zipped, but the whole-world file is simplest to keep: one copy, filtered by country code when the lookup is built.

1. Check the file and its size:
   ```
   day=$(date -u +%Y%m%d)
   curl -sIL "https://download.geonames.org/export/dump/allCountries.zip" | grep -i -E "^HTTP|content-length|last-modified"
   ```
   It should say 200 and a `content-length` of about 420 million.
2. Copy it on Azure's side, with `az rest` for the same reason as step 3 of section 2 (nothing goes through the Cloud Shell disk):
   ```
   az account set --subscription sub-free
   az rest --method put --url "https://svnashastorage.blob.core.windows.net/basemap/geonames-$day.zip" --resource "https://storage.azure.com/" --headers "x-ms-version=2023-11-03" "x-ms-copy-source=https://download.geonames.org/export/dump/allCountries.zip" "Content-Length=0"
   ```
3. Watch it until `status` is `success` and `bytes` equals the `content-length` from step 1 (about 420 MB, so a minute or two; run again if it says `pending`):
   ```
   az storage blob show --account-name svnashastorage --auth-mode login -c basemap -n "geonames-$day.zip" --query "{status:properties.copy.status,progress:properties.copy.progress,bytes:properties.contentLength}" -o json
   ```
4. A newer download gets a new dated name; keep the old file until the code names the new one, then delete it with `az storage blob delete --auth-mode login --account-name svnashastorage -c basemap -n geonames-<old>.zip`.

## 3d. GeoNames as a PMTiles file (converted on a Mac, uploaded)

This turns the GeoNames copy from section 3c into one PMTiles file that a reader can fetch by byte range (a lookup reads a few KB, not the whole world).
The file is a vector tile file at **one zoom, 11** (tiles about 19 km wide), so a lookup around a point reads one to four tiles.
Built on a Mac on 2026-12-14 from `allCountries.zip` with tippecanoe 2.79.0 it gave: **13,485,011 places** (the same as the zip), **507,041 tiles**, **417 MB**, the largest tile 145 KB gzipped, none over 1 MB, about 7 minutes.
Nothing reads it yet, and nothing else changes: it is one new blob, `geonames-<yyyymmdd>.pmtiles`, in the `basemap` container.
The conversion runs on a Mac, not in Cloud Shell: tippecanoe is a C++ tool with no ready-made Linux download, Cloud Shell has no root, and its home holds only about 5 GB, less than the conversion needs (a 2.5 GB GeoJSON file plus several GB of tippecanoe temporary files).
Only the finished 417 MB file goes up, so the "nothing through a dev box" rule of section 2 (written for the 130 GB basemap) does not apply.
This is the by-hand route; a build started by a queue message is the later phase of open item #90 and replaces these steps.

Run these from the project root on the Mac, in a terminal where you are signed in with `az login`.

1. Install tippecanoe once (**2.17 or later** is needed, the first version that writes `.pmtiles`; the build above used 2.79.0):
   ```
   brew install tippecanoe
   tippecanoe --version
   ```
2. Get the zip, either straight from GeoNames or the copy in the container (section 3c). The date is the copy's date in `yyyymmdd`:
   ```
   day=<yyyymmdd>
   mkdir -p .nasha-data/geonames
   curl -L -C - -o .nasha-data/geonames/allCountries.zip https://download.geonames.org/export/dump/allCountries.zip
   ```
   or, for exactly the copy in the container:
   ```
   az storage blob download --account-name svnashastorage --auth-mode login -c basemap -n "geonames-$day.zip" -f .nasha-data/geonames/allCountries.zip
   ```
3. Convert it to newline-delimited GeoJSON, one place per line. The columns kept are the id, name, position, feature class and code, country code and population; the other GeoNames columns (ascii and alternate names, alternate country codes, admin codes, elevation, time zone, date) are left out on purpose.
   ```
   unzip -p .nasha-data/geonames/allCountries.zip allCountries.txt | awk -F'\t' '{n=$2; gsub(/\\/,"\\\\",n); gsub(/"/,"\\\"",n); p=($15==""?0:$15); printf "{\"type\":\"Feature\",\"geometry\":{\"type\":\"Point\",\"coordinates\":[%s,%s]},\"properties\":{\"id\":%s,\"name\":\"%s\",\"class\":\"%s\",\"code\":\"%s\",\"country\":\"%s\",\"population\":%s}}\n",$6,$5,$1,n,$7,$8,$9,p}' > .nasha-data/geonames/allCountries.geojsonl
   wc -l .nasha-data/geonames/allCountries.geojsonl
   ```
   `wc -l` must say about 13.5 million lines (13,485,011 for the 2026-12-13 copy; the file grows by a few thousand a month). Coordinates are longitude then latitude, as GeoJSON requires. The extension `.geojsonl` is deliberate: the file is one Feature per line, not one JSON document.
4. Build the tiles. Zoom 11 only, and nothing dropped (without the two `--no-` flags tippecanoe throws points away from crowded tiles):
   ```
   tippecanoe -o .nasha-data/geonames/allCountries.pmtiles -l places -Z11 -z11 --no-feature-limit --no-tile-size-limit --read-parallel --force .nasha-data/geonames/allCountries.geojsonl
   ```
   About 7 minutes. The `.nasha-data` folder is git-ignored, so none of these files can reach the repository.
5. Check it before uploading. `ls -l` should show about 420 MB. `pmtiles show .nasha-data/geonames/allCountries.pmtiles` (the CLI is in `brew install pmtiles`; section 2, step 2 has the Linux download) should say tile type `mvt`, min zoom 11, max zoom 11, about 507,000 tiles. Without the CLI, `tippecanoe-decode .nasha-data/geonames/allCountries.pmtiles 11 656 917 | head -c 600` should print the places around the British Virgin Islands (tile 11/656/917).
6. Upload it, under the date of the GeoNames copy it was built from:
   ```
   az account set --subscription sub-free
   az storage blob upload --account-name svnashastorage --auth-mode login --overwrite -f .nasha-data/geonames/allCountries.pmtiles -c basemap -n "geonames-$day.pmtiles"
   ```
   Then read it back: `az storage blob show --account-name svnashastorage --auth-mode login -c basemap -n "geonames-$day.pmtiles" --query "properties.contentLength"` must equal the local file size.
7. A newer GeoNames copy gets a new dated name (section 3c, then these steps); keep the old files until the code names the new one, then delete the old blob with `az storage blob delete --auth-mode login --account-name svnashastorage -c basemap -n geonames-<old>.pmtiles`. The local `allCountries.geojsonl` (2.5 GB) can be deleted once the upload is read back.

Credit: GeoNames is CC BY 4.0, so any page that shows a name from this file must credit GeoNames.
Positions in the tiles are rounded to about 5 m by the tile grid, and a tile carries a border of its neighbours' points, so a reader that merges tiles must drop repeats by `id`.

## 4. A smaller regional file instead

To serve one region instead of the world, in Cloud Shell:

1. Run `pmtiles extract "https://build.protomaps.com/$day.pmtiles" region.pmtiles --bbox="west,south,east,north" --maxzoom=15` (use `--dry-run` first for the size; the BVI to Florida box `-81.5,17.5,-63.5,27.5` is 532 MB at zoom 15).
2. Then `az storage blob upload --auth-mode login --overwrite -f region.pmtiles -c basemap -n tiles.pmtiles --account-name svnashastorage`.

Cloud Shell's home holds about 5 GB, so this route is for regional files only.

## 5. If it does not work

| Symptom | Cause and fix |
|---|---|
| `az rest` says 403 | Your account lacks Storage Blob Data Contributor on the account or container; check it with `az role assignment list`. |
| 400 about `x-ms-version` | Try an older version such as `2021-08-06`. |
| `status` stays `pending` with no progress | Re-run step 4 after a few minutes; if it is still 0, cancel with `az storage blob copy cancel` and restart. |
| Map fails with a 500 from the token call after writing `current.json` (setting empty) | The JSON is invalid or the name has a slash, `..` or no `.pmtiles` ending; the API log has the error. Rewrite it ([contract](../guides/basemap.md#dated-tile-files)). |
| Map is blank after a successful copy | Check the container CORS and the token endpoint ([Basemap](../guides/basemap.md#in-azure-production)). |

## 6. Later

A **Refresh basemap** button on the admin page, running the same copy from NashaApi (managed identity, Owner only, audit entry), is tracked in [gps-tracking.md](../plan/gps-tracking.md) §3.9.
Until then this runbook is the procedure.
