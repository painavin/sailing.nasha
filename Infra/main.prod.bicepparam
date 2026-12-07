using 'main.bicep'

param environment = 'prod'
param dnsSubscriptionId = readEnvironmentVariable('NASHA_DNS_SUBSCRIPTION_ID')
