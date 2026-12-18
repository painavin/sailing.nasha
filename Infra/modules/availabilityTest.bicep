// Outside monitoring: a standard availability test on the site's /api/health,
// which fails whenever svnasha-fn can't start (missing settings stop it,
// StorageOptions), and a metric alert on failed locations to svnasha-alerts.
param name string
param location string
param tags object
param appInsightsName string
param url string

@description('Availability test location ids; docs/architecture/common/observability.md section 6 owns the choice.')
param testLocations array

param frequencySeconds int = 300

@description('False when svnasha-alerts is skipped (no NASHA_ALERT_EMAIL): the test still runs, with no alert.')
param alertEnabled bool
param actionGroupId string = ''

@description('Locations that must fail together before the alert fires, so one location\'s network blip stays quiet.')
param failedLocationCount int = 2

resource appInsights 'Microsoft.Insights/components@2020-02-02' existing = {
  name: appInsightsName
}

resource webTest 'Microsoft.Insights/webtests@2022-06-15' = {
  name: name
  location: location
  // The portal shows a test under its Application Insights resource only with
  // this tag.
  tags: union(tags, { 'hidden-link:${appInsights.id}': 'Resource' })
  kind: 'standard'
  properties: {
    SyntheticMonitorId: name
    Name: name
    Description: 'GET /api/health through www; fails if svnasha-fn is down or the backend link is missing.'
    Enabled: true
    Frequency: frequencySeconds
    Timeout: 30
    Kind: 'standard'
    RetryEnabled: true
    Locations: [for testLocation in testLocations: { Id: testLocation }]
    Request: {
      RequestUrl: url
      HttpVerb: 'GET'
      ParseDependentRequests: false
    }
    ValidationRules: {
      ExpectedHttpStatusCode: 200
      SSLCheck: true
      SSLCertRemainingLifetimeCheck: 7
      ContentValidation: {
        ContentMatch: '"status":"ok"'
        IgnoreCase: false
        PassIfTextFound: true
      }
    }
  }
}

resource availabilityAlert 'Microsoft.Insights/metricAlerts@2018-03-01' = if (alertEnabled) {
  name: '${name}-alert'
  location: 'global'
  tags: tags
  properties: {
    description: 'www.sailingnasha.com/api/health failed from ${failedLocationCount} or more test locations.'
    severity: 1
    enabled: true
    scopes: [webTest.id, appInsights.id]
    evaluationFrequency: 'PT1M'
    windowSize: 'PT5M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.WebtestLocationAvailabilityCriteria'
      webTestId: webTest.id
      componentId: appInsights.id
      failedLocationCount: failedLocationCount
    }
    actions: [{ actionGroupId: actionGroupId }]
  }
}

output webTestName string = webTest.name
