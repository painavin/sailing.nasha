# Asks Azure to check the Domain, SPF, DKIM and DKIM2 records of an email
# domain, then prints the result (docs/guides/deploy.md 5.3). It changes no
# resource: it only re-runs Azure's own DNS check. Run again until all four
# read Verified (DMARC can stay NotStarted).
#   Tests/Scripts/verify-email-domain.ps1
#   Tests/Scripts/verify-email-domain.ps1 -Domain svnasha.com
param(
  [string]$Domain = 'svnasha.com'
)

$ErrorActionPreference = 'Continue'
$rg = 'svnasha-rg'

az account show --subscription sub-free --query id -o tsv 1>$null 2>$null
if ($LASTEXITCODE -ne 0) { Write-Host 'Not signed in. Run: az login' -ForegroundColor Red; exit 1 }

foreach ($kind in 'Domain', 'SPF', 'DKIM', 'DKIM2') {
  Write-Host "Checking $kind ..."
  az communication email domain initiate-verification --domain-name $Domain `
    --email-service-name svnasha-email -g $rg --subscription sub-free `
    --verification-type $kind 1>$null 2>$null
}

Write-Host "`n=== Verification states of $Domain ===" -ForegroundColor Cyan
az communication email domain show --domain-name $Domain `
  --email-service-name svnasha-email -g $rg --subscription sub-free `
  --query verificationStates -o jsonc 2>$null
