using 'main.bicep'

param environment = 'prod'
param dnsSubscriptionId = readEnvironmentVariable('NASHA_DNS_SUBSCRIPTION_ID')
// Personal data: comes from the shell at deploy time, never from this file.
param alertEmail = readEnvironmentVariable('NASHA_ALERT_EMAIL', '')


// ---- Phase 2 ----
param dmarcReportAddress = readEnvironmentVariable('NASHA_DMARC_RUA', '')
// ---- end Phase 2 ----
