// The Functions storage account (svnashastorage): host state, Durable queues
// and tables, and the Flex deployment package. Entra only: shared keys are off,
// so every caller (the app, the pipeline, people) goes through RBAC.
param name string
param location string
param tags object
param deploymentContainerName string = 'app-package'

@description('Sites whose browsers may upload and read media straight to blob storage (docs/architecture/logbook/photos-and-attachments.md section 1): the site\'s own origins.')
param mediaCorsOrigins array

@description('Also allow http://localhost:7180 (NashaWeb) to reach the account from a browser; off in every real deployment.')
param allowLocalhostCors bool = false

// A browser PUT and GET of the SAS links the API hands out (LogbookApi media
// routes), and the map's ranged GET/HEAD of the basemap PMTiles
// (docs/architecture/mapping/basemap-and-places.md). The one account-wide rule
// already allows range, if-match and if-none-match and exposes content-range,
// accept-ranges, content-length and etag; nothing here grants access, which the
// link's signature and Entra still decide.
var localhostOrigins = allowLocalhostCors ? ['http://localhost:7180'] : []

@description('Entra object id of the Owner (the CLI import, via az login); empty skips the grant.')
param ownerPrincipalId string = ''

@description('Name of the egress metric alert (docs/architecture/tech-stack.md section 6: svnasha-egress-alert).')
param egressAlertName string = 'svnasha-egress-alert'

@description('Action group id for the egress alert (svnasha-alerts); empty skips the alert.')
param actionGroupId string = ''

@description('Blob egress in GB over one day that raises the alert. docs/architecture/mapping/basemap-and-places.md owns the value and the reason.')
param egressAlertGb int = 20

// Storage Blob Data Contributor.
var blobDataContributorRoleId = 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'

// Storage Blob Data Reader.
var blobDataReaderRoleId = '2a2b9908-6ea1-4ae2-8e65-a410df84e7d1'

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

// The processing requests (docs/architecture/tracking/gps-fix-processing.md
// section 3.2): one message per vessel after new positions arrive, and the
// queue that holds a request that failed three times. The Functions identity
// already has Storage Queue Data Contributor (functionAppRoles.bicep).
resource queueService 'Microsoft.Storage/storageAccounts/queueServices@2026-09-01' = {
  parent: account
  name: 'default'
}

resource processRequestsQueue 'Microsoft.Storage/storageAccounts/queueServices/queues@2026-09-01' = {
  parent: queueService
  name: 'process-requests'
}

resource processRequestsPoisonQueue 'Microsoft.Storage/storageAccounts/queueServices/queues@2026-09-01' = {
  parent: queueService
  name: 'process-requests-poison'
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

// The audit log (docs/architecture/common/security.md section 1 and
// docs/architecture/common/storage.md section 2): one append blob per vessel
// and UTC day, written by svnasha-fn (BlobAuditLog).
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

// Unlocked (docs/architecture/common/storage.md section 2): it protects now,
// and can still be shortened or removed until Navin locks it. Protected append
// writes: blocks can be appended to an append blob, never changed or deleted.
resource auditImmutability 'Microsoft.Storage/storageAccounts/blobServices/containers/immutabilityPolicies@2026-09-01' = if (!auditPolicyLocked) {
  parent: auditContainer
  name: 'default'
  properties: {
    immutabilityPeriodSinceCreationInDays: auditRetentionDays
    allowProtectedAppendWrites: true
  }
}

// Once locked, only read: its period changes through Extend
// (docs/architecture/common/storage.md section 2), never through a deploy.
resource lockedAuditImmutability 'Microsoft.Storage/storageAccounts/blobServices/containers/immutabilityPolicies@2026-09-01' existing = if (auditPolicyLocked) {
  parent: auditContainer
  name: 'default'
}

// Photos and PDFs on project notes
// (docs/architecture/logbook/photos-and-attachments.md section 1): private,
// written and read only through the API's short-lived SAS links. svnasha-fn's
// Storage Blob Data Owner at account scope (functionAppRoles.bicep) already
// includes the user-delegation key those links are signed with.
resource mediaContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2026-09-01' = {
  parent: blobService
  name: 'media'
  properties: {
    publicAccess: 'None'
  }
}

// Raw position payloads (docs/architecture/tracking/position-data.md section
// 9): KML exports, check-in bodies and poll responses, gzip, named by content
// hash and never overwritten. No immutability policy yet: retention is open
// (docs/architecture/tracking/position-data.md section 10), and a locked policy
// can't be undone.
resource rawContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2026-09-01' = {
  parent: blobService
  name: 'raw'
  properties: {
    publicAccess: 'None'
  }
}

// The basemap (docs/architecture/mapping/basemap-and-places.md): one PMTiles
// file plus fonts and sprites, public map data. Private: the site reads it with
// a short-lived read-only user-delegation SAS from GET /api/public-files/token,
// and the Owner writes the files with
// docs/architecture/mapping/basemap-and-places.md, Operations.
resource basemapContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2026-09-01' = {
  parent: blobService
  name: 'basemap'
  properties: {
    publicAccess: 'None'
  }
}

// The upload writes only this container, so the Owner gets it and not the
// account.
resource ownerBasemapRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(ownerPrincipalId)) {
  scope: basemapContainer
  name: guid(basemapContainer.id, ownerPrincipalId, blobDataContributorRoleId)
  properties: {
    principalId: ownerPrincipalId
    principalType: 'User'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)
  }
}

// Photos for pages and the site's own documentation
// (docs/architecture/site/public-files.md): private, read by the browser with a
// short-lived read-only SAS from GET /api/public-files/token. Everything in it
// is public to a visitor of a page that asks for it.
resource siteContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2026-09-01' = {
  parent: blobService
  name: 'site'
  properties: {
    publicAccess: 'None'
  }
}

// The Owner changes the files in Storage Explorer, so the Owner gets this
// container and not the account.
resource ownerSiteRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(ownerPrincipalId)) {
  scope: siteContainer
  name: guid(siteContainer.id, ownerPrincipalId, blobDataContributorRoleId)
  properties: {
    principalId: ownerPrincipalId
    principalType: 'User'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)
  }
}

// A leaked or abused basemap link shows up as egress (the real backstop beside
// the budget). The whole account counts: media too.
resource egressAlert 'Microsoft.Insights/metricAlerts@2018-03-01' = if (!empty(actionGroupId)) {
  name: egressAlertName
  location: 'global'
  tags: tags
  properties: {
    description: 'svnashastorage sent more than ${egressAlertGb} GB in a day (basemap hotlinking or abuse?). See docs/architecture/mapping/basemap-and-places.md.'
    severity: 2
    enabled: true
    scopes: [account.id]
    evaluationFrequency: 'PT1H'
    windowSize: 'P1D'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          name: 'egress'
          criterionType: 'StaticThresholdCriterion'
          metricNamespace: 'Microsoft.Storage/storageAccounts'
          metricName: 'Egress'
          timeAggregation: 'Total'
          operator: 'GreaterThan'
          threshold: egressAlertGb * 1073741824
        }
      ]
    }
    actions: [{ actionGroupId: actionGroupId }]
  }
}

// The import only appends audit entries, so the Owner gets the audit container,
// not the account.
resource ownerAuditRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(ownerPrincipalId)) {
  scope: auditContainer
  name: guid(auditContainer.id, ownerPrincipalId, blobDataContributorRoleId)
  properties: {
    principalId: ownerPrincipalId
    principalType: 'User'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)
  }
}

// The export (docs/architecture/export/export-and-backups.md section 13) reads
// media, raw and site, and lists the account's containers to find any the
// export catalog does not know; listing needs the account scope.
resource ownerExportReaderRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(ownerPrincipalId)) {
  scope: account
  name: guid(account.id, ownerPrincipalId, blobDataReaderRoleId)
  properties: {
    principalId: ownerPrincipalId
    principalType: 'User'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataReaderRoleId)
  }
}

// The import restores files into media and raw (export-and-backups.md section
// 13): Contributor on those two containers only, not the account.
resource ownerMediaRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(ownerPrincipalId)) {
  scope: mediaContainer
  name: guid(mediaContainer.id, ownerPrincipalId, blobDataContributorRoleId)
  properties: {
    principalId: ownerPrincipalId
    principalType: 'User'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)
  }
}

resource ownerRawRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(ownerPrincipalId)) {
  scope: rawContainer
  name: guid(rawContainer.id, ownerPrincipalId, blobDataContributorRoleId)
  properties: {
    principalId: ownerPrincipalId
    principalType: 'User'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)
  }
}

output auditPolicyState string = auditPolicyLocked ? lockedAuditImmutability!.properties.state : auditImmutability!.properties.state
output mediaContainerName string = mediaContainer.name
output rawContainerName string = rawContainer.name
output basemapContainerName string = basemapContainer.name
output siteContainerName string = siteContainer.name
output name string = account.name
output blobEndpoint string = account.properties.primaryEndpoints.blob
output queueEndpoint string = account.properties.primaryEndpoints.queue
output deploymentContainerUrl string = '${account.properties.primaryEndpoints.blob}${deploymentContainer.name}'
