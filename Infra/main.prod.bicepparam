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

// The second domain served from the same static web app (docs/architecture/site/domain-and-email.md section 1) and its apex validation token (public by design, published in DNS).
param extraDomainName = 'svnasha.com'
param extraApexValidationToken = '_vbpdufaj7ruq8s4uwr60ftczmk9684p'

// Boat sign-in (docs/architecture/architecture.md section 5.1): IDs from Infra/entra/boatIdentity.bicep's outputs, from the shell until they settle.
param boatTenantId = readEnvironmentVariable('NASHA_BOAT_TENANT_ID', '')
param boatApiClientId = readEnvironmentVariable('NASHA_BOAT_API_CLIENT_ID', '')
param boatDeviceClientIds = filter(split(readEnvironmentVariable('NASHA_BOAT_DEVICE_CLIENT_IDS', ''), ','), clientId => !empty(clientId))

// AI assistant connector (docs/architecture/common/mcp-connector.md section 3): the svnasha tenant and the svnasha-web app (docs/guides/deploy.md section 3).
param mcpTenantId = readEnvironmentVariable('NASHA_MCP_TENANT_ID', '')
param mcpAudience = readEnvironmentVariable('NASHA_MCP_AUDIENCE', '')
param mcpPublicBaseUrl = readEnvironmentVariable('NASHA_MCP_PUBLIC_BASE_URL', '')
param mcpInstance = readEnvironmentVariable('NASHA_MCP_INSTANCE', '')
param mcpAuthorizationInstance = readEnvironmentVariable('NASHA_MCP_AUTHORIZATION_INSTANCE', '')
param mcpAllowedClients = readEnvironmentVariable('NASHA_MCP_ALLOWED_CLIENTS', '')

// Entra domain verification of sailingnasha.com (the MCP server's identifier URI): the MS=ms... value, joined to the apex TXT list. Keep it exported on every deploy.
param entraDomainTxt = readEnvironmentVariable('NASHA_ENTRA_DOMAIN_TXT', '')

// ---- Phase 2 ----
param dmarcReportAddress = readEnvironmentVariable('NASHA_DMARC_RUA', '')
// ---- end Phase 2 ----
