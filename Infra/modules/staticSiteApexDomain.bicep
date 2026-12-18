// The apex custom domain, validated by a TXT token (an apex can't hold the
// CNAME that cname-delegation needs). Its PUT waits until validation succeeds,
// so main.bicep registers it in a separate first stage (the apex block).
param siteName string
param domainName string

resource site 'Microsoft.Web/staticSites@2024-04-01' existing = {
  name: siteName
}

resource domain 'Microsoft.Web/staticSites/customDomains@2024-04-01' = {
  parent: site
  name: domainName
  properties: {
    validationMethod: 'dns-txt-token'
  }
}
