# Logbook API

> Feature: [Projects, tasks and notes](../../features.md#projects-tasks-and-notes), [Logbook dashboard and search](../../features.md#logbook-dashboard-and-search).
> Last updated: 2027-01-02 (a note response carries no author flag; earlier: Local media files are rows of the SQLite file; earlier: a caption or a link's title is changed from the site's Edit control or the assistant's `update_attachment`, both through the PUT below; attachment routes: a link is added with the same POST as a file, read, retitled and removed by id; a note's PUT never touches attachments). Earlier: 2027-01-01 (the money card gains a Completed section and a grand total: the `completed*` money fields, section 8; a project saved as Complete with no completed date gets the save time, section 4; creating or editing a note or a task moves the project's `updatedAt`, section 5; earlier: 2026-12-31, the default categories gain Appliance and Tender; earlier: the end-of-Leg route in the tracking routes; earlier: a signed-in caller without the role gets 404 on every logbook route, not 403, section 3). Earlier: 2026-12-30 (the money tile counts budgeted projects only, with spentWithoutBudget apart; docs review: the site's address `www.svnasha.com`, closed item numbers removed, links and statuses corrected). Earlier: 2026-12-21 (the role order Public, Crew, Lookout, Editor, Owner; the project kind `Maintenance`: routes, lists, search and dashboard take a `kind`; a job's meter is a Readings counter; see [maintenance](maintenance.md)). Earlier: 2026-12-21 (the ship's log is dropped), 2026-12-19. Split out of `architecture.md` section 8 on 2026-12-15; the people part is in [people](../people/people.md) and the note attachments are in [photos-and-attachments](photos-and-attachments.md).

## 1. Overview and code

The contract for project tracking slice 1, with project notes as a dated log.

Code:

- Records in `Libs/NashaLib/Logbook/Domain/`.
- The store interface in `Libs/NashaLib/Logbook/Storage/` (implementations in its `Cosmos/`, `Sqlite/` and `InMemory/` folders).
- The audit interface in `Libs/NashaLib/Common/Audit/`.
- Requests, responses and routes in `Libs/NashaApi/Logbook/LogbookContracts.cs`.
- Operations in `Libs/NashaApi/Logbook/LogbookApi*.cs` (one partial class: shared helpers in `LogbookApi.cs`, then `.Dashboard`, `.Projects`, `.Tasks`, `.Notes`, `.Media`) with the pure rules in `Libs/NashaLib/Logbook/Domain/LogbookRules.cs` and `LogbookPeople.cs`.
- People from `Libs/NashaLib/People/Storage/IPeopleDirectory.cs`.
- The NashaWeb mapping in `Apps/NashaWeb/Apis/Logbook/LogbookEndpoints.cs`.
- One Functions trigger per route in `Webs/NashaFn/Apis/Http/Logbook/` (named as the NashaWeb endpoints, `GetLogbookSettings` to `DeleteProjectNote`, sharing `LogbookHttp.cs`).

Tests: `Tests/NashaLib.Tests/Logbook/` and `Hosts/`, including:

- a role matrix over every operation, caller and vessel with literal expectations (`Logbook/LogbookApiRoleFacts.cs`);
- every trigger called with a `DefaultHttpContext` (`Hosts/LogbookFnTriggerFacts.cs`).

## 2. Routes

**Routes** (all under `/api`, all `Cache-Control: no-store`):

| Method | Route | Who | Returns |
|---|---|---|---|
| GET | `vessels/{vesselId}/logbook/settings` | Logbook readers | categories, assignees, `currentAssignee` (the caller as an assignee, or null), the status and priority lists, `canEdit` / `canSeeMoney` for drawing the page, `boatTimeZone`, and `media` (`maxPhotoBytes`, `maxPdfBytes`, `photoLongEdgePx`: the three `Nasha:Media` settings the attach form shrinks and checks against) |
| GET | `vessels/{vesselId}/logbook/dashboard?kind=` | Logbook readers | The dashboard as prototype D draws it (for the `kind`, `Project` by default or `Maintenance`; for jobs the Overdue panel counts overdue jobs, [maintenance](maintenance.md#6-the-due-rules)): a count (from a `COUNT` query) and the first projects for each panel, `overdueTaskCount`, the recently updated list, and `money` totals for Money readers |
| GET | `vessels/{vesselId}/logbook/search?q=&kind=` | Logbook readers | Search (of the `kind`; jobs are ordered by the date done, newest first): every project whose projects, tasks and notes hold all the words of `q` ([Search](#7-search)): `results` (each the projects list's item plus `matchedIn`), `total` and `truncated`; `no-store`; 400 for an empty or too long query, 429 when repeated too fast |
| GET | `public-files/token?container=&folder=` (not under `vessels/`) | anyone, signed in or not (the public pages need it) | `{ baseUrl, token, expiresAt, files, selected }`, `no-store` (see the route notes below) |
| GET | `tracking/segments?from=&until=&cursor=` (optional `vessel`) | Crew, Lookout, Editor, Owner | Legs and Stays overlapping the range, or with no range the whole log newest first, 40 at a time by `cursor` (the Where we are page), with metrics (nm, knots) and each Leg's simplified GeoJSON track; private, exact positions, never anonymous. See [GPS fix serving §3](../tracking/gps-fix-serving.md#3-the-crew-segments-api), [GPS fix serving §3](../tracking/gps-fix-serving.md#3-the-crew-segments-api) |
| GET | `tracking/latest` (optional `vessel`) | Crew, Lookout, Editor, Owner | The newest valid GPS fix (time and position) for the Where we are Live card; 404 when none; exact position. See [map component](../site/where-we-are.md#latest-gps-fix-crew-lookout-editor-owner) |
| GET | `timelapse/years`, `timelapse/years/{year}` | Anyone; the role picks the source | The years (newest first) and one consolidated `MultiLineString` for a calendar year in the boat's zone: Crew, Lookout, Editor, Owner get the stored Legs, everyone else the public passages; no Stays; never HTTP-cached. See [timelapse](../tracking/timelapse.md). |
| GET | `public/passages` | Anonymous | The public passages as GeoJSON lines plus `stays` (the Stays that passed the same rules, [GPS fix privacy §7](../tracking/gps-fix-privacy.md#7-stays-in-the-public-answer)) plus `privacyRulesOff` (true only while the delay is 0), computed at request time through one narrow source; success-only public cache. Rules and caches: [GPS fix privacy §4](../tracking/gps-fix-privacy.md#4-the-public-source-one-door-and-its-inputs); shape: [GPS fix serving §5](../tracking/gps-fix-serving.md#5-the-anonymous-passages-endpoint) |
| GET | `public/site` | Anonymous | The public site values: one fixed record of the settings that publish and are wired (today `generalPlans` and `cruisingRegion`, with the computed `region`) plus a `version` hash; fails closed, success-only public cache. Never a view of `settings`. [Public site values](../site/public-site-values.md) |
| GET | `stats/lifetime` | anyone, signed in or not | The six public lifetime counters, `since` and per-counter `sources`, read from one stored derived record (see the route notes below) |
| GET | `settings` (not under `vessels/`) | Editor, Owner (each row by its own read role) | The categories and every setting the caller may read, with effective value, default, per-setting ETag and the catalog fields; `no-store`. [Settings guide](../settings/settings.md) |
| GET | `settings/{key}` | as above | One setting |
| PUT | `settings/{key}` | Owner | Body `{value, confirm}`, header `If-Match`; 412 carries `current`. Refused for read-only, "Coming soon" and Entra rows |
| DELETE | `settings/{key}?confirm=` | Owner | Reset to default (`If-Match`) |
| GET | `settings/changes` | Editor, Owner | The last 20 changes, for the settings Home. In NashaFn the `settings/{key}` functions use `SettingsFnRoutes.One`, which leaves `changes` and `people` out: the Functions host answers with the first matching route, not the most specific |
| PUT | `tracking/stays/{segmentId}/kind` | Owner | Body `{kind}` (Anchor, Mooring or Marina): sets the Stay's kind and its source to Owner; the role is checked before the body is read, the body is capped; an id that is a Leg or unknown 404; audited by field name; asks for a processing run so the night counters follow; `no-store`. [GPS fix privacy §7](../tracking/gps-fix-privacy.md#7-stays-in-the-public-answer) |
| PUT | `tracking/passages/{segmentId}/owner-end` | Owner | Body `{ended}`: ends the newest open Leg where it is (a run then makes the Laid up Stay) or takes the mark back; the role is checked before the body is read (a signed-in role below Owner is told 404), the body is capped; a Leg that is not the newest or already closed is refused (400); audited by field name; Busy 409 while a run holds the lock |
| POST | `tracking/process` | Owner | Body `{reprocess, confirm, confirmHidden}`: queues the work and answers **202** `{status: "queued", message, reprocess}` at once, running nothing; a reprocess needs `confirm` (else 400) and `confirmHidden` when it would lose Owner choices (else 400); nothing is queued on a refusal; a press while a run is live still queues (never 409); `no-store`. [GPS fix processing](../tracking/gps-fix-processing.md) |
| POST | `tracking/process/failure/acknowledge` | Owner | Body `{at}`: clears the aborted-Reprocess failure the card showed (only the one with that time); 204; role before body; `no-store` |
| GET | `tracking/process/last` | Owner | The last run's summary, whether a run is going (`running`), a message is queued (`requested`), a Reprocess is queued or running (`reprocessRequested`), an aborted Reprocess's `reprocessFailure`, the late GPS fix count and the delay in words; the card polls it; `no-store` |
| POST | `alerts/test` | Owner | Body `{confirm: true}` (the role is checked before the body is read; the body is capped): sends the test alarm to everyone on the alert list and answers the running test; no confirm 400; one already running 409; inside the cool-down 429; nobody with a working Pushover subscription 400. [Alarm delivery](../notify/alarm-delivery.md) |
| GET | `alerts/test` | Owner | The running test (advanced first, reading Pushover's receipts) or the last one, and older results: names, states, times and words only, never a key, an email or a receipt; `no-store` |
| GET | `settings/people` | Editor, Owner | Query `role`, `q`, `take` (1 to 50), `after`: the counts for every role and a page of names (no email, id or time) for the settings page's people list; `no-store`. [Admin settings guide, people list](../settings/settings.md#the-people-list-summary-groups-search-paging) |
| GET | `vessels/{vesselId}/projects` | Logbook readers | `?kind=` (`Project` by default, or `Maintenance`) and `?series=` (one maintenance series) narrow every read below ([maintenance](maintenance.md#5-the-api)); a bad `kind` or `series` is a 400. `?view=` returns **one pane**: a page of the view's projects (each with its task summaries and its note, photo and document counts), the view's accurate `total` and a `nextCursor`; `?view=&cursor=&limit=` loads more. Without `view` it returns the five exclusive **sections** (below), or one with `?section=` |
| POST | `vessels/{vesselId}/projects` | Editor, Owner | the created project; the body may carry `kind` (create only) and `maintenance` |
| GET | `vessels/{vesselId}/projects/{projectId}` | Logbook readers | the project, its tasks, its newest notes (`latestNotes`) and `notesTotal` |
| PUT | `vessels/{vesselId}/projects/{projectId}` | Editor, Owner; `If-Match` required | the updated project; a change of `kind` is a 400, and a maintenance job moved from open to Complete or Cancelled creates its next job in the same write ([maintenance](maintenance.md#5-the-api)) |
| DELETE | `vessels/{vesselId}/projects/{projectId}` | Editor, Owner; `If-Match` required | 204; its tasks and notes go with it |
| POST | `vessels/{vesselId}/projects/{projectId}/tasks` | Editor, Owner | the created task |
| PUT | `vessels/{vesselId}/projects/{projectId}/tasks/{taskId}` | Editor, Owner; `If-Match` required | the updated task |
| DELETE | `vessels/{vesselId}/projects/{projectId}/tasks/{taskId}` | Editor, Owner; `If-Match` required | 204 |
| GET | `vessels/{vesselId}/projects/{projectId}/notes` | Logbook readers | every note of the project, newest first |
| POST | `vessels/{vesselId}/projects/{projectId}/notes` | Editor, Owner | the created note |
| PUT | `vessels/{vesselId}/projects/{projectId}/notes/{noteId}` | Editor, Owner; `If-Match` required | the note with its new text |
| DELETE | `vessels/{vesselId}/projects/{projectId}/notes/{noteId}` | Editor, Owner; `If-Match` required | 204 |
| POST | `vessels/{vesselId}/projects/{projectId}/notes/{noteId}/attachments` | Editor, Owner | adds one attachment (`kind`): a file asks for an upload slot, the new `Pending` attachment with a write-only upload link (`upload`: `url`, `method`, `headers`, `expiresAt`, `blockUpload`, `blockSizeBytes`); a link (`kind` Link, `url`, optional `title`, no file field) is `Ready` at once and `upload` is null; either way with the note's new `noteEtag` |
| POST | `.../attachments/{attachmentId}/upload` | Editor, Owner | a fresh upload link for a file still `Pending` (409 once it is Ready) |
| POST | `.../attachments/{attachmentId}/complete` | Editor, Owner | checks the uploaded file and returns the note with the attachment `Ready` (400 and the file and attachment removed when the size or magic number is wrong; 400 and nothing removed when nothing was uploaded yet) |
| GET | `.../attachments/{attachmentId}` | Logbook readers (a receipt: Money readers) | `{ url, expiresAt }`: a read-only address to one `Ready` file; for a link its own address and a null `expiresAt`; 404 for a Pending file or a receipt the caller can't read |
| PUT | `.../attachments/{attachmentId}` | Editor, Owner | the note with a file's `caption` or a link's `title` changed (`UpdateAttachmentRequest`; null leaves it, empty clears it). The site's Edit control on each attachment and the assistant's `update_attachment` call this route; a file takes `caption` and a link `title`, the other is a 400 |
| DELETE | `.../attachments/{attachmentId}` | Editor, Owner | the note without that file or link (a file's blob is deleted too; a link has none) |
| POST | `client-log` (not under `vessels/`) | any signed-in site role (Owner, Editor, Crew, Lookout); not Guest | 204, 400, 401, 403 or 429: one failure the browser saw, as a fixed-shape record (see the route notes below) |

**Route notes** for the rows above that say "see the route notes below":

- `public-files/token`:
  - It returns a container-scoped read-only user-delegation SAS for an allowlisted private container (`basemap`, `site`), the file names of the folder asked for and the container's choices (`selected`); 404 for any other container, 400 for a folder that breaks the rule, 429 when one address asks too often (best effort, per instance).
  - Everything about it: [public files](../site/public-files.md) and [server side](../site/public-files-api.md); the basemap's choices and what it protects: [basemap guide](../mapping/basemap-and-places.md#in-azure-production).
- `stats/lifetime`:
  - All zeros (pending) before the first run; no positions or times finer than the start date.
  - The query string, the rate limit ([rate limiting](../common/rate-limiting.md)), the cache and the delay check are in [GPS fix serving §6](../tracking/gps-fix-serving.md#6-the-lifetime-stats-endpoint); definitions in [GPS fix processing §7](../tracking/gps-fix-processing.md#7-step-2-the-lifetime-stats).
- `client-log`:
  - The record is `ClientLogRequest`: an allow-listed event and step, bounded numbers, short tokens, the page path without query.
  - Body at most `ClientLogApi.MaxRequestBytes`.
  - Logged as one `ClientEvent` line and nothing else is stored or returned.

## 3. Rules every operation follows

**Rules every operation follows:**
- **Vessel first:** an unknown `vesselId` is 404; `sim` needs Editor (`Vessels.ReadRole`), so Crew never see simulator data.
- **Then the area** (§4): reading needs the Logbook area (Crew, Lookout, Editor, Owner), writing needs Editor.
  - **Money** (`money.budget` and `money.spent`, and every note's `cost`) is returned only to callers who may read the Money area (Editor, Owner): for anyone else `money` is `null`, whatever is stored.
  - A request carrying money from someone who can't edit the Money area is refused (400), not silently dropped, and such a caller's update keeps the stored money.
  - With today's area table everyone who may write the logbook may also edit Money, so this check is defence in depth (`LogbookRules.CheckMoneyEdit`, tested directly); it starts to matter if the table changes.
  - A `PUT` from an Editor replaces the money as sent, so `money: null` clears it.
- **Optimistic concurrency:** every response carries the record's `etag`.
  - `PUT` and `DELETE` must send it back as `If-Match`; if the record changed meanwhile the answer is **412** and nothing changes.
  - The site reloads and lets the person redo their edit.
  - A missing or blank `If-Match`, or `*` (which would match any version), is a 400.
  - A stale `If-Match` is a 412 even when the body is also invalid, so reloading comes first.
- **Errors** are RFC 9457 problem details (`Libs/NashaApi/Common/Http/ApiProblems.cs`), the same from NashaWeb and NashaFn:
  - validation 400
  - not signed in 401
  - signed in without the role 404 on the logbook routes (never 403, as for the inventory); 403 elsewhere
  - not found 404
  - changed since read 412
  - boat offline 503
- **A 401 means only that no valid principal arrived**: a missing, malformed, duplicated, oversized or unknown-provider `x-ms-client-principal` is anonymous (`ClientPrincipalHeader.Parse`), so it gets 401; a valid principal without the role gets 404 on the logbook routes (403 on routes that do not hide themselves), never 401.
- **Every 400 from `LogbookApi` is ASP.NET Core's `HttpValidationProblemDetails`**: RFC 9457 with an `errors` map from field name to messages (`Error.FieldErrors`), and `detail` repeats the first message.
  - Field names are the request's wire names:
    - `title`, `category`, `blockedReason`, `dueDate`
    - `money.budget`, `money.currency`
    - a note's `cost`
    - `money` for refused money
    - a task's `name`, `notes` and `assignedTo`
    - a note's `text`, `attachments` and `attachments[n]`
    - `If-Match` for the header
  - Every bad field is reported, not just the first.
  - A 400 with no field to blame (a missing body) has an empty `errors`.
  - NashaWeb's own binding failures (malformed JSON, a missing `If-Match` header) are the framework's plain 400 and carry no `errors`.
- **The order of checks** is: vessel (404), roles (401, or 404 when signed in), then the request (400, 413 or 415), then the record (404/412).
  - Both hosts check the vessel and roles before reading the body (`LogbookApi.CheckAccess`): NashaFn's write triggers call it first, and NashaWeb runs it as middleware (`UseLogbookAccess` in `LogbookEndpoints.cs`) on the logbook route templates, before model binding.
  - So a refused caller gets 401 (signed out) or 404 (signed in) whatever their body or `If-Match`, and their body is never read.
  - An id that isn't a `LogbookIds.NewId()` value (32 hex digits) is a 404 without reaching the store.
  - A missing or malformed JSON body is a 400 from both hosts, except that NashaWeb answers 415 to a body that isn't JSON at all (NashaFn: 400).
  - A body over the request cap is a 413: NashaFn stops reading at the cap, and NashaWeb sets it as the endpoints' `RequestSizeLimit`, which Kestrel enforces.
- **Every `/api` answer carries `X-Trace-Id`** (`TraceReference`, set as the response starts by NashaFn's `ApiTimingMiddleware` and NashaWeb's `UseApiNoStore`).
  - Every refused or failed call logs one `ApiOutcome` line with the status, error kind, field names and the reason the caller was shown (`ApiProblems.ToProblemDetails` records it, `ApiTiming.Finish` logs it).
- **Every `/api` answer is `Cache-Control: no-store`**, binding failures included: NashaWeb sets it in middleware before routing reaches an endpoint (`UseApiNoStore` in `ApiEndpoints.cs`), and each NashaFn trigger sets it first.
- **Audit:** after every successful write, one `AuditEntry` (actor object id, vessel, action such as `project.update`, target, and the **names** of the fields that changed, never their values) is appended to `IAuditLog`.
  - `targetType` is `project`, `task` or `note` and `targetId` is that record's id.
  - Attachments audit as the note with the actions `note.attachment.add` (a file's upload slot was issued, or a link was added; fields `attachments` and, when given, `caption`, `capture` or `title`), `.renew`, `.ready`, `.update` (a caption or a link title changed) and `.remove` (a delete, a failed check, or `clean-pending`), naming fields only.
  - `changedFields` uses the API's field names (`title`, `status`, `blockedReason`, `money`, `assignedTo`, `text` and so on; money is the one name `money`):
    - a create lists the fields it set,
    - an update lists the fields whose values differ (empty if nothing did, and it is still audited),
    - and a delete lists none.
  - If the append fails, `LogbookApi` logs it at Error (action and target only) and rethrows, so the host answers 500: an edit that can't be audited never looks successful.
  - The write itself has already been stored and is not rolled back.
  - The append runs on its own timeout (the audit append timeout in the limits table), not the request's cancellation token, so a caller who disconnects after the write can't leave it unaudited.

## 4. Dates, blocked projects and categories

- **Dates:** every date is a `DateTimeOffset` (OpenAPI `format: date-time`, ISO on the wire), stored in UTC as epoch milliseconds, read as nothing else (the storage mapping converts both ways).
  - The API converts what it receives with `ToUniversalTime()`, and the site shows it in the **boat's** local time zone, which changes as she cruises, so a date reads the same for everyone.
  - `createdAt` is set by the server when the project is entered and never changes; `startDate`, `completedDate` and the optional `dueDate` are set by the editor.
  - `completedDate` and `dueDate` can't be before `startDate` when both are set, compared as instants.
  - `LogbookRules` refuses a stored date whose offset isn't zero, so a date can't skip the conversion.
  - **The boat's time zone** is `Nasha:Logbook:BoatTimeZone`, an IANA id (default `America/New_York`, since she is in Florida), validated at startup (`TimeZoneInfo.FindSystemTimeZoneById`, and a Windows id is refused) and sent as `boatTimeZone` in the (signed-in) settings response.
    - The leg and stay splitter takes the zone from the position (GeoTimeZone) and stores it on each segment; this setting is only its fallback when the lookup cannot answer.
  - It follows her position: the system sets it from the last valid GPS fix each process run handled, one lookup per run, written only when it changes ([admin settings](../settings/settings.md#the-boat-time-zone-follows-the-boat)). It is crew-only; public answers use UTC.
  - The server uses it too: a task is overdue only once its due day has passed on the boat's calendar (`BoatCalendar`).
- **Blocked:** a project with status `Blocked` must say why in `blockedReason` (waiting for parts, a rigger, the weather); any other status has none: a `blockedReason` of `""` is accepted and stored as `null`, anything else is a 400.
  Other optional text (`description`, a task's `notes` and `assignedTo`) is stored as `null` when sent empty.
- **Categories** come from `Nasha:Logbook:Categories` (`LogbookOptions`) and match exactly (case-sensitive).
  - The defaults, when nothing is configured, are Electrical, Plumbing, Rigging, Engines, Electronics, Hull, Interior, Safety, Housekeeping, Exterior, Appliance, Tender, Miscellaneous and Livability (`LogbookOptions.DefaultCategories`, placeholders for Navin to edit).
  - Money's `currency` is a three-letter upper-case ISO 4217 code (`USD` by default), and budget and cost can't be negative.

**Completed date default** (Navin, 2027-01-01): when a create or update saves a project as `Complete` with no `completedDate`, the server sets it to the save time (its clock, UTC; the site shows it in the boat's zone). A date the owner sends is kept and never overwritten by a later save; an update that keeps a project Complete with no date fills it, so an old one gets the time of that save. Leaving `Complete` is unchanged: the request's `completedDate` is stored as sent. One rule, `LogbookRules.WithDefaultCompletedDate`, used by both routes; maintenance jobs use the same routes, so it applies to them too (the site's job form already sends the day, so nothing is set twice). `LogbookRules.CompletedAt` still falls back to `updatedAt` for old data that has no date.

## 5. Project notes, what a project spent, note authors

- A maintenance job is a project like any other for its notes, costs and spent totals ([maintenance](maintenance.md#3-what-changes-in-the-records)); nothing here changes for it.
- **Project notes** are a log of dated entries, not one text field (`ProjectNote` in `Projects.cs`).
  - Each note has its text (blank is allowed when it has at least one attachment of any kind), `recordedAt` (set by the server when the note is created, UTC, never changed), its author and its attachments, and the log is shown newest first (`recordedAt`, then id, descending).
  - `PUT` changes the text and the cost (a null `cost` clears it); `recordedAt`, the author and the attachments, links included, are never touched by it and stay as stored, and `updatedAt` shows it was edited.
  - A note's optional `cost` (decimal, not negative, 400 on `cost`) is Money-area data: `null` in every response to a caller who can't read the Money area, a request carrying one from a caller who can't edit it is refused like other money (`CheckMoneyEdit`), and the audit entry names `cost` when it is set or changed.
  - **A note needs text or an attachment:** `LogbookRules.ValidateNote` refuses a note whose text is blank (whitespace counts as blank) and that has no attachment (a link, photo, PDF or `Pending` file all count), as a 400 on `text` ("A note needs some text or an attachment.").
  - Files are added after the note exists, so `ProjectNoteRequest.filesFollow: true` lets a create with blank text through; the note then has no attachment until the first add.
  - `DELETE` of a `Pending` file, a failed `complete`, and `NashaApp job run clean-pending` delete a text-less note whose last attachment goes that way, so no empty note is left; removing a `Ready` file or link, the last attachment, from a text-less note is a 400.
  - A task keeps a single short `notes` field.
- **What a project spent** is not stored: `money.spent` is the sum of all the project's notes' costs (a missing cost counts as nothing; `null` when no note has one, which the site shows as $0).
  - It is computed on read from the `NoteTallies` projection (`projectId`, `attachments`, `cost` of the shown projects' notes; `NoteTally.Cost`), so the list and the detail get it with no extra query, and the dashboard reads one such projection over the open and panel projects (Crew skip it).
  - The same projection serves Cosmos, SQLite and memory.
  - `ProjectMoney` stores only `budget` and `currency`; an old document's `money.actualCost` is ignored on read and dropped the next time the project is written, a client's `actualCost` or `spent` in a request is ignored, and `NashaApp logbook carry-over-costs` ([logbook maintenance guide](../../guides/logbook-maintenance.md)) turns existing ones into notes.
- **Note authors:** the note stores the author's object id (`stamp.createdBy`) and whether they wrote it as Owner or Editor (`authorRole`).
  - Responses carry `authorName`: the author's display name from the people list, by object id (compared as object ids, so case and GUID format don't matter); once the list no longer has them, "Owner" or "Editor" from `authorRole`.
  - `authorRole` is Owner for a caller with the Owner role, else Editor.
  - The object id is never sent.
  - A note keeps its author's name whether or not their account is disabled; the response has no flag for it.

**A note or task write moves the project up** (Navin, 2027-01-01). Creating or editing a note or a task sets the project's `stamp.updatedAt` to that write's time, so the project rises in `RecentlyUpdated` and in the list ordered by the Updated column (a maintenance job the same way). Was: only a project edit moved it, so an assistant's new notes left the project where it was.
- **Not counted:** deleting a note or task, a finished attachment upload, and anything the server writes through the store itself (a reading-driven due date, the next job of a repeating series). There is no separate "last activity" field.
- **How:** after the note or task is saved, `LogbookApi.BumpProjectAsync` (`Libs/NashaApi/Logbook/LogbookApi.ProjectBump.cs`) reads the project and replaces it with the later `updatedAt`, under the project's ETag, reading again on a 412 (three tries). It never moves `updatedAt` backwards, leaves `updatedBy` alone (no one is shown it for a project), adds no audit entry (the note's or task's entry is the record) and changes no visibility. Cost: one extra read and one small write per note or task write.
- **If the bump fails** the note or task stays written and is returned as a success; the failure is logged as a warning and the project simply does not move up.
- **ETags:** the bump changes the project's ETag. A project edit or delete that carries an ETag read before someone else's note or task write gets 412 and reloads, as for any concurrent change; the site reloads after its own writes.
- A Complete project with no `completedDate` counts its completion from `updatedAt` ([section 8](#8-dashboard)), so a note on it moves that date; projects normally carry `completedDate`.

## 6. Project statuses, lists, views and paging

- **Kinds.** A project has a `kind`, `Project` (the default, and what a document without one is read as) or `Maintenance` ([maintenance](maintenance.md)). Every store query takes it from `ProjectFilter.Kind`, so a job is in no project view, panel, count, total, search or money total, and a project is in no maintenance one (`LogbookStoreContract`, the leak test both ways). `ListProjectsAsync(vesselId)` with no filter is the one read of every kind; the pages never use it. A job with open tasks past their due date is not in the project Overdue count: the overdue tasks are read for every kind and the project ones kept.
- **Project statuses:** `Planned`, `Active`, `Blocked`, `Complete`, `Cancelled`, stored and sent as names (the enum's numbers are never stored; 3, the retired `Testing`, is left unused).
  - `Active` was `InProgress` and `Testing` was retired: testing is a task, and the project's creator completes it when the testing task is done.
  - The compatibility window is gone: the stores read a stored status strictly, so a document still holding `InProgress`, `Testing` or any unknown name fails loudly on read, and a status filter matches exactly the names it lists.
  - The API accepts only the five names (`status` or `view=InProgress|Testing` is a 400).
  - Run `NashaApp logbook verify` (check 1 reports retired and unknown names) and, for a local database or a restore that predates the rename, `NashaApp logbook migrate-statuses` ([logbook maintenance guide](../../guides/logbook-maintenance.md)), which rewrites the raw documents.
- **The project list in sections (the site uses the views below).**
  - `GET projects` without `view` still returns five sections, and `?section=` pages one.
  - Every project is in exactly one, so the page never shows one twice and the totals add up to the project count.
  - `ProjectSections` (`Libs/NashaLib/Logbook/Domain/ProjectSections.cs`) owns the rules and the response lists them in this order:

| Section | Holds | Order inside it | First response |
|---|---|---|---|
| `Blocked` | status Blocked, any priority | latest update | all of it |
| `Active` | status Active | latest update | all of it |
| `HighPriority` | Planned and High (the other open High projects are already in Blocked or Active) | latest update | all of it |
| `Planned` | Planned, not High | priority (High, Normal, Low), then latest update | the first page |
| `Completed` | Complete **and Cancelled** | completion date (`completedDate`, else the last update), newest first | the first page |

  The id breaks every tie, so no two projects have the same place.
  "All of it" is capped at `OpenSectionLimit`; past that a section gets a cursor like the others.

  Each item (`ProjectListItemResponse`) carries:

  - the project (money redacted as everywhere),
  - its task summaries (`id`, `name`, `status`, `assignedTo`, `dueDate`; at most the list task limit, with `tasksTotal`),
  - `noteCount`,
  - and the photo and document counts over the `Ready` attachments the caller may see (a receipt isn't counted for Crew, a Pending upload isn't counted).

  A response is `{ sections: [{ section, items, total, nextCursor }] }`; with `?section=` it holds that section only.
- **The single-pane views.** The landing page shows one list, so `?view=` names the set a count tile picks (or the default `Open`; the site no longer uses `All`, which stays in the API; the `InProgress` and `Testing` views are gone, so those names are a 400).
  - A view is a **filter**: unlike the sections, a project can be in several (a Blocked High project is in Blocked and High priority, as the approved tile was).
  - `ProjectViews` (`Libs/NashaLib/Logbook/Domain/ProjectViews.cs`) owns the filter and order of each; the tile views use the dashboard panels' filters (`ProjectSections.FilterOf(DashboardPanel)`), so a tile's `total` and its list's `total` are the same `COUNT` by construction, and a test checks every tile.

| View | Holds | Order | First response |
|---|---|---|---|
| `Open` (the default) | every open project | Blocked, Active, Planned High, Planned Normal, Planned Low (`OpenFirst`), latest update inside each | all Blocked, Active and Planned-High projects, then one page of the rest, up to `OpenSectionLimit` |
| `All` | `Open`, then Complete and Cancelled | `OpenFirst`, closed work by completion date | the same as `Open` |
| `Active`, `Blocked` | the dashboard panel (status Active; Blocked) | priority, then latest update | all of it |
| `HighPriority` | open projects with High priority, whatever the status | latest update | all of it |
| `Planned` | status Planned, any priority | priority, then latest update | the first page |
| `Completed` | status Complete (Cancelled is not counted, as on the dashboard) | completion date, newest first | the first page |
| `Cancelled` | that status; the Cancelled tile's list, with the dashboard's count-only `Cancelled` panel as its count (the same `COUNT`) | completion date, newest first | the first page |
| `Overdue` | open projects with an unfinished task due before the boat's day | priority, then latest update | all of it |

  - `Overdue` is worked out as the dashboard does (one tasks query, then the open projects among them), so its `total` is the dashboard panel's; the tile's own number counts tasks.
  - A response with `view` is `{ sections: [], pane: { view, items, total, nextCursor } }`.
  - The id breaks every tie.
  - "All of it" is capped at `OpenSectionLimit`; past that the view gets a cursor like the others.
- **Query:**
  - `section` or `view` (not both) is one of the names above (case-insensitive).
  - `cursor` is the `nextCursor` of the previous answer for that section or view.
  - `limit` is a whole number of 1 or more, cut to `MaxPageSize`.
  - `cursor` and `limit` without a `section` or `view` are a 400, and so is an unknown name, both together or a bad limit.
  - Both hosts read the same four strings and `LogbookApi` parses them, so NashaWeb and NashaFn answer a bad query the same way.
  - The vessel and role are checked **before** the query is looked at, so a refused caller never learns whether their cursor was good.
- **Cursors** (`Libs/NashaApi/Logbook/ProjectCursor.cs`) are base64url JSON of the vessel, the section or view (`section:Planned`, `view:Open`, so a section's cursor can't open a view of the same name) and the last project shown (its rank, time and id), at most 512 characters.
  - They are positions, not permission: the vessel in the path decides what is read, so a cursor from another vessel, section or view is refused (400) rather than followed, and a forged one only moves the page.
  - They are not signed because they hold nothing to protect.
  - A project that changes or goes between two requests can't make the next page repeat or skip one, because the cursor is a place in the order, not a count of rows.
- **Page sizes** (`LogbookOptions`, section `Nasha:Logbook`, validated at startup; this table owns the values):

| Setting | Default | Meaning |
|---|---|---|
| `PlannedPageSize` | 10 | the Planned section's first page, and a "load more" without a `limit`; also the page of Planned that follows the open work in the `Open` and `All` views, and the `Planned` view's page |
| `CompletedPageSize` | 10 | the same for Completed (and the `Completed` and `Cancelled` views) |
| `OpenSectionLimit` | 200 | the most Blocked, Active or High-priority projects one answer carries |
| `MaxPageSize` | 100 | the largest `limit` a caller may ask for; more is cut to this |

- **Cost of a page** (store reads; the numbers don't depend on how many projects there are, except as noted; a view costs the same as one section, plus three `COUNT` queries to size the `Open` and `All` first page, and the `Overdue` view is the dashboard's tasks query):
  - Each section or view takes, in order:
    1. a `COUNT` query for its total;
    2. then, when the section doesn't fit its page or isn't starting at the top, one read of the matching rows' **sort fields only** (id, status, priority, update and completion time: no documents, and no composite index, because the order is worked out in memory by `ProjectSections.Page` over the rows);
    3. and one read of the page's documents; a section that fits its first page skips the row read.
  - A response then makes **one** query for the tasks of every project shown and **one** for their note counts and attachment kinds (a projection without the note text).
  - That replaces the old 1 + 2N reads.
  - The row read grows with the size of the section, about 100 bytes a project, so it is cheap at this boat's scale; if a section ever reaches many thousands, replace it with keyset paging on a composite index (`ORDER BY` update, id) in `Infra/modules/cosmos.bicep`.
  - Counters stored on the project were rejected: a task or note write and the counter write are two requests, so they could disagree, where a query is always right.

## 7. Search

**Search** reads note text, which no other code did before. The code is `LogbookApi.SearchAsync` (`Libs/NashaApi/Logbook/LogbookApi.Search.cs`) and the match rule `LogbookSearch` (`Libs/NashaLib/Logbook/Domain/LogbookSearch.cs`).

- **Route:** `GET vessels/{vesselId}/logbook/search?q=`, the same vessel and Logbook-area check as the projects list (Crew, Lookout, Editor, Owner; the simulated vessel needs an Editor), run before the query is read. No Static Web Apps route rule is needed: `/api/*` is gated by the server, as for the projects list.
- **Match rule** (the same as the settings page search): `q` is trimmed, lowercased and split on whitespace; every word must be a substring of the searched text, in any order. No accent folding, no fuzziness, no ranking.
- **Across parts:** a project matches when every word is found somewhere in the union of its own text, its tasks' text and its notes' text, so "engine oil" finds a project titled "Engine service" whose task is "Change the oil".
  - The text of one task or note is searched on its own and never joined to another's, but a word may sit in different ones.
- **What is searched:** a project's title, description, blocked reason and category; a task's name and notes; a note's text and the title of its links and YouTube links.
  - **Not searched, never returned:** photos, PDFs and their file names or captions, link addresses, people's names and keys, and every Money field (budget, currency, a note's `cost`).
- **Answer:** `{ results: [{ item, matchedIn }], total, truncated }`. `item` is the projects list's `ProjectListItemResponse` (task summaries, counts, `money` null below Editor), built by the same code.
  - `matchedIn` lists, in the order `Project`, `Task`, `Note`, the parts where at least one word was found: names only, never text. Note text is not in the answer. Completed and Cancelled projects are searched.
  - Order: latest update first, the id breaking ties (as the list). No paging.
- **Limits** (this list owns the values, each a `[FixedLimit]` in the code):
  - the query is at most 100 characters after trimming and at most 8 words (400 on `q` above, and on an empty one; the message never repeats the query).
  - at most 500 projects are returned, with `total` the full count and `truncated` true when the ceiling cut the list.
  - one signed-in person may run 20 searches a minute per server instance (`LogbookApi.SearchesPerMinute`; policy `logbook-search` in [rate limiting](../common/rate-limiting.md); a refused call is a 429 and refused or invalid calls are not counted).
- **How it reads:** `ILogbookStore.ReadSearchDataAsync` makes three fixed-text reads of the vessel's partition (the live projects, every task, and each note's text, attachments and cost), and the matching is done in memory by `LogbookSearch`, the same code for Cosmos, SQLite and in memory.
  - No search word is ever put in a Cosmos query, so there is nothing to inject, and the three stores cannot give different answers (`LogbookStoreContract`).
  - The notes read is a projection (`projectId`, `text`, `attachments`, `cost`); `cost` is read only to total the list item's money for Editor and Owner and is never matched; for Crew it is dropped before the item is built.
- **Cost:** about 3 to 4 MB read for a few hundred projects and a few thousand notes, so roughly 150 to 400 request units a search on Cosmos (an estimate, not measured), which is why the route has its own limit.
  - If a vessel ever holds tens of thousands of notes, replace it with a search index (Cosmos full-text or Azure AI Search) behind the same contract.
- **Logging:** counts only (words, matches, truncated); never the query, a project, or any text.
- **Site:** the search box on `/logbook/` calls this route through the generated client (`createLogbookApi(...).search`); see [site design, logbook](../site/site-design.md).

## 8. Dashboard

**Dashboard (`LogbookRules.PanelsFor`), as prototype D draws it:**

- Every panel is in every response, in the `DashboardPanel` order, each with its `total` (the tile's count) and at most the panel size of projects.
- A project can be in several panels.
- The landing page draws its tiles from this and its one list from the project list's view, so the counts stay right however few projects are loaded.
- Each panel is a `COUNT` plus one page of ten (`ProjectSections.FilterOf`/`OrderOf` for the panel; `LogbookRules.PanelsFor` stays the membership rule, and a test checks the two agree).
- `overdueTaskCount` and the OverdueTasks panel come from **one** query for unfinished tasks due before the start of the boat's day (`BoatCalendar.StartOfToday`) joined to the open projects.
- `money` reads the open and the Complete projects (two reads, one notes projection for both); Cancelled projects are in neither.
- No panel lists every project.

| Panel | Holds | Order |
|---|---|---|
| `Active` | status `Active` | priority (High first), then latest update |
| `Planned` | status `Planned` | priority, then latest update |
| `Blocked` | status `Blocked` | priority, then latest update |
| `HighPriority` | priority `High` and still open (not `Complete` or `Cancelled`) | latest update |
| `Completed` | status `Complete` | latest completion first (`completedDate`, else `updatedAt`) |
| `OverdueTasks` | open projects with at least one overdue task: not `Done`, with a due day before today on the boat's calendar (due today isn't overdue) | priority, then latest update |
| `RecentlyUpdated` | every project: a list, not a count | latest update first: the project's `updatedAt`, which a project edit and creating or editing one of its notes or tasks move ([section 5](#5-project-notes-what-a-project-spent-note-authors)) |
| `Cancelled` | status `Cancelled`; a **count only** (`Projects` is empty, the panel is read with `Limit` 0), and Cancelled projects stay out of every other panel, the overdue count and the money totals | none |

`overdueTaskCount` counts the overdue tasks themselves (the tile reads "N overdue tasks in M projects").

For `kind=Maintenance` the same panels are read for jobs, `OverdueTasks` holds the overdue **jobs** (open, due day passed or meter at its due reading; oldest due first) and `overdueTaskCount` is their number ([maintenance](maintenance.md#6-the-due-rules)).

**`money`** is the Money card: for open and for Complete projects with a budget or note costs, one entry per currency (ordered by code; a project with no money is in the default currency, USD). Cancelled projects and maintenance jobs are in no figure (the card is for `kind=Project`; a job is in no project total).
- `budget`, `spent` and `projectCount` count **budgeted open** projects only (a budget above 0), so the card's left (`budget - spent`) never sets one project's budget against the spending of all the others.
- `completedBudget`, `completedSpent` and `completedProjectCount` are the same three figures over projects with status `Complete` (whatever their `completedDate`; a project moves between the two groups when its status changes), and `completedSpentWithoutBudget` the notes' cost of the Complete projects with no budget. A currency is listed when either group has something in it.
- **The card** draws one set of sections per currency: an **Open projects** section (`budget`, `spent`, `spentWithoutBudget`), a **Completed projects** section (the `completed*` figures), and a **Spent in total** line at the bottom, the sum of both sections' spending (budgeted and not), drawn only when both sections have spending (with one it would repeat that section's total). A section is drawn when it has a budget or spending without one. Each section has its own lines, drawn the same way: spending past the budget reads "$50 over budget" in place of "left", in both sections, and the bar is clamped at 100%. The bars are labelled "N% of open budgets spent" and "N% of completed budgets spent". The site works out every total.
- `spentWithoutBudget` is what the notes of the other open projects cost; a section shows it on its own line when it is above 0: the amount in the same large figure style as the budgeted "spent", then "spent without a budget" in small text. When there is also a budgeted line, a full bar (always 100%, decorative) sits under it as a separator, and a further line shows the total (`spent + spentWithoutBudget`, worked out on the site) as "spent total"; with only one of the two lines it would repeat it, so it is hidden.
It is `null` for anyone who can't read the Money area, like every other money field.

## 9. Limits

**Limits** (`LogbookLimits` in `Libs/NashaLib/Logbook/Domain/Projects.cs`, and the two `LogbookApi` constants named below; this table owns the values):

| Limit | Value |
|---|---|
| Project title | 200 characters |
| Project description | 4,000 characters |
| Task notes | 4,000 characters |
| Note text | 4,000 characters (a few paragraphs: what was done, what's next; the same as a description) |
| Notes per project | 500 (a long refit logged daily for over a year fits; it also bounds the unpaged notes list) |
| Notes on the project detail | 5 newest (`notesTotal` counts them all; the full log is one call away) |
| Attachments per note | 1000, files and links together, Pending uploads included (it was 10) |
| Attachments size budget per note (`LogbookLimits.MaxAttachmentsDocumentBytes`) | 1,800,000 bytes of estimated stored size (`NoteMedia.EstimatedBytes`: 512 bytes each plus the UTF-8 bytes of the file name, content type, caption, link title and address), so a note document stays under Cosmos's 2 MB item limit even with 1000 attachments at their longest names and captions; only a note with hundreds of the longest non-ASCII captions or 2,048-character links can hit it (400 on `attachments`) |
| Caption | 300 characters, one line, optional (`LogbookLimits.MaxCaptionLength`) |
| File name | 255 characters, no control characters (`LogbookLimits.MaxFileNameLength`) |
| Photo size | Setting `Nasha:Media:MaxPhotoBytes`, [Largest photo](../../guides/settings-reference.md#nasha-media-maxphotobytes); applies to new uploads, a stored file is checked against the range end (`MediaLimits.Ceiling`), so lowering it never invalidates a note; the browser shrinks every photo under it |
| Link address | 2,048 characters, https only (`LogbookLimits.MaxLinkUrlLength`) |
| Link title | 120 characters, optional (`LogbookLimits.MaxLinkTitleLength`) |
| PDF size | Setting `Nasha:Media:MaxPdfMiB`, [Largest PDF](../../guides/settings-reference.md#nasha-media-maxpdfmib); same rule as photos; the local upload endpoint is capped at the range end (`LogbookLimits.MaxAttachmentBytes`) |
| Blocked reason | 500 characters |
| Task name | 200 characters |
| Tasks per project | 100 |
| Projects per dashboard panel | 10 (the panel's `total` counts them all) |
| Task summaries per project list item (`TasksOnProjectList`) | 100, the same as tasks per project, so the list carries every task (`tasksTotal` counts them all) |
| Request body (`LogbookApi.MaxRequestBytes`) | 32 KiB (the largest valid request, a project with a full title, description and blocked reason, is 4,700 characters; even with every character JSON-escaped to six bytes that's under 29 KB) |
| Audit append timeout (`LogbookApi.AuditAppendTimeout`) | 30 seconds (long enough for a slow blob append, short enough not to hold a request forever) |

## 10. The generated API client

**Generated client:**

- NashaWeb publishes the OpenAPI 3.1 document at `/openapi/v1.json` (Local only; `Apps/NashaWeb/Helpers/OpenApiSetup.cs`).
- The committed snapshot `Webs/NashaSite/src/api/openapi.json` must match it (`Tests/NashaLib.Tests/Hosts/OpenApiSnapshotFacts.cs`; `NASHA_UPDATE_OPENAPI=1 dotnet test -m:1` rewrites it), and `src/api/schema.d.ts` is generated from it by `pnpm api:types` (checked by `pnpm api:types:check` in `scripts/check.sh` and CI).
- The site calls the API through `src/api/client.ts` (openapi-fetch).
- Never hand-edit the two generated files.

## 11. Storage per environment

**Storage per environment** (`Libs/NashaLib/Common/Storage/NashaStorageServices.cs`, registered by `AddNashaApi`):

- Local uses `InMemoryLogbookStore`, `InMemoryAuditLog` and `InMemoryMediaStore` (with `Nasha:Storage:Provider=Sqlite`, `SqliteMediaStore` keeps the files as rows of the database's blobs table, [storage](../common/storage.md#local-files-in-the-database)) (design rule 2: never production data) and creates no Azure client.
- Test and Prod use:
  - `CosmosLogbookStore` on the `logbook` container (partition `/vesselId`, document shape in §3.1; the ETag is Cosmos's `_etag`, so `If-Match` is checked by Cosmos itself),
  - `BlobAuditLog` on the write-once `audit` container,
  - and `BlobMediaStore` on the private `media` container (§3.2).
- The Local media stores answer the signed `/api/local-media/<blob>` links that NashaWeb maps in Local only (never in the OpenAPI document, never registered in Test or Prod).
- Both logbook stores pass the same contract facts (`Tests/NashaLib.Tests/Logbook/Storage/LogbookStoreContract.cs`).

How the Cosmos store keeps the contract:
- **Children follow their project.** Every task and note read, write and list first reads the project (one point read) and answers 404 if it's missing or being deleted; a list reads it again after its query, so a list that a starting delete swept halfway is a 404, never a partial list.
  - A task or note created while its project's delete starts is taken back out: after writing it, the store reads the project again and deletes the new record if the project is gone or marked.
  - If that take-back itself fails, the request fails, and the child is left orphaned: unreachable (every child operation checks the project) until a delete of that project id sweeps it.
- **`If-Match`** that is missing, blank or `*` is a 412 before any Cosmos call: Cosmos would read `*` as "any version" and a missing one as no condition at all.
  The shared contract checks every store does this.
- **Limits** (`MaxTasksPerProject`, `MaxNotesPerProject`) are checked with a count before the create.
  Two creates at the same moment can both pass at the limit, leaving one over; nothing depends on the exact count, and the delete below handles any number.
- **Notes newest first** come from the query (`ORDER BY c.recordedAt DESC, c.id DESC`, on the composite index in §3.1).
- **Project delete looks atomic to every caller.** Cosmos allows at most 100 operations (and 2 MB) per transactional batch, and a project can hold 1 + 100 tasks + 500 notes, so it can't be one batch.
  Instead:
  1. The project document is replaced, with the caller's `If-Match`, by a copy marked `deleting: true` that also records that `If-Match`; from then on every read, list and child operation answers 404, and a stale `If-Match` gets 412 with nothing marked.
  2. Its tasks and notes are deleted in transactional batches of up to 100 (one query for their ids, repeated until none are left).
  3. The project document is deleted, with the mark's own ETag.

  Steps 2 and 3 run on their own timeout (`CosmosLogbookStore.FinishTimeout`, 60 s), not the request's, so a caller who gives up or a proxy timeout doesn't stop them.
  - If they're interrupted anyway (a crash, a restart, the timeout), the mark stays and callers keep seeing 404; there is **no background sweeper**.
  - So the mark and the children stay in Cosmos until either of these happens:
    - the **next delete** of that project finishes the job (it returns 204 to a retry with the original `If-Match` and 404 to anyone else),
    - or **creating a project with the same id** finishes it first, so the new project never inherits old tasks or notes.
  - Each step is idempotent and tied to the marked version: every sweep round re-reads the project and stops if it's gone or no longer that mark, and the final delete is conditional on the mark's ETag, so a project re-created with the same id is never deleted by a stale attempt.
  - When two creates race on a marked id, both finish the old delete and exactly one creates the new project; the other gets "already exists".
