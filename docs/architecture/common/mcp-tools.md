# AI assistant connector: the tools

> Feature: [AI assistant connector](../../features.md#ai-assistant-connector).
> Last updated: 2026-12-30 (the read tools for site info, readings, timelapse, position, logbook, maintenance and visits). Built, not deployed. The connector itself (sign-in, token check, role gate, audit) is in [mcp-connector](mcp-connector.md).

The tools. Each one **forwards the call to the API class the site already uses and mirrors that API exactly**: the same parameters, the same limits, the same answer for the caller's roles. A tool adds no rule and removes none.

## 1. Design in short

- **Nineteen read tools:** the five first ones (`lifetime_stats`, `public_passages`, `list_posts`, `get_post`, `whoami`) and fourteen more by area (section 2). `ping` and `ping_crew` are removed. No tool writes.
- **One tool, one API call.** A tool method turns its arguments into the API's own request record, calls the API class and returns the API's own response record as JSON text. No second role layer and no filtering of our own.
- **Who is calling** comes from the token: a small adapter, `McpPrincipal`, builds the `NashaPrincipal` the API classes already take, from `oid` and `roles` (section 3). The API class's `RoleGuard` does the checks, so an Owner in a Claude chat gets what the site shows an Owner, and a person with no role gets what the site shows a signed-in person with no role.
- **Same parameters as the routes.** `list_posts` takes `kind`, `excludeKind`, `state`, `cursor` and `limit` like `GET vessels/{vesselId}/journal`; paging is the API's opaque cursor, so a caller pages as the site does.
- **The gate stays as a first filter.** `McpToolGate` still hides tools the caller's roles cannot use and audits every call (`mcp.tool-call`). Each tool is declared with the lowest role its API allows: the visit tools Owner, the position and logbook tools Crew, the rest Public. Below that role the tool is hidden and a call is "Unknown tool"; at or above it the API still decides what comes back, including money (Editor and Owner) and its own refusals.
- **Each person has their own rate bucket.** The API classes limit by a client key. The tool passes the caller's `oid` as the key, so the limits that already exist (public stats, public passages) apply per person, not to every Claude user at once.

## 2. The tools

| Tool | API called | Arguments (all as the route) | Lowest role |
|---|---|---|---|
| `lifetime_stats` | `StatsApi.GetLifetimeAsync` (`GET /api/stats/lifetime`) | none | Public |
| `public_passages` | `PublicPassagesApi.GetAsync` (`GET /api/public/passages`) | none | Public |
| `list_posts` | `ContentApi.ReadJournalAsync` (`GET vessels/{vesselId}/journal`) | `vesselId`, `kind`, `excludeKind`, `state`, `cursor`, `limit` | Public |
| `get_post` | `ContentApi.ReadJournalAsync` with `postId` | `vesselId`, `postId` | Public |
| `whoami` | `MeApi.Get` (`GET /api/me`) | none | Public |
| `site_info` | `PublicSiteApi.GetAsync` (`GET /api/public/site`) | none | Public |
| `readings` | `ReadingsApi.GetAsync` (`GET /api/readings`) | `series`, `from`, `to`, `cursor`, `limit` | Public |
| `timelapse_years` | `TimelapseApi.GetYearsAsync` (`GET /api/timelapse/years`) | none | Public |
| `timelapse_year` | `TimelapseApi.GetYearAsync` (`GET /api/timelapse/years/{year}`) | `year` | Public |
| `latest_gps_fix` | `TrackingApi.GetLatestAsync` (`GET /api/tracking/latest`) | `vessel` | Crew (the gate hides it below Crew; the API also refuses) |
| `track_segments` | `SegmentsApi.GetSegmentsAsync` (`GET /api/tracking/segments`) | `vessel`, `from`, `until`, `cursor` | Crew (as above) |
| `list_projects` | `LogbookApi.ListProjectsAsync` (`GET vessels/{v}/projects`) | `vesselId`, `section`, `view`, `kind`, `series`, `cursor`, `limit` | Crew (the logbook area's read role; the gate hides it below Crew) |
| `get_project` | `LogbookApi.GetProjectAsync` (`GET vessels/{v}/projects/{id}`) | `vesselId`, `projectId` | Crew (the logbook area's read role; the gate hides it below Crew) |
| `list_project_notes` | `LogbookApi.ListNotesAsync` (`GET .../notes`) | `vesselId`, `projectId` | Crew (the logbook area's read role; the gate hides it below Crew) |
| `logbook_dashboard` | `LogbookApi.GetDashboardAsync` (`GET vessels/{v}/logbook/dashboard`) | `vesselId`, `kind` | Crew (the logbook area's read role; the gate hides it below Crew) |
| `logbook_search` | `LogbookApi.SearchAsync` (`GET vessels/{v}/logbook/search`) | `vesselId`, `q`, `kind` | Crew (the logbook area's read role; the gate hides it below Crew) |
| `logbook_settings` | `LogbookApi.GetSettingsAsync` (`GET vessels/{v}/logbook/settings`) | `vesselId` | Crew (the logbook area's read role; the gate hides it below Crew) |
| `visit_stats` | `VisitStatsApi.GetAsync` (`GET /api/stats/visits`) | none | Owner (the gate hides it below Owner; the API also says not found) |
| `latest_visits` | `VisitStatsApi.GetLatestAsync` (`GET /api/stats/visits/latest`) | `before` | Owner (as above) |


- **`limit`** is a number in the tool (the route reads text); the tool sends it as text to the same API field.
- **`vesselId`** is optional and defaults to the one vessel, `Vessels.Nasha` (`"nasha"`). It is there because the route has it.
- **`list_posts`**: what the site's journal page gets. A person with no role sees Public published posts. A person with a role sees published posts up to their audience ceiling (`PostRules.CeilingOf`), Owner included. `state` (Draft, Published, Unpublished, All) is Editor and Owner only: the API refuses it for anyone else, and the tool passes that refusal on. Default 10 posts, at most 20 (`ContentApi.DefaultLimit`, `MaxLimit`); the answer carries the next cursor.
- **`get_post`** is `list_posts` with `postId`: one post, a post the caller may not read is "not found" (the API's 404), never "forbidden".
- **`whoami`** now answers with `MeResponse` (`signedIn`, `id`, `roles`), the same as the site's `/api/me`. It no longer says the scopes. Its `Public` stays: a person with no role gets `roles: ["Guest"]` or empty exactly as `/api/me` answers.
- **Maintenance has no tools of its own.** A maintenance job is a project of kind `Maintenance` ([maintenance §5](../logbook/maintenance.md)): `list_projects`, `get_project`, `list_project_notes`, `logbook_dashboard` and `logbook_search` take `kind` as the routes do, and `kind=Maintenance` on `logbook_dashboard` is what is due soon and overdue (its Overdue panel).
- **`readings`**: the API gives each role its own series list (the public one for a person with no role, cached for anonymous callers only; the tool is never anonymous); `series` adds that series' history, paged by the history's own `nextCursor`. Money in the logbook answers is redacted below Editor by the API, not by the tool.
- **`latest_gps_fix` and `track_segments`**: the API refuses a caller below the location roles ([GPS fix privacy](../tracking/gps-fix-privacy.md)) and the tool passes the refusal on; the public never gets a current position through the connector. A test asserts it.
- **`visit_stats` and `latest_visits`**: declared Owner, so they are not listed for anyone below Owner and a call is "Unknown tool" (the API's "Not found." is the second line of defence). The store holds no visitor id, no IP address and nothing personal ([visit telemetry](visit-telemetry.md)).
- **Answers are JSON text**, the same record the route returns, written with the web defaults the hosts use (camel case). The tool descriptions, written for the model, say what the answer holds and how to page.
- **Errors** are the API's `Error`: the tool returns a tool result with `isError: true` and the error's message (`NotFound`, `Forbidden`, `Validation`, `RateLimited`), never an exception and never a hint of what a hidden thing was. Infrastructure failures stay exceptions (the SDK answers an error).
- **Not tools:** photo bytes and read links (text only for now), the post editor routes, readings, site info, visit telemetry. See section 6.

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
| `lifetime_stats` | the public numbers | same | same | same | same |
| `public_passages` | the public view (delayed, zones trimmed) | same | same | same | same |
| `list_posts` | Public published | up to the Crew audience | up to its audience | up to its audience, `state` allowed | everything, `state` allowed |
| `get_post` | as the list; not readable is not found | as the list | as the list | any state | any state |
| `whoami` | `signedIn`, `id`, no roles | its roles | its roles | its roles | its roles |
| `site_info` | the public values | same | same | same | same |
| `readings` | the public series | series up to its audience | same | same | all, plus the seen paths |
| `timelapse_years`, `timelapse_year` | the public view | the API's | the API's | the API's | the API's |
| `latest_gps_fix`, `track_segments` | not listed | the API's | the API's | the API's | the API's |
| logbook tools | not listed | read | read | read, Money visible | read, Money visible |
| `visit_stats`, `latest_visits` | not listed | not listed | not listed | not listed | the counts |

The rows for `list_posts` and `get_post` are whatever `PostRules` says; the tests (section 7) compare each answer with the API's, so this table cannot drift.

**What leaves the site.** A tool answer goes into a chat with the assistant's provider. For a caller with a role that can include Crew or Private posts. That is the caller's choice and it is the site's own view of them. The first four data tools carry no money, passports, medical data or live position. The logbook tools carry what the caller's role sees on the site (money only for Editor and Owner); `latest_gps_fix` and `track_segments` carry positions for Crew and above only, which then go into the chat as that person's own choice.

## 5. Sizes, limits, rate

- A tool answer is exactly the API's answer. `list_posts` is bounded by the API's own limit (20). `lifetime_stats` is a few numbers. **`public_passages` returns the whole public GeoJSON, which can be long**; it is sent unchanged in the first version and its size is measured with real data (decision 1 below).
- The tool passes `McpPrincipal.User.Value` as the client key where the API takes one (`callerAddress`). The anonymous journal limiter does not apply (the caller is signed in), as on the site.
- No connector-wide rate limit yet (as in [mcp-connector §7](mcp-connector.md#7-the-role-gate-and-the-audit)); these tools only read.

## 6. Not built

- No write tools, no photos or files (no attachment read links, no photo bytes), no routes that change anything.
- **Alerts: no tool.** No read API returns alerts or their history: `AlertsApi`'s reads are the caller's own Pushover subscription, the people list with their contact details and the token status, which are account and personal data, not alerts. Alarm history has no read route yet. When one exists it is a later tool that forwards to it.
- **Live boat status: no tool.** No read API class reports it beyond the latest GPS fix. `ProcessApi.LastAsync` (the Owner's processing job) and `HealthApi` are operations, not the boat's status.
- **Settings, people and Owner administration reads** are not tools: they are the Owner's own administration and hold personal data.
- No per-tool argument the API does not have. If the API gains a parameter, the tool gains it in the same change.
- `ping` and `ping_crew` are gone. The gate tests keep their own test-only Crew tool in the test project.

## 7. Code layout

```text
Libs/NashaApi/Mcp/McpPrincipal.cs        the adapter (section 3)
Libs/NashaApi/Mcp/McpDataTools.cs        lifetime_stats, public_passages
Libs/NashaApi/Mcp/McpPostTools.cs        list_posts, get_post
Libs/NashaApi/Mcp/McpWhoAmITool.cs       whoami, now a call to MeApi
Libs/NashaApi/Mcp/McpToolResults.cs      Result<T> to a tool result (JSON text or isError)
Libs/NashaApi/Mcp/McpToolCalls.cs        runs a tool body as the caller (principal or refusal)
Libs/NashaApi/Mcp/McpSiteTools.cs        site_info
Libs/NashaApi/Mcp/McpReadingsTools.cs    readings
Libs/NashaApi/Mcp/McpTrackingTools.cs    timelapse_years, timelapse_year, latest_gps_fix, track_segments
Libs/NashaApi/Mcp/McpLogbookTools.cs     the six logbook and maintenance reads
Libs/NashaApi/Mcp/McpVisitTools.cs       visit_stats, latest_visits
Libs/NashaApi/Mcp/McpPingTools.cs        deleted
Libs/NashaApi/Mcp/McpServices.cs         WithTools for the new classes
```

The tool classes take the API classes by constructor injection (the SDK resolves a tool's dependencies from the request's services). Both hosts already register `ContentApi`, `StatsApi`, `PublicPassagesApi` and `MeApi` in `NashaApiServices`.

**Tests** (`Tests/NashaLib.Tests/Mcp/`, headers cite this document):

- `McpPrincipalFacts`: oid and roles to principal; no role is Guest alone; a bad oid is refused; unknown role names dropped.
- `McpToolFacts`, on both hosts with signed test tokens, a seeded post store (a public, a crew, a private-audience and a draft post): for each of Guest, Crew, Lookout, Editor and Owner, the tool's answer equals the API class's answer for the same principal (`list_posts` with a cursor page and `limit`; `get_post` for each post; `state` refused below Editor; a hidden post is not found; `lifetime_stats`, `public_passages`, `whoami`).
- `McpReadToolFacts`, one test per area on a test host: for each of Guest, Crew, Lookout, Editor and Owner the tool's text and `isError` equal what the API class answers for the same principal (site info, readings with and without a series, timelapse, position and segments with a seeded GPS fix, the logbook tools on a seeded project, visits); a caller below a tool's lowest role does not see the tool and a call is "Unknown tool" (position and logbook below Crew, visits below Owner); the readings and site limiters are keyed on the caller's `oid`.
- An API error comes back as `isError` with the API's message and nothing more.
- The two limiters key on the caller: two different people do not share a bucket.
- `McpToolGateFacts` and `McpConnectorFacts`: the matrix names every tool and calls each one the caller may use (an API refusal is a tool error, not an exception) (`ping` and `ping_crew` out; a test-only Crew tool stays for the gate); `whoami`'s text assertions move to the `MeResponse` shape; every tool still declares `McpToolAccess`; every call is still audited.

## 8. Docs to update with the code

`mcp-connector.md` (sections 1, 2, 5 and 6: the tools table points here, the tool-less first version is no longer the whole story), `features.md` (the connector entry), `docs/README.md` (the table row and the status), and the Public-caller wording that mentions `ping`.

## 9. Decisions for Navin

| # | Proposal | Why it needs a yes | Navin: comments |
|---|---|---|---|
| 1 | Send `public_passages` unchanged in the first version, then measure the answer's size with the live data. | A very long answer may not fit a chat. The remedy, if needed, is a tool-only argument the route lacks (a recent-N limit), which breaks "mirror the API". | |
| 2 | `whoami` drops the scopes and returns `MeResponse` only. | The scope is always `mcp.access` and the account API shows the rest. | |
| 3 | `vesselId` is optional and defaults to `nasha`. | The route has it; the site has one vessel. | |
| 5 | Maintenance is `kind=Maintenance` on the logbook tools, not tools of its own. | The routes have no maintenance route; a tool must not add a default the API lacks. | |
| 6 | `track_segments` is built too (the track, Crew and above), though the brief named only the current position. | It is the API's own read for the same position data. | |
