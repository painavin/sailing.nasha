#!/usr/bin/env pwsh
#Requires -Version 7
<#
.SYNOPSIS
Runs NashaWeb locally on a SQLite file, and can seed it from the projects CSV.

.DESCRIPTION
Sets Nasha__Environment=Local and Nasha__Storage__Provider=Sqlite for this process only, builds the site if
Webs/NashaSite/dist is missing or stale, then starts NashaWeb (default http://localhost:7180). The data lives in
<repo>/.nasha-data/localdb/nasha.db, shared with NashaApp. Local never uses Cosmos or blob storage, so Nasha__Storage__CosmosEndpoint,
Nasha__Storage__BlobEndpoint and Nasha__Storage__SqlitePath are unset for the child processes (your shell is restored
afterwards). The script refuses to run when Nasha__Environment is Test or Prod, and never passes --env prod.
See docs/guides/dev-setup.md and docs/guides/import-projects.md.

.PARAMETER Import
A projects CSV to import into the local SQLite file first: a dry run, a Y/N question, then --apply. ~ and
environment variables are expanded.

.PARAMETER AssignOwners
After the plain import, also run the --assign-owners backfill (dry run, question, --apply). Owners are matched to the
people recorded at sign-in, so sign in once as each dev user first, then run again with -Import and -AssignOwners.

.PARAMETER ImportOnly
Import, then exit without starting NashaWeb. Needs -Import.

.PARAMETER SkipFlagged
Passes --skip-flagged to --apply, leaving out projects the importer flags.

.PARAMETER Reset
Deletes .nasha-data/localdb/nasha.db, -wal and -shm (never anything outside .nasha-data/localdb), then carries on with the run. Stop NashaWeb first. Honours -WhatIf and -Confirm; -Force skips the question.

.PARAMETER BuildSite
Forces 'pnpm --dir Webs/NashaSite build' even when dist/ looks current.

.PARAMETER Port
The NashaWeb port, passed as ASPNETCORE_URLS (NashaWeb honours it; default 7180). The printed sign-in URLs follow it.

.PARAMETER Analyzer
Also builds the splitter analyzer page (pnpm install if needed, then pnpm build in Apps/NashaWeb/Local/ui), runs NashaWeb in Development
(the analyzer's routes need it) and prints its address. The port defaults to 7183 here unless -Port is given. See docs/guides/splitter-analyzer.md.

.PARAMETER Force
Skips the Y/N and delete questions.

.EXAMPLE
./scripts/run-local.ps1
Starts NashaWeb on the local SQLite file.

.EXAMPLE
./scripts/run-local.ps1 -Import "./.nasha-data/logbook/amnesia-logs.csv"
Dry-runs, asks, imports, then starts NashaWeb.

.EXAMPLE
./scripts/run-local.ps1 -Import "./.nasha-data/logbook/amnesia-logs.csv" -AssignOwners -ImportOnly
Backfills owners after signing in once as each dev user.

.EXAMPLE
./scripts/run-local.ps1 -Analyzer
Builds the analyzer page, starts NashaWeb on 7183 and prints http://localhost:7183/local/splitter/.

.EXAMPLE
./scripts/run-local.ps1 -Reset -WhatIf
Shows which database files would be deleted.
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High')]
param(
    [ValidateNotNullOrEmpty()][string]$Import,
    [switch]$AssignOwners,
    [switch]$ImportOnly,
    [switch]$SkipFlagged,
    [switch]$Reset,
    [switch]$BuildSite,
    [ValidateRange(1024, 65535)][int]$Port = 7180,
    [switch]$Analyzer,
    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$localDir = Join-Path $repoRoot '.nasha-data/localdb'
$siteDir = Join-Path $repoRoot 'Webs/NashaSite'
$distDir = Join-Path $siteDir 'dist'
$analyzerUiDir = Join-Path $repoRoot 'Apps/NashaWeb/Local/ui'
# The analyzer gets its own port so it never collides with a usual NashaWeb on 7180.
if ($Analyzer -and -not $PSBoundParameters.ContainsKey('Port')) { $Port = 7183 }

function Assert-Prerequisites {
    if (-not (Test-Path (Join-Path $repoRoot 'Apps/NashaWeb')) -or -not (Test-Path (Join-Path $repoRoot 'global.json'))) {
        throw "Repo root not found above $PSScriptRoot (expected Apps/NashaWeb and global.json)."
    }
    foreach ($tool in 'dotnet', 'pnpm') {
        if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "'$tool' is not on PATH." }
    }
    $wanted = (Get-Content (Join-Path $repoRoot 'global.json') -Raw | ConvertFrom-Json).sdk.version
    $have = (& dotnet --version) | Select-Object -First 1
    if ([version]($have -replace '[-+].*') -lt [version]($wanted -replace '[-+].*')) {
        Write-Warning "global.json wants .NET SDK $wanted (rolls forward to newer), but 'dotnet --version' is $have."
    }
    if ($ImportOnly -and -not $Import) { throw '-ImportOnly needs -Import <csv>.' }
    if ($AssignOwners -and -not $Import) { throw '-AssignOwners needs -Import <csv>.' }
}

function Assert-LocalOnlyShell {
    # Local uses neither Cosmos nor blobs; refuse anything that points at Test or Prod.
    $current = $env:Nasha__Environment
    if ($current -and $current -ne 'Local') {
        throw "Nasha__Environment is '$current' in this shell. This script only runs Local; clear it (Remove-Item Env:Nasha__Environment)."
    }
    foreach ($var in Get-ChildItem Env: | Where-Object { $_.Name -match '^NASHA_(ENV|ENVIRONMENT)' -and $_.Value -match '^(Test|Prod)' }) {
        throw "$($var.Name)=$($var.Value) points at Test or Prod; refusing to run."
    }
}

function Set-EnvironmentValue([string]$Name, [string]$Value) {
    # PowerShell turns $null into '' for string parameters, and '' is not 'unset'; NullString removes the variable.
    [Environment]::SetEnvironmentVariable($Name, $(if ($Value) { $Value } else { [NullString]::Value }))
}

function Set-LocalEnvironment {
    # Remembers every touched variable so the finally block can put the shell back exactly as it was.
    $script:savedEnv = @{}
    $settings = [ordered]@{
        Nasha__Environment             = 'Local'
        Nasha__Storage__Provider       = 'Sqlite'
        Nasha__Storage__CosmosEndpoint = $null
        Nasha__Storage__BlobEndpoint   = $null
        Nasha__Storage__SqlitePath     = $null
        ASPNETCORE_URLS                = "http://localhost:$Port"
        ASPNETCORE_ENVIRONMENT         = $(if ($Analyzer) { 'Development' } else { $env:ASPNETCORE_ENVIRONMENT })
    }
    foreach ($name in $settings.Keys) {
        $script:savedEnv[$name] = [Environment]::GetEnvironmentVariable($name)
        if ($name -match 'Endpoint|SqlitePath' -and $script:savedEnv[$name]) {
            Write-Host "Unset $name for this run (Local never uses it; your shell keeps it)."
        }
        Set-EnvironmentValue $name $settings[$name]
    }
}

function Restore-Environment {
    foreach ($name in $script:savedEnv.Keys) { Set-EnvironmentValue $name $script:savedEnv[$name] }
}

function Invoke-Reset {
    $files = 'nasha.db', 'nasha.db-wal', 'nasha.db-shm' | ForEach-Object { Join-Path $localDir $_ } | Where-Object { Test-Path $_ }
    foreach ($file in $files) {
        # Guard: only ever delete direct children of <repo>/.nasha-data/localdb.
        if ((Split-Path -Parent ([IO.Path]::GetFullPath($file))) -ne [IO.Path]::GetFullPath($localDir)) { throw "Refusing to delete outside .nasha-data/localdb: $file" }
    }
    if (-not $files) { Write-Host 'No local database to delete.'; return }
    if ($Force) { $ConfirmPreference = 'None' }
    foreach ($file in $files) {
        if ($PSCmdlet.ShouldProcess($file, 'Delete')) { Remove-Item -LiteralPath $file -Force -Confirm:$false }
    }
}

function Test-SiteStale {
    $index = Join-Path $distDir 'index.html'
    if (-not (Test-Path $index)) { return $true }
    $built = (Get-Item $index).LastWriteTimeUtc
    $sources = @(Get-ChildItem (Join-Path $siteDir 'src'), (Join-Path $siteDir 'public') -Recurse -File -ErrorAction SilentlyContinue)
    $sources += Get-Item (Join-Path $siteDir 'package.json'), (Join-Path $siteDir 'astro.config.mjs')
    return [bool]($sources | Where-Object { $_.LastWriteTimeUtc -gt $built } | Select-Object -First 1)
}

function Build-Site {
    if (-not $BuildSite -and -not (Test-SiteStale)) { Write-Host 'Site build in dist/ is current.'; return }
    Write-Host 'Building the site (pnpm build)...'
    if (-not (Test-Path (Join-Path $siteDir 'node_modules'))) { & pnpm --dir $siteDir install --frozen-lockfile; Assert-Exit 'pnpm install' }
    & pnpm --dir $siteDir build
    Assert-Exit 'pnpm build'
}

function Build-AnalyzerPage {
    # The built page lands in Apps/NashaWeb/Local/page, which the dotnet build below copies next to the app.
    Write-Host 'Building the analyzer page (pnpm build in Local/ui)...'
    if (-not (Test-Path (Join-Path $analyzerUiDir 'node_modules'))) { & pnpm --dir $analyzerUiDir install --frozen-lockfile; Assert-Exit 'analyzer pnpm install' }
    & pnpm --dir $analyzerUiDir build
    Assert-Exit 'analyzer pnpm build'
}

function Assert-Exit([string]$What) {
    if ($LASTEXITCODE -ne 0) { throw "$What failed with exit code $LASTEXITCODE." }
}

function Confirm-Step([string]$Question) {
    if ($Force) { return $true }
    return (Read-Host "$Question [y/N]") -match '^(y|yes)$'
}

function Invoke-ImportStep([string]$CsvPath, [string[]]$ExtraFlags, [string]$Title) {
    # Dry run first, always; --apply only after an explicit yes. --env local is hard-coded.
    $base = @('run', '--project', (Join-Path $repoRoot 'Apps/NashaApp'), '--', 'import', 'projects', $CsvPath, '--env', 'local') + $ExtraFlags
    Write-Host "`n== $Title (dry run) =="
    & dotnet @base
    Assert-Exit 'import dry run'
    if (-not (Confirm-Step "Apply '$Title' to $localDir/nasha.db?")) { Write-Host 'Skipped.'; return }
    $apply = $base + '--apply'
    if ($SkipFlagged) { $apply += '--skip-flagged' }
    & dotnet @apply
    Assert-Exit 'import --apply'
}

function Invoke-Import {
    $csv = [Environment]::ExpandEnvironmentVariables(($Import -replace '^~(?=$|[\\/])', $HOME))
    if (-not (Test-Path -LiteralPath $csv -PathType Leaf)) { throw "CSV not found: $csv" }
    $csv = (Resolve-Path -LiteralPath $csv).Path
    Invoke-ImportStep $csv @() 'Import projects'
    if ($AssignOwners) {
        Write-Host 'Owners match the people recorded at sign-in: sign in once as each dev user (owner with name Navin, editor with Shannon''s name) through the chooser, then run again with -Import ... -AssignOwners.'
        Invoke-ImportStep $csv @('--assign-owners') 'Assign owners'
    }
}

function Write-Banner {
    $site = "http://localhost:$Port"
    Write-Host @"

NashaWeb (Local, SQLite)
  Site:        $site/
  Sign in:     $site/.auth/login/entra?post_login_redirect_uri=/logbook/
  Direct:      $site/.auth/login/dev?user=owner&name=Navin
               $site/.auth/login/dev?user=editor&name=Shannon
               $site/.auth/login/dev?user=crew
  Database:    $(Join-Path $localDir 'nasha.db')
$(if ($Analyzer) { "  Analyzer:    $site/local/splitter/`n" })  Stop:        Ctrl+C
"@
}

Assert-Prerequisites
Assert-LocalOnlyShell
Set-LocalEnvironment
try {
    if ($Reset) { Invoke-Reset }
    # -WhatIf previews the reset only; it must never build, import or start anything.
    if ($WhatIfPreference) { return }
    if ($Import) { Invoke-Import }
    if (-not $ImportOnly) {
        Build-Site
        if ($Analyzer) { Build-AnalyzerPage }
        Write-Banner
        # Build with -m:1 first: MSBuild's worker-node socket hangs `dotnet run` inside the Claude sandbox (CLAUDE.md).
        & dotnet build (Join-Path $repoRoot 'Apps/NashaWeb') -m:1 --nologo -v:q
        Assert-Exit 'dotnet build'
        & dotnet run --no-build --project (Join-Path $repoRoot 'Apps/NashaWeb')
        Assert-Exit 'NashaWeb'
    }
}
finally {
    Restore-Environment
}
