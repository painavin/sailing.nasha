# Read-only: prints the verification state of both email domains, what
# svnasha-acs links, the sender setting, and the DNS records involved
# (docs/guides/deploy.md 5.3a). Changes nothing.
#   Tests/Scripts/check-email-domains.ps1
#   Tests/Scripts/check-email-domains.ps1 -OldDomain sailingnasha.com -NewDomain svnasha.com
param(
  [string]$OldDomain = 'sailingnasha.com',
  [string]$NewDomain = 'svnasha.com'
)

$ErrorActionPreference = 'Continue'
$rg = 'svnasha-rg'
$dnsRg = 'rg-sub-paid'

function Section($title) { Write-Host "`n=== $title ===" -ForegroundColor Cyan }

az account show --subscription sub-free --query id -o tsv 1>$null 2>$null
if ($LASTEXITCODE -ne 0) { Write-Host 'Not signed in. Run: az login' -ForegroundColor Red; exit 1 }

foreach ($domain in @($NewDomain, $OldDomain)) {
  Section "Email domain $domain (verification states)"
  az communication email domain show --domain-name $domain `
    --email-service-name svnasha-email -g $rg --subscription sub-free `
    --query "{provisioning:provisioningState,verification:verificationStates}" -o jsonc
  if ($LASTEXITCODE -ne 0) { Write-Host "  not found (not created yet, or already removed)" -ForegroundColor Yellow }
  Write-Host "Senders on $domain :"
  az communication email domain sender-username list --domain-name $domain `
    --email-service-name svnasha-email -g $rg --subscription sub-free `
    --query "[].{username:username,name:name}" -o table 2>$null
}

Section 'Domains linked to svnasha-acs'
az communication show -n svnasha-acs -g $rg --subscription sub-free --query linkedDomains -o tsv

Section 'Alarm email settings on svnasha-fn (Nasha__AlertMail__*, set by Bicep)'
foreach ($setting in 'Nasha__AlertMail__Sender', 'Nasha__AlertMail__AcsEndpoint') {
  $value = az functionapp config appsettings list -n svnasha-fn -g $rg --subscription sub-free `
    --query "[?name=='$setting'].value" -o tsv
  if ($value) { Write-Host "$setting = $value" } else { Write-Host "$setting is NOT SET" -ForegroundColor Yellow }
}

foreach ($zone in @($NewDomain, $OldDomain)) {
  Section "DNS in $zone (sub-paid): apex TXT"
  az network dns record-set txt show -z $zone -g $dnsRg --subscription sub-paid -n '@' `
    --query "TXTRecords[].value[]" -o tsv
  Section "DNS in $zone : DKIM, DKIM2 and DMARC"
  foreach ($name in 'selector1-azurecomm-prod-net._domainkey', 'selector2-azurecomm-prod-net._domainkey') {
    Write-Host "$name -> $(az network dns record-set cname show -z $zone -g $dnsRg --subscription sub-paid -n $name --query CNAMERecord.cname -o tsv 2>$null)"
  }
  Write-Host "_dmarc -> $(az network dns record-set txt show -z $zone -g $dnsRg --subscription sub-paid -n _dmarc --query 'TXTRecords[].value[]' -o tsv 2>$null)"
  Section "DNS in $zone : every record set"
  az network dns record-set list -z $zone -g $dnsRg --subscription sub-paid `
    --query "[].{name:name,type:type}" -o table
}
