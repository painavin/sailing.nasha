// Apex (@) A record as an Azure DNS alias of an Azure resource; a CNAME isn't
// allowed at the apex.
param zoneName string
param targetResourceId string
param ttl int = 3600

resource zone 'Microsoft.Network/dnsZones@2018-05-01' existing = {
  name: zoneName
}

resource record 'Microsoft.Network/dnsZones/A@2018-05-01' = {
  parent: zone
  name: '@'
  properties: {
    TTL: ttl
    targetResource: {
      id: targetResourceId
    }
  }
}
