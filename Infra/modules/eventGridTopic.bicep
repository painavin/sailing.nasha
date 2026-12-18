// The Event Grid system topic (svnasha-evgt) for blob events on svnashastorage:
// Flex blob triggers need the Event Grid source. Its event subscription is
// added with the blob-trigger function, which supplies the webhook endpoint and
// key.
param name string
param location string
param tags object
param storageAccountName string

resource storage 'Microsoft.Storage/storageAccounts@2025-01-01' existing = {
  name: storageAccountName
}

resource topic 'Microsoft.EventGrid/systemTopics@2025-02-15' = {
  name: name
  location: location
  tags: tags
  properties: {
    source: storage.id
    topicType: 'Microsoft.Storage.StorageAccounts'
  }
}

output name string = topic.name
