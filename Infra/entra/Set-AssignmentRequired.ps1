#!/usr/bin/env pwsh
#Requires -Version 7
<#
.SYNOPSIS
Turns "assignment required" off (or back on) for the svnasha-web enterprise app, so a signed-in person with no role becomes a Guest.

.DESCRIPTION
Design: docs/architecture/people/people.md section 5. With assignment required ON, Entra refuses anyone without a role (AADSTS50105) before the site sees
them. With it OFF, they reach the site as a Guest: signed in, with the public's rights. DEPLOY THE GUEST CODE FIRST
(docs/architecture/people/people.md section 4); until it is live, a role-less person would be signed in with no Guest handling.

Dry run by default: prints the setting before and what it would become, and changes nothing. -Apply asks you to type
"yes", changes the setting on the service principal of svnasha-web, then reads it back and prints the before and after.
Uses the Azure CLI with the svnasha profile (AZURE_CONFIG_DIR, default ~/.azure-svnasha), set for this process only. The
tenant id is read from the public OpenID Connect metadata of the sign-in domain; nothing secret is written to disk or
printed. Never touches Azure subscriptions; only the svnasha tenant.

.PARAMETER Apply
Make the change. Without it nothing is changed.

.PARAMETER Required
Set the value to $true instead of $false (the way back). Default: turn assignment required off.

.PARAMETER Yes
Skip the typed "yes" with -Apply.

.PARAMETER ConfigDir
The Azure CLI profile folder for the svnasha tenant. Default ~/.azure-svnasha, or NASHA_ENTRA_CONFIG_DIR.

.PARAMETER TenantId
Override the tenant id instead of reading it from the OpenID Connect metadata.

.EXAMPLE
pwsh Infra/entra/Set-AssignmentRequired.ps1            # dry run
pwsh Infra/entra/Set-AssignmentRequired.ps1 -Apply     # after the Guest code is deployed
#>
[CmdletBinding()]
param(
    [switch]$Apply,
    [switch]$Required,
    [switch]$Yes,
    [string]$ConfigDir = $(if ($env:NASHA_ENTRA_CONFIG_DIR) { $env:NASHA_ENTRA_CONFIG_DIR } else { Join-Path $HOME '.azure-svnasha' }),
    [string]$TenantId
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$appName = 'svnasha-web'
$metadataUrl = 'https://svnasha.ciamlogin.com/svnasha.onmicrosoft.com/v2.0/.well-known/openid-configuration'

function Invoke-Az {
    # Runs az, fails loudly with its own message, and returns the text it printed.
    $output = & az @args 2>&1
    if ($LASTEXITCODE -ne 0) { throw "az $($args -join ' ') failed: $output" }
    return ($output | Out-String)
}

$previousConfigDir = $env:AZURE_CONFIG_DIR
try {
    $env:AZURE_CONFIG_DIR = (Resolve-Path -LiteralPath $ConfigDir).Path

    if (-not $TenantId) {
        $metadata = Invoke-RestMethod -Uri $metadataUrl -TimeoutSec 30
        if ($metadata.issuer -notmatch '^https://[^/]+/(?<tid>[0-9a-fA-F-]{36})/') { throw "Could not read the tenant id from $metadataUrl." }
        $TenantId = $Matches['tid']
    }

    $account = Invoke-Az account show --output json | ConvertFrom-Json
    if ($account.tenantId -ne $TenantId) {
        throw "The $ConfigDir profile is signed in to a different tenant. Run: AZURE_CONFIG_DIR=$ConfigDir az login --allow-no-subscriptions --tenant <svnasha tenant id>"
    }

    $apps = @(Invoke-Az ad app list --display-name $appName --query '[].{id:id,appId:appId,displayName:displayName}' --output json | ConvertFrom-Json | Where-Object { $_.displayName -eq $appName })
    if ($apps.Count -ne 1) { throw "Expected exactly one app registration named $appName, found $($apps.Count)." }

    $principals = @(Invoke-Az ad sp list --filter "appId eq '$($apps[0].appId)'" --query '[].{id:id,required:appRoleAssignmentRequired}' --output json | ConvertFrom-Json)
    if ($principals.Count -ne 1) { throw "Expected exactly one enterprise app (service principal) for $appName, found $($principals.Count)." }

    $principal = $principals[0]
    $target = [bool]$Required
    Write-Host "Enterprise app $appName in tenant $TenantId"
    Write-Host "  assignment required, before: $($principal.required)"
    Write-Host "  assignment required, wanted: $target"

    if ([bool]$principal.required -eq $target) {
        Write-Host 'Nothing to change.'
        return
    }
    if (-not $Apply) {
        Write-Host 'Dry run: nothing was changed. Add -Apply to change it (deploy the Guest code first).'
        return
    }
    if (-not $Yes) {
        $answer = Read-Host "Type yes to set assignment required to $target on $appName"
        if ($answer -ne 'yes') { throw 'Not confirmed; nothing was changed.' }
    }

    $bodyFile = New-TemporaryFile
    try {
        Set-Content -LiteralPath $bodyFile -Value (@{ appRoleAssignmentRequired = $target } | ConvertTo-Json -Compress) -NoNewline
        Invoke-Az rest --method PATCH --uri "https://graph.microsoft.com/v1.0/servicePrincipals/$($principal.id)" --headers 'Content-Type=application/json' --body "@$($bodyFile.FullName)" | Out-Null
    }
    finally {
        Remove-Item -LiteralPath $bodyFile -Force -ErrorAction SilentlyContinue
    }

    $after = Invoke-Az ad sp show --id $principal.id --query appRoleAssignmentRequired --output tsv
    Write-Host "  assignment required, after:  $($after.Trim())"
}
finally {
    if ($null -eq $previousConfigDir) { Remove-Item Env:AZURE_CONFIG_DIR -ErrorAction SilentlyContinue } else { $env:AZURE_CONFIG_DIR = $previousConfigDir }
}
