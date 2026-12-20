# Converts a GeoNames country file (tab-separated, e.g. VG.txt) to GeoJSON points.
# Usage:  Tests/Scripts/geonames-to-geojson.ps1                       # VG.txt -> VG.geojson, every place
#         Tests/Scripts/geonames-to-geojson.ps1 -Codes ISL,BAY,COVE,HBR,RF,PT   # only these feature codes
# Columns used: 0 id, 1 name, 4 latitude, 5 longitude, 6 feature class, 7 feature code, 8 country code, 14 population.
[CmdletBinding()]
param(
    [string]$Path = (Join-Path $PSScriptRoot '../../.nasha-data/geonames/VG.txt'),
    [string]$Output,
    [string[]]$Codes = @()
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$Codes = @($Codes | ForEach-Object { $_ -split ',' } | Where-Object { $_ })  # `pwsh -File` passes a comma list as one string
if (-not $Output) { $Output = [IO.Path]::ChangeExtension($Path, '.geojson') }
$inv = [Globalization.CultureInfo]::InvariantCulture
$features = foreach ($line in [IO.File]::ReadLines($Path)) {
    $c = $line.Split("`t")
    if ($Codes.Count -gt 0 -and $c[7] -notin $Codes) { continue }
    [ordered]@{
        type       = 'Feature'
        geometry   = [ordered]@{ type = 'Point'; coordinates = @([double]::Parse($c[5], $inv), [double]::Parse($c[4], $inv)) }
        properties = [ordered]@{ id = [int]$c[0]; name = $c[1]; class = $c[6]; code = $c[7]; country = $c[8]; population = [long]$c[14] }
    }
}
$collection = [ordered]@{ type = 'FeatureCollection'; features = @($features) }
$collection | ConvertTo-Json -Depth 6 -Compress | Set-Content -Path $Output -Encoding utf8
Write-Host "Wrote $Output with $(@($features).Count) places ($([math]::Round((Get-Item $Output).Length / 1KB)) KiB)." -ForegroundColor Green
