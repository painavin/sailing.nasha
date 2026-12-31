# Lists the custom domains of an Entra tenant and the verification TXT value
# of each, so you can see which tenant NASHA_ENTRA_DOMAIN_TXT belongs to.
#   Tests/Scripts/list-entra-domains.ps1
#       the svnasha tenant, from the ~/.azure-svnasha login
#   Tests/Scripts/list-entra-domains.ps1 -Tenant b83d5710-7367-4851-9bcc-f343b8203d15 -ConfigDir ~/.azure
#       the navinpai tenant, from your normal Azure login
# Read only: it changes nothing in Azure, Entra or DNS. The values printed
# are public DNS records, not secrets.
# Reference: docs/guides/deploy.md (NASHA_ENTRA_DOMAIN_TXT).
[CmdletBinding()]
param(
    [string]$Tenant = 'e467d860-84b4-4c5f-8319-1ca3e6f20db2',
    [string]$ConfigDir = (Join-Path $HOME '.azure-svnasha')
)

$ErrorActionPreference = 'Stop'
function Fail($message) { Write-Host $message -ForegroundColor Red; exit 1 }

$ConfigDir = $ConfigDir -replace '^~', $HOME
if (-not (Test-Path $ConfigDir)) { Fail "No ${ConfigDir}: sign in first (Tests/Scripts/sign-in-svnasha.ps1 for svnasha)." }

$previous = $env:AZURE_CONFIG_DIR
$env:AZURE_CONFIG_DIR = $ConfigDir
try {
    $signedIn = az account show --query tenantId -o tsv 2>$null
    if ($LASTEXITCODE -ne 0) { Fail 'Not signed in: az login --allow-no-subscriptions' }
    if ($signedIn -ne $Tenant) { Fail "Signed in to $signedIn, not $Tenant." }

    $graph = 'https://graph.microsoft.com/v1.0'
    $listed = az rest --method GET --url "$graph/domains" -o json
    if ($LASTEXITCODE -ne 0) { Fail 'Could not list the domains.' }
    $domains = @(($listed | ConvertFrom-Json).value)

    Write-Host "`nTenant $Tenant" -ForegroundColor Cyan
    foreach ($domain in ($domains | Sort-Object id)) {
        $flags = @()
        if ($domain.isVerified) { $flags += 'verified' } else { $flags += 'NOT verified' }
        if ($domain.isDefault) { $flags += 'default' }
        if ($domain.isInitial) { $flags += 'initial' }
        Write-Host "`n$($domain.id)  ($($flags -join ', '), $($domain.authenticationType))"
        if ($domain.id -like '*.onmicrosoft.com') { continue }
        $records = az rest --method GET --url "$graph/domains/$($domain.id)/verificationDnsRecords" -o json 2>$null
        if ($LASTEXITCODE -ne 0) { Write-Host '  verification records: not readable'; continue }
        foreach ($record in @(($records | ConvertFrom-Json).value)) {
            if ($record.recordType -eq 'Txt') { Write-Host "  TXT  $($record.text)" }
        }
    }
    Write-Host "`nCompare the TXT values with the apex TXT of each domain in DNS (the MS=ms... entry)."
}
finally {
    if ($null -eq $previous) { Remove-Item Env:AZURE_CONFIG_DIR -ErrorAction SilentlyContinue }
    else { $env:AZURE_CONFIG_DIR = $previous }
}
