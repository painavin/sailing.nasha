// The email DNS records in the sailingnasha.com zone (sub-paid): both DKIM
// CNAMEs and the DMARC policy. The apex `@` TXT (domain verification and SPF)
// belongs to the apex owner; it gets those values from email.bicep's
// apexTxtValues.
param zoneName string
param dkim object
param dkim2 object

@allowed(['none', 'quarantine', 'reject'])
param dmarcPolicy string

@description('Mailbox for DMARC aggregate reports; empty leaves rua out. Supplied from an environment variable, never committed.')
param dmarcReportAddress string = ''

// One policy for the whole domain, so a later mailbox
// (docs/architecture/site/domain-and-email.md section 3) is covered without a
// second record.
var dmarcValue = empty(dmarcReportAddress)
  ? 'v=DMARC1; p=${dmarcPolicy}'
  : 'v=DMARC1; p=${dmarcPolicy}; rua=mailto:${dmarcReportAddress}'

resource zone 'Microsoft.Network/dnsZones@2018-05-01' existing = {
  name: zoneName
}

// ACS's selectors (selector1/2-azurecomm-prod-net) don't clash with a future
// mailbox provider's own selectors.
resource dkimRecord 'Microsoft.Network/dnsZones/CNAME@2018-05-01' = {
  parent: zone
  name: dkim.name
  properties: {
    TTL: dkim.ttl
    CNAMERecord: {
      cname: dkim.value
    }
  }
}

resource dkim2Record 'Microsoft.Network/dnsZones/CNAME@2018-05-01' = {
  parent: zone
  name: dkim2.name
  properties: {
    TTL: dkim2.ttl
    CNAMERecord: {
      cname: dkim2.value
    }
  }
}

resource dmarcRecord 'Microsoft.Network/dnsZones/TXT@2018-05-01' = {
  parent: zone
  name: '_dmarc'
  properties: {
    TTL: 3600
    TXTRecords: [
      {
        value: [dmarcValue]
      }
    ]
  }
}

output dmarcValue string = dmarcValue
