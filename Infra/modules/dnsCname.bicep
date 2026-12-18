// A CNAME in an existing Azure DNS zone (the zone lives in sub-paid; this
// module is scoped there).
param zoneName string
param recordName string
param target string
param ttl int = 3600

resource zone 'Microsoft.Network/dnsZones@2018-05-01' existing = {
  name: zoneName
}

resource record 'Microsoft.Network/dnsZones/CNAME@2018-05-01' = {
  parent: zone
  name: recordName
  properties: {
    TTL: ttl
    CNAMERecord: {
      cname: target
    }
  }
}
