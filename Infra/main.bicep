// SV Nasha infrastructure entry point (subscription scope, deployed into sub-free).
// Names follow decision #29: svnasha-<type>; a non-prod environment adds a suffix (decision #26).
targetScope = 'subscription'

@description('prod gives the exact names; any other value suffixes them, so a test copy can be added later.')
param environment string = 'prod'

param location string = 'eastus2'

@description('Static Web Apps plan. Free hosts the static site; Standard is needed once svnasha-fn is linked (Phase 0c).')
@allowed(['Free', 'Standard'])
param swaSku string = 'Free'

@description('Subscription and resource group holding the sailingnasha.com DNS zone (sub-paid).')
param dnsSubscriptionId string
param dnsResourceGroup string = 'rg-sub-paid'
param dnsZoneName string = 'sailingnasha.com'

// GitHub's OIDC subject carries immutable IDs (owner@id/repo@id), so a renamed or recreated repo can't inherit trust.
@description('GitHub repository allowed to publish, as owner@ownerId/name@repoId (gh api repos/<owner>/<name>).')
param githubRepository string = 'painavin@18041711/sailing.nasha@1486463148'

var suffix = environment == 'prod' ? '' : '-${environment}'
var tags = { env: environment, project: 'svnasha' }

resource rg 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: 'svnasha-rg${suffix}'
  location: location
  tags: tags
}

module site 'modules/staticSite.bicep' = {
  name: 'site'
  scope: rg
  params: {
    name: 'svnasha-swa${suffix}'
    location: location
    sku: swaSku
    tags: tags
  }
}

// Production only: the test copy never owns www.
module wwwRecord 'modules/dnsCname.bicep' = if (environment == 'prod') {
  name: 'dns-www'
  scope: resourceGroup(dnsSubscriptionId, dnsResourceGroup)
  params: {
    zoneName: dnsZoneName
    recordName: 'www'
    target: site.outputs.defaultHostname
  }
}

// The CNAME must exist before Static Web Apps can validate the domain.
module wwwDomain 'modules/staticSiteDomain.bicep' = if (environment == 'prod') {
  name: 'site-domain-www'
  scope: rg
  dependsOn: [wwwRecord]
  params: {
    siteName: site.outputs.name
    domainName: 'www.${dnsZoneName}'
  }
}

module githubIdentity 'modules/githubIdentity.bicep' = {
  name: 'github-identity'
  scope: rg
  params: {
    name: 'svnasha-id-github${suffix}'
    location: location
    tags: tags
    repository: githubRepository
    siteName: site.outputs.name
  }
}

output siteName string = site.outputs.name
output githubClientId string = githubIdentity.outputs.clientId
output defaultHostname string = site.outputs.defaultHostname
