// The identity GitHub Actions signs in as through OIDC: no secret is stored in
// GitHub. It may only publish to the static web app and the Functions app, and
// only for pushes to main of the given repo.
param name string
param location string
param tags object
param repository string
param branch string = 'main'
param siteName string
param functionAppName string

// Contributor, scoped to the one static web app: enough to read its upload key
// and publish.
var contributorRoleId = 'b24988ac-6180-42a0-ab88-20f7382dd24c'
// Website Contributor, scoped to the one Functions app: what Flex one-deploy
// over OIDC needs.
var websiteContributorRoleId = 'de139f84-1756-47ae-9be6-808fbbe84772'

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

resource functionApp 'Microsoft.Web/sites@2025-03-01' existing = {
  name: functionAppName
}

resource functionPublishRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(functionApp.id, identity.id, websiteContributorRoleId)
  scope: functionApp
  properties: {
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', websiteContributorRoleId)
  }
}

output clientId string = identity.properties.clientId
