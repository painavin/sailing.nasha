// Entra app registrations for boat sign-in
// (docs/architecture/boat/boat-checkin.md section 2). Microsoft Graph resources
// only, no Azure ones. Deployed by hand after Navin approves (what-if doesn't
// cover Graph resources); see docs/guides/dev-setup.md section 5b.
extension microsoftGraphV1

@description('Prefix for the registrations\' unique names; a non-prod environment adds a suffix, as in main.bicep.')
param environment string = 'prod'

@description('The gateway\'s PUBLIC certificate, base64 DER. Its private key never leaves the boat (or the trial folder).')
param gatewayCertificate string

@description('Shown in Entra next to the credential, so a rotated certificate can be told apart.')
param gatewayCertificateName string = 'gateway-cert-1'

var suffix = environment == 'prod' ? '' : '-${environment}'

// A fixed role ID, so redeploying never orphans an assignment.
var checkInRoleId = guid('svnasha', 'app-role', 'Boat.CheckIn')

// The API the boat calls. v2 tokens, so `aud` is this app's client ID and the
// issuer is .../v2.0.
resource api 'Microsoft.Graph/applications@v1.0' = {
  uniqueName: 'svnasha-api${suffix}'
  displayName: 'svnasha-api${suffix}'
  signInAudience: 'AzureADMyOrg'
  api: {
    requestedAccessTokenVersion: 2
  }
  // idtyp = 'app' marks app-only tokens; the API sets it because the resource
  // owns its access tokens.
  optionalClaims: {
    accessToken: [
      { name: 'idtyp', essential: false }
    ]
  }
  appRoles: [
    {
      id: checkInRoleId
      value: 'Boat.CheckIn'
      displayName: 'Boat check-in'
      description: 'A boat device may check in, upload data and collect its commands.'
      allowedMemberTypes: ['Application']
      isEnabled: true
    }
  ]
}

// Assignment required: Entra won't issue a token for this API to an app that
// holds no role on it.
resource apiPrincipal 'Microsoft.Graph/servicePrincipals@v1.0' = {
  appId: api.appId
  appRoleAssignmentRequired: true
}

// One registration per device, so each can be revoked alone (delete its
// credential or drop its client ID).
resource gateway 'Microsoft.Graph/applications@v1.0' = {
  uniqueName: 'svnasha-boat-gateway${suffix}'
  displayName: 'svnasha-boat-gateway${suffix}'
  signInAudience: 'AzureADMyOrg'
  keyCredentials: [
    {
      displayName: gatewayCertificateName
      type: 'AsymmetricX509Cert'
      usage: 'Verify'
      key: gatewayCertificate
    }
  ]
}

resource gatewayPrincipal 'Microsoft.Graph/servicePrincipals@v1.0' = {
  appId: gateway.appId
}

resource checkIn 'Microsoft.Graph/appRoleAssignedTo@v1.0' = {
  appRoleId: checkInRoleId
  principalId: gatewayPrincipal.id
  resourceId: apiPrincipal.id
}

// IDs, not secrets: they go into svnasha-fn's Nasha:Boat settings and the
// gateway's configuration.
output tenantId string = tenant().tenantId
output apiClientId string = api.appId
output gatewayClientId string = gateway.appId
