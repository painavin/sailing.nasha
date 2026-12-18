// A custom domain on the static web app, validated through its CNAME; HTTPS is
// issued automatically.
param siteName string
param domainName string

resource site 'Microsoft.Web/staticSites@2024-04-01' existing = {
  name: siteName
}

resource domain 'Microsoft.Web/staticSites/customDomains@2024-04-01' = {
  parent: site
  name: domainName
  properties: {
    validationMethod: 'cname-delegation'
  }
}
