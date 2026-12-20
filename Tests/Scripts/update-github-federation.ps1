# Updates the GitHub Actions sign-in (federated credential) in Azure to the CURRENT repository's immutable subject.
# Why: GitHub puts the owner and repository IDs in the OIDC subject, and a recreated repository has a new ID, so Azure no longer matched it.
# Usage (from the project root):
#   Tests/Scripts/update-github-federation.ps1            # dry run: shows the subject Azure trusts now and the one GitHub sends, changes nothing
#   Tests/Scripts/update-github-federation.ps1 -Apply     # asks you to type UPDATE, then changes ONLY that credential's subject, reads it back
# Needs: az login (your own account, sub-free) and the gh CLI signed in. The Bicep default (Infra/main.bicep githubRepository) is edited to match, so a later full deploy changes nothing.
[CmdletBinding()]
param(
    [switch]$Apply,
    [string]$Repository = 'painavin/sailing.nasha',
    [string]$Branch = 'main',
    [string]$ResourceGroup = 'svnasha-rg',
    [string]$Identity = 'svnasha-id-github',
    [string]$Subscription = 'sub-free'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$info = gh api "repos/$Repository" | ConvertFrom-Json
$wanted = "repo:$($info.owner.login)@$($info.owner.id)/$($info.name)@$($info.id):ref:refs/heads/$Branch"
$name = "github-$Branch"
$current = az identity federated-credential show --identity-name $Identity --name $name --resource-group $ResourceGroup --subscription $Subscription --query subject -o tsv
if ($LASTEXITCODE -ne 0) { throw "Could not read the federated credential $name on $Identity." }

Write-Host "Azure trusts now : $current"
Write-Host "GitHub will send : $wanted"
if ($current -eq $wanted) { Write-Host 'Already the same. Nothing to do.' -ForegroundColor Green; return }
if (-not $Apply) { Write-Host 'Dry run: nothing changed. Add -Apply to update the credential.' -ForegroundColor Yellow; return }

$answer = Read-Host 'This changes the Azure credential GitHub uses to publish the site and API. Type UPDATE to continue'
if ($answer -ne 'UPDATE') { throw 'Not confirmed. Nothing was changed.' }
az identity federated-credential update --identity-name $Identity --name $name --resource-group $ResourceGroup --subscription $Subscription --subject $wanted --output none
if ($LASTEXITCODE -ne 0) { throw 'The update failed. Nothing else was changed.' }
$after = az identity federated-credential show --identity-name $Identity --name $name --resource-group $ResourceGroup --subscription $Subscription --query subject -o tsv
Write-Host "Azure trusts now : $after" -ForegroundColor Green
if ($after -ne $wanted) { throw 'The credential does not read back as expected.' }
Write-Host 'Done. Tell Claude to re-run the failed publish jobs.' -ForegroundColor Green
