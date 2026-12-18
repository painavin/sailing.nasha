// The static web app (svnasha-swa). Content is deployed separately, not linked
// to a repo build. Sign-in (trial 2, docs/architecture/people/people.md section
// 5) reads two application settings named in staticwebapp.config.json:
// ENTRA_CLIENT_ID and ENTRA_CLIENT_SECRET (app svnasha-web in the svnasha
// External ID tenant). They are set with `az staticwebapp appsettings set`,
// never here: an appsettings resource would replace the whole set and put the
// secret in the deployment.
param name string
param location string
@allowed(['Free', 'Standard'])
param sku string
param tags object

resource site 'Microsoft.Web/staticSites@2024-04-01' = {
  name: name
  location: location
  tags: tags
  sku: {
    name: sku
    tier: sku
  }
  properties: {
    stagingEnvironmentPolicy: 'Disabled'
    allowConfigFileUpdates: true
  }
}

output name string = site.name
output defaultHostname string = site.properties.defaultHostname
