// The zone's only apex (@) TXT record set. Every apex TXT value (site
// validation, email verification, SPF) goes through here, because a second @
// TXT deployment would overwrite this one.
param zoneName string

@minLength(1)
param values string[]

param ttl int = 3600

resource zone 'Microsoft.Network/dnsZones@2018-05-01' existing = {
  name: zoneName
}

resource record 'Microsoft.Network/dnsZones/TXT@2018-05-01' = {
  parent: zone
  name: '@'
  properties: {
    TTL: ttl
    TXTRecords: [for value in values: { value: [value] }]
  }
}
