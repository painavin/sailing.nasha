# Stage d of the email move (docs/guides/deploy.md 5.3a), after the Bicep
# deploy of stage d: deletes the old email domain and its DKIM and DMARC
# records. Never touches the zone's @ records, www, or the zone itself.
# Preview by default.
#   Tests/Scripts/remove-legacy-email-domain.ps1           preview
#   Tests/Scripts/remove-legacy-email-domain.ps1 -Apply    after "yes"
param(
  [string]$OldDomain = 'sailingnasha.com',
  [string]$NewDomain = 'svnasha.com',
  [switch]$Apply
)

$ErrorActionPreference = 'Stop'
$rg = 'svnasha-rg'
$dnsRg = 'rg-sub-paid'
function Fail($message) { Write-Host $message -ForegroundColor Red; exit 1 }

az account show --subscription sub-free --query id -o tsv 1>$null 2>$null
if ($LASTEXITCODE -ne 0) { Fail 'Not signed in. Run: az login' }

# Refuse while anything still depends on the old domain.
$sender = az functionapp config appsettings list -n svnasha-fn -g $rg --subscription sub-free `
  --query "[?name=='Nasha__AlertMail__Sender'].value" -o tsv
if ($sender -notmatch "@$([regex]::Escape($NewDomain))$") { Fail "The sender is '$sender', not on $NewDomain. Finish stage c first." }
$linked = az communication show -n svnasha-acs -g $rg --subscription sub-free --query linkedDomains -o tsv
if ($linked -match [regex]::Escape("/domains/$OldDomain")) { Fail "svnasha-acs still links $OldDomain. Deploy stage d first (scripts/deploy-infra.ps1 -EmailStage d -Create)." }
if (-not ($linked -match [regex]::Escape("/domains/$NewDomain"))) { Fail "svnasha-acs does not link ${NewDomain}: nothing could send." }

$selectors = 'selector1-azurecomm-prod-net._domainkey', 'selector2-azurecomm-prod-net._domainkey'
Write-Host "Will delete the email domain $OldDomain from svnasha-email, and in the $OldDomain zone:"
foreach ($name in $selectors) { Write-Host "  CNAME $name" }
Write-Host '  TXT   _dmarc'
Write-Host 'Stays: every @ record, www, the zone.'
if (-not $Apply) { Write-Host 'Preview only. Add -Apply to delete.'; exit 0 }

if ((Read-Host "Type yes to delete the old email domain $OldDomain") -ne 'yes') { Fail 'Not deleted.' }
az communication email domain delete --domain-name $OldDomain --email-service-name svnasha-email -g $rg --subscription sub-free --yes
foreach ($name in $selectors) {
  az network dns record-set cname delete -z $OldDomain -g $dnsRg --subscription sub-paid -n $name --yes
}
az network dns record-set txt delete -z $OldDomain -g $dnsRg --subscription sub-paid -n _dmarc --yes
Write-Host 'Done. Run Tests/Scripts/check-email-domains.ps1 to confirm.' -ForegroundColor Green
