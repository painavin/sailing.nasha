# SV Nasha: trials

> Status: **DRAFT** (2026-12-11).
> The trials listed in [tech-stack §10](../architecture/tech-stack.md#10-trials-to-run-first), in the order set by [plan §0b](plan.md#0b-trials).
> Each section gives the question, the setup, the exact steps, what we expect and, once run, what happened.
> Anything that changes a choice gets a decision-log entry; when a trial ends, its conclusions go into the doc that owns them (see [architecture §7](../architecture/architecture.md#7-decided-by-trials-update-this-doc-when-each-ends)).

## Trial 1: boat sign-in through the site's `/api`

### Question

Decision #32 replaced mutual TLS with **OAuth 2.0 client credentials against Entra ID** (the workforce tenant of `sub-free`).
Each boat device has its own app registration with a **certificate credential**, so the private key never leaves the boat.
It asks for an access token for our API (`svnasha-api`) and sends it on every check-in to **`https://www.sailingnasha.com/api/boat/...`**, the same linked Static Web Apps route as the website (T2, T3).

The trial answers:

1. **Does the token reach our code?** Does the Static Web Apps proxy forward `Authorization: Bearer …` to `svnasha-fn` unchanged, and does `svnasha-fn`'s "Azure Static Web Apps (Linked)" App Service authentication let the request through?
   If the proxy replaces `Authorization`, the boat sends the token in **`X-Boat-Authorization`** instead.
2. **Can the Entra side be Bicep?** App registrations, the `Boat.CheckIn` app role, the certificate credential and the role assignment.
3. **How long do tokens last**, and how should the boat refresh them so an Entra hiccup never looks like the boat going silent (N7)?

### What the documentation says (Microsoft Learn, 2026-12-07)

- **Linked backends.** Linking adds an identity provider named "Azure Static Web Apps (Linked)" that "permits only traffic that is proxied through the static web app" ([apis-app-service](https://learn.microsoft.com/azure/static-web-apps/apis-app-service#manage-access-to-azure-app-service)). A boat request that comes through `www` is proxied, so it passes that check.
  - Requests are cut at **45 seconds** ([apis-overview](https://learn.microsoft.com/azure/static-web-apps/apis-overview#api-constraints)).
- **Whether `Authorization` survives the proxy is not documented.**
  - For API Management backends the docs say the static web app "include[s] … a valid access token when proxying" and that a `validate-jwt` policy checks it ([apis-api-management](https://learn.microsoft.com/azure/static-web-apps/apis-api-management#link-an-azure-api-management-service)).
  - The linked provider on `svnasha-fn` very likely works the same way, so **the proxy probably puts its own token in `Authorization`**.
  - Treat that as unconfirmed: the trial settles it (calls 1–3 below).
- **Standards.**
  - RFC 6750 defines `Authorization: Bearer` as the standard header.
  - `X-Boat-Authorization` is our own header, so it isn't RFC 6750, but the token inside it and the way we check it are unchanged (the same pattern as App Service's own `X-ZUMO-AUTH`).
  - If the trial shows `Authorization` survives, the boat uses `Authorization`.
- **Bicep for Entra.**
  - The Microsoft Graph Bicep extension is generally available (`microsoftgraph/v1.0:1.0.0`, [what's new](https://learn.microsoft.com/graph/templates/bicep/whats-new)) and supports `applications`, `servicePrincipals` and `appRoleAssignedTo`, with **`keyCredentials` (certificates) but not passwords**.
  - It does **not support `what-if`** ([limitations](https://learn.microsoft.com/graph/templates/bicep/limitations)), so it lives in its own file, deployed by hand.
- **Token lifetime.**
  - Entra gives an access token a random lifetime of **60–90 minutes** ([access tokens](https://learn.microsoft.com/entra/identity-platform/access-tokens#token-lifetime)).
  - Client credentials issue no refresh token; the client asks again with its certificate.
  - MSAL refreshes **proactively**: when Entra returns `refresh_in` (about half the lifetime) MSAL renews in the background and keeps serving the cached token, so a failed renewal doesn't affect the app ([MSAL high availability](https://learn.microsoft.com/entra/msal/dotnet/advanced/high-availability#proactive-token-renewal)).
- **Assertion format.** The boat signs a JWT with `alg` PS256 and `x5t#S256` ([certificate credentials](https://learn.microsoft.com/entra/identity-platform/certificate-credentials#assertion-format)); MSAL's `WithCertificate()` does this.

### What the server checks

`Libs/NashaApi/Common/Auth/BoatTokenValidator.cs`, using **Microsoft.IdentityModel** (`JsonWebTokenHandler` and the OpenID Connect `ConfigurationManager`, the libraries under Microsoft.Identity.Web; NashaApi stays host-independent, so it doesn't use the ASP.NET Core middleware).
It returns `Result<DeviceIdentity>`, Forbidden for every token fault:

| Check | Rule |
|---|---|
| Header | `Bearer <token>`, scheme case-insensitive, at most `BoatTokenValidator.MaxHeaderLength` (16 KB) |
| Signature | RS256, a key from the tenant's published signing keys. Keys are cached and refreshed when an unknown key ID turns up, so Entra's key rollover needs no deploy |
| Issuer | exactly `https://login.microsoftonline.com/{tenant}/v2.0` (v2 tokens only; v1's `sts.windows.net` issuer is refused) |
| Audience | the `svnasha-api` client ID (a v2 token's `aud` is the client ID, not the App ID URI) |
| Lifetime | `nbf` and `exp` against the **injected `TimeProvider`**, with `BoatTokenValidator.ClockSkew` (**1 minute**). Expired from `exp` + skew |
| App-only | a token with an `scp` claim of any type (a user token) is refused, and `idtyp` must be `app`: an optional access-token claim that `svnasha-api` requests in `Infra/entra/boatIdentity.bicep` ([optional claims reference](https://learn.microsoft.com/entra/identity-platform/optional-claims-reference#v10-and-v20-optional-claims-set)) |
| Role | `roles` contains `Boat.CheckIn` |
| Device | `azp` is in `Nasha:Boat:AllowedClientIds`. Removing a client ID revokes that device on its next request |
| Identity | `oid` (the device's service principal) must be present |

An Entra metadata outage **throws** (a 500, logged) instead of refusing the boat, so it's a visible fault, not a false "boat refused".

Configuration is the `Nasha:Boat` section (`BoatAuthOptions`): `TenantId`, `Audience`, `AllowedClientIds`.
- Malformed values stop the host at startup.
- An empty section starts with every boat refused and logs an error on each attempt.

Tests: `Tests/NashaLib.Tests/Boat/BoatTokenValidatorFacts.cs`, `BoatAuthOptionsFacts.cs`, `BoatTrialApiFacts.cs`.

### Method

- **Code (ships with the next push to `main`):** `POST /api/boat/trial-echo` (`Libs/NashaApi/Boat/BoatTrialApi.cs`, trigger `Webs/NashaFn/Apis/Http/Boat/BoatTrialEcho.cs`), anonymous to the Functions runtime.
  - It checks `Authorization` first, then `X-Boat-Authorization`, and answers 200 with `{clientId, servicePrincipalId, expiresAt, tokenHeader}` or a bare 403.
  - Each refusal is logged with the reason and the token's **unverified** `iss`/`aud`, which shows directly whether the proxy replaced `Authorization`.
  - Until the settings below exist, it refuses everything.
- **Entra (new, by hand):** `Infra/entra/boatIdentity.bicep` creates `svnasha-api` (v2 tokens, app role `Boat.CheckIn` for applications, assignment required) and `svnasha-boat-gateway` (certificate credential), and assigns the role.
  Outputs: `tenantId`, `apiClientId`, `gatewayClientId`.
- **App settings (main Bicep):** `boatTenantId`, `boatApiClientId`, `boatDeviceClientIds` in `Infra/main.bicep` become `Nasha__Boat__*` settings on `svnasha-fn` (`Infra/modules/functionApp.bicep`).
  - Empty by default, so nothing changes until they're set.
  - `main.prod.bicepparam` reads them from `NASHA_BOAT_TENANT_ID`, `NASHA_BOAT_API_CLIENT_ID` and `NASHA_BOAT_DEVICE_CLIENT_IDS` (comma-separated).
  - They're IDs, not secrets.
- **Client:** `scripts/trial1-get-token-and-call.sh` does the following:
  - Makes a throwaway key and self-signed certificate (30 days) in `/private/tmp/claude-501/trial1/`, never in the repo.
  - Gets a token from Entra with a PS256 client assertion.
  - Makes the calls below.

### Steps for the main session (each Azure or Entra change needs Navin's approval first)

1. **Push the code** (Navin commits; CI publishes `svnasha-fn`). `/api/health` through `www` still answers 200.
2. **Make the throwaway credential:** `scripts/trial1-get-token-and-call.sh make-cert`. It prints the public certificate (base64 DER).
3. **Create the Entra registrations** *(Entra change: Navin approves; needs his sign-in with the Application Developer role or higher; `what-if` isn't available for Graph resources)*:
   ```bash
   az deployment group create -g svnasha-rg --name svnasha-boat-identity \
     --template-file Infra/entra/boatIdentity.bicep \
     --parameters gatewayCertificate="<output of step 2>"
   ```
   Fallback without the Graph extension (same result):
   ```bash
   API=$(az ad app create --display-name svnasha-api --sign-in-audience AzureADMyOrg \
     --app-roles '[{"id":"<uuidgen>","value":"Boat.CheckIn","displayName":"Boat check-in","description":"A boat device may check in.","allowedMemberTypes":["Application"],"isEnabled":true}]' --query appId -o tsv)
   az ad app update --id "$API" --set api.requestedAccessTokenVersion=2
   API_SP=$(az ad sp create --id "$API" --query id -o tsv)
   az ad sp update --id "$API_SP" --set appRoleAssignmentRequired=true
   GW=$(az ad app create --display-name svnasha-boat-gateway --sign-in-audience AzureADMyOrg --query appId -o tsv)
   az ad app credential reset --id "$GW" --cert @/private/tmp/claude-501/trial1/gateway.crt --append
   GW_SP=$(az ad sp create --id "$GW" --query id -o tsv)
   az rest -m POST -u "https://graph.microsoft.com/v1.0/servicePrincipals/$API_SP/appRoleAssignedTo" \
     -b "{\"principalId\":\"$GW_SP\",\"resourceId\":\"$API_SP\",\"appRoleId\":\"<the same uuid>\"}"
   ```
4. **Point `svnasha-fn` at them** *(Azure change: Navin approves the `what-if` first)*:
   ```bash
   export NASHA_DNS_SUBSCRIPTION_ID=$(az account show --subscription sub-paid --query id -o tsv)
   export NASHA_BOAT_TENANT_ID=<tenantId> NASHA_BOAT_API_CLIENT_ID=<apiClientId> NASHA_BOAT_DEVICE_CLIENT_IDS=<gatewayClientId>
   az deployment sub what-if --subscription sub-free --location eastus2 --name svnasha-site \
     --template-file Infra/main.bicep --parameters Infra/main.prod.bicepparam
   az deployment sub create  --subscription sub-free --location eastus2 --name svnasha-site \
     --template-file Infra/main.bicep --parameters Infra/main.prod.bicepparam
   az functionapp config appsettings list -g svnasha-rg -n svnasha-fn --query "[?starts_with(name,'Nasha__Boat')]"
   ```
   `what-if` can't show `siteConfig.appSettings` (it showed the same diff with and without the boat values on 2026-12-07), so the last command is the check.
   **Every later deploy must export the same three variables**, or it clears them and every boat is refused (fail closed, logged as an error).
5. **Run the calls:** `scripts/trial1-get-token-and-call.sh call` with the three IDs exported as `NASHA_BOAT_TENANT_ID`, `NASHA_BOAT_API_CLIENT_ID` and `NASHA_BOAT_GATEWAY_CLIENT_ID`.
6. **Read the log** for the refusal lines (`Boat token in … refused`), in Application Insights `traces`, to see what arrived in `Authorization`.
7. **Clean up:** `scripts/trial1-get-token-and-call.sh clean`. Keep or delete the Entra registrations (Navin's call); deleting `svnasha-boat-gateway` revokes the throwaway credential.

### Expected results

| Call | Expected | What it tells us |
|---|---|---|
| Token request | 200 with `expires_in` 3600–5400; claims `iss` …/v2.0, `aud` = API client ID, `azp` = gateway, `roles` = [`Boat.CheckIn`], `ver` 2.0 | Registrations, role and certificate credential work (question 2); actual lifetime and `refresh_in` (question 3) |
| 1. `Authorization` via `www` | **200** with `tokenHeader: Authorization` if the proxy forwards it; **403** (log shows a foreign `iss`) if it replaces it; **401** if the linked auth rejects our token | Question 1 |
| 2. `X-Boat-Authorization` via `www` | **200**, `tokenHeader: X-Boat-Authorization` | The fallback works |
| 3. Both headers | 200; `tokenHeader` names whichever arrived intact | Confirms 1 and 2 together |
| 4. No token | 403 | Fails closed |
| 5. Tampered token | 403 | Signature checked |
| 6. Straight to `svnasha-fn` | 401 | Only proxied traffic gets in |
| 7. `/api/health` via `www` | 200 | Website path unchanged |

### Boat refresh rule (question 3, proposed for the contract)

Get a token through MSAL (`AcquireTokenForClient`) before every check-in and let MSAL's cache and `refresh_in` do the renewal.
- If Entra returns no `refresh_in`, renew once less than half the lifetime remains.
- A token that fails to renew is still used until it expires, and a failed renewal is never reported as the server being down.
- The server's gone-silent watchdog (N7) should allow at least one token lifetime plus the clock skew before it counts a refused boat as silent, and it raises a separate "boat can't sign in" alarm when check-ins arrive but are refused.

Both belong in the check-in contract in `architecture/architecture.md`.

### Results

*Not run yet.*

| Item | Result |
|---|---|
| Date run | |
| Token: `expires_in`, `refresh_in` | |
| Call 1 (`Authorization` via `www`) | |
| Call 2 (`X-Boat-Authorization`) | |
| Calls 3–7 | |
| What arrived in `Authorization` (from the log) | |
| Decision: which header the boat uses | |

## Trial 2: sign-in with Entra External ID through Static Web Apps, roles from Entra app roles

**Status:** prepared 2026-12-07, **not run**.
Code, config and docs are ready; nothing in Azure, Entra or the `svnasha` tenant has been changed.
Navin approves the [setup](#t2-setup) first.

### T2 question

Can `www.sailingnasha.com` sign invited people in through the External ID tenant `svnasha` with an email one-time code, and give them the **Entra app roles** assigned to them on `svnasha-web` through Static Web Apps' roles function, with NashaApi checking those roles on the server for every request (A2–A5, A8)?

### T2 findings (Microsoft Learn, 2026-12-07)

| Topic | Finding | Source |
|---|---|---|
| External ID as a Static Web Apps provider | A **custom OpenID Connect provider** under `auth.identityProviders.customOpenIdConnectProviders`, Standard plan only. Any custom provider **disables all the preconfigured ones** (GitHub, aad…). Client id and secret are **application-setting names**, never values. Callback: `https://<site>/.auth/login/<provider>/callback`. | [Custom authentication](https://learn.microsoft.com/azure/static-web-apps/authentication-custom) |
| Metadata URL | `https://svnasha.ciamlogin.com/e467d860-84b4-4c5f-8319-1ca3e6f20db2/v2.0/.well-known/openid-configuration`. The tenant id comes from the tenant's public metadata (`login.microsoftonline.com/svnasha.onmicrosoft.com/v2.0/.well-known/openid-configuration`); it isn't a secret. | [Supported features: authority](https://learn.microsoft.com/entra/external-id/customers/concept-supported-features-customers#openid-connect-and-oauth2-flows) |
| Roles function | `auth.rolesSource: "/api/GetRoles"`. Static Web Apps POSTs `{identityProvider, userId, userDetails, claims[{typ,val}], accessToken}` **after each sign-in** and needs `200 {"roles":[...]}`. Needs Standard, custom authentication and a managed or **linked** function app. Once configured it **can't be called from outside**, and invitation roles are ignored. Roles are fixed for the session. Unlimited roles this way (25 by invitation); the config file allows 50 distinct roles and 20 KB. **It is a preview feature.** | [Manage roles (function)](https://learn.microsoft.com/azure/static-web-apps/authentication-custom#manage-roles), [Quotas](https://learn.microsoft.com/azure/static-web-apps/quotas), [Configuration restrictions](https://learn.microsoft.com/azure/static-web-apps/configuration#restrictions) |
| Claims reaching the API | **Not forwarded.** The `x-ms-client-principal` header sent to the API carries `identityProvider`, `userId`, `userDetails` and `userRoles`; the **`claims` array is only in `/.auth/me` and the roles function**. NashaApi can't read `amr` or any other claim per request. | [User information](https://learn.microsoft.com/azure/static-web-apps/user-information) |
| `userId` | Static Web Apps' own id: different per app, and new if a user is removed and re-added. Not used as our key. | [User information](https://learn.microsoft.com/azure/static-web-apps/user-information) |
| MFA limits in external tenants | When the first factor is the **email one-time code, email can't also be the second factor**; only TOTP or SMS (a paid add-on) could be. Conditional Access is included for the first 50,000 monthly users, but in external tenants it **targets apps (or all resources), not groups**: assignments are "all users, minus exclusions". Roles can't select a policy. | [MFA in external tenants](https://learn.microsoft.com/entra/external-id/customers/concept-multifactor-authentication-customers#enable-mfa-methods), [Supported features: Conditional Access](https://learn.microsoft.com/entra/external-id/customers/concept-supported-features-customers#conditional-access), [MFA licensing](https://learn.microsoft.com/entra/identity/authentication/concept-mfa-licensing#available-versions-of-microsoft-entra-multifactor-authentication) |
| Client credentials in external tenants | Machine-to-machine sign-in (client credentials) in an **external** tenant is a **paid add-on, billed per token**. So the boat's app registrations (decision #32) **stay in the workforce tenant**. | [Pricing: premium add-ons](https://learn.microsoft.com/entra/external-id/external-identities-pricing#premium-add-ons) |
| Microsoft personal accounts later | Possible: "Add Microsoft account as an identity provider" exists for external tenants, alongside Google, Apple and Facebook. It's added to the user flow without changing our code. | [Add an identity provider to a user flow](https://learn.microsoft.com/entra/external-id/customers/how-to-add-identity-provider-to-user-flow-customers) |
| Where the secret goes | Static Web Apps application settings are **encrypted at rest** and set with `az staticwebapp appsettings set`. A **Key Vault reference** (`@Microsoft.KeyVault(...)`) also works for custom-auth secrets: Standard plan, the site's system identity, production environment only. | [Application settings](https://learn.microsoft.com/azure/static-web-apps/application-settings), [Key Vault secrets](https://learn.microsoft.com/azure/static-web-apps/key-vault-secrets) |
| Bicep for the tenant | The Microsoft Graph Bicep extension can deploy to an external tenant (tenant scope, no subscription), but it **can't create client secrets**, has **no what-if**, and needs Owner at `/` in that tenant. **We use `az rest` against Graph.** | [Deploy without a subscription](https://learn.microsoft.com/graph/templates/bicep/how-to-deploy-without-azure-sub), [Limitations](https://learn.microsoft.com/graph/templates/bicep/limitations) |
| User flow and app link (Graph) | `POST /identity/authenticationEventsFlows` (`#microsoft.graph.externalUsersSelfServiceSignUpEventsFlow`, identity provider `EmailOtpSignup-OAUTH`), then `POST .../conditions/applications/includeApplications`. One user flow per app. | [Create a user flow](https://learn.microsoft.com/graph/api/identitycontainer-post-authenticationeventsflows), [Add an app to it](https://learn.microsoft.com/graph/api/authenticationconditionsapplications-post-includeapplications), [Identity provider ids](https://learn.microsoft.com/graph/api/onauthenticationmethodloadstartexternalusersselfservicesignup-post-identityproviders) |
| App roles in external tenants | **Supported, no extra licence:** define app roles on the app registration and assign users to them; External ID puts the assigned roles in the **`roles` claim of the ID token**. Assigning **groups** to roles works only through Microsoft Graph, and nested groups aren't supported. | [RBAC in external tenants](https://learn.microsoft.com/entra/external-id/customers/how-to-use-app-roles-customers), [Supported features: app registration](https://learn.microsoft.com/entra/external-id/customers/concept-supported-features-customers#application-registration) |
| Roles function from claims | One of the documented uses of a roles function is to "determine a user's roles based on claims returned by the identity provider". The body's `claims` are the identity provider's sign-in claims (the documented example is an ID token's). | [Manage roles (function)](https://learn.microsoft.com/azure/static-web-apps/authentication-custom#manage-roles) |
| Assignment required | With **Assignment required?** on the enterprise app, only users assigned to it get a token; anyone else gets **AADSTS50105** on Entra's own page, which can't be customised. **Global Administrators skip the check.** | [Restrict an app to a set of users](https://learn.microsoft.com/entra/identity-platform/howto-restrict-your-app-to-a-set-of-users), [AADSTS50105](https://learn.microsoft.com/troubleshoot/entra/entra-id/app-integration/error-code-aadsts50105-user-not-assigned-role) |
| Invited users only | Self-service sign-up can be turned off in a sign-up-and-sign-in user flow (`isSignUpAllowed: false`, Graph). External users can be created by an admin in the Entra admin center or with Graph. | [Disable sign-up](https://learn.microsoft.com/entra/external-id/customers/how-to-disable-sign-up-user-flow), [Groups and app roles support](https://learn.microsoft.com/entra/external-id/customers/how-to-use-app-roles-customers#groups-and-application-roles-support), [Default user permissions](https://learn.microsoft.com/entra/external-id/customers/reference-user-permissions) |
| Session length | **Not documented for Static Web Apps.** App Service authentication, which Static Web Apps' sign-in follows, keeps a session for 8 hours (plus a refresh grace period). Test 6 measures it. | [App Service: session token expiry](https://learn.microsoft.com/azure/app-service/configure-authentication-oauth-tokens#refresh-auth-tokens) |

### T2 decisions (#34, #35)

- **Email one-time codes only, for everyone** ([decision #34](../decisions/README.md)): one provider, `entra`, and one app registration, `svnasha-web`, with one 180-day secret.
- **Roles are Entra app roles** ([decision #35](../decisions/README.md)): Microsoft's standard pattern instead of our own role store.
  1. The Owner assigns roles in the Entra admin center (Enterprise apps → `svnasha-web` → Users and groups).
  2. Entra puts them in the sign-in's `roles` claim.
  3. Our roles function passes them on to Static Web Apps.
  4. NashaApi checks them on every request.

  There is no `people` role data, no Cosmos access for the site's sign-in, and no `NashaApp role` command.

What the code does ([architecture §4](../architecture/architecture.md#4-security-model)):

- **The roles function only passes roles on** (`RolesApi`): from claims of type `roles` (or the long `.../claims/role`), it keeps the four app role values exactly (`crew`, `shorecontact`, `editor`, `owner`, case-sensitive) and drops anything else.
  It needs a sign-in that names one account by object id (the `oid` claim and `userDetails` must agree) and reads no store.
- **NashaApi reads roles from the header** Static Web Apps sets (`userRoles`), keeping only the four names, and only with an account (`NashaPrincipal`); `RoleGuard` checks them on every call.
  - A malformed, oversized or duplicated header, an unknown provider or more than 16 roles is anonymous.
  - NashaWeb drops any header the browser sends, and its dev sign-in exists only for Local.
- **Key = External ID object id**, never an email. `/account/` shows the account id, so the Owner can find the person in the admin center.
- **Changes take effect at the next sign-in**, because Static Web Apps fixes roles for the session. **Crew dates (CR3) are manual:** the Owner removes the assignment when a trip ends.

<a id="t2-setup"></a>
### T2 setup (for Navin to approve; the main session runs it)

Nothing in Bicep changes for this trial, so the push doesn't wait for a deploy. Do steps 1–6 before pushing anyway, so sign-in works as soon as the site has it.

**To create or change** (the list for approval):

| # | Where | What |
|---|---|---|
| 1 | `svnasha` tenant | app registration **`svnasha-web`** with **four app roles** (`owner`, `editor`, `crew`, `shorecontact`, users only): web redirect `https://www.sailingnasha.com/.auth/login/entra/callback`, logout `.../.auth/logout/entra/callback`, ID tokens on, Graph `openid profile email` with admin consent, optional ID-token claim `email`; its service principal with **Assignment required** on |
| 2 | `svnasha` tenant | one **client secret** on `svnasha-web`, 180 days (ends 2027-06-05) |
| 3 | `svnasha` tenant | user flow **`svnasha-signin`**: email one-time code, **sign-up turned off**, collects email and display name; `svnasha-web` linked to it |
| 4 | `svnasha-swa` | application settings **`ENTRA_CLIENT_ID`** and **`ENTRA_CLIENT_SECRET`** |
| 5 | Navin's calendar | reminder on 2027-05-06 to rotate the secret |
| 6 | `svnasha` tenant | Navin's account, made through a short **sign-up window** (not the admin center, see [T2 results](#t2-results)), assigned **Owner** on `svnasha-web` |

Commands:

1. **Sign in to the external tenant in a separate CLI profile**, so its session never mixes with `sub-free`.
   Graph calls need Application Administrator and External ID User Flow Administrator (or Global Administrator).
   If the Azure CLI's token lacks a Graph scope (403 on the user flow), do that step in the Entra admin center; the portal path is given.
   ```sh
   export AZURE_CONFIG_DIR="$HOME/.azure-svnasha"
   az login --tenant e467d860-84b4-4c5f-8319-1ca3e6f20db2 --allow-no-subscriptions
   ```
2. **App registration** `svnasha-web` with its app roles (row 1). The three scope ids are Graph's public `openid`, `profile` and `email` permissions. The app role ids are fixed here so the doc and the tenant agree; they aren't secrets.
   ```sh
   app=$(az rest --method POST --url https://graph.microsoft.com/v1.0/applications --body '{
     "displayName": "svnasha-web", "signInAudience": "AzureADMyOrg",
     "web": { "redirectUris": ["https://www.sailingnasha.com/.auth/login/entra/callback"],
              "logoutUrl": "https://www.sailingnasha.com/.auth/logout/entra/callback",
              "implicitGrantSettings": { "enableIdTokenIssuance": true } },
     "appRoles": [
       { "id": "a346b43d-0c57-41db-9ee0-91efa8323c5b", "value": "owner", "displayName": "Owner", "description": "Manages users, roles and boat devices (A4).", "allowedMemberTypes": ["User"], "isEnabled": true },
       { "id": "3cfa324c-4237-441c-9f7c-1235702d4788", "value": "editor", "displayName": "Editor", "description": "Creates and edits content and sends boat commands (A3).", "allowedMemberTypes": ["User"], "isEnabled": true },
       { "id": "06dd8bfa-84e1-4cfc-b80c-3904a3848c0c", "value": "crew", "displayName": "Crew", "description": "Sees the exact live location and Crew content (A2).", "allowedMemberTypes": ["User"], "isEnabled": true },
       { "id": "48f9434a-adb7-402c-933d-0ff7e3d2d33c", "value": "shorecontact", "displayName": "Shore contact", "description": "Sees the emergency page, float plans and the position during passages (A8).", "allowedMemberTypes": ["User"], "isEnabled": true } ],
     "requiredResourceAccess": [{ "resourceAppId": "00000003-0000-0000-c000-000000000000", "resourceAccess": [
         { "id": "37f7f235-527c-4136-accd-4a02d197296e", "type": "Scope" },
         { "id": "14dad69e-099b-42c9-810b-d002981feec1", "type": "Scope" },
         { "id": "64a6cdd6-aab1-4aaf-94b8-3cc8405e90d0", "type": "Scope" } ] }],
     "optionalClaims": { "idToken": [{ "name": "email", "essential": false }] } }')
   appObjectId=$(jq -r .id <<<"$app"); appId=$(jq -r .appId <<<"$app")
   # Assignment required: only people assigned a role can sign in (A2).
   sp=$(az rest --method POST --url https://graph.microsoft.com/v1.0/servicePrincipals \
     --body "{\"appId\":\"$appId\",\"appRoleAssignmentRequired\":true}" --query id -o tsv)
   graphSp=$(az rest --url "https://graph.microsoft.com/v1.0/servicePrincipals(appId='00000003-0000-0000-c000-000000000000')" --query id -o tsv)
   # Admin consent, so nobody sees a consent prompt (required when assignment is required).
   az rest --method POST --url https://graph.microsoft.com/v1.0/oauth2PermissionGrants --body "{
     \"clientId\":\"$sp\",\"consentType\":\"AllPrincipals\",\"resourceId\":\"$graphSp\",\"scope\":\"openid profile email\"}"
   ```
3. **Client secret, straight into Static Web Apps, never printed or saved** (rows 2, 4, 5):
   ```sh
   secret=$(az rest --method POST --url "https://graph.microsoft.com/v1.0/applications/$appObjectId/addPassword" \
     --body '{"passwordCredential":{"displayName":"svnasha-swa","endDateTime":"2027-06-05T00:00:00Z"}}' --query secretText -o tsv)
   AZURE_CONFIG_DIR="$HOME/.azure" az staticwebapp appsettings set --name svnasha-swa --resource-group svnasha-rg \
     --subscription sub-free --setting-names "ENTRA_CLIENT_ID=$appId" "ENTRA_CLIENT_SECRET=$secret" --output none
   unset secret
   ```
   *Later (recommended):*
   - Keep the secret in `svnasha-kv` with `--expires`.
   - Give `svnasha-swa` a system identity with Key Vault Secrets User.
   - Set the app setting to `@Microsoft.KeyVault(VaultName=svnasha-kv;SecretName=entra-client-secret)`, so Key Vault's near-expiry event can warn through `svnasha-alerts` (T9-style).

   That is an Azure change for a later what-if.
4. **User flow** `svnasha-signin`, sign-up off, and the app link (row 3).
   Portal: *External Identities › User flows › New user flow*, then the Graph PATCH for sign-up.
   Check *External Identities › All identity providers › Email one-time passcode* is enabled for the tenant.
   ```sh
   flow=$(az rest --method POST --url https://graph.microsoft.com/v1.0/identity/authenticationEventsFlows --body '{
     "@odata.type": "#microsoft.graph.externalUsersSelfServiceSignUpEventsFlow",
     "displayName": "svnasha-signin",
     "onAuthenticationMethodLoadStart": { "@odata.type": "#microsoft.graph.onAuthenticationMethodLoadStartExternalUsersSelfServiceSignUp",
       "identityProviders": [{ "id": "EmailOtpSignup-OAUTH" }] },
     "onInteractiveAuthFlowStart": { "@odata.type": "#microsoft.graph.onInteractiveAuthFlowStartExternalUsersSelfServiceSignUp", "isSignUpAllowed": false },
     "onAttributeCollection": { "@odata.type": "#microsoft.graph.onAttributeCollectionExternalUsersSelfServiceSignUp",
       "attributes": [
         { "id": "email", "displayName": "Email Address", "userFlowAttributeType": "builtIn", "dataType": "string" },
         { "id": "displayName", "displayName": "Display Name", "userFlowAttributeType": "builtIn", "dataType": "string" } ],
       "attributeCollectionPage": { "views": [{ "inputs": [
         { "attribute": "email", "label": "Email Address", "inputType": "text", "hidden": true, "editable": false, "writeToDirectory": true, "required": true },
         { "attribute": "displayName", "label": "Your name", "inputType": "text", "hidden": false, "editable": true, "writeToDirectory": true, "required": true } ] }] } } }' --query id -o tsv)
   az rest --method POST --url "https://graph.microsoft.com/v1.0/identity/authenticationEventsFlows/$flow/conditions/applications/includeApplications" \
     --body "{\"@odata.type\":\"#microsoft.graph.authenticationConditionApplication\",\"appId\":\"$appId\"}"
   ```
   If creating the flow with `isSignUpAllowed: false` is refused, create it with `true`, then switch it off with the documented `PATCH https://graph.microsoft.com/beta/identity/authenticationEventsFlows/$flow` (body in [Disable sign-up](https://learn.microsoft.com/entra/external-id/customers/how-to-disable-sign-up-user-flow#disable-sign-up-flow)).
5. **Navin's account and the Owner role** (row 6), in the Entra admin center of the `svnasha` tenant:
   1. **Not** *Users › New user* (that makes an email-with-password account): turn sign-up on in `svnasha-signin`, sign up at `/account/` with the email and the code (AADSTS50105 at the end is expected), then turn sign-up off. Steps in [T2 results](#t2-results), "Inviting someone".
   2. *Enterprise apps › svnasha-web › Users and groups › Add user/group*: him, role **Owner**, **Assign**.
6. **Push the code.** CI publishes the site (with the auth, routes and `rolesSource` in `staticwebapp.config.json`) and the API (`/api/GetRoles`, `/api/me`).
7. **Sign in** at `https://www.sailingnasha.com/account/` with his email and the code. It should show Owner in both rows.

### T2 how to test

| # | Do | Expect |
|---|---|---|
| 1 | Open `https://www.sailingnasha.com/account/` signed out, sign in as Navin (setup step 7) | 302 to `/.auth/login/entra`; the External ID page asks for an email and sends a code; back on `/account/`: "Signed in as <name> with roles: Owner", **Owner in both rows** |
| 2 | Look at `/.auth/me` | `identityProvider: "entra"`, **`userDetails` is a GUID** (the object id: proves `nameClaimType` set to the long object id claim), and claims include `oid`, `email`, `name` and **one `roles` claim per app role** (note the claim type and value shape exactly; `RolesApi` accepts `roles` or `.../claims/role`, one role per claim) |
| 3 | Sign in with a **second test email** that exists as an external user but has **no assignment** | Entra's error page (AADSTS50105); no Static Web Apps session. Then assign it **Crew** and sign in again: `/account/` shows Crew in both rows |
| 4 | Signed in as Owner, open `/admin/` | Passes the route rule (404, since there's no admin page yet, not 403). The Crew test user: the account page (403). Signed out: sign-in (401) |
| 5 | Remove the test user's Crew assignment while they're signed in; refresh `/account/`; then sign out and in | Still Crew until the session ends (expected, decision #35); after signing in again, AADSTS50105 (no assignment left) |
| 6 | Leave a signed-in session idle; note when `/.auth/me` turns null | Records Static Web Apps' session length (not documented; App Service's is 8 hours) in architecture §4 |
| 7 | `curl -s -H "x-ms-client-principal: <base64 of a forged principal with userRoles ["owner"]>" https://www.sailingnasha.com/api/me` | `{"signedIn":false,...}`. **Critical**: proves Static Web Apps drops a client-sent header. If it doesn't, stop the trial (the API would trust forged roles) |
| 8 | `curl -X POST https://www.sailingnasha.com/api/GetRoles` with a body claiming `roles: owner`, and the same to `https://svnasha-fn.azurewebsites.net/api/GetRoles` | Refused (Static Web Apps blocks external calls to a `rolesSource`; the function app refuses direct calls, 401). If the first one answers, record it: it echoes made-up roles to the caller but can't change any session. **Re-run 7 and 8 after every `Infra/` deploy**, since a redeploy of `svnasha-fn` must not reset the link's auth |
| 8a | `curl -sI` on `/api/me`, `/api/health`, `/account/` and `/admin/` and look at the headers | `Cache-Control: no-store` on all four (the `/api/*`, `/account*` and `/admin*` route rules, and the API itself) |
| 8b | Assign the test user **two** roles (Crew and ShoreContact), sign in, and look at `/.auth/me` and `/account/` | Both roles arrive and both show in both rows. If either is missing, the claim shape differs from test 2 (one claim per role) and `RolesApi` must be taught it: a user with two roles must not end up with none |
| 9 | Sign in with an email that isn't in the tenant at all | No sign-up page: the flow refuses an unknown email (sign-up is off) |
| 10 | Locally: NashaWeb, then `/.auth/login/dev?user=crew` (also owner, editor, lookout, public) and `/account/` | The same page, with each sample user's role; with `Nasha__Environment=Test` there's no `/.auth/login/dev` (404) |

**Hard gate:** tests 6, 7 and 8 must pass **before any role-protected data is served** (the logbook, documents, money, admin).
Tests 7 and 8 are automated as `scripts/check-live-auth.sh`: CI runs it in `verify-live`, after both deploys, and it's run by hand (`scripts/check.sh live`) after every `Infra/` deploy ([deploy runbook](../runbooks/deploy.md)).
A failure means stop and fix, never serve.

**Expected result:** all pass. Then the trial's conclusions (claim shape, session length) go into [architecture §4](../architecture/architecture.md#4-security-model), and the secret's expiry into Navin's reminders.

### T2 risks and open points

- **Forged header (test 7).** The design relies on Static Web Apps replacing any `x-ms-client-principal` the browser sends, now including its `userRoles`. Microsoft documents that its edge adds the header, not that it strips a client's; the test proves it.
- **The `roles` claim's shape in the roles function's body** isn't documented for custom OpenID Connect providers.
  If it arrives differently (for example one claim holding a JSON array), `RolesApi` returns no roles (fails closed) and test 2 shows the shape to support.
- **`nameClaimType`:** first set to `"oid"`, which broke the first real sign-in (Static Web Apps retried the roles call, then showed a 500).
  - App Service authentication, which Static Web Apps uses, maps `oid` to `http://schemas.microsoft.com/identity/claims/objectidentifier`, so it now names that.
  - The roles function logs the claim names it receives (never values) so test 2 can confirm the shape.
  - **Caveat (2026-12-08):** the 04:41 500 had the same signature as the later sign-in loop (many sign-ins in a row, then a 500), so the `oid` change may not have been its whole cause; the cacheable sign-in redirect (8a) likely contributed.
- **The roles function is preview.** If it breaks, sign-in still works but nobody has roles, in the route rules or the API.
- **Changes wait for the next sign-in** (test 5). A removed role or a finished Crew trip keeps working until the session ends; blocking the account in Entra stops new sign-ins only.
- **Admin and customer accounts.** If Navin's site sign-in resolves to the same user as his tenant admin account (a Global Administrator), the assignment check doesn't apply to it. Test 3 uses a separate test email for that reason.
- **Admin-created users signing in with an email code** (setup step 5) is documented for external users but not yet tried here; if it fails, switch sign-up on for one sign-in (step 4's PATCH), then off again.
- **Email codes only (decision #34):** whoever controls an Owner's mailbox controls the Owner role. Server-side role checks and Entra's audit log are the protection.
- **Audit (X4):** role changes are in Entra's audit log; alarm-recipient changes and boat commands still need our `audit` container when they're built.
- **No email binding.** The roles function's body can't be verified on our side, so no email in it ever decides anything; only the app roles Entra issued for that sign-in count.
- **Route rules are fixed at sign-in.** `/admin*` (Owner) and `/account*` keep the roles from sign-in until sign-out, so pages behind them must hold no private data; NashaApi checks every call.
- **`*.ciamlogin.com` is not on the Claude Code allowlist** (blocked from this Mac's sandbox on 2026-12-07). The sign-in happens in Navin's browser, so the trial doesn't need it.
- **What keeps direct calls out (test 8).** Linking `svnasha-fn` to the site adds an identity provider named *Azure Static Web Apps (Linked)* to the function app's authentication settings, and the function app then accepts only proxied traffic.
  - Unlinking deliberately leaves that provider in place, and `az staticwebapp backends unlink --remove-backend-auth` removes it ([bring your own functions](https://learn.microsoft.com/azure/static-web-apps/functions-bring-your-own#unlink-an-azure-functions-app), [`az staticwebapp backends unlink`](https://learn.microsoft.com/cli/azure/staticwebapp/backends?view=azure-cli-latest)).
  - The docs say nothing about whether a Bicep redeploy of the `Microsoft.Web/sites` resource can reset it, so we don't declare `authsettingsV2` ourselves (it could fight the link) and instead check after every deploy (`scripts/check-live-auth.sh`).
  - Never run the unlink command with `--remove-backend-auth`.
- A9 (account recovery and sessions) is outside this trial.

### T2 results

**Run 2026-12-08. Sign-in works: Navin is signed in as Owner.**
Setup steps 1–4 and 6 were run by the main session with Navin's approval (app `svnasha-web`, app id `ff6af954-3f5e-4a87-939c-fe91801f7de0`; user flow `svnasha-signin`).

| # | Result |
|---|---|
| 1 | **Pass** (2026-12-08 13:40 UTC), after two fixes found on the way. (a) The first account, created through Graph, was an **email-with-password** account: Graph requires a password when creating a customer account, and existing accounts keep their sign-in method ([update sign-in methods](https://learn.microsoft.com/entra/external-id/customers/concept-authentication-methods-customers#update-sign-in-methods)). It was deleted and re-created through the code sign-up (see "Inviting someone" below). (b) `nameClaimType: "oid"` gave a 500 after sign-in; the long object id claim name fixed it (commit `58f9458`). |
| 2 | **Pass.** The roles function's log (claim names only) shows what Static Web Apps sends for this provider: the object id as `http://schemas.microsoft.com/identity/claims/objectidentifier`, the email as `http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress`, `name`, `preferred_username`, and the app roles as short **`roles`** claims, one per role. Identity consistent; one role (Owner). **Correction (2026-12-08):** the "about nine roles calls per sign-in" were not retries: App Insights shows each with its own operation id, about 70 sign-ins between 13:37 and 13:53 UTC. That was the sign-in loop in 8a. **One roles call per sign-in is the healthy signature.** |
| 3 | Not run yet: needs a second test email. |
| 4 | **Pass** signed out: `/admin/` and `/account/` redirect (302) to `/.auth/login/entra`. Signed-in half not run yet. |
| 5 | Not run yet: needs the test user. |
| 6 | **Started** 2026-12-08 13:40 UTC (Navin's sign-in). Check when `/.auth/me` turns null. |
| 7 | **Pass** (`scripts/check-live-auth.sh`, and in CI after every API publish): a forged Owner header through `www` isn't believed. |
| 8 | **Pass.** `POST https://www.sailingnasha.com/api/GetRoles` returns 404 (Static Web Apps blocks external calls to a `rolesSource`); direct to `svnasha-fn`, 401. |
| 8a | **Failed, then fixed (2026-12-08).** `/api/me` sends `no-store` (set by the API); `/api/health` sends none (not per-user). But the signed-out 302s from `/account/`, `/admin/` and `/.auth/complete` carried the global `public, max-age=300`: **Static Web Apps gives its own auth redirects the `globalHeaders`**, and route-rule headers don't reach them. It wasn't harmless: the browser's own cache replayed the 302 after sign-in, Entra signed in silently again, and sign-in looped until Static Web Apps returned a 500. GPS fix: the global `Cache-Control` is now `no-cache` ([site plumbing §3](../architecture/site-plumbing.md)); `swa-config.test.ts` keeps it uncacheable and `scripts/check-live-auth.sh` checks the live redirects after every publish. |
| 8b, 9 | Not run yet: need the test user and an unknown email. |
| 10 | Covered by `DevSignInFacts` (Local, Test and Prod). |

**Inviting someone (found in test 1):** don't create people in the admin center or through Graph: that makes an email-*with-password* account, which keeps asking for a password.
Instead:
1. Turn sign-up **on** in `svnasha-signin`.
2. The person signs up at `/account/` with their email and the code, and sees AADSTS50105 (no role yet).
3. The Owner assigns their role on `svnasha-web` and turns sign-up **off**.
4. They sign in again.

While sign-up is on, a stranger could create an account but still can't get in (assignment required).
Toggle: `PATCH https://graph.microsoft.com/beta/identity/authenticationEventsFlows/<flow id>` with `onInteractiveAuthFlowStart.isSignUpAllowed` ([disable sign-up](https://learn.microsoft.com/entra/external-id/customers/how-to-disable-sign-up-user-flow)).
`NashaApp users invite` now does these steps, emailing the link and returning, then `users finish` gives the role and closes sign-up (decision #59): see the [users runbook](../runbooks/users.md).

## Trial 7: place names from our own map tiles

> Status: **RUN** locally 2026-12-12; the production script is not yet run. Open items #6 (place names) and #70 (the region name on Where we are). Read-only; nothing is deployed and nothing is merged.

### Question

The production basemap (`tiles.pmtiles` and the dated copy in the private `basemap` container) is the Protomaps build 4.15.2 of OpenStreetMap data dated 2026-12-09, with the layers `places`, `pois`, `water`, `earth` and `boundaries`, zoom 0 to 15 ([basemap guide](../guides/basemap.md)). The trial answers:

1. **Can C# read that file** with the Function app's own identity, by byte range, without a download: the archive header and directories, then one tile? Does `PMTiles.NET` (0.1.2) do it (v3 archives, reading from an Azure blob, leaf directories, gzip, maintenance), or do we need a small reader of our own (about 200 lines)? The tile is decoded with `NetTopologySuite.IO.VectorTiles.Mapbox`.
2. **What do our tiles name?** For the 26 stored segments (13 Legs, 13 Stays: the Stay centre, the Leg start and end) and a few synthetic points, which layer and kind comes back: marina, cay or island, town, named water, or only a region? How many get nothing?
3. **How long does a lookup take** and how many range reads (cold, then with the directory cached)?
4. **Is the answer deterministic** for the same file (two runs, two dated copies)?
5. **Which source gives the right country** (ISO 3166-1 alpha-2) for a point, for the stored `startCountry` and `endCountry` of open item #88: (a) our tiles (`boundaries` lines, `places` labels), (b) Natural Earth country polygons with a point-in-polygon test, or (c) the time zone's country from the tz database? Per source: how many points get a country, none, or disagree with another source (counts only), the cost, and the borders it cannot decide.

The outcome is a source for place names (one of: **tiles are enough**; **tiles plus GeoNames** (cays, marinas, anchorages, CC BY 4.0) for what the tiles lack; or **region only for now**) and a source for the country.

### What the documentation says

To fill in (Microsoft Learn and the PMTiles v3 specification): the header layout (127 bytes), the Hilbert tile id, the directory encoding, the compression of directories and tiles, `BlobClient.DownloadStreamingAsync` with an `HttpRange`, and the Protomaps layer and `kind` values in the `pois` and `places` layers.

### Method

- Branch `agent/place-names-trial`, read-only, **never merged**. Nothing under `Libs/` or `Webs/` changes; the code lives in a trial folder that is deleted when the trial ends (prototypes are temporary).
- Local runs read `~/.nasha-data/basemap/bvi-fll.pmtiles` from disk (a bounding box from the BVI to Florida via the Bahamas); production runs read `tiles.pmtiles` in `svnashastorage` with Navin's own sign-in (`az login`), run by Navin from a script the agent writes in `~/.nasha-data/`.
- Positions come from the stored segments through the existing read path. **Names and coordinates never go into the repo, a test, a doc or a report**: the agent writes them to a local file in `~/.nasha-data/` only, and reports counts and kinds.
- Tests, if any, use a tiny synthetic PMTiles file built in the test with invented places.
- No Azure change. No `--env prod` from the agent: Navin runs the production step.

### Steps

1. Read the PMTiles v3 specification and the Protomaps layer documentation; list the `kind` values of `pois`, `places`, `water` and `earth` that could name a marina, a cay, an anchorage, a town or a region.
2. Evaluate `PMTiles.NET` against the local file, then write the minimal reader if it falls short.
3. Decode tiles with `NetTopologySuite.IO.VectorTiles.Mapbox`; pick the nearest named feature, or the one that contains the point, by kind priority.
4. Run the 26 segments and the synthetic points locally; count by kind.
5. Write `~/.nasha-data/place-names-trial.ps1` for Navin to run against the production file; he pastes the counts.
6. Time the lookups (cold, cached) and count range reads; run twice for determinism.

### Expected results

Region and town names for every point; some marinas as `pois`; small cays and anchorages possibly missing (cartographic tiles drop features that do not pass their own rules). We expect **tiles plus GeoNames**, and the trial shows how large the gap is.

### Results

> Run 2026-12-12 on `agent/place-names-trial` (last commit `fcd38a9`, never merged; the code lives in `Trials/PlaceNames/` on that branch). Local part run; the production part is the script `~/.nasha-data/place-names-trial.ps1`, written and not yet run. No names or coordinates are in this section.

- **Reading the file.** A C# PMTiles v3 reader of 222 lines reads the header, the root directory, a leaf directory and a tile by byte range: 3 reads cold (16 KiB for header and root, one leaf, one tile), then 1 per new tile. Its tile bytes match `PMTiles.NET` 0.1.2 exactly. `PMTiles.NET` also works over a stream, but its URL source cannot authenticate to a private blob, it has no metadata access or cache bound, one maintainer and a README saying "not fully tested". `NetTopologySuite.IO.VectorTiles.Mapbox` 1.1.0 decodes the tiles. The Azure blob read (`BlobClient` with an `HttpRange`, `DefaultAzureCredential`) is written and compiles but was not run.
- **What the tiles name** (39 local segment points: 13 Stay centres, 13 Leg starts, 13 Leg ends; 23 synthetic points). The file holds more kinds than the Protomaps documentation lists: `places` (city, town, village, hamlet, neighbourhood, macrohood, country and region at low zoom), `pois` (marina, harbour, bay, beach, ferry terminal, boat rental, slipway), `water` (bay, strait, reef, canal, dock), `earth|island` (named but rare), `boundaries` (country lines). **There is no anchorage kind.** Best name by priority (marina within 300 m, island within 300 m, named water within 300 m, town within 5 km, region): local points marina 4, named water 9, town 11, region only 15, nothing 0; island or cay 0 within 300 m (17 within 1.5 km). A town lies within 20 km for 39 of 39 points. So 15 of 39 (38%) get only a region and 4 of 39 (10%) a marina.
- **Speed and determinism.** A 27-tile lookup (three scans at zoom 15, 12 and 7) takes a median of 28 ms cold and 15 ms warm on local disk; a lean lookup (one tile at zoom 15 and one at low zoom) would be about 5 reads cold, about 2 warm. The classification hash is identical on two runs of the same file. Network cost, the world file's larger directories (cold reads may be 4 or more) and the comparison of `tiles.pmtiles` with the dated copy come from the production script.
- **Country (question 5).** (a) Our tiles cannot give an ISO code: country labels carry only a name and a Wikidata id, country lines were absent within 80 km of nearly every point, and the nearest label disagreed with Natural Earth on 6 of 18 local points; not recommended. (b) Natural Earth 10 m countries (public domain, 12 MiB): 21 of 39 local points fall in the sea (the polygons are land only), all within 22 km (12 nautical miles) of land; with a "nearest polygon within 22 km" rule 39 of 39 are decided, and only 3 of 23 synthetic open-ocean points stay undecided. The map units variant gave identical answers. (c) The time zone's country through `zone.tab`: 39 of 39 decided, 0 disagreements with Natural Earth, but 6 of 39 local points are in `America/Puerto_Rico`, a zone shared by 20 countries, so a zone alone cannot say which; GeoTimeZone 7.0.0 returns ocean zones for open water. Not decidable near a border: land borders between neighbours, and open sea beyond 12 nautical miles.
- **Outcome.** Tiles are not enough for cays, anchorages and most marinas: **tiles plus GeoNames** (CC BY 4.0, not yet measured; a short follow-up trial) is the recommended source for place names, with **region only** as the fallback. For the country: **Natural Earth with the 22 km nearest-polygon rule, the time zone as a cross-check**, and an empty country for open ocean. Decisions and follow-ups are open items #88 and #90.
