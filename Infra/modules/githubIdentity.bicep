// The identity GitHub Actions signs in as through OIDC: no secret is stored in GitHub.
// It may only publish to the static web app, and only for pushes to main of the given repo.
param name string
param location string
param tags object
param repository string
param branch string = 'main'
param siteName string

// Contributor, scoped to the one static web app: enough to read its upload key and publish.
var contributorRoleId = 'b24988ac-6180-42a0-ab88-20f7382dd24c'

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: name
  location: location
  tags: tags
}

resource federation 'Microsoft.ManagedIdentity/userAssignedIdentities/federatedIdentityCredentials@2023-01-31' = {
  parent: identity
  name: 'github-${branch}'
  properties: {
    issuer: 'https://token.actions.githubusercontent.com'
    subject: 'repo:${repository}:ref:refs/heads/${branch}'
    audiences: ['api://AzureADTokenExchange']
  }
}

resource site 'Microsoft.Web/staticSites@2024-04-01' existing = {
  name: siteName
}

resource publishRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(site.id, identity.id, contributorRoleId)
  scope: site
  properties: {
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', contributorRoleId)
  }
}

output clientId string = identity.properties.clientId
