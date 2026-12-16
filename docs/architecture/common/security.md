# Security model

> Feature: [Roles and area access](../../features.md#roles-and-area-access), [Sign-in and account](../../features.md#sign-in-and-account), [Audit log](../../features.md#audit-log), [Hosting and cost](../../features.md#hosting-and-cost).
> Last updated: 2026-12-15 (moved here from the architecture overview: roles and area visibility, Azure access, deploys, local development and environments).
> The cross-cutting security rules. Sign-in and how roles reach the API are in [people](../people/people.md#5-sign-in-and-how-roles-reach-the-api); the boat token is in [boat check-in](../boat/boat-checkin.md); the stores are in [storage](storage.md).

## 1. Roles and visibility by area and role

**Roles:**

- `Public` (no sign-in)
- `Guest` (signed in, no role)
- `Crew`
- `Lookout` (earlier Shore contact)
- `Editor`
- `Owner`

Crew, Lookout, Editor and Owner are **Entra app roles** on the `svnasha-web` registration (Microsoft's standard pattern), with the values `crew`, `lookout`, `editor`, `owner`; these are also the names `staticwebapp.config.json` uses.

**Guest is not an app role**: it is the effective role of a signed-in person who holds none, with exactly the public's rights; it is never assigned and every area check is closed to it as to an anonymous caller.

Roles are the same on every vessel, so the simulated vessel's data follows them too.

- **Role rules** (`Libs/NashaLib/Common/Domain/Roles.cs`): Owner includes Editor; Editor includes Crew and Lookout; Crew and Lookout don't include each other.
- **Visibility by area and role:** items carry no visibility of their own.
  - Each area has a fixed list of roles, and every endpoint declares its area.
  - One check in NashaApi decides from the area and the principal's roles, and every endpoint has a test that a role outside the list can't read or edit; see the definition of done in [CLAUDE.md](../../../.claude/CLAUDE.md#definition-of-done).
  - Static Web Apps route rules gate each area's pages as well, but the API check is what protects the data.

  | Area | Contents | Read | Edit | Route |
  |---|---|---|---|---|
  | Public | landing page, published blog and journal, the Boat page (equipment names and makes only, no serials, costs or locations aboard) | everyone | Editor, Owner | (none) |
  | Logbook | projects, tasks, maintenance, equipment, ship's log | Crew, Editor, Owner | Editor, Owner | `/logbook*` (API: [logbook](../logbook/logbook.md)) |
  | Money | budget, notes' costs, the computed total spent, invoice fields, purchase records | Editor, Owner | Editor, Owner | API fields only, left out of responses for other roles |
  | Documents | manuals, invoices, surveys, papers | Editor, Owner | Editor, Owner | `/documents*` |
  | Crew documents | e.g. safety briefings | Crew, Editor, Owner | Editor, Owner | `/documents/crew/*` and `/documents/crew` (checked before `/documents*`) |
  | Admin | settings, alarm recipients | Owner | Owner | `/admin*` |
  | Content | blog, journal and recipe posts (`Area.Content`) | everyone, then each post's audience (see below) | Editor, Owner | API: [posts API](../content/post-api.md) |

  Blog and journal posts are the one exception to "items carry no visibility of their own" (Navin, 2026-12-16): each post carries an **audience** (`public`, `crew`, `editor` or `owner`, each including the roles above it; the Lookout sees only `public`), chosen by the Editor. Drafts and unpublished posts are Editor and Owner only. Only Owner and Editor can create or change posts ([posts](../content/posts.md#4-who-may-do-what)).
  The Lookout sees only its own pages (emergency information, float plans) and the exact position, always.
  `tracking/latest` and `tracking/segments` allow Crew **or** Lookout (`RoleGuard.RequireLocationAccess`; Editor and Owner include both); the full who-sees-what table for position data is [GPS fix serving §2](../tracking/gps-fix-serving.md#2-who-may-call-what).
  The crew cards on Where we are are shown to the Lookout.
  It has no logbook, money, documents or settings.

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
| The audit log container and its retention | [storage §2](storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only) |
| Location privacy rules | [GPS fix privacy](../tracking/gps-fix-privacy.md) |
| Security headers, the content security policy | [site plumbing](../site/site-plumbing.md) |
