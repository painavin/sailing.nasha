// The Flex Consumption plan (svnasha-plan) and the Functions app (svnasha-fn),
// .NET isolated. Everything authenticates with the app's system identity: no
// storage keys, no publishing passwords.
param planName string
param name string
param location string
param tags object
param deploymentContainerUrl string
param storageAccountName string
param appInsightsConnectionString string
@allowed(['Test', 'Prod'])
param nashaEnvironment string
param runtimeVersion string = '11.0'

// Storage endpoints for StorageOptions
// (Libs/NashaLib/Common/Storage/StorageOptions.cs). Names, not secrets: access
// is by managed identity.
param cosmosEndpoint string
param blobEndpoint string
param queueEndpoint string

// The Key Vault that holds the Pushover token (SecretStoreOptions,
// Nasha__SecretStore__VaultName). A name, not a secret.
param keyVaultName string

// The Log Analytics workspace behind Application Insights (VisitsOptions,
// Nasha__Visits__WorkspaceId): its id, not a secret.
param logAnalyticsWorkspaceId string

// Boat sign-in (docs/architecture/boat/boat-checkin.md section 2): IDs, not
// secrets. An empty tenant adds no settings, so every boat is refused.
param boatTenantId string = ''
param boatApiClientId string = ''
param boatDeviceClientIds array = []

var boatSettings = empty(boatTenantId) ? [] : concat(
  [
    { name: 'Nasha__Boat__TenantId', value: boatTenantId }
    { name: 'Nasha__Boat__Audience', value: boatApiClientId }
  ],
  map(range(0, length(boatDeviceClientIds)), clientIdx => {
    name: 'Nasha__Boat__AllowedClientIds__${clientIdx}'
    value: boatDeviceClientIds[clientIdx]
  })
)

// AI assistant connector (docs/architecture/common/mcp-connector.md section 3):
// IDs, not secrets. An empty tenant adds no settings, so every call is refused.
param mcpTenantId string = ''
param mcpAudience string = ''
param mcpPublicBaseUrl string = ''
param mcpInstance string = ''
param mcpAuthorizationInstance string = ''
param mcpAllowedClients string = ''

var mcpSettings = empty(mcpTenantId) ? [] : [
  { name: 'Nasha__Mcp__TenantId', value: mcpTenantId }
  { name: 'Nasha__Mcp__Audience', value: mcpAudience }
  { name: 'Nasha__Mcp__PublicBaseUrl', value: mcpPublicBaseUrl }
  { name: 'Nasha__Mcp__Instance', value: mcpInstance }
  { name: 'Nasha__Mcp__AuthorizationInstance', value: mcpAuthorizationInstance }
  { name: 'Nasha__Mcp__AllowedClients', value: mcpAllowedClients }
]

// Alarm email (docs/architecture/site/domain-and-email.md section 3): the ACS
// endpoint and the sender address, not secrets. Empty adds no settings, so the
// alarm email reports "not set up".
param alertMailAcsEndpoint string = ''
param alertMailSender string = ''

var alertMailSettings = empty(alertMailAcsEndpoint) || empty(alertMailSender) ? [] : [
  { name: 'Nasha__AlertMail__AcsEndpoint', value: alertMailAcsEndpoint }
  { name: 'Nasha__AlertMail__Sender', value: alertMailSender }
]

// Design: docs/architecture/tech-stack.md section 6: one instance per function
// group.
param maximumInstanceCount int = 1
@allowed([512, 2048, 4096])
param instanceMemoryMB int = 2048

resource plan 'Microsoft.Web/serverfarms@2025-03-01' = {
  name: planName
  location: location
  tags: tags
  kind: 'functionapp'
  sku: {
    name: 'FC1'
    tier: 'FlexConsumption'
  }
  properties: {
    reserved: true
  }
}

resource site 'Microsoft.Web/sites@2025-03-01' = {
  name: name
  location: location
  tags: tags
  kind: 'functionapp,linux'
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    // Design: docs/architecture/boat/boat-checkin.md section 2: boats
    // authenticate with Entra tokens, not client certificates.
    clientCertEnabled: false
    siteConfig: {
      minTlsVersion: '1.2'
      appSettings: concat(
        [
          { name: 'AzureWebJobsStorage__accountName', value: storageAccountName }
          { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsightsConnectionString }
          { name: 'APPLICATIONINSIGHTS_AUTHENTICATION_STRING', value: 'Authorization=AAD' }
          { name: 'Nasha__Environment', value: nashaEnvironment }
          { name: 'Nasha__Storage__CosmosEndpoint', value: cosmosEndpoint }
          { name: 'Nasha__Storage__BlobEndpoint', value: blobEndpoint }
          { name: 'Nasha__Storage__QueueEndpoint', value: queueEndpoint }
          { name: 'Nasha__SecretStore__VaultName', value: keyVaultName }
          { name: 'Nasha__Visits__WorkspaceId', value: logAnalyticsWorkspaceId }
          // The queue trigger's identity-based connection (shared-key access is
          // off); the Flex app uses its own identity.
          { name: 'NashaQueue__queueServiceUri', value: queueEndpoint }
          // DefaultAzureCredential uses only the managed identity here, with
          // its production retries (Azure.Identity 1.16+).
          { name: 'AZURE_TOKEN_CREDENTIALS', value: 'ManagedIdentityCredential' }
        ],
        boatSettings,
        mcpSettings,
        alertMailSettings
      )
    }
    // Flex takes the runtime from here; FUNCTIONS_WORKER_RUNTIME is not allowed
    // as an app setting.
    functionAppConfig: {
      deployment: {
        storage: {
          type: 'blobContainer'
          value: deploymentContainerUrl
          authentication: {
            type: 'SystemAssignedIdentity'
          }
        }
      }
      scaleAndConcurrency: {
        maximumInstanceCount: maximumInstanceCount
        instanceMemoryMB: instanceMemoryMB
      }
      runtime: {
        name: 'dotnet-isolated'
        version: runtimeVersion
      }
    }
  }
}

// Flex deploys with Entra tokens (OIDC), so publishing passwords are never
// needed.
resource ftpCredentials 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2025-03-01' = {
  parent: site
  name: 'ftp'
  properties: {
    allow: false
  }
}

resource scmCredentials 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2025-03-01' = {
  parent: site
  name: 'scm'
  properties: {
    allow: false
  }
}

output name string = site.name
output id string = site.id
output defaultHostname string = site.properties.defaultHostName
output principalId string = site.identity.principalId
