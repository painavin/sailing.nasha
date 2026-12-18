// Links svnasha-fn as the static web app's /api backend (needs the Standard
// plan). Linking also adds an "Azure Static Web Apps (Linked)" auth provider to
// the function app, which then refuses direct calls.
param siteName string
param backendResourceId string
param backendRegion string

resource site 'Microsoft.Web/staticSites@2025-03-01' existing = {
  name: siteName
}

resource backend 'Microsoft.Web/staticSites/linkedBackends@2025-03-01' = {
  parent: site
  name: 'backend'
  properties: {
    backendResourceId: backendResourceId
    region: backendRegion
  }
}
