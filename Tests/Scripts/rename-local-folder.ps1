# One-off: rename the local project folder and keep Claude Code's sessions,
# memory, MCP server and trust settings with it (the GitHub repository was
# renamed to svnasha on 2027-01-01).
#   Tests/Scripts/rename-local-folder.ps1           preview (changes nothing)
#   Tests/Scripts/rename-local-folder.ps1 -Apply    asks for a typed "yes"
# Run it from your home folder (not inside the project), after closing every
# Claude Code session and editor window that has the folder open.
param(
  [string]$OldPath = (Join-Path $HOME 'projects/sailing.nasha'),
  [string]$NewPath = (Join-Path $HOME 'projects/svnasha'),
  [switch]$Apply
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Fail($message) { Write-Host $message -ForegroundColor Red; exit 1 }

# Claude Code names a project's folder by replacing every character that is
# not a letter or digit with a dash.
function Get-ClaudeKey($path) { return ($path -replace '[^A-Za-z0-9]', '-') }

$claudeProjects = Join-Path $HOME '.claude/projects'
$oldClaude = Join-Path $claudeProjects (Get-ClaudeKey $OldPath)
$newClaude = Join-Path $claudeProjects (Get-ClaudeKey $NewPath)
$claudeJson = Join-Path $HOME '.claude.json'
$localSettings = Join-Path $NewPath '.claude/settings.local.json'
$pathPattern = [regex]::Escape($OldPath) + '(?=["/])'

if ((Get-Location).Path.StartsWith($OldPath)) {
  Fail "Run this from your home folder, not inside $OldPath (cd ~)."
}
if (-not (Test-Path $OldPath)) { Fail "Not found: $OldPath" }
if (Test-Path $NewPath) { Fail "Already exists: $NewPath" }
if (Test-Path $newClaude) { Fail "Already exists: $newClaude" }
if (-not (Test-Path $claudeJson)) { Fail "Not found: $claudeJson" }

$oldClaudeFound = Test-Path $oldClaude
$jsonHits = ([regex]::Matches(
    (Get-Content -Raw $claudeJson), $pathPattern)).Count

# Anything still running with the folder open would keep the old path.
$busy = @(ps -axo 'pid,command' |
  Where-Object { $_ -like "*$OldPath*" -and $_ -notlike "*rename-local-folder*" })

Write-Host 'Plan:'
Write-Host "  1. move  $OldPath"
Write-Host "     to    $NewPath"
if ($oldClaudeFound) {
  Write-Host "  2. move  $oldClaude"
  Write-Host "     to    $newClaude   (sessions and memory)"
} else {
  Write-Host "  2. (no Claude folder at ${oldClaude}: nothing to move)"
}
Write-Host "  3. rewrite the old path in $claudeJson ($jsonHits places: the MCP server and trust settings); a copy is kept next to it"
Write-Host "  4. rewrite the old path in $localSettings (if it is there)"
Write-Host '  5. git worktree repair for the agent worktrees, then list them'
if ($busy.Count -gt 0) {
  Write-Host 'Still running with the old folder open:' -ForegroundColor Yellow
  $busy | ForEach-Object { Write-Host "  $_" }
}

if (-not $Apply) {
  Write-Host 'Preview only. Close Claude Code and editor windows, then run with -Apply.'
  exit 0
}
if ($busy.Count -gt 0) { Fail 'Close those first, then run again.' }

$answer = Read-Host 'Claude Code and the editor are closed. Type yes to rename'
if ($answer -ne 'yes') { Fail 'Stopped. Nothing was changed.' }

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
Copy-Item $claudeJson "$claudeJson.bak-$stamp"

Move-Item -Path $OldPath -Destination $NewPath
if ($oldClaudeFound) { Move-Item -Path $oldClaude -Destination $newClaude }

# Plain text replace keeps the file's formatting; only a quoted path or a path
# followed by a slash is touched.
$text = Get-Content -Raw $claudeJson
Set-Content -Path $claudeJson -Value ($text -replace $pathPattern, $NewPath) -NoNewline
$null = Get-Content -Raw $claudeJson | ConvertFrom-Json  # still valid JSON

if (Test-Path $localSettings) {
  $local = Get-Content -Raw $localSettings
  Set-Content -Path $localSettings -Value ($local -replace $pathPattern, $NewPath) -NoNewline
}

$worktrees = @()
$worktreeRoot = Join-Path $NewPath '.claude/worktrees'
if (Test-Path $worktreeRoot) {
  $worktrees = @(Get-ChildItem $worktreeRoot -Directory | ForEach-Object { $_.FullName })
}
git -C $NewPath worktree repair @worktrees
git -C $NewPath worktree list
git -C $NewPath status -sb

Write-Host ''
Write-Host "Done. The old ~/.claude.json is kept as $claudeJson.bak-$stamp." -ForegroundColor Green
Write-Host "Next: cd $NewPath, then 'pnpm install' in Webs/NashaSite and 'dotnet build -m:1' (build outputs hold the old path), open the folder in the editor, start claude and check 'claude --resume' and 'claude mcp list'."
