// The Cosmos DB for NoSQL account (svnasha-cosmos) and its one
// shared-throughput database (tech-stack §5). Production uses the
// subscription's single free-tier account; any other environment is serverless
// (tech-stack §6).
param name string
param location string
param tags object
param databaseName string = 'nasha'
param isProd bool

@description('Function app whose system identity gets data access; empty skips the grant.')
param functionAppName string = ''

@description('Entra object id of the Owner (the CLI import, via az login); empty skips the grant.')
param ownerPrincipalId string = ''

// The free tier covers exactly 1000 RU/s; the account-wide cap below stops
// anything beyond it being billed.
var freeTierThroughput = 1000

// Cosmos DB Built-in Data Contributor (data plane): read and write items, no
// account or key management.
var dataContributorRoleId = '00000000-0000-0000-0000-000000000002'

resource account 'Microsoft.DocumentDB/databaseAccounts@2025-04-15' = {
  name: name
  location: location
  tags: tags
  kind: 'GlobalDocumentDB'
  properties: {
    databaseAccountOfferType: 'Standard'
    enableFreeTier: isProd
    capacity: isProd ? { totalThroughputLimit: freeTierThroughput } : null
    capabilities: isProd ? [] : [{ name: 'EnableServerless' }]
    consistencyPolicy: {
      defaultConsistencyLevel: 'Session'
    }
    locations: [
      {
        locationName: location
        failoverPriority: 0
        isZoneRedundant: false
      }
    ]
    // Entra RBAC only: no account keys, so no connection string can leak.
    disableLocalAuth: true
    disableKeyBasedMetadataWriteAccess: true
    minimalTlsVersion: 'Tls12'
    // The 7-day continuous tier has no backup-storage charge and allows
    // self-service restores (docs/architecture/common/export-and-backups.md
    // section 1). Can't revert to periodic.
    backupPolicy: {
      type: 'Continuous'
      continuousModeProperties: {
        tier: 'Continuous7Days'
      }
    }
  }
}

// Manual 1000 RU/s shared by up to 25 containers; containers are defined with
// the data model (docs/architecture/common/storage.md section 1).
resource database 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases@2025-04-15' = {
  parent: account
  name: databaseName
  properties: {
    resource: {
      id: databaseName
    }
    options: isProd ? { throughput: freeTierThroughput } : {}
  }
}

// Projects, tasks and notes now; maintenance, equipment and the ship's log
// later (docs/architecture/common/storage.md section 1). No throughput of its
// own: it shares the database's 1000 RU/s.
resource logbook 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers@2025-04-15' = {
  parent: database
  name: 'logbook'
  properties: {
    resource: {
      id: 'logbook'
      partitionKey: {
        paths: ['/vesselId']
        kind: 'Hash'
        version: 2
      }
      indexingPolicy: {
        indexingMode: 'consistent'
        automatic: true
        includedPaths: [{ path: '/*' }]
        excludedPaths: [{ path: '/"_etag"/?' }]
        // A project's notes newest first (ORDER BY c.recordedAt DESC, c.id DESC
        // needs this index).
        compositeIndexes: [
          [
            { path: '/recordedAt', order: 'descending' }
            { path: '/id', order: 'descending' }
          ]
        ]
      }
    }
  }
}

// Posts (blog, journal, recipes) today; pages and series later
// (docs/architecture/content/post-storage.md section 7). No throughput of its
// own: it shares the database's 1000 RU/s. The body is never filtered or
// ordered on, so it is not indexed.
resource content 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers@2025-04-15' = {
  parent: database
  name: 'content'
  properties: {
    resource: {
      id: 'content'
      partitionKey: {
        paths: ['/vesselId']
        kind: 'Hash'
        version: 2
      }
      indexingPolicy: {
        indexingMode: 'consistent'
        automatic: true
        includedPaths: [{ path: '/*' }]
        excludedPaths: [{ path: '/"_etag"/?' }, { path: '/body/?' }]
        // The list order: newest first by sortAt, ties by postId (ORDER BY
        // c.sortAt DESC, c.postId DESC needs this index).
        compositeIndexes: [
          [
            { path: '/sortAt', order: 'descending' }
            { path: '/postId', order: 'descending' }
          ]
        ]
      }
    }
  }
}

// Readings of counters and sensors (docs/architecture/readings/readings.md
// section 3). The container's default time-to-live is ON (-1: nothing expires
// unless a document carries its own `ttl`): reading documents carry one, the
// series and meta documents do not. Only the fields the queries filter and
// order on are indexed; ORDER BY at DESC, id DESC needs the composite index.
resource readings 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers@2025-04-15' = {
  parent: database
  name: 'readings'
  properties: {
    resource: {
      id: 'readings'
      partitionKey: {
        paths: ['/vesselId']
        kind: 'Hash'
        version: 2
      }
      defaultTtl: -1
      indexingPolicy: {
        indexingMode: 'consistent'
        automatic: true
        includedPaths: [{ path: '/type/?' }, { path: '/seriesId/?' }, { path: '/at/?' }]
        excludedPaths: [{ path: '/*' }]
        compositeIndexes: [
          [
            { path: '/at', order: 'descending' }
            { path: '/id', order: 'descending' }
          ]
        ]
      }
    }
  }
}

// GPS fixes from every source (docs/architecture/tracking/position-data.md
// section 3, docs/architecture/tracking/position-data.md). Hierarchical key
// vessel + UTC day of the GPS fix. Only /time and /source are indexed (the
// write cost matters on 1000 RU/s shared with `logbook`). NO TTL, item or
// default: the archive tier that makes expiry safe does not exist yet, and
// imported history must never expire.
resource telemetry 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers@2025-04-15' = {
  parent: database
  name: 'telemetry'
  properties: {
    resource: {
      id: 'telemetry'
      partitionKey: {
        paths: ['/vesselId', '/day']
        kind: 'MultiHash'
        version: 2
      }
      indexingPolicy: {
        indexingMode: 'consistent'
        automatic: true
        includedPaths: [{ path: '/time/?' }, { path: '/source/?' }]
        excludedPaths: [{ path: '/*' }]
      }
    }
  }
}

// The searchable copy of the audit log (docs/architecture/common/audit-search.md
// section 3). The write-once blobs stay the record; this is filled again from them
// by `NashaApp audit reindex`. The document id is the entry's own id, so
// a write is an upsert. Only the filter fields are indexed; ORDER BY at DESC,
// id DESC needs the composite index. No time-to-live: it keeps what the blobs
// keep. No throughput of its own: it shares the database's 1000 RU/s.
resource audit 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers@2025-04-15' = {
  parent: database
  name: 'audit'
  properties: {
    resource: {
      id: 'audit'
      partitionKey: {
        paths: ['/vesselId']
        kind: 'Hash'
        version: 2
      }
      indexingPolicy: {
        indexingMode: 'consistent'
        automatic: true
        includedPaths: [
          { path: '/at/?' }
          { path: '/action/?' }
          { path: '/targetType/?' }
          { path: '/targetId/?' }
          { path: '/parentId/?' }
          { path: '/actor/?' }
        ]
        excludedPaths: [{ path: '/*' }]
        compositeIndexes: [
          [
            { path: '/at', order: 'descending' }
            { path: '/id', order: 'descending' }
          ]
        ]
      }
    }
  }
}

resource functionApp 'Microsoft.Web/sites@2024-04-01' existing = if (!empty(functionAppName)) {
  name: functionAppName
}

resource functionDataRole 'Microsoft.DocumentDB/databaseAccounts/sqlRoleAssignments@2025-04-15' = if (!empty(functionAppName)) {
  parent: account
  name: guid(account.id, functionAppName, dataContributorRoleId)
  properties: {
    principalId: functionApp!.identity.principalId
    roleDefinitionId: '${account.id}/sqlRoleDefinitions/${dataContributorRoleId}'
    // Scoped to the one database rather than the whole account.
    scope: '${account.id}/dbs/${database.name}'
  }
}

// The Owner's own data access for NashaApp import
// (docs/architecture/boat/boat-checkin.md section 2 guard): the one database,
// never the account.
resource ownerDataRole 'Microsoft.DocumentDB/databaseAccounts/sqlRoleAssignments@2025-04-15' = if (!empty(ownerPrincipalId)) {
  parent: account
  name: guid(account.id, ownerPrincipalId, dataContributorRoleId)
  properties: {
    principalId: ownerPrincipalId
    roleDefinitionId: '${account.id}/sqlRoleDefinitions/${dataContributorRoleId}'
    scope: '${account.id}/dbs/${database.name}'
  }
}

output name string = account.name
output endpoint string = account.properties.documentEndpoint
output databaseName string = database.name
output logbookContainerName string = logbook.name
output contentContainerName string = content.name
output readingsContainerName string = readings.name
output telemetryContainerName string = telemetry.name
output auditContainerName string = audit.name
