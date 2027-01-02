# Security model

> Feature: [Roles and area access](../../features.md#roles-and-area-access), [Sign-in and account](../../features.md#sign-in-and-account), [Audit log](../../features.md#audit-log), [Hosting and cost](../../features.md#hosting-and-cost).
> Last updated: 2027-01-02 (the Money area has its own read route, the Money card's). Earlier: 2026-12-31 (an Audit area row: the Owner reads the log back). Earlier: 2026-12-30 (the Logbook row lists spares and inventory; docs review: the site's address `www.svnasha.com`, closed item numbers removed, links and statuses corrected). Earlier: 2026-12-29 (the connector serves Public and every role, each tool gated by its roles; earlier: the connector needs a site role and an allowed client; a row for the AI assistant connector; earlier: 2026-12-21, the role order Public, Crew, Lookout, Editor, Owner; earlier: the Lookout's pages no longer name float plans; the Documents and Crew documents areas are gone; earlier: 2026-12-20; the cross-site check, section 6, with the cookie and header checks made on production on 2026-12-20; earlier 2026-12-15: moved here from the architecture overview: roles and area visibility, Azure access, deploys, local development and environments).
> The cross-cutting security rules. Sign-in and how roles reach the API are in [people](../people/people.md#5-sign-in-and-how-roles-reach-the-api); the boat token is in [boat check-in](../boat/boat-checkin.md); the stores are in [storage](storage.md).

## 1. Roles and visibility by area and role

**Roles:**

The order, lowest first (Navin, 2026-12-21): **Public** (no sign-in) -> **Guest** (signed in, no role; the same rights as Public) -> **Crew** -> **Lookout** (earlier Shore contact) -> **Editor** -> **Owner**. Each role can do everything the roles before it can, and more: a Lookout sees everything Crew sees and more, and cannot edit; an Editor includes Lookout and Crew; the Owner includes all.

Crew, Lookout, Editor and Owner are **Entra app roles** on the `svnasha-web` registration (Microsoft's standard pattern), with the values `crew`, `lookout`, `editor`, `owner`; these are also the names `staticwebapp.config.json` uses.

**Guest is not an app role**: it is the effective role of a signed-in person who holds none, with exactly the public's rights; it is never assigned and every area check is closed to it as to an anonymous caller.

Roles are the same on every vessel, so the simulated vessel's data follows them too.

- **Role rules** (`Libs/NashaLib/Common/Domain/Roles.cs`): `RoleRules.Satisfies(callerRoles, required)` is true when the caller's highest level is at or above the required one (Public 0, Crew 1, Lookout 2, Editor 3, Owner 4; Guest is 0). Every server check, the post and series audiences and the Readings area use it. The site has the same order in `Webs/NashaSite/src/lib/site-tabs.ts` (`ROLE_ORDER`, `rolesAtLeast`) and `staticwebapp.config.json` lists a role wherever the roles above it are listed.
- **Visibility by area and role:** items carry no visibility of their own.
  - Each area has a fixed list of roles, and every endpoint declares its area.
  - One check in NashaApi decides from the area and the principal's roles, and every endpoint has a test that a role outside the list can't read or edit; see the definition of done in [CLAUDE.md](../../../.claude/CLAUDE.md#definition-of-done).
  - Static Web Apps route rules gate each area's pages as well, but the API check is what protects the data.

  | Area | Contents | Read | Edit | Route |
  |---|---|---|---|---|
  | Public | landing page, published blog and journal, the Boat page (equipment names and makes only, no serials, costs or locations aboard) | everyone | Editor, Owner | (none) |
  | Logbook | projects, tasks, maintenance, equipment, spares and inventory | Crew, Lookout, Editor, Owner | Editor, Owner | `/logbook*` (API: [logbook](../logbook/logbook.md)) |
  | Money | budget, notes' costs, the computed total spent, invoice fields, purchase records | Editor, Owner | Editor, Owner | API fields only, left out of responses for other roles; and the route `GET vessels/{vesselId}/money` ([Money card](../logbook/money-card.md)), which answers every other role 404 |
  | Admin | settings, alarm recipients | Owner | Owner | `/admin*` |
  | Content | blog, journal and recipe posts (`Area.Content`) | everyone, then each post's audience (see below) | Editor, Owner | API: [posts API](../content/post-api.md) |
  | Readings | the boat's meters (counters, gauges, events) | each series' audience, Public up to Owner, set per series by the Owner ([readings](../readings/readings.md#4-who-may-do-what)) | Editor (add a reading), Owner (series) | API: `/api/readings` |
  | Position | the exact GPS fixes, tracks and the Live card | Crew, Lookout, Editor, Owner | (none) | `/api/tracking/latest`, `/api/tracking/segments` |
  | Audit | the audit log read back: who did what to which thing and when, field names only ([audit search](audit-search.md)) | Owner, answered 404 to everyone else | (none: the log is written by the site's own code) | API: `GET /api/audit`; the assistant tool `search_audit_log` |
  | Alarm self-service | the person's own Pushover subscription | Crew, Lookout, Editor, Owner | the same person | `/alerts/*`, `/api/alerts/pushover/*` |

  Blog and journal posts are the one exception to "items carry no visibility of their own" (Navin, 2026-12-16): each post carries an **audience** (`public`, `crew`, `editor` or `owner`, each including the ones before it; a Lookout reads up to `crew`), chosen by the Editor. Drafts and unpublished posts are Editor and Owner only. Only Owner and Editor can create or change posts ([posts](../content/posts.md#4-who-may-do-what)).
  The Lookout sees everything Crew sees (the logbook, Crew posts, the exact position, the crew cards on Where we are, alarm self-service) and cannot edit: no Money, no logbook writes, no settings, no user management and no commands to the boat.
  `tracking/latest` and `tracking/segments` allow Crew and up (`RoleGuard.RequireLocationAccess`); the full who-sees-what table for position data is [GPS fix serving §2](../tracking/gps-fix-serving.md#2-who-may-call-what).

- **Location privacy** is applied in NashaLib before anything reaches a public response; the rules that are built (delay, hold-back, privacy zones, computed at request time) are in [GPS fix privacy §4](../tracking/gps-fix-privacy.md#4-the-public-source-one-door-and-its-inputs) and what is not built (the owner's override text; there are no regions or hysteresis) in [GPS fix privacy §16](../tracking/gps-fix-privacy.md#16-where-the-features-disagree-with-the-code).

## 2. Azure access and deploys

- **Azure access:** managed identity everywhere.
  - `svnasha-fn`'s identity has:
    - Storage Blob/Queue/Table roles
    - Key Vault Secrets User
    - the custom "SV Nasha Key Vault Secret Setter" role at the vault (only `Microsoft.KeyVault/vaults/secrets/setSecret/action`, for saving the Pushover token; [alarm delivery §9](../notify/alarm-delivery.md#9-secret-stores-and-the-token))
    - Monitoring Metrics Publisher
    - Cosmos DB Built-in Data Contributor (database `nasha`)
    - the custom "SV Nasha email sender" role
  - The Owner (the CLI import) gets Cosmos Data Contributor on database `nasha` and Storage Blob Data Contributor on the `audit` container, from `ownerPrincipalId` ([deploy runbook §3](../../guides/deploy.md#3-inputs-that-never-go-in-git)).
  - No account keys exist in configuration (storage and Cosmos keys are disabled).
- **Deploys:** GitHub signs in as `svnasha-id-github` through OIDC (Contributor on `svnasha-swa`, Website Contributor on `svnasha-fn` only).
  Bicep is applied by Navin's own sign-in after a `what-if`.

## 3. Local development

- **Local development:** NashaWeb refuses to start unless `Nasha:Environment` is Local or Test (design rule 2), and always drops an `x-ms-client-principal` sent by the browser.
  - Its development sign-in (`/.auth/login/dev?user=owner|editor|crew|lookout|public`, `Apps/NashaWeb/Helpers/DevSignIn.cs`) is registered **only for Local**.
  - It mimics `/.auth/me` and the header with sample users, each carrying its app role in a `roles` claim through the real roles function code.
  - An optional `name` sets the sample user's display name ([dev-setup](../../guides/dev-setup.md)).

## 4. Environments and data separation

| Environment | Where | Data |
|---|---|---|
| **Local** | NashaWeb (port 7180) + Azurite | a local store behind the `Storage/` interfaces, never production data |
| **Prod** | `svnasha-rg` | the real data, plus the simulated vessel `sim` |

A test environment can be added later without template changes.

## 5. Where the rest of the security model lives

| Topic | Document |
|---|---|
| Sign-in, the roles function, platform facts, the identity key | [people §5](../people/people.md#5-sign-in-and-how-roles-reach-the-api) |
| Boat device credentials and token checks | [boat check-in](../boat/boat-checkin.md) |
| AI assistant connector sign-in, scopes, per-tool role gate (Public and every role may connect), audit and token checks | [AI assistant connector](mcp-connector.md) |
| The audit log container and its retention | [storage §2](storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only) |
| Reading the audit log back (the Owner's search, its Cosmos copy, the reindex) | [audit search](audit-search.md) |
| Location privacy rules | [GPS fix privacy](../tracking/gps-fix-privacy.md) |
| Security headers, the content security policy | [site plumbing](../site/site-plumbing.md) |

## 6. The cross-site check

A page on another site can make a signed-in person's browser send a request to our API with their cookie. A JSON body or a `PUT` or `DELETE` needs a CORS preflight that we never answer, so those are safe. A **`POST` with no body** is a "simple" request and needs none, so it needs its own guard (review item R-025, 2026-12-20, Navin: "implement this"). The guard does not depend on the Static Web Apps cookie's `SameSite` attribute, which could change. It was checked once, on 2026-12-20 (below).

**The standard followed:** [Fetch Metadata](https://web.dev/articles/fetch-metadata) (`Sec-Fetch-Site`), with the `Origin` header as the fallback, the same order as Go's `http.CrossOriginProtection`. ASP.NET Core antiforgery needs a token and a form flow, and CORS does not stop a simple request from being sent, so neither fits a token-less Functions API. One class, `Libs/NashaApi/Common/Http/CrossSiteCheck.cs`, holds the rule; both hosts call it.

| `Sec-Fetch-Site` | `Origin` | Answer |
|---|---|---|
| `same-origin`, `none` (any letter case) | anything | allowed |
| `cross-site` (any letter case) | anything | **403** |
| any other value (`same-site` too: a sibling subdomain is same-site and carries the cookie, and our own pages are same-origin), an empty value, or the header more than once | anything | **403** |
| absent | absent | allowed (not a browser, or an old one: current browsers always send Origin on a cross-origin POST) |
| absent | the site's own origin (`Nasha:Site:PublicUrl`) or the request's own scheme, host and port | allowed |
| absent | `null`, another origin, a path, or more than one value | **403** |

The refusal is one fixed Problem Details body (`403`, detail "cross-site request refused"), the same for every caller, so it says nothing about whether the caller is signed in. It runs **first**: before the role check, any read of the body, the rate limiter, a store, the audit log or Pushover, so a refused request has no effect and a cross-site page cannot use up a visitor's rate-limit budget.

**Where it is applied** (NashaFn: `LogbookHttp.RefuseCrossSite` at the top of the trigger; NashaWeb: the `RejectCrossSite()` endpoint filter):

| Route | Why |
|---|---|
| `POST alerts/pushover/subscribe`, `POST alerts/pushover/unsubscribe`, `POST alerts/check-subscribers`, `DELETE alerts/people/{id}/email`, `DELETE alerts/people/{id}/pushover` | no body: change who is alerted or call Pushover |
| `POST .../attachments/{id}/upload`, `POST .../attachments/{id}/complete`, `POST vessels/{id}/posts/{id}/media/{id}/complete` | no body: change an upload's state |
| `POST visits` (the anonymous beacon) | a cross-site page could otherwise add false visits from a visitor's address; Navin, 2026-12-20 |

Every other mutating route reads a body that must be JSON (`BoundedJson` and `LogbookHttp.ReadBodyAsync` refuse any other content type), so a cross-site request needs a preflight first. The boat check-in is **not** a browser route (it uses a bearer token, [boat check-in](../boat/boat-checkin.md)) and never gets this check; `GetRoles` is called only by Static Web Apps.

**Checked on production, 2026-12-20 (Navin, signed in as the Owner, Chrome):** a `fetch` from `https://www.example.com` with `credentials: 'include'` and `mode: 'no-cors'` to `POST /api/alerts/pushover/subscribe` left the browser as `Origin: https://www.example.com`, `Sec-Fetch-Site: cross-site`, `Sec-Fetch-Mode: no-cors`, with **no `Cookie` header**. Static Web Apps answered `302` to the Entra sign-in page, so the request was treated as anonymous and nothing was subscribed. So the browser withholds the sign-in cookie on a cross-site POST (what `SameSite=Lax` does), and the check is a second line of defence. This was one browser, Chrome; Safari and Firefox are not checked. The edge answered before the function, so this did not show what the function sees.

**Behind Static Web Apps:** verified on production on 2026-12-20: a POST to the anonymous `/api/visits` with `Origin: https://evil.example` got `403` with the body "cross-site request refused", which only our function writes, so the linked backend passes `Origin` on to the function. The alert routes sit behind a role rule at the edge, so an anonymous request is answered there (a redirect to sign in) and never reaches the function; they cannot be tested without a sign-in. To repeat the signed-in browser test, sign in at https://www.svnasha.com, open another site in a second tab, and in its console run `fetch('https://www.svnasha.com/api/alerts/pushover/subscribe', {method: 'POST', credentials: 'include', mode: 'no-cors'})`; in the Network tab expect a redirect to sign in (no cookie sent) or `403` (our check); a `200` or `204` means both defences failed and you are subscribed (unsubscribe in the admin page). On NashaWeb the logbook's access middleware (`UseLogbookAccess`) still answers a non-member first on the two attachment routes; it changes nothing.

Tests: `Tests/NashaLib.Tests/Hosts/CrossSiteCheckFacts.cs` (every header combination and each NashaFn trigger) and `CrossSiteHostFacts.cs` (NashaWeb routes).
