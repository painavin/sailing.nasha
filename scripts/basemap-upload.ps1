<#
.SYNOPSIS
  Uploads the basemap (tiles, fonts, sprites) from ~/.nasha-data/basemap to the private "basemap" container.

.DESCRIPTION
  Production setup for the map (docs/guides/basemap.md). Uses the Azure CLI with YOUR sign-in (az login; --auth-mode login), so you
  need Storage Blob Data Contributor on the container (Infra/modules/storage.bicep grants it to the Owner). Layout in the container
  matches the site's URL contract: tiles.pmtiles (from bvi-fll.pmtiles), fonts/<font>/<range>.pbf, sprites/<name>.
  Dry run by default: it lists what it would upload. -Apply uploads. A blob whose size already matches is skipped, so a re-run
  only sends what changed. Prints counts, progress and rate only.

.PARAMETER Directory    Local basemap folder. Default: ~/.nasha-data/basemap
.PARAMETER TilesFile    The PMTiles file inside Directory. Default: bvi-fll.pmtiles
.PARAMETER Container    Target container. Default: basemap
.PARAMETER AccountName  Storage account. Default: svnashastorage
.PARAMETER ResourceGroup, Subscription  Used once to confirm the account exists. Defaults: svnasha-rg, sub-free
.PARAMETER Apply        Really upload (otherwise a dry run).
.PARAMETER Parallel     Concurrent uploads for the small files. Default: 6

.EXAMPLE
  ./scripts/basemap-upload.ps1            # dry run
  ./scripts/basemap-upload.ps1 -Apply
#>
[CmdletBinding()]
param(
    [string]$Directory = (Join-Path $HOME '.nasha-data/basemap'),
    [string]$TilesFile = 'bvi-fll.pmtiles',
    [string]$Container = 'basemap',
    [string]$AccountName = 'svnashastorage',
    [string]$ResourceGroup = 'svnasha-rg',
    [string]$Subscription = 'sub-free',
    [switch]$Apply,
    [int]$Parallel = 6
)

$ErrorActionPreference = 'Stop'

$contentTypes = @{
    '.pbf'     = 'application/x-protobuf'
    '.json'    = 'application/json'
    '.png'     = 'image/png'
    '.pmtiles' = 'application/octet-stream'
}

if (-not (Test-Path -LiteralPath $Directory)) { throw "No basemap folder at $Directory. Run scripts/basemap-extract.ps1 and scripts/basemap-fetch-assets.ps1 first." }
$tilesPath = Join-Path $Directory $TilesFile
if (-not (Test-Path -LiteralPath $tilesPath)) { throw "No tiles file at $tilesPath." }

# Local file -> blob name, inside the container (the URL contract: tiles.pmtiles, fonts/..., sprites/...).
$jobs = @([pscustomobject]@{ Path = $tilesPath; Blob = 'tiles.pmtiles'; Size = (Get-Item -LiteralPath $tilesPath).Length })
foreach ($folder in 'fonts', 'sprites') {
    $root = Join-Path $Directory $folder
    if (-not (Test-Path -LiteralPath $root)) { throw "No $folder folder in $Directory." }
    $rootFull = (Resolve-Path -LiteralPath $root).Path
    foreach ($file in Get-ChildItem -LiteralPath $root -Recurse -File) {
        $relative = $file.FullName.Substring($rootFull.Length).TrimStart('/', '\').Replace('\', '/')
        $jobs += [pscustomobject]@{ Path = $file.FullName; Blob = "$folder/$relative"; Size = $file.Length }
    }
}
$unknown = @($jobs | Where-Object { -not $contentTypes.ContainsKey([IO.Path]::GetExtension($_.Path).ToLowerInvariant()) })
if ($unknown.Count -gt 0) { throw "$($unknown.Count) file(s) have an extension with no content type (first: $($unknown[0].Blob))." }

Write-Host "Confirming $AccountName in $ResourceGroup ($Subscription)..."
az storage account show --name $AccountName --resource-group $ResourceGroup --subscription $Subscription --query name --output tsv | Out-Null
if ($LASTEXITCODE -ne 0) { throw "az could not read the storage account; run 'az login' and check the names." }

Write-Host "Listing what is already in '$Container'..."
$existingJson = az storage blob list --account-name $AccountName --container-name $Container --subscription $Subscription --auth-mode login `
    --query '[].{n:name,s:properties.contentLength}' --output json
if ($LASTEXITCODE -ne 0) { throw "Could not list '$Container' (needs Storage Blob Data Contributor or Reader; has Infra been deployed?)." }
$existing = @{}
foreach ($blob in ($existingJson | ConvertFrom-Json)) { $existing[$blob.n] = [long]$blob.s }

$todo = @($jobs | Where-Object { -not $existing.ContainsKey($_.Blob) -or $existing[$_.Blob] -ne $_.Size })
$skipped = $jobs.Count - $todo.Count
$megabytes = [math]::Round((($todo | Measure-Object Size -Sum).Sum ?? 0) / 1MB, 1)
Write-Host "$($jobs.Count) local files: $($todo.Count) to upload ($megabytes MB), $skipped already there with the same size"

if (-not $Apply) {
    Write-Host 'Dry run: nothing uploaded. Re-run with -Apply to upload.'
    return
}
if ($todo.Count -eq 0) { Write-Host 'Nothing to do.'; return }

$counter = [hashtable]::Synchronized(@{ Done = 0; Failed = 0; Bytes = [long]0 })
$total = $todo.Count
$clock = [System.Diagnostics.Stopwatch]::StartNew()
$todo | ForEach-Object -ThrottleLimit $Parallel -Parallel {
    $job = $_; $state = $using:counter; $clock = $using:clock; $types = $using:contentTypes
    $type = $types[[IO.Path]::GetExtension($job.Path).ToLowerInvariant()]
    az storage blob upload --account-name $using:AccountName --container-name $using:Container --subscription $using:Subscription --auth-mode login `
        --name $job.Blob --file $job.Path --content-type $type --content-cache-control 'public, max-age=86400' --overwrite --max-connections 8 `
        --only-show-errors --output none
    if ($LASTEXITCODE -ne 0) {
        $state.Failed++
        if ($state.Failed -le 3) { Write-Warning "Failed: $($job.Blob)" }
    }
    else {
        $state.Bytes += $job.Size
    }
    $state.Done++
    if ($state.Done % 25 -eq 0 -or $state.Done -eq $using:total) {
        $secs = [math]::Max($clock.Elapsed.TotalSeconds, 0.001)
        $left = [timespan]::FromSeconds(($using:total - $state.Done) / [math]::Max($state.Done / $secs, 0.001))
        Write-Host ('{0}/{1} done, {2} failed, {3:n1} MB at {4:n2} MB/s, {5:mm\:ss} elapsed, about {6:mm\:ss} left' -f $state.Done, $using:total, $state.Failed, ($state.Bytes / 1MB), ($state.Bytes / 1MB / $secs), $clock.Elapsed, $left)
    }
}
Write-Host "Uploaded $($counter.Done - $counter.Failed) of $total ($($counter.Failed) failed) in $($clock.Elapsed.ToString('mm\:ss'))."
if ($counter.Failed -gt 0) { throw "$($counter.Failed) upload(s) failed; re-run to retry only those (sizes already matching are skipped)." }
