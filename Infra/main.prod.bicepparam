using 'main.bicep'

param environment = 'prod'
param dnsSubscriptionId = readEnvironmentVariable('NASHA_DNS_SUBSCRIPTION_ID')
// Personal data: comes from the shell at deploy time, never from this file.
param alertEmail = readEnvironmentVariable('NASHA_ALERT_EMAIL', '')

// The Owner's Entra object id in the tenant being deployed to (same variable as the CLI's production guard); never commit it.
param ownerPrincipalId = readEnvironmentVariable('NASHA_OWNER_OBJECT_ID', '')

// Static Web Apps validation token for the bare domain. Public by design (it's published in DNS);
// kept here so every deploy rewrites the apex TXT record with it.
param apexValidationToken = '_3n4ikq9972kn976vf49a58gbdtjjtk9'

// Boat sign-in (decision #32): IDs from Infra/entra/boatIdentity.bicep's outputs, from the shell until they settle.
param boatTenantId = readEnvironmentVariable('NASHA_BOAT_TENANT_ID', '')
param boatApiClientId = readEnvironmentVariable('NASHA_BOAT_API_CLIENT_ID', '')
param boatDeviceClientIds = filter(split(readEnvironmentVariable('NASHA_BOAT_DEVICE_CLIENT_IDS', ''), ','), clientId => !empty(clientId))

// ---- Phase 2 ----
param dmarcReportAddress = readEnvironmentVariable('NASHA_DMARC_RUA', '')
// ---- end Phase 2 ----
