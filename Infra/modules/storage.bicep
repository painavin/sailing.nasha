// The Functions storage account (svnashastorage): host state, Durable queues and tables, and the Flex deployment package.
// Entra only: shared keys are off, so every caller (the app, the pipeline, people) goes through RBAC.
param name string
param location string
param tags object
param deploymentContainerName string = 'app-package'

@description('Sites whose browsers may upload and read media straight to blob storage (decision #58): the site\'s own origins.')
param mediaCorsOrigins array

@description('Also allow http://localhost:7180 (NashaWeb) to reach the account from a browser; off in every real deployment.')
param allowLocalhostCors bool = false

// A browser PUT and GET of the SAS links the API hands out (LogbookApi media routes). The headers are the ones the Azure blob SDK sends
// (x-ms-*, content-type, range, conditional headers); nothing here grants access, which the link's signature and Entra still decide.
var localhostOrigins = allowLocalhostCors ? ['http://localhost:7180'] : []

@description('Entra object id of the Owner (the CLI import, via az login); empty skips the grant.')
param ownerPrincipalId string = ''

// Storage Blob Data Contributor.
var blobDataContributorRoleId = 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'

resource account 'Microsoft.Storage/storageAccounts@2026-09-01' = {
  name: name
  location: location
  tags: tags
  kind: 'StorageV2'
  sku: {
    name: 'Standard_LRS'
  }
  properties: {
    accessTier: 'Hot'
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    allowBlobPublicAccess: false
    allowSharedKeyAccess: false
    defaultToOAuthAuthentication: true
    publicNetworkAccess: 'Enabled'
  }
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2026-09-01' = {
  parent: account
  name: 'default'
  properties: {
    cors: {
      corsRules: [
        {
          allowedOrigins: concat(mediaCorsOrigins, localhostOrigins)
          allowedMethods: ['PUT', 'GET', 'HEAD', 'OPTIONS']
          allowedHeaders: [
            'x-ms-*'
            'content-type'
            'content-md5'
            'accept'
            'range'
            'if-match'
            'if-none-match'
            'cache-control'
          ]
          exposedHeaders: [
            'x-ms-*'
            'etag'
            'content-length'
            'content-type'
            'content-md5'
            'content-range'
            'accept-ranges'
            'last-modified'
          ]
          maxAgeInSeconds: 3600
        }
      ]
    }
  }
}

resource deploymentContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2026-09-01' = {
  parent: blobService
  name: deploymentContainerName
  properties: {
    publicAccess: 'None'
  }
}

// The audit log (X4, decision #38): one append blob per vessel and UTC day, written by svnasha-fn (BlobAuditLog).
resource auditContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2026-09-01' = {
  parent: blobService
  name: 'audit'
  properties: {
    publicAccess: 'None'
  }
}

@description('Days each audit blob is kept unchangeable from its creation. Architecture §3.2 owns the value and the reason.')
param auditRetentionDays int = 2555

@description('True once Navin has locked the audit policy: a locked policy only accepts Extend, so Bicep must stop writing it.')
param auditPolicyLocked bool = false

// Unlocked (decision #38): it protects now, and can still be shortened or removed until Navin locks it.
// Protected append writes: blocks can be appended to an append blob, never changed or deleted.
resource auditImmutability 'Microsoft.Storage/storageAccounts/blobServices/containers/immutabilityPolicies@2026-09-01' = if (!auditPolicyLocked) {
  parent: auditContainer
  name: 'default'
  properties: {
    immutabilityPeriodSinceCreationInDays: auditRetentionDays
    allowProtectedAppendWrites: true
  }
}

// Once locked, only read: its period changes through Extend (architecture §3.2), never through a deploy.
resource lockedAuditImmutability 'Microsoft.Storage/storageAccounts/blobServices/containers/immutabilityPolicies@2026-09-01' existing = if (auditPolicyLocked) {
  parent: auditContainer
  name: 'default'
}

// Photos and PDFs on project notes (decision #58): private, written and read only through the API's short-lived SAS links. svnasha-fn's
// Storage Blob Data Owner at account scope (functionAppRoles.bicep) already includes the user-delegation key those links are signed with.
resource mediaContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2026-09-01' = {
  parent: blobService
  name: 'media'
  properties: {
    publicAccess: 'None'
  }
}

// Raw position payloads (decision #84): KML exports, check-in bodies and poll responses, gzip, named by content hash and never overwritten.
// No immutability policy yet: retention is an open decision in docs/plan/gps-tracking.md, and a locked policy can't be undone.
resource rawContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2026-09-01' = {
  parent: blobService
  name: 'raw'
  properties: {
    publicAccess: 'None'
  }
}

// The import only appends audit entries, so the Owner gets the audit container, not the account.
resource ownerAuditRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(ownerPrincipalId)) {
  scope: auditContainer
  name: guid(auditContainer.id, ownerPrincipalId, blobDataContributorRoleId)
  properties: {
    principalId: ownerPrincipalId
    principalType: 'User'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)
  }
}

output auditPolicyState string = auditPolicyLocked ? lockedAuditImmutability!.properties.state : auditImmutability!.properties.state
output mediaContainerName string = mediaContainer.name
output rawContainerName string = rawContainer.name
output name string = account.name
output blobEndpoint string = account.properties.primaryEndpoints.blob
output deploymentContainerUrl string = '${account.properties.primaryEndpoints.blob}${deploymentContainer.name}'
