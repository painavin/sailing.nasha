// SV Nasha infrastructure entry point (subscription scope, deployed into
// sub-free). Names follow docs/architecture/tech-stack.md section 6:
// svnasha-<type>; a non-prod environment adds a suffix
// (docs/architecture/boat/vessels.md section 3).
targetScope = 'subscription'

@description('prod gives the exact names; any other value suffixes them, so a test copy can be added later.')
param environment string = 'prod'

param location string = 'eastus2'

@description('Static Web Apps plan. Standard is needed to link svnasha-fn as the /api backend.')
@allowed(['Free', 'Standard'])
param swaSku string = 'Standard'

@description('Subscription and resource group holding the DNS zones (sub-paid); dnsZoneName is the name that also serves the site.')
param dnsSubscriptionId string
param dnsResourceGroup string = 'rg-sub-paid'
param dnsZoneName string = 'sailingnasha.com'

// GitHub's OIDC subject carries immutable IDs (owner@id/repo@id), so a renamed
// or recreated repo can't inherit trust.
@description('GitHub repository allowed to publish, as owner@ownerId/name@repoId (gh api repos/<owner>/<name>).')
param githubRepository string = 'painavin@18041711/sailing.nasha@1495111412'

@description('Where svnasha-alerts sends email. Read from NASHA_ALERT_EMAIL by the bicepparam file; never commit it. Empty skips the alerts and the budget.')
@secure()
param alertEmail string = ''

// Boat sign-in (docs/architecture/boat/boat-checkin.md section 2): outputs of
// Infra/entra/boatIdentity.bicep. Empty leaves svnasha-fn refusing every boat.
@description('Entra tenant the boat tokens come from; empty until the boat registrations exist.')
param boatTenantId string = ''

@description('Client ID of the svnasha-api registration: a v2 token\'s audience.')
param boatApiClientId string = ''

@description('Client IDs of the device registrations allowed to check in; removing one revokes that device.')
param boatDeviceClientIds array = []

// AI assistant connector (docs/architecture/common/mcp-connector.md section 3):
// the svnasha tenant and its svnasha-web server app. Empty leaves svnasha-fn refusing
// every connector call.
@description('Entra tenant (svnasha) the connector tokens come from; empty until the connector is switched on.')
param mcpTenantId string = ''

@description('Client ID of the svnasha-web registration (the connector server app).')
param mcpAudience string = ''

@description('Public origin of the site the connector is reached through, such as https://www.svnasha.com.')
param mcpPublicBaseUrl string = ''

@description('Host of the issuer and signing keys, of the form https://<tenant id>.ciamlogin.com/.')
param mcpInstance string = ''

@description('Host clients sign in on, such as https://svnasha.ciamlogin.com/; empty means mcpInstance.')
param mcpAuthorizationInstance string = ''

@description('Comma separated client IDs allowed to call the connector; empty allows any client.')
param mcpAllowedClients string = ''

@description('Off if Cost Management budgets turn out not to be available on this subscription offer.')
param deployBudget bool = true

@description('Monthly budget in USD: the Visual Studio credit.')
param budgetAmount int = 150

@description('Budget start: the first of the current month. Azure requires the first of a month within the current period.')
param budgetStartDate string = utcNow('yyyy-MM-01')

var isProd = environment == 'prod'
var suffix = isProd ? '' : '-${environment}'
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
module wwwRecord 'modules/dnsCname.bicep' = if (isProd) {
  name: 'dns-www'
  scope: resourceGroup(dnsSubscriptionId, dnsResourceGroup)
  params: {
    zoneName: dnsZoneName
    recordName: 'www'
    target: site.outputs.defaultHostname
  }
}

// The CNAME must exist before Static Web Apps can validate the domain.
module wwwDomain 'modules/staticSiteDomain.bicep' = if (isProd) {
  name: 'site-domain-www'
  scope: rg
  dependsOn: [wwwRecord]
  params: {
    siteName: site.outputs.name
    domainName: 'www.${dnsZoneName}'
  }
}

// Storage names can't have hyphens, so the suffix loses its hyphen there.
@description('True once the audit container\'s immutability policy is locked (docs/architecture/common/storage.md section 2); deploys then leave it alone.')
param auditPolicyLocked bool = false

@description('Entra object id of the Owner, from NASHA_OWNER_OBJECT_ID by the bicepparam file; never commit it. Empty creates no Owner data roles.')
param ownerPrincipalId string = ''

@description('Also let a browser on http://localhost:7180 reach the blob account (CORS). Only for a test account; never in production.')
param allowLocalhostMediaCors bool = false

@description('Blob egress (GB per day, whole storage account) that raises the egress alert; docs/architecture/mapping/basemap-and-places.md owns the reason.')
param egressAlertGb int = 20

module storage 'modules/storage.bicep' = {
  name: 'storage'
  scope: rg
  params: {
    name: 'svnashastorage${replace(suffix, '-', '')}'
    location: location
    tags: tags
    auditPolicyLocked: auditPolicyLocked
    ownerPrincipalId: ownerPrincipalId
    mediaCorsOrigins: concat(
      ['https://www.${dnsZoneName}', 'https://${dnsZoneName}'],
      extraDomainLive ? ['https://www.${extraDomainName}', 'https://${extraDomainName}'] : []
    )
    allowLocalhostCors: allowLocalhostMediaCors
    actionGroupId: alerts.?outputs.id ?? ''
    egressAlertName: 'svnasha-egress-alert${suffix}'
    egressAlertGb: egressAlertGb
  }
}

module monitoring 'modules/monitoring.bicep' = {
  name: 'monitoring'
  scope: rg
  params: {
    logName: 'svnasha-log${suffix}'
    appInsightsName: 'svnasha-appi${suffix}'
    location: location
    tags: tags
  }
}

// A processing request that failed three times: the alert needs svnasha-alerts,
// so it is skipped when no alert address is set.
module processPoisonAlert 'modules/processPoisonAlert.bicep' = if (!empty(alertEmail)) {
  name: 'process-poison-alert'
  scope: rg
  params: {
    name: 'svnasha-process-poison-alert${suffix}'
    location: location
    tags: tags
    appInsightsName: monitoring.outputs.appInsightsName
    actionGroupId: alerts.?outputs.id ?? ''
  }
}

module keyVault 'modules/keyVault.bicep' = {
  name: 'key-vault'
  scope: rg
  params: {
    name: 'svnasha-kv${suffix}'
    location: location
    tags: tags
  }
}

module functionApp 'modules/functionApp.bicep' = {
  name: 'function-app'
  scope: rg
  params: {
    planName: 'svnasha-plan${suffix}'
    name: 'svnasha-fn${suffix}'
    location: location
    tags: tags
    deploymentContainerUrl: storage.outputs.deploymentContainerUrl
    storageAccountName: storage.outputs.name
    appInsightsConnectionString: monitoring.outputs.connectionString
    nashaEnvironment: isProd ? 'Prod' : 'Test'
    // Empty if deployCosmos is off, and then svnasha-fn refuses to start
    // (StorageOptions): never a silent fallback.
    cosmosEndpoint: cosmos.?outputs.endpoint ?? ''
    blobEndpoint: storage.outputs.blobEndpoint
    queueEndpoint: storage.outputs.queueEndpoint
    keyVaultName: keyVault.outputs.name
    logAnalyticsWorkspaceId: monitoring.outputs.workspaceId
    boatTenantId: boatTenantId
    boatApiClientId: boatApiClientId
    boatDeviceClientIds: boatDeviceClientIds
    mcpTenantId: mcpTenantId
    mcpAudience: mcpAudience
    mcpPublicBaseUrl: mcpPublicBaseUrl
    mcpInstance: mcpInstance
    mcpAuthorizationInstance: mcpAuthorizationInstance
    mcpAllowedClients: mcpAllowedClients
    // Empty without the email module; built from names, since this module
    // comes first (see the alert mail block near emailDomainName).
    alertMailAcsEndpoint: deployPhase2 ? emailEndpointExpected : ''
    alertMailSender: deployPhase2 ? emailSenderExpected : ''
  }
}

module functionAppRoles 'modules/functionAppRoles.bicep' = {
  name: 'function-app-roles'
  scope: rg
  params: {
    principalId: functionApp.outputs.principalId
    storageAccountName: storage.outputs.name
    keyVaultName: keyVault.outputs.name
    appInsightsName: monitoring.outputs.appInsightsName
    logAnalyticsName: monitoring.outputs.workspaceName
  }
}

module siteBackend 'modules/staticSiteBackend.bicep' = {
  name: 'site-backend'
  scope: rg
  params: {
    siteName: site.outputs.name
    backendResourceId: functionApp.outputs.id
    backendRegion: location
  }
}

// ---- Apex domain (sailingnasha.com) ----
// Two stages, because the domain's PUT waits for validation and the token it
// needs only exists once that PUT has started:
// 1) deploy with the token empty (--no-wait) to register the domain; 2)
//    redeploy with the token read from `az staticwebapp hostname show`.
@description('Static Web Apps TXT validation token for the apex, empty until stage 1 has registered the domain. Public (it is published in DNS).')
param apexValidationToken string = ''

@description('Stage 1 of the apex: register sailingnasha.com on the static web app. Run as its own deployment (it waits for validation).')
param registerApex bool = false

@description('Entra domain verification TXT value (MS=ms...) for sailingnasha.com, from NASHA_ENTRA_DOMAIN_TXT by the bicepparam file. Empty adds nothing. Removing it un-verifies the domain.')
param entraDomainTxt string = ''

var apexLive = environment == 'prod' && !empty(apexValidationToken)

// The zone's single @ TXT record set; every apex TXT value joins this list.
var apexTxtValues = concat(
  apexLive ? [apexValidationToken] : [],
  environment == 'prod' && !empty(entraDomainTxt) ? [entraDomainTxt] : [],
  // The legacy email domain's verification value and SPF, until stage d of
  // docs/guides/deploy.md section 5.3a drops them.
  deployPhase2 ? (email.?outputs.legacyApexTxtValues ?? []) : []
)

module apexDomain 'modules/staticSiteApexDomain.bicep' = if (environment == 'prod' && registerApex && empty(apexValidationToken)) {
  name: 'site-domain-apex'
  scope: rg
  params: {
    siteName: site.outputs.name
    domainName: dnsZoneName
  }
}

// The condition must be known before deployment starts, so it can't test
// apexTxtValues itself.
module apexTxt 'modules/dnsApexTxt.bicep' = if (environment == 'prod' && (apexLive || deployPhase2 || !empty(entraDomainTxt))) {
  name: 'dns-apex-txt'
  scope: resourceGroup(dnsSubscriptionId, dnsResourceGroup)
  params: {
    zoneName: dnsZoneName
    values: apexTxtValues
  }
}

// Route the apex only once its token is published, so it never points at the
// site unvalidated.
module apexAlias 'modules/dnsApexAlias.bicep' = if (apexLive) {
  name: 'dns-apex-a'
  scope: resourceGroup(dnsSubscriptionId, dnsResourceGroup)
  params: {
    zoneName: dnsZoneName
    targetResourceId: resourceId(subscription().subscriptionId, rg.name, 'Microsoft.Web/staticSites', site.outputs.name)
  }
}

output apexStage string = environment != 'prod' ? 'none' : (apexLive ? 'live' : 'register')
// ---- end apex ----

// ---- Second domain (docs/architecture/site/domain-and-email.md section 1):
// the same site and API on another domain, no redirect ---- Same modules as
// sailingnasha.com, in the second domain's own Azure DNS zone (same
// subscription and group as the first). Stages (deploy.md §5.4a): 1) set
// extraDomainName (www CNAME, www domain, CORS); 2) registerExtraApex=true
// --no-wait;
// 3) read the new token and set extraApexValidationToken; 4) deploy normally
//    (TXT and apex A record).
@description('The site\'s own domain (svnasha.com), served by the same static web app as dnsZoneName, and the email domain. Its DNS zone is in dnsResourceGroup. Production email needs it set.')
param extraDomainName string = 'svnasha.com'

@description('Static Web Apps TXT validation token of the second apex: its own, not the first apex\'s. Empty until stage 2 has registered the domain. Public (it is published in DNS).')
param extraApexValidationToken string = ''

@description('Stage 2 of the second domain: register its apex on the static web app. Run as its own deployment (it waits for validation).')
param registerExtraApex bool = false

var extraDomainLive = isProd && !empty(extraDomainName)
var extraApexLive = extraDomainLive && !empty(extraApexValidationToken)

module extraWwwRecord 'modules/dnsCname.bicep' = if (extraDomainLive) {
  name: 'dns-www-extra'
  scope: resourceGroup(dnsSubscriptionId, dnsResourceGroup)
  params: {
    zoneName: extraDomainName
    recordName: 'www'
    target: site.outputs.defaultHostname
  }
}

module extraWwwDomain 'modules/staticSiteDomain.bicep' = if (extraDomainLive) {
  name: 'site-domain-www-extra'
  scope: rg
  dependsOn: [extraWwwRecord]
  params: {
    siteName: site.outputs.name
    domainName: 'www.${extraDomainName}'
  }
}

module extraApexDomain 'modules/staticSiteApexDomain.bicep' = if (extraDomainLive && registerExtraApex && empty(extraApexValidationToken)) {
  name: 'site-domain-apex-extra'
  scope: rg
  params: {
    siteName: site.outputs.name
    domainName: extraDomainName
  }
}

@description('Other apex TXT values this zone must keep (such as an Entra MS=ms... value), since the apex TXT is one record set. Check it first: Tests/Scripts/check-email-domains.ps1.')
param extraApexOtherTxtValues array = []

// The zone's single @ TXT record set: the site's token, the email domain's
// verification value and SPF, and anything listed above.
var extraApexTxtValues = concat(
  extraApexLive ? [extraApexValidationToken] : [],
  deployPhase2 ? (email.?outputs.apexTxtValues ?? []) : [],
  extraApexOtherTxtValues
)

module extraApexTxt 'modules/dnsApexTxt.bicep' = if (extraApexLive || (deployPhase2 && extraDomainLive)) {
  name: 'dns-apex-txt-extra'
  scope: resourceGroup(dnsSubscriptionId, dnsResourceGroup)
  params: {
    zoneName: extraDomainName
    values: extraApexTxtValues
  }
}

module extraApexAlias 'modules/dnsApexAlias.bicep' = if (extraApexLive) {
  name: 'dns-apex-a-extra'
  scope: resourceGroup(dnsSubscriptionId, dnsResourceGroup)
  params: {
    zoneName: extraDomainName
    targetResourceId: resourceId(subscription().subscriptionId, rg.name, 'Microsoft.Web/staticSites', site.outputs.name)
  }
}

output extraDomainStage string = !extraDomainLive ? 'none' : (extraApexLive ? 'live' : 'register')
// ---- end second domain ----

module githubIdentity 'modules/githubIdentity.bicep' = {
  name: 'github-identity'
  scope: rg
  params: {
    name: 'svnasha-id-github${suffix}'
    location: location
    tags: tags
    repository: githubRepository
    siteName: site.outputs.name
    functionAppName: functionApp.outputs.name
  }
}

module alerts 'modules/actionGroup.bicep' = if (!empty(alertEmail)) {
  name: 'alerts'
  scope: rg
  params: {
    name: 'svnasha-alerts${suffix}'
    tags: tags
    alertEmail: alertEmail
  }
}

@description('The outside health check (docs/architecture/common/observability.md section 6). Deferred: off until Navin decides, as the last item.')
param deployAvailabilityTest bool = false

// Production only: it tests www, which only production owns. Location ids and
// the threshold: docs/architecture/common/observability.md section 6.
module availability 'modules/availabilityTest.bicep' = if (isProd && deployAvailabilityTest) {
  name: 'availability-test'
  scope: rg
  params: {
    name: 'svnasha-webtest'
    location: location
    tags: tags
    appInsightsName: monitoring.outputs.appInsightsName
    url: 'https://www.${dnsZoneName}/api/health'
    testLocations: ['us-va-ash-azr', 'us-tx-sn1-azr', 'us-ca-sjc-azr']
    alertEnabled: !empty(alertEmail)
    actionGroupId: alerts.?outputs.id ?? ''
  }
}

// Production only: the budget covers the whole subscription, so a test copy
// would just duplicate it.
module budget 'modules/budget.bicep' = if (isProd && deployBudget && !empty(alertEmail)) {
  name: 'budget'
  params: {
    name: 'svnasha-budget'
    amount: budgetAmount
    startDate: budgetStartDate
    actionGroupId: alerts.?outputs.id ?? ''
  }
}

output siteName string = site.outputs.name
output githubClientId string = githubIdentity.outputs.clientId
output defaultHostname string = site.outputs.defaultHostname
output functionAppName string = functionApp.outputs.name
output functionAppHostname string = functionApp.outputs.defaultHostname


// ---- Phase 2 ----
// Cosmos DB, the blob Event Grid topic and email (tech-stack §5–§6). Storage
// and the function app come from the Phase 0c block.

@description('Create svnasha-cosmos (approved 2026-12-07, continuous 7-day backup).')
param deployCosmos bool = true

@description('Create the email resources (svnasha-acs, svnasha-email, their DNS records); approved 2026-12-07.')
param deployPhase2 bool = true

@description('Create svnasha-evgt. Needs svnashastorage to exist first.')
param deployEventGrid bool = true

@description('Grant svnasha-fn\'s system identity Cosmos data access and email sending. Needs svnasha-fn to exist first.')
param grantFunctionApp bool = true

@description('True once svnasha-email\'s domain exists, so deploys read it instead of re-applying it (re-applying resets its verification).')
param emailDomainExists bool = true

@description('Second email deployment: true once the domain\'s Domain, SPF, DKIM and DKIM2 verifications all pass.')
param emailDomainVerified bool = true

// The sender moves from the old email domain to the new one in stages
// (docs/guides/deploy.md section 5.3a); empty and true are the finished state.
@description('Email domain being retired, which must exist: it stays linked and keeps its apex TXT values while set. Empty once stage d is done.')
param legacyEmailDomainName string = ''

@description('Stage c: true once senderAddress is the new domain\'s.')
param emailSenderOnNewDomain bool = true

@description('Start at none and tighten once reports show only ACS sends as the domain.')
@allowed(['none', 'quarantine', 'reject'])
param dmarcPolicy string = 'none'

@description('DMARC aggregate-report mailbox, from NASHA_DMARC_RUA; empty leaves rua out.')
param dmarcReportAddress string = ''

var storageAccountName = 'svnashastorage${environment == 'prod' ? '' : environment}'
var functionAppName = 'svnasha-fn${suffix}'

// A test environment would send from a subdomain, so it never contends for the
// production domain.
var emailDomainName = environment == 'prod' ? extraDomainName : '${environment}.${extraDomainName}'

// The function app's alarm email settings. The function app module is built
// before the email module, so these repeat its endpoint and senderAddress
// from the same inputs; the emailEndpoint and emailSenderAddress outputs show
// the real ones to compare after a deploy.
var emailSenderUsername = 'alert'
var emailSenderDomainName = emailSenderOnNewDomain || empty(legacyEmailDomainName)
  ? emailDomainName
  : legacyEmailDomainName
var emailSenderExpected = '${emailSenderUsername}@${emailSenderDomainName}'
var emailEndpointExpected = 'https://svnasha-acs${suffix}.unitedstates.communication.azure.com'

module cosmos 'modules/cosmos.bicep' = if (deployCosmos) {
  name: 'cosmos'
  scope: rg
  params: {
    name: 'svnasha-cosmos${suffix}'
    location: location
    tags: tags
    isProd: environment == 'prod'
    functionAppName: grantFunctionApp ? functionAppName : ''
    ownerPrincipalId: ownerPrincipalId
  }
}

module blobEvents 'modules/eventGridTopic.bicep' = if (deployPhase2 && deployEventGrid) {
  name: 'blob-events'
  scope: rg
  params: {
    name: 'svnasha-evgt${suffix}'
    location: location
    tags: tags
    storageAccountName: storageAccountName
  }
}

module email 'modules/email.bicep' = if (deployPhase2) {
  name: 'email'
  scope: rg
  params: {
    emailServiceName: 'svnasha-email${suffix}'
    communicationServiceName: 'svnasha-acs${suffix}'
    domainName: emailDomainName
    tags: tags
    domainVerified: emailDomainVerified
    domainExists: emailDomainExists
    legacyDomainName: legacyEmailDomainName
    senderOnDomain: emailSenderOnNewDomain
    senderUsername: emailSenderUsername
    functionAppName: grantFunctionApp ? functionAppName : ''
  }
}

// Production only, like www, in the email domain's own zone. The apex `@` TXT
// is not written here: extraApexTxt takes email.outputs.apexTxtValues.
module emailDns 'modules/emailDns.bicep' = if (deployPhase2 && extraDomainLive) {
  name: 'dns-email'
  scope: resourceGroup(dnsSubscriptionId, dnsResourceGroup)
  params: {
    zoneName: extraDomainName
    dkim: email!.outputs.dkim
    dkim2: email!.outputs.dkim2
    dmarcPolicy: dmarcPolicy
    dmarcReportAddress: dmarcReportAddress
  }
}

output cosmosEndpoint string = cosmos.?outputs.endpoint ?? ''
output cosmosDatabaseName string = cosmos.?outputs.databaseName ?? ''
output emailEndpoint string = email.?outputs.endpoint ?? ''
output emailSenderAddress string = email.?outputs.senderAddress ?? ''
output apexTxtValues array = apexTxtValues
output emailApexTxtValues array = extraApexTxtValues
// ---- end Phase 2 ----
