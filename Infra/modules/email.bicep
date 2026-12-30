// Email sending from the domain (docs/architecture/site/domain-and-email.md
// sections 2 and 3): svnasha-email with a customer-managed domain, and
// svnasha-acs that sends through it. Two deployments: the first creates the
// domain and DNS records; after
// `az communication email domain initiate-verification`, the second links it.
// A legacy domain can stay linked beside the new one while the sender moves
// (docs/guides/deploy.md section 5.3a).
param emailServiceName string
param communicationServiceName string
param domainName string
param tags object

@description('Set true only after all four verifications (Domain, SPF, DKIM, DKIM2) report Verified; linking fails before that.')
param domainVerified bool

@description('True once the domain exists: deploys then only read it, because re-applying it resets its verification to NotStarted.')
param domainExists bool = false

@description('Email domain being retired: it must already exist, stays linked and keeps its verification values in the apex TXT list until this is empty. Never created or deleted here.')
param legacyDomainName string = ''

@description('True once the sender address in the settings has moved to domainName; false keeps senderAddress on the legacy domain.')
param senderOnDomain bool = true

@description('Function app whose system identity may send email; empty skips the grant.')
param functionAppName string = ''

// ACS keeps data at rest in this geography; both resources themselves are
// global.
var dataLocation = 'United States'

// Design: docs/architecture/site/domain-and-email.md section 3: one alert
// sender until there's a mailbox. main.bicep passes the same name to the
// function app's settings.
param senderUsername string = 'alert'

resource emailService 'Microsoft.Communication/emailServices@2025-09-01' = {
  name: emailServiceName
  location: 'global'
  tags: tags
  properties: {
    dataLocation: dataLocation
  }
}

resource domainNew 'Microsoft.Communication/emailServices/domains@2025-09-01' = if (!domainExists) {
  parent: emailService
  name: domainName
  location: 'global'
  tags: tags
  properties: {
    domainManagement: 'CustomerManaged'
    userEngagementTracking: 'Disabled'
  }
}

resource domainExisting 'Microsoft.Communication/emailServices/domains@2025-09-01' existing = if (domainExists) {
  parent: emailService
  name: domainName
}

var domainId = domainExists ? domainExisting.id : domainNew.id

resource legacyDomain 'Microsoft.Communication/emailServices/domains@2025-09-01' existing = if (!empty(legacyDomainName)) {
  parent: emailService
  name: legacyDomainName
}

resource sender 'Microsoft.Communication/emailServices/domains/senderUsernames@2025-09-01' = if (domainVerified) {
  name: '${emailService.name}/${domainName}/${senderUsername}'
  dependsOn: [domainNew]
  properties: {
    username: senderUsername
    displayName: 'SV Nasha'
  }
}

resource communication 'Microsoft.Communication/communicationServices@2025-09-01' = {
  name: communicationServiceName
  location: 'global'
  tags: tags
  properties: {
    dataLocation: dataLocation
    // Entra only: no access keys or connection strings.
    disableLocalAuth: true
    linkedDomains: concat(
      domainVerified ? [domainId] : [],
      !empty(legacyDomainName) ? [legacyDomain.id] : []
    )
  }
}

// Narrowest set Microsoft documents for sending with Entra; the built-in owner
// role can also list keys and delete.
resource senderRole 'Microsoft.Authorization/roleDefinitions@2022-04-01' = {
  name: guid(resourceGroup().id, 'svnasha-email-sender')
  properties: {
    roleName: 'SV Nasha email sender (${resourceGroup().name})'
    description: 'Send email through Azure Communication Services with Entra ID.'
    type: 'CustomRole'
    permissions: [
      {
        actions: [
          'Microsoft.Communication/CommunicationServices/Read'
          'Microsoft.Communication/CommunicationServices/Write'
          'Microsoft.Communication/EmailServices/write'
        ]
      }
    ]
    assignableScopes: [resourceGroup().id]
  }
}

resource functionApp 'Microsoft.Web/sites@2024-04-01' existing = if (!empty(functionAppName)) {
  name: functionAppName
}

// Role assignments need the subscription-level form of a custom role's ID.
var senderRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', senderRole.name)

resource functionSendRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(functionAppName)) {
  name: guid(communication.id, functionAppName, senderRole.name)
  scope: communication
  properties: {
    principalId: functionApp!.identity.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: senderRoleId
  }
}

var records = domainExists ? domainExisting!.properties.verificationRecords : domainNew!.properties.verificationRecords

output communicationServiceName string = communication.name
output endpoint string = 'https://${communication.properties.hostName}'
var senderDomainName = senderOnDomain || empty(legacyDomainName)
  ? domainName
  : legacyDomainName
output senderAddress string = '${senderUsername}@${senderDomainName}'
output dkim object = { name: records.DKIM.name, value: records.DKIM.value, ttl: records.DKIM.ttl }
output dkim2 object = { name: records.DKIM2.name, value: records.DKIM2.value, ttl: records.DKIM2.ttl }

// Contract with the apex owner: these TXT values join the single `@` TXT record
// set; this module never writes `@`.
output apexTxtValues array = [records.Domain.value, records.SPF.value]

// The legacy domain's values, for the apex TXT of its own zone while it stays.
output legacyApexTxtValues array = !empty(legacyDomainName)
  ? [
      legacyDomain!.properties.verificationRecords.Domain.value
      legacyDomain!.properties.verificationRecords.SPF.value
    ]
  : []
