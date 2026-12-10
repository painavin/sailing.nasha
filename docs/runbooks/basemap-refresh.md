# Runbook: refreshing the basemap from the Azure portal

> Status: **DRAFT** (2026-12-10). The start of the copy and its progress are checked in production; the finished copy and the map reading it are not yet. How to put a new Protomaps basemap into the private `basemap` container without downloading it to a dev box. Background and the URL contract: [Basemap](../guides/basemap.md). Decision [#86](../decisions/README.md).

## 1. What this does and why

The map reads one PMTiles file, `tiles.pmtiles`, from the private `basemap` container in `svnashastorage` (read with a short-lived token from `GET /api/basemap/token`). Protomaps publishes a whole-world build every day at `https://build.protomaps.com/<yyyymmdd>.pmtiles`. **Azure Storage can copy that file into our container by itself**, on Azure's side, so nothing goes through a dev box or the Cloud Shell disk, and the copy carries on if you close the session.

Use **Azure Cloud Shell** (portal toolbar, or <https://shell.azure.com>, **Bash**). You are already signed in as yourself; you hold Storage Blob Data Contributor on the account, which is all it needs. Nothing here changes Bicep or any Azure resource: it only writes one blob.

Last checked sizes (2026-12-10): the world build is **130.7 GiB** (140,306,028,883 bytes), zoom 0 to 15; hot storage costs about $2.60 a month (rate from memory). The egress alert (`svnasha-egress-alert`) watches the reads.

## 2. Refresh the tiles

1. Pick the build and check it exists and its size (the build date is yesterday in UTC):
   ```
   day=$(date -u -d yesterday +%Y%m%d)
   curl -sI "https://build.protomaps.com/$day.pmtiles" | grep -i -E "^HTTP|content-length"
   ```
   If it is a 404, take a date from the Protomaps builds page instead.
2. Optional, to see what is inside: install the CLI once (`pmtiles` from the `protomaps/go-pmtiles` GitHub releases, Linux x86_64, into `~/bin`) and run `pmtiles show "https://build.protomaps.com/$day.pmtiles"`. The placeholder text `<yyyymmdd>` must be replaced by a real date, or the URL 404s.
3. Start the copy. **Use `az rest`, not `az storage blob copy start`**: that command rejects a source that is not a blob in a container ("Invalid URL. Provide a blob_url with a valid blob and container name"), although the storage service itself accepts any URL that answers GET.
   ```
   az account set --subscription sub-free
   az rest --method put --url "https://svnashastorage.blob.core.windows.net/basemap/tiles.pmtiles" --resource "https://storage.azure.com/" --headers "x-ms-version=2023-11-03" "x-ms-copy-source=https://build.protomaps.com/$day.pmtiles" "Content-Length=0"
   ```
   It returns at once with no output. **Not verified:** whether the old `tiles.pmtiles` keeps serving while a copy over it is still `pending`. Until that is checked, treat the map as unreliable during a refresh, or copy to a new name (for example `tiles-20261209.pmtiles`) and switch the name the token endpoint returns once it is `success`.
4. Watch it (any time, from any Cloud Shell):
   ```
   az storage blob show --account-name svnashastorage --auth-mode login -c basemap -n tiles.pmtiles --query "properties.copy.{status:status,progress:progress}" -o json
   ```
   `progress` is bytes copied over total bytes; `status` goes `pending` to `success`. `failed` or `aborted`: read `properties.copy.statusDescription` and start again. To get a rate, read `progress` twice a minute apart.
5. Check the map: open `/where-we-are/` signed in as crew; the basemap should draw with labels.

## 3. Fonts and sprites

They rarely change and are small. Upload them with [`scripts/basemap-upload.ps1`](../../scripts/basemap-upload.ps1) after `scripts/basemap-fetch-assets.ps1` (both run in Cloud Shell's `pwsh` too). A world copy does not need `scripts/basemap-extract.ps1`.

## 4. A smaller regional file instead

To serve one region instead of the world: in Cloud Shell, `pmtiles extract "https://build.protomaps.com/$day.pmtiles" region.pmtiles --bbox="west,south,east,north" --maxzoom=15` (use `--dry-run` first for the size; the BVI to Florida box `-81.5,17.5,-63.5,27.5` is 532 MB at zoom 15), then `./basemap-upload.ps1 -Apply` or `az storage blob upload --auth-mode login --overwrite -f region.pmtiles -c basemap -n tiles.pmtiles --account-name svnashastorage`. Cloud Shell's home holds about 5 GB, so this route is for regional files only.

## 5. If it does not work

| Symptom | Cause and fix |
|---|---|
| `az rest` says 403 | Your account lacks Storage Blob Data Contributor on the account or container; check it with `az role assignment list`. |
| 400 about `x-ms-version` | Try an older version such as `2021-08-06`. |
| `status` stays `pending` with no progress | Re-run step 4 after a few minutes; if it is still 0, cancel with `az storage blob copy cancel` and restart. |
| Map is blank after a successful copy | Check the container CORS and the token endpoint ([Basemap](../guides/basemap.md#in-azure-production)). |

## 6. Later

A **Refresh basemap** button on the admin page, running the same copy from NashaApi (managed identity, Owner only, audit entry), is tracked in [gps-tracking.md](../plan/gps-tracking.md) §3.9. Until then this runbook is the procedure.
