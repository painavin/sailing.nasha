<#
.SYNOPSIS
Email domain tasks for the alarm sender domain: check its state, verify it.
Run from the project root, signed in with az login.

.DESCRIPTION
Usage: Tests/Scripts/email.ps1 <action> [options]
With no action, or an unknown one, it prints the usage and exits with 1.
Reference: docs/guides/deploy.md (section 5.3).

.PARAMETER Action
check   Read only: the verification state of both email domains, what
        svnasha-acs links, the sender settings and the DNS records
        (-OldDomain, -NewDomain). Changes nothing.
verify  Asks Azure to re-run its DNS check of the Domain, SPF, DKIM and
        DKIM2 records of -Domain, then prints the result. It changes no
        resource. Run again until all four read Verified (DMARC can stay NotStarted).

.PARAMETER OldDomain
check: the old domain (default sailingnasha.com).

.PARAMETER NewDomain
check: the new domain (default svnasha.com).

.PARAMETER Domain
verify: the email domain (default svnasha.com).

.EXAMPLE
Tests/Scripts/email.ps1 check
Tests/Scripts/email.ps1 check -OldDomain sailingnasha.com -NewDomain svnasha.com
Tests/Scripts/email.ps1 verify
Tests/Scripts/email.ps1 verify -Domain svnasha.com
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string]$Action,
    [string]$OldDomain = 'sailingnasha.com',
    [string]$NewDomain = 'svnasha.com',
    [string]$Domain = 'svnasha.com'
)

function Invoke-Check {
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
}

function Invoke-Verify {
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
}
$script:CommonParameters = @(
    'Verbose', 'Debug', 'ErrorAction', 'WarningAction', 'InformationAction',
    'ErrorVariable', 'WarningVariable', 'InformationVariable', 'OutVariable',
    'OutBuffer', 'PipelineVariable', 'ProgressAction')
$script:ActionParameters = @{
    'check' = @('OldDomain', 'NewDomain')
    'verify' = @('Domain')
}

function Assert-ActionParameters([string]$action, $bound) {
    if (-not $script:ActionParameters.ContainsKey($action)) { return }
    foreach ($name in $bound.Keys) {
        if ($name -eq 'Action' -or $script:CommonParameters -contains $name) {
            continue
        }
        if ($script:ActionParameters[$action] -notcontains $name) {
            Write-Host "-$name does not belong to the action '$action'. Nothing was done." -ForegroundColor Red
            exit 1
        }
    }
}

function Show-Usage {
    Write-Host 'Usage: Tests/Scripts/email.ps1 <action> [options]'
    Write-Host '  Actions: check | verify'
    Write-Host '  Details: Get-Help Tests/Scripts/email.ps1 -Full'
}

if (-not $Action) { Show-Usage; exit 1 }
Assert-ActionParameters $Action $PSBoundParameters
switch ($Action) {
    'check' { Invoke-Check }
    'verify' { Invoke-Verify }
    default {
        Write-Host "Unknown action '$Action'." -ForegroundColor Red
        Show-Usage
        exit 1
    }
}
