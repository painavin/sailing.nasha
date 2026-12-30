# Sign in to the svnasha Entra tenant in its own profile folder (~/.azure-svnasha),
# the login the other Entra scripts and NashaApp users verbs read.
# Usage (from any folder):
#   Tests/Scripts/sign-in-svnasha.ps1
# Changes nothing in Azure or Entra; the sub-free login is not touched.
# Reference: docs/architecture/people/people.md (the Entra login, once).
[CmdletBinding()]
param(
    [string]$Tenant = 'e467d860-84b4-4c5f-8319-1ca3e6f20db2',
    [string]$ConfigDir = (Join-Path $HOME '.azure-svnasha')
)

$ErrorActionPreference = 'Stop'
$previous = $env:AZURE_CONFIG_DIR
$env:AZURE_CONFIG_DIR = $ConfigDir
try {
    az login --allow-no-subscriptions --tenant $Tenant | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'az login failed.' }
    $signedIn = az account show --query tenantId -o tsv
    if ($signedIn -ne $Tenant) {
        Write-Host "Signed in to $signedIn, not $Tenant." -ForegroundColor Red
        exit 1
    }
    Write-Host "Signed in to the svnasha tenant ($Tenant) in $ConfigDir."
}
finally {
    if ($null -eq $previous) { Remove-Item Env:AZURE_CONFIG_DIR -ErrorAction SilentlyContinue }
    else { $env:AZURE_CONFIG_DIR = $previous }
}
