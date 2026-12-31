# AI assistant connector: the tools

> Feature: [AI assistant connector](../../features.md#ai-assistant-connector).
> Last updated: 2026-12-30 (`list_settings`, `list_people`, `get_alert_status` and `list_alert_people` added, every read tool named `get_`, `list_` or `search_`; the planning sections 8 and 9 are removed; the read tools for site info, readings, timelapse, position, logbook, maintenance and visits). Built; the first five tools are deployed, the 14 read tools are deployed and tested (Navin, 2026-12-30); `list_spares` is built. The connector itself (sign-in, token check, role gate, audit) is in [mcp-connector](mcp-connector.md).

The tools. Each one **forwards the call to the API class the site already uses and mirrors that API exactly**: the same parameters, the same limits, the same answer for the caller's roles. A tool adds no rule and removes none.

## 1. Design in short

- **Twenty-three read tools:** the five first ones (`get_lifetime_stats`, `list_public_passages`, `list_posts`, `get_post`, `whoami`) and eighteen more by area (section 2). All 14 first read tools are deployed and tested (Navin, 2026-12-30); `list_spares`, `list_settings`, `list_people`, `get_alert_status` and `list_alert_people` are new. `ping` and `ping_crew` are removed. No tool writes.
- **Naming rule (Navin, 2026-12-30).** Read tools start `get_` (one thing), `list_` (many) or `search_` (a search). Write tools will be separate tools, because the role gate is per tool, and will start `create_`, `update_`, `delete_` or `set_`: a read and a write never share a name (`get_readings` now, `set_readings` later). `whoami` is the one deliberate exception: it has no write counterpart and will never have one.
- **One tool, one API call.** A tool method turns its arguments into the API's own request record, calls the API class and returns the API's own response record as JSON text. No second role layer and no filtering of our own.
- **Who is calling** comes from the token: a small adapter, `McpPrincipal`, builds the `NashaPrincipal` the API classes already take, from `oid` and `roles` (section 3). The API class's `RoleGuard` does the checks, so an Owner in a Claude chat gets what the site shows an Owner, and a person with no role gets what the site shows a signed-in person with no role.
- **Same parameters as the routes.** `list_posts` takes `kind`, `excludeKind`, `state`, `cursor` and `limit` like `GET vessels/{vesselId}/journal`; paging is the API's opaque cursor, so a caller pages as the site does.
- **The gate stays as a first filter.** `McpToolGate` still hides tools the caller's roles cannot use and audits every call (`mcp.tool-call`). Each tool is declared with the lowest role its API allows: the visit tools Owner, the settings and people tools Editor, the alert list Owner, the alert status and the position, logbook and spares tools Crew, the rest Public. Below that role the tool is hidden and a call is "Unknown tool"; at or above it the API still decides what comes back, including money (Editor and Owner) and its own refusals.
- **Each person has their own rate bucket.** The API classes limit by a client key. The tool passes the caller's `oid` as the key, so the limits that already exist (public stats, public passages) apply per person, not to every Claude user at once.

## 2. The tools

| Tool | API called | Arguments (all as the route) | Lowest role |
|---|---|---|---|
| `get_lifetime_stats` | `StatsApi.GetLifetimeAsync` (`GET /api/stats/lifetime`) | none | Public |
| `list_public_passages` | `PublicPassagesApi.GetAsync` (`GET /api/public/passages`) | none | Public |
| `list_posts` | `ContentApi.ReadJournalAsync` (`GET vessels/{vesselId}/journal`) | `vesselId`, `kind`, `excludeKind`, `state`, `cursor`, `limit` | Public |
| `get_post` | `ContentApi.ReadJournalAsync` with `postId` | `vesselId`, `postId` | Public |
| `whoami` | `MeApi.Get` (`GET /api/me`) | none | Public |
| `get_site_info` | `PublicSiteApi.GetAsync` (`GET /api/public/site`) | none | Public |
| `get_readings` | `ReadingsApi.GetAsync` (`GET /api/readings`) | `series`, `from`, `to`, `cursor`, `limit` | Public |
| `list_timelapse_years` | `TimelapseApi.GetYearsAsync` (`GET /api/timelapse/years`) | none | Public |
| `get_timelapse_year` | `TimelapseApi.GetYearAsync` (`GET /api/timelapse/years/{year}`) | `year` | Public |
| `get_latest_gps_fix` | `TrackingApi.GetLatestAsync` (`GET /api/tracking/latest`) | `vessel` | Crew (the gate hides it below Crew; the API also refuses) |
| `list_track_segments` | `SegmentsApi.GetSegmentsAsync` (`GET /api/tracking/segments`) | `vessel`, `from`, `until`, `cursor` | Crew (as above) |
| `list_projects` | `LogbookApi.ListProjectsAsync` (`GET vessels/{v}/projects`) | `vesselId`, `section`, `view`, `kind`, `series`, `cursor`, `limit` | Crew (the logbook area's read role; the gate hides it below Crew) |
| `get_project` | `LogbookApi.GetProjectAsync` (`GET vessels/{v}/projects/{id}`) | `vesselId`, `projectId` | Crew (the logbook area's read role; the gate hides it below Crew) |
| `list_project_notes` | `LogbookApi.ListNotesAsync` (`GET .../notes`) | `vesselId`, `projectId` | Crew (the logbook area's read role; the gate hides it below Crew) |
| `get_logbook_dashboard` | `LogbookApi.GetDashboardAsync` (`GET vessels/{v}/logbook/dashboard`) | `vesselId`, `kind` | Crew (the logbook area's read role; the gate hides it below Crew) |
| `search_logbook` | `LogbookApi.SearchAsync` (`GET vessels/{v}/logbook/search`) | `vesselId`, `q`, `kind` | Crew (the logbook area's read role; the gate hides it below Crew) |
| `list_spares` | `InventoryApi.ListAsync` (`GET vessels/{v}/inventory`) | `vesselId`, `view` (All, LowStock, ToBuy, RecentlyUsed), `q` | Crew (the logbook area's read role; the gate hides it below Crew). Never changes stock; no write or use tool |
| `list_settings` | `SettingsApi.ListAsync` (`GET /api/settings`) | none | Editor (the gate hides it below Editor; the API also refuses) |
| `list_people` | `SettingsApi.PeopleAsync` (`GET /api/settings/people`) | `role`, `search`, `take`, `after` | Editor (the API's own role for this read) |
| `get_alert_status` | `AlertsApi.GetStatusAsync` (`GET /api/alerts/pushover/me`) | none | Crew (the location roles, as the API says) |
| `list_alert_people` | `AlertsApi.ListPeopleAsync` (`GET /api/alerts/people`) | none | Owner |
| `get_visit_stats` | `VisitStatsApi.GetAsync` (`GET /api/stats/visits`) | none | Owner (the gate hides it below Owner; the API also says not found) |
| `list_latest_visits` | `VisitStatsApi.GetLatestAsync` (`GET /api/stats/visits/latest`) | `before` | Owner (as above) |


- **`limit`** is a number in the tool (the route reads text); the tool sends it as text to the same API field.
- **`vesselId`** is optional and defaults to the one vessel, `Vessels.Nasha` (`"nasha"`). It is there because the route has it.
- **`list_posts`**: what the site's journal page gets. A person with no role sees Public published posts. A person with a role sees published posts up to their audience ceiling (`PostRules.CeilingOf`), Owner included. `state` (Draft, Published, Unpublished, All) is Editor and Owner only: the API refuses it for anyone else, and the tool passes that refusal on. Default 10 posts, at most 20 (`ContentApi.DefaultLimit`, `MaxLimit`); the answer carries the next cursor.
- **`get_post`** is `list_posts` with `postId`: one post, a post the caller may not read is "not found" (the API's 404), never "forbidden".
- **`whoami`** now answers with `MeResponse` (`signedIn`, `id`, `roles`), the same as the site's `/api/me`. It no longer says the scopes. Its `Public` stays: a person with no role gets `roles: ["Guest"]` or empty exactly as `/api/me` answers.
- **Maintenance has no tools of its own.** A maintenance job is a project of kind `Maintenance` ([maintenance §5](../logbook/maintenance.md)): `list_projects`, `get_project`, `list_project_notes`, `get_logbook_dashboard` and `search_logbook` take `kind` as the routes do, and `kind=Maintenance` on `get_logbook_dashboard` is what is due soon and overdue (its Overdue panel).
- **`get_readings`**: the API gives each role its own series list (the public one for a person with no role, cached for anonymous callers only; the tool is never anonymous); `series` adds that series' history, paged by the history's own `nextCursor`. Money in the logbook answers is redacted below Editor by the API, not by the tool.
- **`get_latest_gps_fix` and `list_track_segments`**: the API refuses a caller below the location roles ([GPS fix privacy](../tracking/gps-fix-privacy.md)) and the tool passes the refusal on; the public never gets a current position through the connector. A test asserts it.
- **`get_visit_stats` and `list_latest_visits`**: declared Owner, so they are not listed for anyone below Owner and a call is "Unknown tool" (the API's "Not found." is the second line of defence). The store holds no visitor id, no IP address and nothing personal ([visit telemetry](visit-telemetry.md)).
- **Answers are JSON text**, the same record the route returns, written with the web defaults the hosts use (camel case). The tool descriptions, written for the model, say what the answer holds and how to page.
- **Errors** are the API's `Error`: the tool returns a tool result with `isError: true` and the error's message (`NotFound`, `Forbidden`, `Validation`, `RateLimited`), never an exception and never a hint of what a hidden thing was. Infrastructure failures stay exceptions (the SDK answers an error).
- **Not tools:** photo bytes and read links (text only for now) and the post editor routes. See section 6.

## 3. The caller: `McpPrincipal`

```mermaid
flowchart TD
    T["Token: oid, roles, scp"] --> V["McpTokenValidator (unchanged)"]
    V --> C["McpCaller.From(context.User)"]
    C --> G["McpToolGate: tool shown or refused"]
    G --> P["McpPrincipal.From(caller)"]
    P --> A["API class (RoleGuard decides)"]
    A --> R["Result of the API's own record"]
    R --> J["Tool result: JSON text, or isError with the message"]
```

`McpPrincipal.From(McpCaller)` in `Libs/NashaApi/Mcp/McpPrincipal.cs` gives a `NashaPrincipal` with:

- `User`: `IdentityKey.ForObjectId` of the token's `oid` (a token with no valid `oid` GUID is refused as a tool error, never treated as anonymous);
- `IdentityProvider`: `SignInProviders.Entra`;
- `Roles`: the caller's site roles, and **`Guest` alone when there are none**, exactly as `ClientPrincipalHeader.Parse` does for the site (`NashaPrincipal.cs`: signed in with no app role is Guest).

Nothing else about the person is known: tokens carry no email. The adapter is the only new thing between the token and the API.

## 4. Who may see what

No new rule. The matrix is the API's, as the site shows it (areas in [security](security.md); posts in [posts](../content/posts.md)):

| Tool | Guest (no role) | Crew | Lookout | Editor | Owner |
|---|---|---|---|---|---|
| `get_lifetime_stats` | the public numbers | same | same | same | same |
| `list_public_passages` | the public view (delayed, zones trimmed) | same | same | same | same |
| `list_posts` | Public published | up to the Crew audience | up to its audience | up to its audience, `state` allowed | everything, `state` allowed |
| `get_post` | as the list; not readable is not found | as the list | as the list | any state | any state |
| `whoami` | `signedIn`, `id`, no roles | its roles | its roles | its roles | its roles |
| `get_site_info` | the public values | same | same | same | same |
| `get_readings` | the public series | series up to its audience | same | same | all, plus the seen paths |
| `list_timelapse_years`, `get_timelapse_year` | the public view | the API's | the API's | the API's | the API's |
| `get_latest_gps_fix`, `list_track_segments` | not listed | the API's | the API's | the API's | the API's |
| logbook tools | not listed | read | read | read, Money visible | read, Money visible |
| `list_spares` | not listed | read | read | read | read |
| `list_settings` | not listed | not listed | not listed | the rows marked for Editors | every row |
| `list_people` | not listed | not listed | not listed | names and roles | names and roles |
| `get_alert_status` | not listed | the caller's own status | same | same | same |
| `list_alert_people` | not listed | not listed | not listed | not listed | the alert people |
| `get_visit_stats`, `list_latest_visits` | not listed | not listed | not listed | not listed | the counts |

The rows for `list_posts` and `get_post` are whatever `PostRules` says; the tests (section 7) compare each answer with the API's, so this table cannot drift.

**What leaves the site.** A tool answer goes into a chat with the assistant's provider. For a caller with a role that can include Crew or Private posts. That is the caller's choice and it is the site's own view of them. The first five tools carry no money, passports, medical data or live position. The logbook tools carry what the caller's role sees on the site (money only for Editor and Owner); `get_latest_gps_fix` and `list_track_segments` carry positions for Crew and above only, which then go into the chat as that person's own choice.

## 5. Sizes, limits, rate

- A tool answer is exactly the API's answer. `list_posts` is bounded by the API's own limit (20). `get_lifetime_stats` is a few numbers. **`list_public_passages` returns the whole public GeoJSON, which can be long**; it is sent unchanged in the first version and its size is still to be measured with real data; if it is too long for a chat, the remedy is a tool-only argument the route lacks, which breaks "mirror the API", so it needs Navin's yes.
- The tool passes `McpPrincipal.User.Value` as the client key where the API takes one (`callerAddress`). The anonymous journal limiter does not apply (the caller is signed in), as on the site.
- No connector-wide rate limit yet (as in [mcp-connector §7](mcp-connector.md#7-the-role-gate-and-the-audit)); these tools only read.

## 6. Not built

- No write tools, no photos or files (no attachment read links, no photo bytes), no routes that change anything.
- **Alerts: two read tools, no alarm history.** `get_alert_status` (`AlertsApi.GetStatusAsync`: the caller's own subscription and since when) and `list_alert_people` (`ListPeopleAsync`: name, roles, Pushover subscribed, the masked email the page shows, place on the list, eligible). The tool drops each person's id (`McpAlertTools.Hidden`), because it is only needed to act on a person. Never tools: subscribe and unsubscribe, the Pushover return, set or clear an email, the subscriber check (it calls Pushover) and the Pushover token and its status. Alarm history has no read route yet; when one exists it is a later tool.
- **Live boat status: no tool.** No read API class reports it beyond the latest GPS fix. `ProcessApi.LastAsync` (the Owner's processing job) and `HealthApi` are operations, not the boat's status.
- **`list_settings`** forwards to `SettingsApi.ListAsync` as the caller, so the service's row filtering applies unchanged: an Editor gets only the rows marked for Editors, the Owner every row. The tool then drops the value and default of every `Sensitive` row (alarm thresholds and recipients, privacy zones, the contact form target), so a chat never holds them ([settings §4](../settings/settings.md)). It has no write, reset or action counterpart.
- **`list_people`** forwards to `SettingsApi.PeopleAsync` (the read behind the settings page's people list), so the role check is the API's: Editor and Owner, as the page. It returns the counts and a page of names with their roles per group and the next cursors, as the page does: no object id, no email. It is not `RolesApi`, the sign-in extension that issues roles, which is never a tool.
- **Other Owner administration reads** are not tools: they hold personal data.
- No per-tool argument the API does not have. If the API gains a parameter, the tool gains it in the same change.
- `ping` and `ping_crew` are gone. The gate tests keep their own test-only Crew tool in the test project.

## 7. Code layout

```text
Libs/NashaApi/Mcp/McpPrincipal.cs        the adapter (section 3)
Libs/NashaApi/Mcp/McpDataTools.cs        get_lifetime_stats, list_public_passages
Libs/NashaApi/Mcp/McpPostTools.cs        list_posts, get_post
Libs/NashaApi/Mcp/McpWhoAmITool.cs       whoami, now a call to MeApi
Libs/NashaApi/Mcp/McpToolResults.cs      Result<T> to a tool result (JSON text or isError)
Libs/NashaApi/Mcp/McpToolCalls.cs        runs a tool body as the caller (principal or refusal)
Libs/NashaApi/Mcp/McpSiteTools.cs        get_site_info
Libs/NashaApi/Mcp/McpReadingsTools.cs    readings
Libs/NashaApi/Mcp/McpTrackingTools.cs    list_timelapse_years, get_timelapse_year, get_latest_gps_fix, list_track_segments
Libs/NashaApi/Mcp/McpLogbookTools.cs     the five logbook and maintenance reads
Libs/NashaApi/Mcp/McpInventoryTools.cs   the spares read (`list_spares`)
Libs/NashaApi/Mcp/McpSettingsTools.cs    the settings read (`list_settings`)
Libs/NashaApi/Mcp/McpPeopleTools.cs      the people list (`list_people`)
Libs/NashaApi/Mcp/McpAlertTools.cs       get_alert_status, list_alert_people
Libs/NashaApi/Mcp/McpVisitTools.cs       get_visit_stats, list_latest_visits
Libs/NashaApi/Mcp/McpPingTools.cs        deleted
Libs/NashaApi/Mcp/McpServices.cs         WithTools for the new classes
```

The tool classes take the API classes by constructor injection (the SDK resolves a tool's dependencies from the request's services). Both hosts already register `ContentApi`, `StatsApi`, `PublicPassagesApi` and `MeApi` in `NashaApiServices`.

**Tests** (`Tests/NashaLib.Tests/Mcp/`, headers cite this document):

- `McpPrincipalFacts`: oid and roles to principal; no role is Guest alone; a bad oid is refused; unknown role names dropped.
- `McpToolFacts`, on both hosts with signed test tokens, a seeded post store (a public, a crew, a private-audience and a draft post): for each of Guest, Crew, Lookout, Editor and Owner, the tool's answer equals the API class's answer for the same principal (`list_posts` with a cursor page and `limit`; `get_post` for each post; `state` refused below Editor; a hidden post is not found; `get_lifetime_stats`, `list_public_passages`, `whoami`).
- `McpReadToolFacts`, one test per area on a test host: for each of Guest, Crew, Lookout, Editor and Owner the tool's text and `isError` equal what the API class answers for the same principal (site info, readings with and without a series, timelapse, position and segments with a seeded GPS fix, the logbook tools on a seeded project, `list_spares` on a seeded spare (an unknown view and an unknown vessel are error results), `list_settings` (the rows each role gets and no value on a sensitive row), `list_people` and the two alert tools (the API's answer for each role, no person id, and no alerts tool that subscribes, sends, checks Pushover or touches a token), visits); a caller below a tool's lowest role does not see the tool and a call is "Unknown tool" (position and logbook below Crew, settings below Editor, visits below Owner); the readings and site limiters are keyed on the caller's `oid`.
- An API error comes back as `isError` with the API's message and nothing more.
- The two limiters key on the caller: two different people do not share a bucket.
- `McpToolGateFacts` and `McpConnectorFacts`: the matrix names every tool and calls each one the caller may use (an API refusal is a tool error, not an exception) (`ping` and `ping_crew` out; a test-only Crew tool stays for the gate); `whoami`'s text assertions move to the `MeResponse` shape; every tool still declares `McpToolAccess`; every call is still audited.
