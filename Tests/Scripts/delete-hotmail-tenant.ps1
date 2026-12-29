# One-off: get the empty directory navinpaihotmail.onmicrosoft.com ready to
# delete. Microsoft has no API to delete a tenant, so the final delete is a
# click in the Entra admin center; this script checks that nothing blocks it
# and (only with -Clean) removes the enterprise apps that can block it.
#   Tests/Scripts/delete-hotmail-tenant.ps1          preview: changes nothing
#   Tests/Scripts/delete-hotmail-tenant.ps1 -Clean   asks you to type the
#       tenant's domain, then removes its enterprise apps
# Run it from the project root. It refuses to touch any other tenant.
param([switch]$Clean)

$ErrorActionPreference = 'Stop'
$domain = 'navinpaihotmail.onmicrosoft.com'
$tenantId = 'fdc3ef0f-48c4-4b95-b323-0aeee6b2a914'

function Fail($message) { Write-Host $message -ForegroundColor Red; exit 1 }

function Token($resource) {
  $t = az account get-access-token --tenant $domain --resource $resource `
    --query accessToken -o tsv 2>$null
  if ($LASTEXITCODE -ne 0 -or -not $t) {
    Fail "No token for $domain. Run: az login --tenant $domain"
  }
  $t
}
$graph = Token 'https://graph.microsoft.com'
$headers = @{ Authorization = "Bearer $graph" }
function Get-Graph($path) {
  (Invoke-RestMethod -Headers $headers `
    -Uri "https://graph.microsoft.com/v1.0/$path").value
}

$org = Get-Graph 'organization'
if ($org[0].id -ne $tenantId) {
  Fail "Signed in to $($org[0].id), not $tenantId. Nothing done."
}
Write-Host "Tenant: $($org[0].displayName) ($domain, $tenantId)" `
  -ForegroundColor Cyan

Write-Host "`n=== what is in it (nothing changes) ===" -ForegroundColor Cyan
$users = Get-Graph 'users?$select=userPrincipalName'
Write-Host "Users: $($users.userPrincipalName -join ', ')"
$apps = Get-Graph 'applications?$select=displayName'
Write-Host "App registrations: $($apps.Count) (must be 0)"
$groups = Get-Graph 'groups?$select=displayName'
Write-Host "Groups: $($groups.Count)"
$sps = @(Get-Graph 'servicePrincipals?$select=id,displayName&$top=200')
Write-Host "Enterprise apps: $($sps.Count) (Microsoft's own; some can block)"
$arm = Token 'https://management.azure.com'
$subs = (Invoke-RestMethod -Headers @{ Authorization = "Bearer $arm" } `
  -Uri 'https://management.azure.com/subscriptions?api-version=2022-12-01'
).value
Write-Host "Azure subscriptions: $($subs.Count) (must be 0)"
if ($apps.Count -gt 0 -or $subs.Count -gt 0) {
  Fail 'Something blocks the delete: remove the apps or subscriptions first.'
}

if (-not $Clean) {
  Write-Host "`nIf the portal delete is blocked by enterprise apps, run:"
  Write-Host '  Tests/Scripts/delete-hotmail-tenant.ps1 -Clean'
} else {
  $answer = Read-Host "`nType $domain to remove its $($sps.Count) enterprise apps"
  if ($answer -ne $domain) { Fail 'Nothing removed.' }
  # Microsoft's steps: remove them all, repeat until none are left (some
  # depend on others), and disable the ones that refuse, then retry.
  $left = $sps
  foreach ($pass in 1..3) {
    $still = @()
    foreach ($sp in $left) {
      $uri = "https://graph.microsoft.com/v1.0/servicePrincipals/$($sp.id)"
      try {
        Invoke-RestMethod -Method Delete -Headers $headers -Uri $uri | Out-Null
        Write-Host "Removed: $($sp.displayName)"
      } catch {
        $why = if ($_.ErrorDetails.Message) { $_.ErrorDetails.Message }
          else { $_.Exception.Message }
        Write-Host "Pass ${pass}, $($sp.displayName): $why" `
          -ForegroundColor DarkYellow
        if ($pass -ge 2) {
          try {
            Invoke-RestMethod -Method Patch -Headers $headers -Uri $uri `
              -ContentType 'application/json' `
              -Body '{"accountEnabled":false}' | Out-Null
          } catch {
            Write-Host "  disable failed: $($_.Exception.Message)" `
              -ForegroundColor DarkYellow
          }
        }
        $still += $sp
      }
    }
    $left = $still
    if ($left.Count -eq 0) { break }
  }
  if ($left.Count -gt 0) {
    Write-Host "Still there ($($left.Count)): " `
      "$($left.displayName -join ', ')" -ForegroundColor Yellow
  } else { Write-Host 'All enterprise apps removed.' -ForegroundColor Green }
}

Write-Host "`n=== the delete itself (in the browser) ===" -ForegroundColor Green
Write-Host "1. Sign in at https://entra.microsoft.com/$tenantId as the tenant's"
Write-Host '   Global Administrator.'
Write-Host '2. Entra ID, Overview, Manage tenants.'
Write-Host "3. Tick $domain and click Delete."
Write-Host '4. If it lists failed checks, fix them (or run -Clean) and retry.'
