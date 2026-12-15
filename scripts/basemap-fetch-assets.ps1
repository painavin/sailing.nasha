<#
.SYNOPSIS
  LOCAL DEVELOPMENT ONLY: not used for production. Downloads the Protomaps glyphs (fonts) and sprites the Nasha basemap
  styles need, for NashaWeb in Local mode. Production's copies were written from Azure Cloud Shell
  (docs/architecture/mapping/basemap-and-places.md, Operations, Fonts and sprites).

.DESCRIPTION
  Source: https://protomaps.github.io/basemaps-assets/ (repo protomaps/basemaps-assets). Fetches only what the light and dark
  flavors of @protomaps/basemaps 5.x reference: the fonts Noto Sans Regular, Medium and Italic (and Devanagari Regular v1 for
  Indic labels), every 256-glyph range of each, and sprites/v4 light and dark in 1x and @2x (json and png). Files go to
  <Directory>/fonts/<font>/<range>.pbf and <Directory>/sprites/<name>. Existing files are skipped unless -Force.
  Prints counts only. See docs/architecture/mapping/basemap-and-places.md.

.PARAMETER Directory  Basemap folder. Default: <repo>/.nasha-data/basemap
.PARAMETER BaseUrl    Assets host. Default: https://protomaps.github.io/basemaps-assets
.PARAMETER Force      Download again even if the file exists.

.EXAMPLE
  pwsh scripts/basemap-fetch-assets.ps1
#>
[CmdletBinding()]
param(
    [string]$Directory = (Join-Path (Split-Path -Parent $PSScriptRoot) '.nasha-data/basemap'),
    [string]$BaseUrl = 'https://protomaps.github.io/basemaps-assets',
    [switch]$Force
)

$ErrorActionPreference = 'Stop'

$fonts = @('Noto Sans Regular', 'Noto Sans Medium', 'Noto Sans Italic', 'Noto Sans Devanagari Regular v1')
$ranges = 0..255 | ForEach-Object { '{0}-{1}' -f ($_ * 256), ($_ * 256 + 255) }
$sprites = foreach ($flavor in 'light', 'dark') { foreach ($scale in '', '@2x') { foreach ($ext in 'json', 'png') { "$flavor$scale.$ext" } } }

$jobs = @()
foreach ($font in $fonts) { foreach ($range in $ranges) { $jobs += [pscustomobject]@{ Url = "$BaseUrl/fonts/$([uri]::EscapeDataString($font))/$range.pbf"; Path = Join-Path $Directory "fonts/$font/$range.pbf" } } }
foreach ($sprite in $sprites) { $jobs += [pscustomobject]@{ Url = "$BaseUrl/sprites/v4/$sprite"; Path = Join-Path $Directory "sprites/$sprite" } }

# Parallel (PowerShell 7): about 1,000 small files, so one at a time takes many minutes.
$todo = @($jobs | Where-Object { $Force -or -not (Test-Path $_.Path) })
$skipped = $jobs.Count - $todo.Count
Write-Host "$($todo.Count) to download, $skipped already present"
$counter = [hashtable]::Synchronized(@{ Done = 0; Failed = 0 })
$total = $todo.Count
$clock = [System.Diagnostics.Stopwatch]::StartNew()
$todo | ForEach-Object -ThrottleLimit 8 -Parallel {
    $job = $_; $state = $using:counter; $clock = $using:clock
    New-Item -ItemType Directory -Force -Path (Split-Path $job.Path) | Out-Null
    $partial = "$($job.Path).partial"
    try {
        Invoke-WebRequest -Uri $job.Url -OutFile $partial -ErrorAction Stop
        Move-Item -Force $partial $job.Path
    }
    catch {
        $state.Failed++
        if (Test-Path $partial) { Remove-Item $partial }
        if ($state.Failed -le 3) { Write-Warning "Failed: $($job.Url) ($($_.Exception.Message))" }
    }
    $state.Done++
    if ($state.Done % 25 -eq 0 -or $state.Done -eq $using:total) {
        $secs = [math]::Max($clock.Elapsed.TotalSeconds, 0.001)
        $rate = $state.Done / $secs
        $left = [timespan]::FromSeconds(($using:total - $state.Done) / [math]::Max($rate, 0.001))
        Write-Host ('[{0:HH:mm:ss}] {1} of {2} ({3:N1}/s, {4} failed, about {5:mm\:ss} left) last: {6}' -f (Get-Date), $state.Done, $using:total, $rate, $state.Failed, $left, (Split-Path $job.Path -Leaf))
    }
}
$failed = $counter.Failed; $downloaded = $counter.Done - $failed

Write-Host ('Assets in {0}: {1} downloaded, {2} already present, {3} failed of {4}, took {5:mm\:ss}' -f $Directory, $downloaded, $skipped, $failed, $jobs.Count, $clock.Elapsed)
if ($failed -gt 0) { exit 1 }
