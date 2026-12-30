# Stage c of the email move (docs/guides/deploy.md 5.3a): points the function
# app's alarm email at the new sender address. Preview by default.
#   Tests/Scripts/set-alert-sender.ps1                          preview
#   Tests/Scripts/set-alert-sender.ps1 -Apply                   after "yes"
#   Tests/Scripts/set-alert-sender.ps1 -Sender donotreply@svnasha.com -Apply
# Only changes Nasha__AlertMail__Sender; every other setting stays.
param(
  [string]$Sender = 'donotreply@svnasha.com',
  [switch]$Apply
)

$ErrorActionPreference = 'Stop'
function Fail($message) { Write-Host $message -ForegroundColor Red; exit 1 }

az account show --subscription sub-free --query id -o tsv 1>$null 2>$null
if ($LASTEXITCODE -ne 0) { Fail 'Not signed in. Run: az login' }

$domain = $Sender.Split('@')[1]
$state = az communication email domain show --domain-name $domain --email-service-name svnasha-email `
  -g svnasha-rg --subscription sub-free --query "properties.verificationStates.[Domain.status,SPF.status,DKIM.status,DKIM2.status]" -o tsv
if ($LASTEXITCODE -ne 0) { Fail "$domain is not an email domain of svnasha-email." }
Write-Host "Verification of ${domain} (Domain, SPF, DKIM, DKIM2): $($state -join ' ')"
$linked = az communication show -n svnasha-acs -g svnasha-rg --subscription sub-free --query linkedDomains -o tsv
if (-not ($linked -match [regex]::Escape("/domains/$domain"))) { Fail "$domain is not linked to svnasha-acs yet (stage b)." }

$current = az functionapp config appsettings list -n svnasha-fn -g svnasha-rg --subscription sub-free `
  --query "[?name=='Nasha__AlertMail__Sender'].value" -o tsv
Write-Host "Now : $current"
Write-Host "New : $Sender"
if (-not $Apply) { Write-Host 'Preview only. Add -Apply to change it.'; exit 0 }

if ((Read-Host 'Type yes to change the sender on svnasha-fn') -ne 'yes') { Fail 'Not changed.' }
az functionapp config appsettings set -n svnasha-fn -g svnasha-rg --subscription sub-free `
  --settings "Nasha__AlertMail__Sender=$Sender" --query "[?name=='Nasha__AlertMail__Sender'].value" -o tsv
if ($LASTEXITCODE -ne 0) { Fail 'The change failed.' }
Write-Host 'Done. Send a test alarm email and check it arrives from the new address.' -ForegroundColor Green
