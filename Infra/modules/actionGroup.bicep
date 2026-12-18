// The action group (svnasha-alerts) that budget alerts, and later operational
// alerts, notify. The address comes in from the environment: it's personal data
// and is never committed.
param name string
param tags object
@secure()
param alertEmail string

resource actionGroup 'Microsoft.Insights/actionGroups@2023-01-01' = {
  name: name
  location: 'global'
  tags: tags
  properties: {
    groupShortName: 'svnasha'
    enabled: true
    emailReceivers: [
      {
        name: 'owner'
        emailAddress: alertEmail
        useCommonAlertSchema: true
      }
    ]
  }
}

output id string = actionGroup.id
