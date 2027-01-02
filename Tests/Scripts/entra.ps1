<#
.SYNOPSIS
Entra tasks for the svnasha tenant: sign in, list domains, create the
connector client. Run from the project root.

.DESCRIPTION
Usage: Tests/Scripts/entra.ps1 <action> [options]
With no action, or an unknown one, it prints the usage and exits with 1.
Reference: docs/guides/deploy.md (NASHA_ENTRA_DOMAIN_TXT),
docs/architecture/people/people.md (the Entra login, once).

.PARAMETER Action
sign-in                  Sign in to the svnasha tenant in its own profile
                         folder (~/.azure-svnasha). Changes nothing in Azure
                         or Entra.
list-domains             Read only: the custom domains of a tenant and the
                         verification TXT of each (-Tenant, -ConfigDir).
create-connector-client  Creates the public client for Claude.ai; preview
                         unless -Apply, then a typed yes (-Scopes, -Apply).
                         Needs the svnasha admin sign-in. Safe to run again.

.PARAMETER Tenant
sign-in and list-domains: the tenant id (default the svnasha tenant).

.PARAMETER ConfigDir
sign-in and list-domains: the az profile folder (default ~/.azure-svnasha).
The navinpai tenant: -Tenant b83d5710-7367-4851-9bcc-f343b8203d15
-ConfigDir ~/.azure

.PARAMETER Scopes
create-connector-client: scopes to pre-authorize (default mcp.access).

.PARAMETER Apply
create-connector-client: make the change after a typed yes.

.EXAMPLE
Tests/Scripts/entra.ps1 sign-in
Tests/Scripts/entra.ps1 list-domains
Tests/Scripts/entra.ps1 create-connector-client
Tests/Scripts/entra.ps1 create-connector-client -Apply
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string]$Action,
    [string]$Tenant = 'e467d860-84b4-4c5f-8319-1ca3e6f20db2',
    [string]$ConfigDir = (Join-Path $HOME '.azure-svnasha'),
    [string[]]$Scopes = @('mcp.access'),
    [switch]$Apply
)

function Invoke-SignIn {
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
}

function Invoke-ListDomains {
    $ErrorActionPreference = 'Stop'
    function Fail($message) { Write-Host $message -ForegroundColor Red; exit 1 }

    $ConfigDir = $ConfigDir -replace '^~', $HOME
    if (-not (Test-Path $ConfigDir)) { Fail "No ${ConfigDir}: sign in first (Tests/Scripts/entra.ps1 sign-in for svnasha)." }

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
}

function Invoke-CreateConnectorClient {
    $ErrorActionPreference = 'Stop'

    function Fail($message) { Write-Host $message -ForegroundColor Red; exit 1 }

    $svnashaTenant = 'e467d860-84b4-4c5f-8319-1ca3e6f20db2'
    $graph = 'https://graph.microsoft.com/v1.0'
    $beta = 'https://graph.microsoft.com/beta'

    $configDir = Join-Path $HOME '.azure-svnasha'
    if (-not (Test-Path $configDir)) { Fail "No ${configDir}: sign in to svnasha first." }
    $env:AZURE_CONFIG_DIR = $configDir

    $tenant = az account show --query tenantId -o tsv 2>$null
    if ($LASTEXITCODE -ne 0) { Fail 'Not signed in to svnasha: az login --allow-no-subscriptions' }
    if ($tenant -ne $svnashaTenant) { Fail "Signed in to $tenant, not $svnashaTenant." }

    function Call($method, $url, $body) {
      if ($body) {
        $file = New-TemporaryFile
        try {
          $body | ConvertTo-Json -Compress -Depth 10 | Set-Content $file
          $out = az rest --method $method --url $url --headers 'Content-Type=application/json' --body "@$file" -o json
        } finally { Remove-Item $file -ErrorAction SilentlyContinue }
      } else {
        $out = az rest --method $method --url $url --headers 'ConsistencyLevel=eventual' -o json
      }
      if ($LASTEXITCODE -ne 0) { Fail "FAILED: $method $url" }
      if ($out) { return ($out | ConvertFrom-Json) }
    }

    $serverAppId = 'ff6af954-3f5e-4a87-939c-fe91801f7de0'
    $clientName = 'svnasha-mcp-client'
    $redirects = @(
      'https://claude.ai/api/mcp/auth_callback',
      'https://claude.com/api/mcp/auth_callback',
      'http://localhost/callback'
    )

    $server = (Call GET "$graph/applications?`$filter=appId eq '$serverAppId'" $null).value[0]
    if ($null -eq $server) { Fail 'svnasha-web not found.' }
    $scopeIds = @()
    foreach ($name in $Scopes) {
      $found = $server.api.oauth2PermissionScopes | Where-Object { $_.value -eq $name }
      if ($null -eq $found) { Fail "svnasha-web has no scope '$name'." }
      $scopeIds += $found.id
    }
    $app = @((Call GET "$graph/applications?`$filter=displayName eq '$clientName'" $null).value)[0]

    Write-Host "`nClient  : $clientName  ($(if ($app) { 'exists, client id ' + $app.appId } else { 'will be created' }))" -ForegroundColor Cyan
    Write-Host 'Type    : public client, no secret'
    Write-Host "Redirect: $($redirects -join ', ')"
    Write-Host "Scopes  : $($Scopes -join ' ') pre-authorized on svnasha-web"
    if (-not $Apply) { Write-Host "`nNothing changed. To apply: add -Apply"; exit 0 }

    $answer = Read-Host "`nType yes to create or update it"
    if ($answer -ne 'yes') { Fail 'Nothing changed.' }

    if ($null -eq $app) {
      $app = Call POST "$graph/applications" @{
        displayName = $clientName
        signInAudience = 'AzureADMyOrg'
        isFallbackPublicClient = $true
        publicClient = @{ redirectUris = $redirects }
      }
      Write-Host "created app $($app.appId)"
    } else {
      Call PATCH "$graph/applications/$($app.id)" @{
        isFallbackPublicClient = $true
        publicClient = @{ redirectUris = $redirects }
      } | Out-Null
      Write-Host 'updated app'
    }

    $sp = @((Call GET "$graph/servicePrincipals?`$filter=appId eq '$($app.appId)'" $null).value)[0]
    if ($null -eq $sp) {
      Call POST "$graph/servicePrincipals" @{ appId = $app.appId } | Out-Null
      Write-Host 'created enterprise app'
    }

    # A second request: Entra refuses to pre-authorize in the scopes' own PATCH.
    $others = @($server.api.preAuthorizedApplications | Where-Object { $_.appId -ne $app.appId })
    $entry = @{ appId = $app.appId; delegatedPermissionIds = $scopeIds }
    Call PATCH "$graph/applications/$($server.id)" @{
      api = @{ preAuthorizedApplications = @($others + $entry) }
    } | Out-Null
    Write-Host 'pre-authorized on svnasha-web'

    Write-Host "`nClient id: $($app.appId)" -ForegroundColor Green
    Write-Host 'Claude.ai: add the connector https://www.svnasha.com/api/mcp, paste this client id, leave the secret empty.'
}
$script:CommonParameters = @(
    'Verbose', 'Debug', 'ErrorAction', 'WarningAction', 'InformationAction',
    'ErrorVariable', 'WarningVariable', 'InformationVariable', 'OutVariable',
    'OutBuffer', 'PipelineVariable', 'ProgressAction')
$script:ActionParameters = @{
    'sign-in' = @('Tenant', 'ConfigDir')
    'list-domains' = @('Tenant', 'ConfigDir')
    'create-connector-client' = @('Scopes', 'Apply')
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
    Write-Host 'Usage: Tests/Scripts/entra.ps1 <action> [options]'
    Write-Host '  Actions: sign-in | list-domains | create-connector-client'
    Write-Host '  Details: Get-Help Tests/Scripts/entra.ps1 -Full'
}

if (-not $Action) { Show-Usage; exit 1 }
Assert-ActionParameters $Action $PSBoundParameters
switch ($Action) {
    'sign-in' { Invoke-SignIn }
    'list-domains' { Invoke-ListDomains }
    'create-connector-client' { Invoke-CreateConnectorClient }
    default {
        Write-Host "Unknown action '$Action'." -ForegroundColor Red
        Show-Usage
        exit 1
    }
}
