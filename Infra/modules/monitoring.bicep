// Log Analytics (svnasha-log) and workspace-based Application Insights
// (svnasha-appi). The daily cap stops a log storm eating the credit; local auth
// is off, so ingestion needs an Entra token.
param logName string
param appInsightsName string
param location string
param tags object
// 90 days: the visit detail the Owner reads (docs/architecture/common/visit-
// telemetry.md section 7).
param retentionInDays int = 90

@description('Daily ingestion cap in GB, a string because Bicep has no decimal literals.')
param dailyQuotaGb string = '0.2'

resource workspace 'Microsoft.OperationalInsights/workspaces@2026-03-01' = {
  name: logName
  location: location
  tags: tags
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: retentionInDays
    workspaceCapping: {
      dailyQuotaGb: json(dailyQuotaGb)
    }
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: appInsightsName
  location: location
  tags: tags
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: workspace.id
    IngestionMode: 'LogAnalytics'
    DisableLocalAuth: true
  }
}

output appInsightsName string = appInsights.name
output workspaceName string = workspace.name
// The workspace's id (not a secret): the visit queries address the workspace by
// it.
output workspaceId string = workspace.properties.customerId
output connectionString string = appInsights.properties.ConnectionString
