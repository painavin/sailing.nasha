// The Functions storage account (svnashastorage): host state, Durable queues and tables, and the Flex deployment package.
// Entra only: shared keys are off, so every caller (the app, the pipeline, people) goes through RBAC.
param name string
param location string
param tags object
param deploymentContainerName string = 'app-package'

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
output name string = account.name
output blobEndpoint string = account.properties.primaryEndpoints.blob
output deploymentContainerUrl string = '${account.properties.primaryEndpoints.blob}${deploymentContainer.name}'
