# AI assistant connector (MCP)

> Feature: [AI assistant connector](../../features.md#ai-assistant-connector).
> Last updated: 2026-12-30 (`sailingnasha.com` is a second name). Twenty-three read-only tools that forward to the site's API classes ([the tools](mcp-tools.md)), every tool gated by the caller's site roles; in the svnasha tenant. The first five tools are deployed and confirmed in Claude.ai; the 14 read tools are deployed and tested (Navin, 2026-12-30); `list_spares` is built.

An MCP server so an assistant such as Claude can call tools on the site. The tools forward to the API classes the site uses ([mcp-tools](mcp-tools.md)); the connector adds the sign-in, the token check, hosting on both hosts, the role gate and the audit.

## 1. Design in short

- **One library, two hosts.** The tools, the scope check and the token check live in `Libs/NashaApi/Mcp/` (no Functions SDK). NashaFn and NashaWeb stay thin.
- **The SDK:** the official C# MCP SDK, `ModelContextProtocol.AspNetCore` 2.5.0, in stateless streamable HTTP mode (no session, nothing kept between calls).
- **NashaFn** (production): an HTTP trigger, `Webs/NashaFn/Apis/Http/Mcp/McpEndpoint.cs`, hands each POST to `McpHttpHandler`, which builds one `McpServer` for that request on the SDK's public `StreamableHttpServerTransport`. `GET` and `DELETE` answer 405 (stateless: no stream, no session). A second trigger serves the protected resource metadata. Routes (under the Functions `/api` prefix): `POST /api/mcp` and `GET /api/mcp/resource-metadata`.
- **NashaWeb** (local): `Apps/NashaWeb/Apis/McpEndpoints.cs` maps the SDK's own `MapMcp("/api/mcp")` behind the same bearer check, and the same metadata route. The same tool class runs in both.
- **Why not `MapMcp` in NashaFn:** tried in a trial (2026-12-29): the Functions ASP.NET Core pipeline answers the SDK endpoint only if a placeholder function exists for the route, every call leaves a failed function invocation, and with the auth middleware on it answered 500. The trigger calling the SDK's public transport works.

## 2. The tools

| Tool | Lowest role | Does |
|---|---|---|
| `get_lifetime_stats` | Public | The lifetime numbers, as `GET /api/stats/lifetime`. |
| `list_public_passages` | Public | The public passages, as `GET /api/public/passages`. |
| `list_posts` | Public | The journal, as `GET vessels/{vesselId}/journal`. |
| `get_post` | Public | One post of the journal, by id. |
| `whoami` | Public | The caller's `MeResponse`, as `GET /api/me`. |
| `get_site_info` | Public | The public site values, as `GET /api/public/site`. |
| `get_readings` | Public | The meters and their history, as `GET /api/readings`. |
| `list_timelapse_years`, `get_timelapse_year` | Public | The season timelapse data, no video. |
| `get_latest_gps_fix`, `list_track_segments` | the API's (Crew and above) | The newest GPS fix and the track. |
| `list_projects`, `get_project`, `list_project_notes`, `get_logbook_dashboard`, `search_logbook` | the API's | The logbook and maintenance (`kind=Maintenance`). |
| `list_spares` | the API's (Crew and above) | The spares and supplies, read only. |
| `list_settings` | the API's (Editor and above) | The site's settings, read only; sensitive values hidden. |
| `list_people` | the API's (Editor and above) | The people with their roles, names only. |
| `get_alert_status`, `list_alert_people` | the API's (Crew; Owner) | The caller's own Pushover status; the alert people with masked emails and no person id. |
| `get_visit_stats`, `list_latest_visits` | the API's (Owner) | The visit counts. |

Each tool forwards to its API class as the caller and mirrors the API's arguments, limits and errors; what comes back depends on the caller's roles as on the site. All the rules are in [mcp-tools](mcp-tools.md). Code: `McpDataTools.cs`, `McpPostTools.cs`, `McpWhoAmITool.cs`, `McpSiteTools.cs`, `McpReadingsTools.cs`, `McpTrackingTools.cs`, `McpLogbookTools.cs`, `McpInventoryTools.cs`, `McpSettingsTools.cs`, `McpPeopleTools.cs`, `McpAlertTools.cs`, `McpVisitTools.cs`, `McpToolCalls.cs`, `McpPrincipal.cs`, `McpToolResults.cs`, the claim reading in `McpScopes.cs`.

**Adding a real tool later:** add a method to a class marked `[McpServerToolType]` in `Libs/NashaApi/Mcp/`, register the class with `WithTools<T>()` in `McpServices.AddNashaMcp`, declare `[McpToolAccess(area, lowest role)]` on the method (section 7); there is no per-tool scope check, the role is the gate. A tool that reads or writes data also applies the area's own role rules from [security](security.md) to what it returns; the gate only decides who may use the tool at all.

## 3. Configuration

`Nasha:Mcp` (`McpOptions`, validated at startup like `Nasha:Boat`):

| Setting | Meaning |
|---|---|
| `TenantId` | The external tenant `svnasha`, `e467d860-84b4-4c5f-8319-1ca3e6f20db2`. **Empty means every call is refused**, and each call logs an error. |
| `Audience` | The server app's client ID: `svnasha-web`, `ff6af954-3f5e-4a87-939c-fe91801f7de0` (a v2 token's `aud`). |
| `PublicBaseUrl` | The origin clients use, `https://www.svnasha.com` (`sailingnasha.com` also reaches the site, as a second name, but is not the connector's address): https, no path, query or trailing slash. **Required when `TenantId` is set.** The proxy gives the function its own backend host, so the resource address cannot come from the request. |
| `Instance` | Where the issuer and signing keys are: `https://<tenant id>.ciamlogin.com/`. Https only; the default (`login.microsoftonline.com`) is the workforce tenant's. |
| `AuthorizationInstance` | Optional. The host clients sign in on, published as `authorization_servers`: `https://svnasha.ciamlogin.com/`. Empty means `Instance`. |
| `AllowedClients` | Optional, comma separated client IDs. When set, the token's `azp` must be one of them (the connector client); empty checks no `azp`. |

Setting one of the first two without the other, a value that is not a GUID, or (with a tenant) a missing or malformed `PublicBaseUrl` stops the host. Infra: `mcpTenantId`, `mcpAudience`, `mcpPublicBaseUrl`, `mcpInstance`, `mcpAuthorizationInstance` and `mcpAllowedClients` in `Infra/main.bicep` become the `Nasha__Mcp__*` settings in `Infra/modules/functionApp.bicep`, empty by default (no settings added), read from `NASHA_MCP_*` (values in [deploy](../../guides/deploy.md#3-inputs-that-never-go-in-git)). **Every later deploy must export all of them**, or it clears them (what-if does not show app settings).

## 4. Sign-in, tokens, scopes and roles

- **The tenant and the server.** The connector lives in the external tenant `svnasha`, the one the site signs people in with. Its server is the site's own app `svnasha-web`: it carries the identifier URI `https://www.svnasha.com/api/mcp` (a domain verified in `svnasha`), the one delegated scope `mcp.access` and, as before, the site's app roles, so the roles the Owner assigned ride on the connector's tokens: one source of roles ([security](security.md)). The one client is `svnasha-mcp-client`, a public client with no secret, pre-authorized for `mcp.access` and redirecting to Claude's callbacks (`https://claude.ai/api/mcp/auth_callback` and the claude.com one). `Tests/Scripts/set-connector-scope.ps1` makes the scope and `Tests/Scripts/create-connector-client.ps1` the client; in Claude.ai add the connector with that client id and an empty secret.
- **Two hosts.** A v2 token's `iss` is `https://<tenant id>.ciamlogin.com/<tenant id>/v2.0` and its signing keys come from that issuer's metadata (`Instance`). Clients must sign in on `https://svnasha.ciamlogin.com/<tenant id>/oauth21/2026-08` (`AuthorizationInstance`): the name host is the one the site's sign-in uses, and the tenant-id host failed in Google with `redirect_uri_mismatch`.
- **Token check** (`McpTokenValidator`, Microsoft.IdentityModel as for boats, `MapInboundClaims = false`): signature against the tenant's published keys, issuer, audience, lifetime (injected clock), then a delegated user token that carries `scp`, **and, if `AllowedClients` is set, an `azp` in it** (empty: any client). `roles` is not required: a token with none is the Public caller, and values that are not site roles (`RoleRules.TryParseSiteRoleName`) are dropped. Anything else is a 401 whose `WWW-Authenticate` carries `resource_metadata` (the metadata document) and `scope="<address>/mcp.access"`. An Entra metadata outage throws; it is not a refusal.
- **Unassigned people.** *Assignment required* stays off (the site's guest design), so a person with no role still signs in and gets a token, with no `roles`: the connector serves them as Public (section 7). The site's own ID token shares the `aud` but has no `scp`, so it is refused too (pinned by a test).
- **No email.** Tokens from this tenant carry no `email`. The caller is keyed by `oid`: `McpCaller.From(context.User)` gives a tool the object id, the roles and the scopes.
- **The scope.** Entra needs one delegated scope before it issues a delegated token, so the registration defines `mcp.access` and nothing else. The validator only requires that `scp` is present, which keeps out the site's own ID tokens and app-only tokens (same audience, no `scp`); it does not look at the scope's name, and tools check no scope. A role is the person's gate.
- **Metadata document** (RFC 9728): `resource`, `authorization_servers` (Entra's OAuth 2.1 profile on `AuthorizationInstance`, `<AuthorizationInstance><TenantId>/oauth21/2026-08`) and `scopes_supported`, the one scope under the resource address, `<PublicBaseUrl>/api/mcp/mcp.access`. It is public by design. `resource` and the 401 challenge's `resource_metadata` are built from `PublicBaseUrl`, never from the request's host, which behind the proxy is `svnasha-fn`'s.
- **A lost client secret** cannot be read back; make a new one on the client in the svnasha tenant (the old ones stay valid).

**AADSTS9010010** ("resource does not match the requested scopes"): Claude sends `resource` = the metadata `resource`, so the scopes must sit under that same address. The remedy is the identifier URI above and these metadata values.

## 5. Not built

- No write tools, no photos or files, no alerts tool (see [mcp-tools §6](mcp-tools.md#6-not-built)).
- No rate limit on the endpoint (described in section 7).
- The 14 read tools were deployed and tested under their earlier names (Navin, 2026-12-30), and the renamed and new tools are not deployed yet; the first five tools run in production and work in Claude.ai, which also shows the Static Web Apps proxy forwards `Authorization` on `/api/mcp`.
- Every deploy must keep the `NASHA_MCP_*` values exported (section 3), or the settings clear and every call is refused.

## 6. Tests

`Tests/NashaLib.Tests/Mcp/` (locally signed tokens, both hosts on a test server): no token and each kind of bad token (audience, issuer, expired, not yet valid, bad signature, no scope, not a bearer) give 401; an empty configuration refuses a well-signed token; the `azp` list; the metadata names the sign-in host (`AuthorizationInstance`) while the issuer stays on `Instance`; the validator facts in `McpOptionsFacts.cs` (audience, issuer, expiry on the injected clock, app-only and site ID tokens refused); the metadata is public and names `PublicBaseUrl` (also in the 401 challenge) whatever Host the request carries; a token with no `roles` is Public and other role values are ignored; the data tools answer what the API answers for each role ([mcp-tools §7](mcp-tools.md#7-code-layout)); `McpToolGateFacts.cs`: an architecture test that every tool method declares `McpToolAccess` (and the matrix names every tool), a role matrix per tool (Public, crew, lookout, editor, owner, on both hosts: what `tools/list` shows and what a call may do, with a refused call identical to an unknown tool), Public cannot see or call a crew-only tool (a test-only tool in the test project), `whoami` returns the `MeResponse` only, and each call is audited; the options validator (including the public origin rules).

## 7. The role gate and the audit

**Who may use the connector (Navin, 2026-12-29).** Anyone who is a site user: the public (a signed-in person with no app role, the Public caller), and anyone with an assigned role (crew, lookout, editor, owner). Entra's *assignment required* stays off. Every call is gated by the roles the caller holds, with the site's own rules (`RoleRules.Satisfies`, the same as the API for that area); the role is the gate and the one scope only lets the person in.

- **Declared in one place.** Each tool method carries `[McpToolAccess(area, lowestRole)]` (`McpToolAccess.cs`); `McpToolAreas.Connector` is the area of every tool. A method without it is never listed or run.
- **Enforced on the server** by two SDK request filters (`McpToolGate.cs`, added in `AddNashaMcp`): `tools/list` returns only the tools the caller may use, and a call to any other tool is refused with the same error as a tool that does not exist (`Unknown tool: '<name>'`, invalid params), never a hint that it exists. The caller is built from the validated token (`McpCaller`): `oid`, the roles that are site roles (no role is Public) and the scopes.
- **Audit.** Each tool call appends one entry to the site's audit log (`IAuditLog`, [storage §2](storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only)), action `mcp.tool-call`: the actor is the token's `oid` (no email exists), the target is the tool name, and the fields are names only: `outcome:ok`, `outcome:tool-error`, `outcome:refused` or `outcome:error`, `role:<name>` and `scope:<name>`. No argument and no result is stored. Refused calls are audited too. A failed append fails the call (never swallowed). Listing tools is not audited. No new store.
- **Not built, described only.**
  - **Rate limit.** The platform offers: Functions host `http.maxConcurrentRequests`, `maxOutstandingRequests` and `dynamicThrottlesEnabled` (per instance, 429 when over, not per caller) ([HTTP trigger host.json settings](https://learn.microsoft.com/azure/azure-functions/functions-bindings-http-webhook#hostjson-settings)); on Flex Consumption `az functionapp scale config set --trigger-type http` sets per-instance HTTP concurrency ([Flex Consumption how-to](https://learn.microsoft.com/azure/azure-functions/flex-consumption-how-to#set-http-concurrency-limits)); API Management `rate-limit-by-key` limits per caller key such as the token's subject, with 429 and `Retry-After`, but it is not in the Consumption tier ([policy](https://learn.microsoft.com/azure/api-management/rate-limit-by-key-policy)) and adds a paid service. Cheapest standard option: the Functions host settings for a ceiling on the whole endpoint now; a per-caller limit would need API Management or our own counter (not "standard first"), so it waits until a tool writes data. Could not verify: a per-caller limit in Static Web Apps (I found none documented), and how the host settings behave on this app's plan.
  - **User consent in an external tenant.** Microsoft's docs say that for applications in external tenants customers cannot consent to permissions themselves and an administrator must grant consent ([consent experience](https://learn.microsoft.com/entra/identity-platform/application-consent-experience), [grant admin consent, external tenants](https://learn.microsoft.com/entra/identity-platform/quickstart-register-app#grant-admin-consent-external-tenants-only)); the feature table says user consent is "limited to permissions that don't require admin consent" ([supported features](https://learn.microsoft.com/entra/external-id/customers/concept-supported-features-customers#enterprise-applications)). Claude sends `prompt=consent`, which forces the consent screen even after an admin grant; the "Claude" agent identity route (client ID metadata document) failed on exactly that, and an admin role on a customer account fails on multi-factor registration. The route used instead is the pre-authorized public client above, which skips consent. Could not verify before the first sign-in: that pre-authorization also suppresses `prompt=consent`, and that Entra accepts an https callback on a public client.
