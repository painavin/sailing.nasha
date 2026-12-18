// The monthly budget (svnasha-budget) on the whole subscription, sized to the
// Visual Studio credit (docs/architecture/tech-stack.md section 6). When the
// credit runs out Azure disables everything, alarms included, so warn well
// before that.
targetScope = 'subscription'

param name string
param amount int
@description('First day of a month (yyyy-MM-dd); Azure rejects any other day.')
param startDate string
param actionGroupId string
param actualThresholds int[] = [50, 75, 90]
param forecastThreshold int = 100

var actualNotifications = toObject(
  actualThresholds,
  threshold => 'actual${threshold}',
  threshold => {
    enabled: true
    operator: 'GreaterThanOrEqualTo'
    threshold: threshold
    thresholdType: 'Actual'
    contactGroups: [actionGroupId]
  }
)

resource budget 'Microsoft.Consumption/budgets@2026-06-01' = {
  name: name
  properties: {
    category: 'Cost'
    amount: amount
    timeGrain: 'Monthly'
    timePeriod: {
      startDate: startDate
    }
    notifications: union(actualNotifications, {
      'forecast${forecastThreshold}': {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: forecastThreshold
        thresholdType: 'Forecasted'
        contactGroups: [actionGroupId]
      }
    })
  }
}
