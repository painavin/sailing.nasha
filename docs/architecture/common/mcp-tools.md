# AI assistant connector: the tools

> Feature: [AI assistant connector](../../features.md#ai-assistant-connector).
> Last updated: 2027-01-02 (`create_note` and `update_note` take `spentOn`; earlier: 2027-01-02 (no toolsSpent or equipmentSpent; earlier: 2027-01-02 (`update_attachment` changes a file's caption or a link's title; the note request carries no attachments; `create_attachment` adds a file, a photo or a link and replaces the file-only upload tool; `create_note`, `update_note`, `create_spare` and `update_spare` take no links; `get_attachment_download` gives a link's own address; the tool descriptions say so). Earlier: 2027-01-02 (`list_spares` and the inventory write tools take the Equipment kind; `list_spares` takes `cursor` and `limit` and answers `total` and `nextCursor`; `delete_attachment` removes links too; the `update_note` and `update_spare` descriptions say a `links` list replaces all the stored links and gives the kept ones new ids). Earlier: 2027-01-01 (the end-of-Leg mark and the Stay kind write their audit entry after the store accepts the change, so a refused call leaves none). Earlier: 2027-01-02 (`delete_attachment` built: the first delete tool, row 21). Earlier: 2027-01-01 (`update_spare` keeps the stored price and date when they are omitted, and `clearPrice` removes them; tools in the inventory: `list_spares` takes `kind`, `create_spare` and `update_spare` take `kind`, `paid`, `purchasedAt` and `links`, and the three attachment tools take a note or an item (`spareId`); earlier: `create_attachment_upload`: `isMoney` is required; earlier: no tool hides, strips or leaves out anything the API allows: `list_settings` and `list_alert_people` answer as the API does, `create_attachment_upload` takes `isMoney` and `capture`, `update_reading_series` takes `audience`, `create_note` takes `filesFollow`, a refusal carries the field errors; earlier: a tool passes the whole API request; the old never-rules are replaced, features 2027-01-01); earlier: 2027-01-01 (`get_attachment_download` added: twenty-five read tools; a tool may return one short-lived read address for one file, besides the upload address). Earlier: 2027-01-01 (section 9: two upload tools for photos and PDFs on a note, `create_attachment_upload` and `complete_attachment_upload`, built and not yet deployed or tried; a tool may return a write-only upload address, the only kind of address a tool returns). Earlier: 2026-12-31 (section 9: the write tools of exposure levels 1 to 3, fifteen, built and not yet deployed or tried; section 8 keeps the plan for rows 16 onward; no idempotency key, Navin). Earlier: 2026-12-31 (`search_audit_log` added: twenty-four read tools; section 8: the plan for the write tools, todo, none built; every delete is exposure 5, every create exposure 1). Earlier: 2026-12-30 (`list_settings`, `list_people`, `get_alert_status` and `list_alert_people` added, every read tool named `get_`, `list_` or `search_`; the planning sections 8 and 9 are removed; the read tools for site info, readings, timelapse, position, logbook, maintenance and visits). Built; the first five tools are deployed, the 14 read tools are deployed and tested (Navin, 2026-12-30); `list_spares` is built. The connector itself (sign-in, token check, role gate, audit) is in [mcp-connector](mcp-connector.md).

The tools. Each one **forwards the call to the API class the site already uses and mirrors that API exactly**: the same parameters, the same limits, the same answer for the caller's roles. A tool adds no rule and removes none.

## 1. Design in short

- **Twenty-five read tools:** the five first ones (`get_lifetime_stats`, `list_public_passages`, `list_posts`, `get_post`, `whoami`) and twenty more by area (section 2). All 14 first read tools are deployed and tested (Navin, 2026-12-30); `list_spares`, `list_settings`, `list_people`, `get_alert_status`, `list_alert_people` and `search_audit_log` and `get_attachment_download` are new. `ping` and `ping_crew` are removed. **Fifteen write tools** (exposure levels 1 to 3 of section 8) are built, described in [section 9](#9-the-write-tools-built), and so is the one delete, `delete_attachment`; no other tool above level 3 exists.
- **Naming rule (Navin, 2026-12-30).** Read tools start `get_` (one thing), `list_` (many) or `search_` (a search). Write tools are separate tools, because the role gate is per tool, and start `create_`, `update_`, `delete_` or `set_`: a read and a write never share a name (`get_readings` and `create_reading`). `whoami` is the one deliberate exception: it has no write counterpart and will never have one.
- **One tool, one API call.** A tool method turns its arguments into the API's own request record, calls the API class and returns the API's own response record as JSON text. No second role layer and no filtering of our own.
- **Who is calling** comes from the token: a small adapter, `McpPrincipal`, builds the `NashaPrincipal` the API classes already take, from `oid` and `roles` (section 3). The API class's `RoleGuard` does the checks, so an Owner in a Claude chat gets what the site shows an Owner, and a person with no role gets what the site shows a signed-in person with no role.
- **Same parameters as the routes.** `list_posts` takes `kind`, `excludeKind`, `state`, `cursor` and `limit` like `GET vessels/{vesselId}/journal`; paging is the API's opaque cursor, so a caller pages as the site does.
- **The gate stays as a first filter.** `McpToolGate` still hides tools the caller's roles cannot use and audits every call (`mcp.tool-call`). Each tool is declared with the lowest role its API allows: the visit tools and the audit search Owner, the settings and people tools Editor, the write tools the role of their route (section 9), the alert list Owner, the alert status and the position, logbook and spares tools Crew, the rest Public. Below that role the tool is hidden and a call is "Unknown tool"; at or above it the API still decides what comes back, including money (Editor and Owner) and its own refusals.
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
| `get_attachment_download` | `LogbookApi.GetAttachmentReadAsync` (`GET .../notes/{noteId}/attachments/{attachmentId}`), or for an item `InventoryMediaApi.GetAttachmentReadAsync` | `vesselId`, `attachmentId` and the owner: `projectId` + `noteId` (a note) or `spareId` (an item), exactly one (the id is in `list_project_notes` or `list_spares`) | Crew (the logbook area's read role). Returns `url` and `expiresAt` of ONE file, photo or link: for a file a short-lived read-only address, for a link its own address with a null `expiresAt`; the API answers not found for a Pending file and a Money receipt the caller may not read. The link is never stored or audited: the gate's `mcp.tool-call` entry holds the tool name only, and the API logs the lifetime, never the link |
| `list_spares` | `InventoryApi.ListAsync` (`GET vessels/{v}/inventory`) | `vesselId`, `view` (All, LowStock, ToBuy, RecentlyUsed), `q`, `kind` (All, Spare, Tool, Equipment), `cursor`, `limit` (items are one page: the answer has `total` and `nextCursor`, inventory [section 5](../inventory/inventory.md)); the answer, with each item's `paid`, is the API's, Money fields left out for roles below Editor | Crew (the logbook area's read role; the gate hides it below Crew). Never changes stock; the count changes through `update_spare_stock` (section 9) |
| `list_settings` | `SettingsApi.ListAsync` (`GET /api/settings`) | none | Editor (the gate hides it below Editor; the API also refuses) |
| `list_people` | `SettingsApi.PeopleAsync` (`GET /api/settings/people`) | `role`, `search`, `take`, `after` | Editor (the API's own role for this read) |
| `get_alert_status` | `AlertsApi.GetStatusAsync` (`GET /api/alerts/pushover/me`) | none | Crew (the location roles, as the API says) |
| `list_alert_people` | `AlertsApi.ListPeopleAsync` (`GET /api/alerts/people`) | none | Owner |
| `get_visit_stats` | `VisitStatsApi.GetAsync` (`GET /api/stats/visits`) | none | Owner (the gate hides it below Owner; the API also says not found) |
| `list_latest_visits` | `VisitStatsApi.GetLatestAsync` (`GET /api/stats/visits/latest`) | `before` | Owner (as above) |
| `search_audit_log` | `AuditSearchApi.SearchAsync` (`GET /api/audit`) | `from`, `to`, `action`, `actionPrefix`, `targetType`, `targetId`, `parentId`, `relatedTo`, `actor`, `pageSize`, `cursor` | Owner (the gate hides it below Owner; the API also says not found) |


- **`limit`** is a number in the tool (the route reads text); the tool sends it as text to the same API field.
- **`vesselId`** is optional and defaults to the one vessel, `Vessels.Nasha` (`"nasha"`). It is there because the route has it.
- **`list_posts`**: what the site's journal page gets. A person with no role sees Public published posts. A person with a role sees published posts up to their audience ceiling (`PostRules.CeilingOf`), Owner included. `state` (Draft, Published, Unpublished, All) is Editor and Owner only: the API refuses it for anyone else, and the tool passes that refusal on. Default 10 posts, at most 20 (`ContentApi.DefaultLimit`, `MaxLimit`); the answer carries the next cursor.
- **`get_post`** is `list_posts` with `postId`: one post, a post the caller may not read is "not found" (the API's 404), never "forbidden".
- **`whoami`** now answers with `MeResponse` (`signedIn`, `id`, `roles`), the same as the site's `/api/me`. It no longer says the scopes. Its `Public` stays: a person with no role gets `roles: ["Guest"]` or empty exactly as `/api/me` answers.
- **Maintenance has no tools of its own.** A maintenance job is a project of kind `Maintenance` ([maintenance §5](../logbook/maintenance.md)): `list_projects`, `get_project`, `list_project_notes`, `get_logbook_dashboard` and `search_logbook` take `kind` as the routes do, and `kind=Maintenance` on `get_logbook_dashboard` is what is due soon and overdue (its Overdue panel).
- **`get_readings`**: the API gives each role its own series list (the public one for a person with no role, cached for anonymous callers only; the tool is never anonymous); `series` adds that series' history, paged by the history's own `nextCursor`. Money in the logbook answers is redacted below Editor by the API, not by the tool.
- **`get_latest_gps_fix` and `list_track_segments`**: the API refuses a caller below the location roles ([GPS fix privacy](../tracking/gps-fix-privacy.md)) and the tool passes the refusal on; the public never gets a current position through the connector. A test asserts it.
- **`get_visit_stats` and `list_latest_visits`**: declared Owner, so they are not listed for anyone below Owner and a call is "Unknown tool" (the API's "Not found." is the second line of defence). The store holds no visitor id, no IP address and nothing personal ([visit telemetry](visit-telemetry.md)).
- **`search_audit_log`**: the audit log newest first, one page at a time; `nextCursor` goes back as `cursor`. Entries hold names of fields, never values, and the actor is an object id or a fixed label, never an email. It only reads: it cannot write, reindex or delete, and the reindex is a command line only ([audit search](audit-search.md)). The call is audited like every call (`mcp.tool-call`); the read itself is not.
- **Answers are JSON text**, the same record the route returns, written with the web defaults the hosts use (camel case). The tool descriptions, written for the model, say what the answer holds and how to page.
- **Errors** are the API's `Error`: the tool returns a tool result with `isError: true` and the error's message (`NotFound`, `Forbidden`, `Validation`, `RateLimited`), followed, when the API's problem body would carry them, by a JSON line with the per-field `errors` and (a stale write) `current`, never an exception and never a hint of what a hidden thing was. Infrastructure failures stay exceptions (the SDK answers an error).
- **Not tools:** photo bytes (the download tool gives a link, never the bytes), any long-lived link, and the post editor routes. See section 6.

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
| the Editor write tools (section 9: the logbook, spares and readings writes except `update_reading_series`) | not listed | not listed | not listed | the API's answer | the API's answer |
| `update_reading_series`, `set_process_failure_acknowledged`, `set_stay_kind`, `set_leg_end` | not listed | not listed | not listed | not listed | the API's answer |

The rows for `list_posts` and `get_post` are whatever `PostRules` says; the tests (section 7) compare each answer with the API's, so this table cannot drift.

**What leaves the site.** A tool answer goes into a chat with the assistant's provider. For a caller with a role that can include Crew or Private posts. That is the caller's choice and it is the site's own view of them. The first five tools carry no money, passports, medical data or live position. The logbook tools carry what the caller's role sees on the site (money only for Editor and Owner); `get_latest_gps_fix` and `list_track_segments` carry positions for Crew and above only, which then go into the chat as that person's own choice.

## 5. Sizes, limits, rate

- A tool answer is exactly the API's answer. `list_posts` is bounded by the API's own limit (20). `get_lifetime_stats` is a few numbers. **`list_public_passages` returns the whole public GeoJSON, which can be long**; it is sent unchanged in the first version and its size is still to be measured with real data; if it is too long for a chat, the remedy is a tool-only argument the route lacks, which breaks "mirror the API", so it needs Navin's yes.
- The tool passes `McpPrincipal.User.Value` as the client key where the API takes one (`callerAddress`). The anonymous journal limiter does not apply (the caller is signed in), as on the site.
- No connector-wide rate limit yet (as in [mcp-connector §7](mcp-connector.md#7-the-role-gate-and-the-audit)); these tools only read.

## 6. Not built

- No write tool above exposure level 3 and no delete but `delete_attachment` (the plan, ordered by exposure, is [section 8](#8-write-tools-the-plan); the fifteen built, and the attachment tools, are in [section 9](#9-the-write-tools-built)), no photo bytes (`create_attachment` and `complete_attachment_upload` of section 9 take a photo or PDF through a write-only address and a link directly, `get_attachment_download` gives one short-lived read link for one file, and nothing else returns an address), no video file (a YouTube address goes in as a link), no routes that change anything beyond section 9.
- **Alerts: two read tools, no alarm history.** `get_alert_status` (`AlertsApi.GetStatusAsync`: the caller's own subscription and since when) and `list_alert_people` (`ListPeopleAsync`: id, name, roles, Pushover subscribed, the masked email the page shows, place on the list, eligible), the answer unchanged. Was: the tool blanked each person's id. Never tools: subscribe and unsubscribe, the Pushover return, set or clear an email, the subscriber check (it calls Pushover) and the Pushover token and its status. Alarm history has no read route yet; when one exists it is a later tool.
- **Live boat status: no tool.** No read API class reports it beyond the latest GPS fix. `ProcessApi.LastAsync` (the Owner's processing job) and `HealthApi` are operations, not the boat's status.
- **`list_settings`** forwards to `SettingsApi.ListAsync` as the caller, so the service's row filtering applies unchanged: an Editor gets only the rows marked for Editors, the Owner every row. The answer is the API's unchanged (2027-01-01, Navin: an assistant sees what the person sees), the value and default of a `Sensitive` row included; the settings page and the API already show them to the same roles ([settings §4](../settings/settings.md)). Was: the tool dropped the value and default of every `Sensitive` row. It has no write, reset or action counterpart.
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
Libs/NashaApi/Mcp/McpLogbookTools.cs     the five logbook and maintenance reads and `get_attachment_download`
Libs/NashaApi/Mcp/McpInventoryTools.cs   the spares read (`list_spares`)
Libs/NashaApi/Mcp/McpSettingsTools.cs    the settings read (`list_settings`)
Libs/NashaApi/Mcp/McpPeopleTools.cs      the people list (`list_people`)
Libs/NashaApi/Mcp/McpAlertTools.cs       get_alert_status, list_alert_people
Libs/NashaApi/Mcp/McpVisitTools.cs       get_visit_stats, list_latest_visits
Libs/NashaApi/Mcp/McpPingTools.cs        deleted
Libs/NashaApi/Mcp/McpLogbookWriteTools.cs   create_note, create_task, create_project, update_task, update_note, update_project
Libs/NashaApi/Mcp/McpInventoryWriteTools.cs create_spare, update_spare, update_spare_stock
Libs/NashaApi/Mcp/McpReadingsWriteTools.cs  create_reading, update_reading_series, update_latest_reading
Libs/NashaApi/Mcp/McpTrackingWriteTools.cs  set_process_failure_acknowledged, set_stay_kind, set_leg_end
Libs/NashaApi/Mcp/McpServices.cs         WithTools for the new classes
```

The tool classes take the API classes by constructor injection (the SDK resolves a tool's dependencies from the request's services). Both hosts already register `ContentApi`, `StatsApi`, `PublicPassagesApi` and `MeApi` in `NashaApiServices`.

**Tests** (`Tests/NashaLib.Tests/Mcp/`, headers cite this document):

- `McpPrincipalFacts`: oid and roles to principal; no role is Guest alone; a bad oid is refused; unknown role names dropped.
- `McpToolFacts`, on both hosts with signed test tokens, a seeded post store (a public, a crew, a private-audience and a draft post): for each of Guest, Crew, Lookout, Editor and Owner, the tool's answer equals the API class's answer for the same principal (`list_posts` with a cursor page and `limit`; `get_post` for each post; `state` refused below Editor; a hidden post is not found; `get_lifetime_stats`, `list_public_passages`, `whoami`).
- `McpReadToolFacts`, one test per area on a test host (the audit search included: the API's answer for each role, read-only, hidden below Owner): for each of Guest, Crew, Lookout, Editor and Owner the tool's text and `isError` equal what the API class answers for the same principal (site info, readings with and without a series, timelapse, position and segments with a seeded GPS fix, the logbook tools on a seeded project, `list_spares` on a seeded spare (an unknown view and an unknown vessel are error results), `list_settings` (the rows each role gets and no value on a sensitive row), `list_people` and the two alert tools (the API's answer for each role, no person id, and no alerts tool that subscribes, sends, checks Pushover or touches a token), visits); a caller below a tool's lowest role does not see the tool and a call is "Unknown tool" (position and logbook below Crew, settings below Editor, visits below Owner); the readings and site limiters are keyed on the caller's `oid`.
- `McpWriteToolFacts` (section 9): every write tool says it writes and is not read-only and not destructive; a role below the API's role neither sees nor can call it, on both hosts, and nothing is written; a successful call reaches the API as the caller (the API's own audit entry carries the caller's object id, not a service identity); a refusal (stale etag, unknown project, a count below 0, a Leg where a Stay is needed) is a tool error and the stored data is unchanged. `McpToolGateFacts` names the write tools in its matrix.
- An API error comes back as `isError` with the API's message and, when the API has them, its field errors and the current value of a stale write.
- The two limiters key on the caller: two different people do not share a bucket.
- `McpToolGateFacts` and `McpConnectorFacts`: the matrix names every tool and calls each one the caller may use (an API refusal is a tool error, not an exception) (`ping` and `ping_crew` out; a test-only Crew tool stays for the gate); `whoami`'s text assertions move to the `MeResponse` shape; every tool still declares `McpToolAccess`; every call is still audited.

## 8. Write tools: the plan

**One tool per API route, and no tool without a route** (Navin, 2026-12-31): a write tool mirrors one existing write route exactly, as each read tool mirrors one read route. A route that takes a `state` or a flag is one tool, not several. A tool that has no API yet (a boat command) is not planned until its API exists.

**Rows 1 to 15, 21 and 26 are built ([section 9](#9-the-write-tools-built)) and are not yet deployed or tried; the other rows from 16 onward are not built.** It lists every write the site's API has that an assistant could make, ordered from the lowest exposure to the highest, so that the tools are built in this order as confidence in the connector grows (Navin, 2026-12-31: all the tools will be built in time). Each row is one tool that forwards to one API call as the caller, exactly as the read tools do, so the API's role check, limits, audit entry and refusals apply unchanged. The API class and method for each are confirmed when the tool is built; the route shown is the write the tool would call.

**Exposure** is how much harm a wrong or careless call can do: who sees the result (private or public), whether it changes computed answers (due dates, counters, public passages), whether it can be undone, whether it touches people's contact data or notifies someone, and whether it reaches the boat. The levels: **1 Low** (every create: it adds a new private record and touches nothing existing), **2 Low to medium** (changes a private record or a value that feeds a due date), **3 Medium** (changes money, counters or what the night counters read), **4 High** (changes what the public sees), **5 Very high** (every delete, whatever it deletes; site-wide settings and privacy, people's contact data, anything that notifies someone), **6 Blocked** (the recorded rule in [features](../../features.md#ai-assistant-connector) says never: boat commands, weakening safety alarms, changing who receives alerts, making anything Public; changing that rule is Navin's decision, as a dated note that keeps the old rule under "Was:").

| # | Tool | Would call | Exposure | What can go wrong | Notes |
|---|---|---|---|---|---|
| 1 | `create_note` | `POST vessels/{vesselId}/projects/{projectId}/notes` | 1 Low | A wrong or unwanted note in a private project | Built, not yet deployed or tried. Text, cost and the day it was spent (`spentOn`); `filesFollow` says attachments come next (`create_attachment`) |
| 2 | `create_task` | `POST .../projects/{projectId}/tasks` | 1 Low | An extra task on a private project | Built, not yet deployed or tried. |
| 3 | `create_spare` | `POST vessels/{vesselId}/inventory` | 1 Low | An extra item | Built, not yet deployed or tried. |
| 4 | `create_project` | `POST vessels/{vesselId}/projects` | 1 Low | An extra private project; renewals set a due date | Built, not yet deployed or tried. Money fields stay Editor and above, as the API |
| 5 | `create_reading` | `POST vessels/{vesselId}/readings/series/{seriesId}/readings` | 2 Low to medium | A wrong counter value moves a due date | Built, not yet deployed or tried. Counters only at first |
| 6 | `update_task` | `PUT .../projects/{projectId}/tasks/{taskId}` | 2 Low to medium | A task wrongly done or moved | Built, not yet deployed or tried. |
| 7 | `update_note` | `PUT .../projects/{projectId}/notes/{noteId}` | 2 Low to medium | Text overwritten | Built, not yet deployed or tried. Last write wins, as the site |
| 8 | `update_spare` | `PUT vessels/{vesselId}/inventory/{spareId}` | 2 Low to medium | A wrong name, place or count | Built, not yet deployed or tried. |
| 9 | `update_spare_stock` | `POST .../inventory/{spareId}/use` | 2 Low to medium | A wrong stock count or To buy flag | Built, not yet deployed or tried. The route changes the count and/or the To buy flag; the site's Use button |
| 10 | `set_process_failure_acknowledged` | `POST tracking/process/failure/acknowledge` | 2 Low to medium | Clears the notice of a failed Reprocess | Built, not yet deployed or tried. |
| 11 | `update_project` | `PUT vessels/{vesselId}/projects/{projectId}` | 3 Medium | Money, renewals and due dates changed | Built, not yet deployed or tried. The project carries money and the renewals that feed the due list |
| 12 | `update_reading_series` | `PUT vessels/{vesselId}/readings/series/{seriesId}` | 3 Medium | A series' definition changes what maintenance reads | Built, not yet deployed or tried. One route creates or updates a series; renames and units affect every reading under it |
| 13 | `update_latest_reading` | `PUT .../readings/series/{seriesId}/latest` | 3 Medium | The newest reading rewritten | Built, not yet deployed or tried. The API corrects only the newest reading, so the tool does too |
| 14 | `set_stay_kind` | `PUT tracking/stays/{segmentId}/kind` | 3 Medium | A Stay's kind changes the night counters, and the kind is public | Built, not yet deployed or tried. Marina counts nights, Laid up does not |
| 15 | `set_leg_end` | `PUT tracking/passages/{segmentId}/owner-end` | 3 Medium | Closes the newest Leg and makes a hidden Laid up Stay | Built, not yet deployed or tried. `ended: false` reopens it and removes the Stay |
| 16 | `update_post` | `PUT vessels/{vesselId}/posts/{postId}` | 4 High | A state flip publishes to the public site at once | One route saves, publishes and unpublishes by `state`, so one tool; at first it refuses any state but draft, and the limit is lifted later |
| 17 | `set_passage_visibility` | `PUT tracking/passages/{segmentId}/visibility` | 4 High | Shows or hides a Leg or Stay to the public | Follows the privacy rules, delay and zones |
| 18 | `create_process_run` | `POST tracking/process` | 4 High | Recomputes every Leg and Stay and the public answer; costs time | One route; a flag asks for a Reprocess, which asks for confirmation when it would lose Owner choices |
| 19 | `delete_task` | `DELETE .../projects/{projectId}/tasks/{taskId}` | 5 Very high | Private data lost | Every delete is Very high (Navin, 2026-12-31); the tool's description tells the assistant to confirm with the person first; recoverable only from the Cosmos backup |
| 20 | `delete_note` | `DELETE .../projects/{projectId}/notes/{noteId}` | 5 Very high | Private text lost | As above |
| 21 | `delete_attachment` | `LogbookApi.DeleteAttachmentAsync` (`DELETE .../notes/{noteId}/attachments/{attachmentId}`), or for an item `InventoryMediaApi.DeleteAttachmentAsync` | 5 Very high | A file, photo or link lost | Built 2027-01-02, not yet deployed or tried. No `confirm` argument: the routes take none, so the tool's description tells the assistant to confirm with the person first |
| 22 | `delete_spare` | `DELETE vessels/{vesselId}/inventory/{spareId}` | 5 Very high | An item and its history lost | As above |
| 23 | `delete_project` | `DELETE vessels/{vesselId}/projects/{projectId}` | 5 Very high | A whole project, its tasks, notes and attachments lost | The most destructive private write |
| 24 | `delete_reading_series` | `DELETE vessels/{vesselId}/readings/series/{seriesId}` | 5 Very high | A series and its readings lost | As above |
| 25 | `delete_post` | `DELETE vessels/{vesselId}/posts/{postId}` | 5 Very high | A published post gone | As above |
| 26 | `update_attachment` | `LogbookApi.UpdateAttachmentAsync` (`PUT .../notes/{noteId}/attachments/{attachmentId}`), or for an item `InventoryMediaApi.UpdateAttachmentAsync` | 1 Low | A caption or a link title rewritten; the file and the address never change | Built 2027-01-02, not yet deployed or tried. Numbered last so the other rows keep their numbers |
| 26 | `set_setting` | `PUT settings/{key}` | 5 Very high | One site-wide setting, some of them privacy (the delay, zones, the hold-back) or alarm thresholds | Alarm (`setting.alarm.*`) and alert recipient keys are decided when it is built; the API's Owner check and confirmation apply |
| 27 | `delete_setting` | `DELETE settings/{key}` | 5 Very high | Resets one setting to its default | As above |
| 28 | `set_alert_email` | `PUT alerts/people/{personId}/email` | 5 Very high | Changes where a person's alerts go and holds personal data | Changing who receives alerts is decided when it is built |
| 29 | `delete_alert_email` | `DELETE alerts/people/{personId}/email` | 5 Very high | Removes where a person's alerts go | As above |
| 30 | `delete_person_pushover` | `DELETE alerts/people/{personId}/pushover` | 5 Very high | Removes a person's Pushover subscription | As above |
| 31 | `create_test_alarm` | `POST alerts/test (body `confirm`)` | 5 Very high | Fires a real test alert to real people | Never without the person present; decide whether it is ever a tool |
| 32 | `send_boat_command` | `no route yet` | 6 Blocked | No API exists, so no tool | Planned only after its API (expiry, id, audit) exists, and decided then |

Routes are under `/api/`. Every row is one method on one route, checked against the endpoint code on 2026-12-31, and every name starts `create_`, `update_`, `delete_` or `set_` (section 1).

**Not candidates for a tool:** post media upload and the attachment upload's renew call (a lapsed upload is requested again), every other read link, every photo byte, and the browser pipeline's resize and capture, the Pushover subscribe, unsubscribe and return routes (a browser flow through Pushover's own page), `PUT alerts/pushover-token` (writes a secret), the visit beacon and the client log (they serve the site's pages), `RolesApi` (the Entra sign-in extension), the local development media route, and anything that would return a token, a secret or a long-lived address. The only addresses a tool returns are the write-only upload address of `create_attachment` (section 9) and the one short-lived read address of `get_attachment_download`. `POST alerts/check-subscribers` (Owner) changes nothing: it asks Pushover whether each stored key is valid, so it is a candidate for a read tool, `check_alert_subscribers`, not a write.

**Rules for every write tool, whatever the row**
- It forwards to the one API call as the caller. The API's role check and limits decide, and the gate hides the tool below that role. **It passes the API's whole request and hides nothing the API allows** (Navin, 2027-01-01); only a secret or a route that does not exist keeps something out.
- Every `delete_` and `remove_` tool is exposure 5 (Navin, 2026-12-31). It takes no `confirm` argument (Navin, 2027-01-02: not needed); its description tells the assistant to name what it will remove and confirm with the person first.
- It is a separate tool from any read, named `create_`, `update_`, `delete_` or `set_` (section 1).
- It declares itself a write in the tool's own description (not read-only; destructive where it deletes), so the client asks the person to approve each call.
- **No idempotency key is built** (Navin, 2026-12-31): the API has no client-supplied id, so repeating a `create_*` call or `update_spare_stock` repeats the write, and each tool's description says so. If the API gains one, the tools pass it through in the same change.
- Every call is audited twice: `mcp.tool-call` from the gate and the API's own audit entry for the change.
- A role test that every role below the API's role cannot see or call it, and a test that a refused call changes nothing (no retry test: there is no key).
- A row leaves this list, with its row number kept in the sentence that built it, only when it is built, deployed and tried (as the read tools were).

## 9. The write tools (built)

Fifteen tools, rows 1 to 15 of section 8, built 2026-12-31 and **not yet deployed or tried**. Each is **one API route**: the tool builds the API's own request record from its arguments and calls the method the route's endpoint calls, as the caller (`McpToolCalls.AsCallerAsync`), and returns the API's record as JSON text or its refusal as a tool error ([section 2](#2-the-tools)). A tool holds no rule, limit, validation, role decision or audit entry of its own. The API's role check, limits, validation and audit entry apply; the gate hides the tool below the route's role and audits `mcp.tool-call`, so each write is audited twice (the gate's line and the API's).

Every tool description starts "WRITES" and says what it changes; every tool is not read-only and not destructive (nothing here deletes). `vesselId` is optional and defaults to `nasha` on every tool that has it. Updates are full replacements as on the site: send every field.

| Tool | Forwards to (route) | Lowest role | Arguments (required first) | Idempotent hint |
|---|---|---|---|---|
| `create_note` | `LogbookApi.CreateNoteAsync` (`POST .../projects/{projectId}/notes`) | Editor | `projectId`, `text`; `cost`, `spentOn`, `filesFollow`, `vesselId` | no |
| `create_task` | `LogbookApi.CreateTaskAsync` (`POST .../projects/{projectId}/tasks`) | Editor | `projectId`, `name`, `status`; `dueDate`, `assignedTo`, `notes`, `vesselId` | no |
| `create_project` | `LogbookApi.CreateProjectAsync` (`POST vessels/{v}/projects`) | Editor | `title`, `category`, `priority`, `status`; `description`, `blockedReason`, `startDate`, `completedDate`, `dueDate`, `money`, `assignedTo`, `kind`, `maintenance`, `vesselId` | no |
| `update_task` | `LogbookApi.UpdateTaskAsync` (`PUT .../tasks/{taskId}`) | Editor | `projectId`, `taskId`, `name`, `status`, `ifMatch`; `dueDate`, `assignedTo`, `notes`, `vesselId` | yes |
| `update_note` | `LogbookApi.UpdateNoteAsync` (`PUT .../notes/{noteId}`) | Editor | `projectId`, `noteId`, `text`, `ifMatch`; `cost`, `spentOn`, `vesselId` | yes |
| `update_project` | `LogbookApi.UpdateProjectAsync` (`PUT vessels/{v}/projects/{projectId}`) | Editor | `projectId`, `title`, `category`, `priority`, `status`, `ifMatch`; the optional fields of `create_project` | yes |
| `create_spare` | `InventoryApi.CreateAsync` (`POST vessels/{v}/inventory`) | Editor | `name`, `category`, `onHand`, `minimum`; `location`, `partNumber`, `fits`, `notes`, `critical`, `toBuy`, `kind` (Spare, Tool or Equipment), `paid`, `purchasedAt` (a Tool or Equipment only; Money area), `vesselId` | no |
| `update_spare` | `InventoryApi.UpdateAsync` (`PUT .../inventory/{spareId}`) | Editor | `spareId`, `name`, `category`, `minimum`; `location`, `partNumber`, `fits`, `notes`, `critical`, `kind`, `paid`, `purchasedAt` (omitted keeps the stored value), `clearPrice` (true removes both), `vesselId` | yes |
| `update_spare_stock` | `InventoryApi.UseAsync` (`POST .../inventory/{spareId}/use`) | Editor | `spareId`; `delta`, `toBuy`, `vesselId` | no |
| `create_reading` | `ReadingsApi.AddReadingAsync` (`POST .../readings/series/{seriesId}/readings`) | Editor | `seriesId`, `value`, `at`; `acceptLower`, `vesselId` | no |
| `update_latest_reading` | `ReadingsApi.CorrectLatestAsync` (`PUT .../series/{seriesId}/latest`) | Editor | `seriesId`, `value`; `vesselId` | yes |
| `update_reading_series` | `ReadingsApi.SaveSeriesAsync` (`PUT .../readings/series/{seriesId}`) | Owner (the API's `ManageSeries`) | `seriesId`, `name`, `unit`; `feed`, `kind`, `category`, `audience`, `vesselId` | yes |
| `set_process_failure_acknowledged` | `ProcessApi.AcknowledgeFailureAsync` (`POST tracking/process/failure/acknowledge`) | Owner | `at` | yes |
| `set_stay_kind` | `StayKindApi.SetAsync` (`PUT tracking/stays/{segmentId}/kind`) | Owner | `segmentId`, `kind` | yes |
| `set_leg_end` | `OwnerEndApi.SetAsync` (`PUT tracking/passages/{segmentId}/owner-end`) | Owner | `segmentId`, `ended` | yes |

- **Arguments are the route's request record, flat.** Enums are their names (`ProjectStatus`, `ProjectPriority`, `ProjectTaskStatus`, `StayKind`, `SeriesKind`, `SeriesCategory`); `money`, `maintenance` and `feed` are the API's own nested records (`ProjectMoney`, `MaintenanceRequest`, `FeedRequest`). `ifMatch` is the etag the caller read (`get_project` gives a project's and its tasks', `list_project_notes` a note's): the route's `If-Match` header is the `IfMatch` field of the API's command, and the API refuses a stale or empty one.
- **Money** on `create_project`, `update_project`, `create_note` and `update_note` keeps the API's rule: the tool passes `money`, `cost` and `spentOn` through and the API refuses a caller who may not edit the Money area.
- **No idempotency key** (Navin, 2026-12-31): the API has no client-supplied id, so the tools take none; repeating a `create_*` call, `create_reading` or `update_spare_stock` repeats the write, and the description says so. The other updates are marked idempotent (the same replacement; an update carrying an etag is refused the second time).
- **`update_reading_series` takes `audience`** (2027-01-01): the API's `SeriesRequest` audience, passed as given; left out, the series keeps its own (a new one starts as Crew). Was: no `audience` argument.
- **Files on a note.** `create_note` takes `filesFollow` (true says attachments come next, so the text may be blank); the note itself carries no attachments, so files, photos and links go through `create_attachment` below, after the note exists.
- **What the fifteen do not do** ([features](../../features.md#ai-assistant-connector)): none sends a boat command, turns off or weakens a safety alarm or changes who receives alerts; those tools are not built. `set_stay_kind` and `set_leg_end` change a Stay's kind and close or reopen a Leg through the API's own Owner-only code; `set_leg_end` on a Stay, or any of the three tracking writes while a processing run holds the run lock, is the API's refusal. `OwnerEndApi` and `StayKindApi` audit only after the store accepted the change, so a refused `set_leg_end` or `set_stay_kind` leaves no audit line.

### Photo and PDF upload (write tools built 2027-01-01 and 2027-01-02, not yet deployed or tried)

| Tool | Forwards to (route) | Lowest role | Arguments | Idempotent hint |
|---|---|---|---|---|
| `create_attachment` | `LogbookApi.RequestUploadAsync` (`POST .../notes/{noteId}/attachments`) | Editor, exposure 1 Low | `kind` (Photo, Document or Link), the owner: `projectId` + `noteId` (a note) or `spareId` (an item; forwards to `InventoryMediaApi.RequestUploadAsync`), exactly one. For a file: `fileName`, `contentType`, `sizeBytes`, `isMoney` (required for a file), `caption`, `capture`. For a link: `url`, `title`, and no file field. `vesselId` | no |
| `complete_attachment_upload` | `LogbookApi.CompleteUploadAsync` (`POST .../attachments/{attachmentId}/complete`), files only | Editor, exposure 1 Low | `attachmentId`, the owner (`projectId` + `noteId`, or `spareId` for `InventoryMediaApi.CompleteUploadAsync`); `vesselId` | yes |

- **The flow:** for a file the first tool stores a Pending attachment and returns it with the API's upload grant (`url`, `method`, `headers`, `expiresAt`): a short-lived address that **writes ONE file and cannot read**. The assistant PUTs the file itself (for example `curl -T`), then calls the second tool, which checks the size and the file's first bytes; a file that does not match is deleted and refused, otherwise the attachment is Ready. Files never pass through the tool or the chat. For a link `create_attachment` stores it Ready at once and returns the new attachment (`upload` null) with the note's etag; there is nothing to complete.
- **Rule change (Navin, 2027-01-01):** a tool may return this write-only upload address and, for `get_attachment_download`, one short-lived read address for one file; those are the only kinds of address a tool returns. Storage keys, secrets, the Pushover token and any long-lived address stay out of every tool. Was: no tool returned an address.
- **Arguments are the route's record** (2027-01-01, Navin): `isMoney` is **required on every call that adds a file, no default** (Navin, 2027-01-01: the API's `UploadAttachmentRequest.IsMoney` is required, and a forgotten flag would silently put an invoice in the Logbook area): true for receipts, invoices and quotes (Money area; only a Money editor may, else the API's 400), false for everything else (Logbook area, readable by everyone who can read the logbook); there is no tool to change the flag on a stored file; `capture` (`capturedAt` UTC, `latitude`, `longitude`; both coordinates or neither) is the API's `AttachmentCapture`, accepted from Owner and Editor and shown to no one below Editor. Nothing is stripped, read from the file, shrunk or re-encoded by the server: photos must be JPEG or WebP under the server's photo limit, PDFs only for documents, one file at a time per note, so the caller shrinks first (for example `sips -Z 2048` on a Mac). No video file: a YouTube address goes in as a link (`kind` Link; the server recognises it). The API's limits and errors apply unchanged. Was: the tool never passed `isMoney` (always false) or `capture`; then `isMoney` optional, default false.
- **Not included:** `RenewUploadAsync` (request the upload again); no idempotency key (repeating the first call adds another Pending file; Pending files that are never completed are cleaned as the browser's are).
- **`update_attachment`** (row 26, built 2027-01-02, not yet deployed or tried): Editor, not destructive, idempotent; `attachmentId`, the owner (`projectId` + `noteId`, or `spareId`), exactly one, and exactly one of `caption` (a file or photo) or `title` (a link), plus `vesselId`. An empty text clears it. It forwards to `LogbookApi.UpdateAttachmentAsync` or `InventoryMediaApi.UpdateAttachmentAsync` and returns the API's note or item; a file given `title`, or a link given `caption`, is the API's 400, and the audit is the route's (`note.attachment.update` or `inventory.attachment.update`, once). Tests: `McpAttachmentUpdateFacts` (a note link's title and a note photo's caption, an item file's caption and a link's title, both or no owner refused, neither or both texts refused, the wrong field for the kind refused with nothing changed, an unknown id, below Editor hidden, audited once per call) and the role and annotation lists in `McpWriteToolFacts` and `McpToolGateFacts`.
- **`delete_attachment`** (row 21, built 2027-01-02, not yet deployed or tried): Editor, destructive, idempotent; `attachmentId` and the owner (`projectId` + `noteId`, or `spareId`), exactly one, `vesselId`. It forwards to `LogbookApi.DeleteAttachmentAsync` or `InventoryMediaApi.DeleteAttachmentAsync` and returns the API's note or item; neither route takes an ETag. The removal is permanent; the description says so and asks the assistant to confirm with the person first. It removes a file, photo or link by its id (a link has no blob). A Money receipt the caller may not read is the API's not found. Tests: `McpAttachmentDeleteFacts` (a note file, an item file, both or no owner refused, below Editor hidden and refused by the API, an unknown id, a Pending item file). A Money receipt hidden from an Editor cannot be reached with real roles: every role that sees the tool may read Money.
- **Tests:** `McpAttachmentToolFacts` and `McpAttachmentDeleteFacts` (a link added to a note and to an item is Ready with no upload and deleted by id; the API holds what the tool says; `isMoney` from an Editor is a Money file Crew cannot see, from below Editor refused; `capture` kept for Editor and Owner and never shown to Crew, an invalid capture is the API's error; the whole flow on the local media store to Ready; a PDF sent as a photo is deleted at complete; wrong content type, size over the limit, a wrong kind, an unknown note and an unknown attachment are the API's errors and store nothing; the address cannot read; no tool reads an attachment or returns a read address). Below Editor the tools are hidden (`McpWriteToolFacts`, `McpToolGateFacts`).
