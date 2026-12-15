#!/usr/bin/env pwsh
#Requires -Version 7
<#
.SYNOPSIS
Renames the ShoreContact app role on svnasha-web to Lookout (value "lookout", display name "Lookout"), keeping its id.

.DESCRIPTION
Design: docs/architecture/common/security.md section 1. Rewrites the app's appRoles with `az ad app update --app-roles`, changing only the value and the display
name of the one role; its id, description, allowed member types, enabled flag and every other role are copied unchanged.
Refuses if anyone (or anything) holds the role, since the rename needs no migration only while nobody has it. Deploy the
code that knows "lookout" first.

Dry run by default: prints the role before and after and changes nothing. -Apply asks you to type "yes", updates the app
registration, then reads it back. Uses the Azure CLI with the svnasha profile (AZURE_CONFIG_DIR, default
~/.azure-svnasha), set for this process only; the tenant id is read from the public OpenID Connect metadata. Nothing
secret is printed.

.PARAMETER Apply
Make the change. Without it nothing is changed.

.PARAMETER Yes
Skip the typed "yes" with -Apply.

.PARAMETER ConfigDir
The Azure CLI profile folder for the svnasha tenant. Default ~/.azure-svnasha, or NASHA_ENTRA_CONFIG_DIR.

.PARAMETER TenantId
Override the tenant id instead of reading it from the OpenID Connect metadata.

.EXAMPLE
pwsh Infra/entra/Rename-ShoreContactRole.ps1           # dry run
pwsh Infra/entra/Rename-ShoreContactRole.ps1 -Apply
#>
[CmdletBinding()]
param(
    [switch]$Apply,
    [switch]$Yes,
    [string]$ConfigDir = $(if ($env:NASHA_ENTRA_CONFIG_DIR) { $env:NASHA_ENTRA_CONFIG_DIR } else { Join-Path $HOME '.azure-svnasha' }),
    [string]$TenantId
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$appName = 'svnasha-web'
$oldValue = 'shorecontact'
$newValue = 'lookout'
$newDisplayName = 'Lookout'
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

    $apps = @(Invoke-Az ad app list --display-name $appName --output json | ConvertFrom-Json | Where-Object { $_.displayName -eq $appName })
    if ($apps.Count -ne 1) { throw "Expected exactly one app registration named $appName, found $($apps.Count)." }
    $app = $apps[0]

    $roles = @($app.appRoles)
    $matching = @($roles | Where-Object { $_.value -eq $oldValue })
    if ($matching.Count -eq 0) {
        if (@($roles | Where-Object { $_.value -eq $newValue }).Count -eq 1) { Write-Host "Already renamed: $appName has a '$newValue' role. Nothing to change."; return }
        throw "$appName has no '$oldValue' role."
    }
    if ($matching.Count -ne 1) { throw "$appName has $($matching.Count) roles valued '$oldValue'." }
    if (@($roles | Where-Object { $_.value -eq $newValue }).Count -ne 0) { throw "$appName already has a '$newValue' role as well; resolve that by hand." }
    $role = $matching[0]

    # Anyone holding the role is listed against the service principal; refuse if there is even one.
    $principals = @(Invoke-Az ad sp list --filter "appId eq '$($app.appId)'" --query '[].id' --output json | ConvertFrom-Json)
    if ($principals.Count -ne 1) { throw "Expected exactly one enterprise app for $appName, found $($principals.Count)." }
    $uri = "https://graph.microsoft.com/v1.0/servicePrincipals/$($principals[0])/appRoleAssignedTo?`$top=999"
    $holders = 0
    while ($uri) {
        $page = Invoke-Az rest --method GET --uri $uri --output json | ConvertFrom-Json
        $holders += @($page.value | Where-Object { $_.appRoleId -eq $role.id }).Count
        $uri = $page.PSObject.Properties['@odata.nextLink']?.Value
    }

    Write-Host "App registration $appName in tenant $TenantId, role id $($role.id)"
    Write-Host "  before: value '$($role.value)', display name '$($role.displayName)'"
    Write-Host "  after:  value '$newValue', display name '$newDisplayName' (description and the rest unchanged)"
    Write-Host "  people or apps holding the role: $holders"
    if ($holders -gt 0) { throw "Refusing: $holders assignment(s) hold the role. Move them first (NashaApp users)." }
    if ($role.description -match 'shore') { Write-Host "  note: the description still says: $($role.description)" }

    if (-not $Apply) {
        Write-Host 'Dry run: nothing was changed. Add -Apply to change it.'
        return
    }
    if (-not $Yes) {
        $answer = Read-Host "Type yes to rename the role on $appName"
        if ($answer -ne 'yes') { throw 'Not confirmed; nothing was changed.' }
    }

    # Every role is sent back as it was, except the one being renamed.
    $updated = foreach ($existing in $roles) {
        if ($existing.id -eq $role.id) { $existing.value = $newValue; $existing.displayName = $newDisplayName }
        $existing
    }
    $rolesFile = New-TemporaryFile
    try {
        Set-Content -LiteralPath $rolesFile -Value (ConvertTo-Json -InputObject @($updated) -Depth 10) -NoNewline
        Invoke-Az ad app update --id $app.id --app-roles "@$($rolesFile.FullName)" | Out-Null
    }
    finally {
        Remove-Item -LiteralPath $rolesFile -Force -ErrorAction SilentlyContinue
    }

    $afterRoles = @((Invoke-Az ad app show --id $app.id --output json | ConvertFrom-Json).appRoles)
    $afterRole = @($afterRoles | Where-Object { $_.id -eq $role.id })[0]
    Write-Host "  now: value '$($afterRole.value)', display name '$($afterRole.displayName)', id $($afterRole.id)"
    if ($afterRoles.Count -ne $roles.Count) { throw "The app has $($afterRoles.Count) roles now but had $($roles.Count); check it in the Entra admin center." }
}
finally {
    if ($null -eq $previousConfigDir) { Remove-Item Env:AZURE_CONFIG_DIR -ErrorAction SilentlyContinue } else { $env:AZURE_CONFIG_DIR = $previousConfigDir }
}
