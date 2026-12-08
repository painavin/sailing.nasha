using 'main.bicep'

param environment = 'prod'
param dnsSubscriptionId = readEnvironmentVariable('NASHA_DNS_SUBSCRIPTION_ID')
// Personal data: comes from the shell at deploy time, never from this file.
param alertEmail = readEnvironmentVariable('NASHA_ALERT_EMAIL', '')

// Static Web Apps validation token for the bare domain. Public by design (it's published in DNS);
// kept here so every deploy rewrites the apex TXT record with it.
param apexValidationToken = '_3n4ikq9972kn976vf49a58gbdtjjtk9'


// ---- Phase 2 ----
param dmarcReportAddress = readEnvironmentVariable('NASHA_DMARC_RUA', '')
// ---- end Phase 2 ----
