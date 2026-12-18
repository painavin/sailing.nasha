// An alert for a processing request that failed three times and went to the
// poison queue (docs/architecture/tracking/gps-fix-processing.md section 12).
// The Functions handler writes one "ProcessRequestPoisoned" line (vessel and
// step, counts only) on the last try; this rule watches for it.
param name string
param location string
param tags object
param appInsightsName string
param actionGroupId string

resource appInsights 'Microsoft.Insights/components@2020-02-02' existing = {
  name: appInsightsName
}

resource poisonAlert 'Microsoft.Insights/scheduledQueryRules@2023-12-01' = {
  name: name
  location: location
  tags: tags
  kind: 'LogAlert'
  properties: {
    displayName: name
    description: 'A processing request failed three times and is in the process-requests-poison queue. See docs/architecture/tracking/gps-fix-processing.md section 12.'
    severity: 2
    enabled: true
    scopes: [appInsights.id]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT5M'
    criteria: {
      allOf: [
        {
          query: 'traces | where message has "ProcessRequestPoisoned"'
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 0
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    actions: {
      actionGroups: [actionGroupId]
    }
  }
}
