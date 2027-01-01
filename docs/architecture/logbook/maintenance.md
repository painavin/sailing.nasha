# Maintenance: jobs that come due, as projects

> Feature: [Maintenance and renewals](../../features.md#maintenance-and-renewals).
> Last updated: 2027-01-01 (a job saved as Complete with no date done gets the save time; a job's notes and tasks move it up in recently updated, as for a project, [logbook section 5](logbook.md#5-project-notes-what-a-project-spent-note-authors); earlier: 2026-12-31, a signed-in caller refused on the job routes gets 404, not 403, section 4; the Add reading button offers counters only, section 7; the New job dialog's axe and keyboard e2e tests; renewals: the `renewal` flag, the new date on completion, the Renewals card on the Maintenance view; a first job with a repeat rule and no due date gets one from the server, sections 3 and 6; the job form is decluttered, section 7; the role order Public, Crew, Lookout, Editor, Owner; built, meters from [Readings](../readings/readings.md); see [section 12](#12-whats-built)). Built on the [logbook](logbook.md) with as little new code as possible. Private (Crew read; Editor and Owner write); nothing is public and nothing sends a notification.

## 1. The design in short

- **A maintenance job is a project of a second kind.** Each time something comes due ("Change port engine oil, due 12 March") is one project with `kind: Maintenance`. It has the project's statuses, tasks (its checklist), notes (its history, with photos, PDFs and links), cost, assignee, due date and page.
- **The Maintenance button shows the Projects page for that kind.** The same count cards, the same single list with sorting and paging, the same search box, the same "Tasks for" switch, the same project page. Only some words change: **Cancelled is called "Skipped"** in the Maintenance view.
- **A job repeats by a rule on the job.** "Every 365 days and/or every 250 units of a meter (a counter of Readings)." **Completing a job creates the next one**, Planned, with its due date and due reading worked out by the server in the same write. Skipping a job (Cancelled) creates the next one from the skipped job's due date.
- **Nothing is specific to engines.** A **meter** is a **counter series of [Readings](../readings/readings.md)** ("Port engine hours", "Generator hours", "Watermaker hours", "Nautical miles"), made by the Owner on the Stats page. A job follows at most one meter. The meter's reading now is the series' latest reading.
- **A renewal is a job with a repeat rule and one flag** (Navin, 2026-12-30: minimal, no new type). Insurance, registration, passports, the life raft service, flares, the EPIRB battery, medications: "Life raft service, every 1095 days, this is a renewal." The serial or policy number and where it is aboard go in the description; there is no field, filter or alert for them. The word shown is "Renewal", never "expiry". A job with no rule is a one-off.
- **A renewal differs from a service in three ways:** completing it takes the **new date** (the authority's date, or the old due date plus the repeat days if none is sent), so renewing early or late never moves the cycle; **"Not renewing"** completes it and creates no next job; skipping it creates no next job.
- **Overdue is worked out, never stored.** An open job is overdue when its due date has passed on the boat's calendar or its meter has reached its due reading. The Overdue card counts those.
- **One list, no notifications** (Navin, 2026-12-21): overdue and due soon show on the page; there is no maintenance alarm, and none is planned. Each job says how long before it is due it should show as due soon.
- **Navin adds each job and its repeat rule himself,** from the manufacturers' manuals. Nothing is created for him and no interval is ever a default.

## 2. Words

| Word | Meaning |
|---|---|
| Job | A project of kind `Maintenance`: one time something comes due or is done. |
| Series | The jobs that repeat the same work: they share a `seriesId`. A job with no repeat rule is a series of one. |
| Repeat rule | `repeatDays` and/or `repeatUsage` (with a `meterId`) on a job: what the next job's due date and due reading are worked out from. |
| Meter | A counter series of Readings, named by its id (`meterId`). A job follows at most one; several jobs and series may follow the same one. |
| Reading | The meter's latest value (`currentReading`, from Readings), its value when a job was done (`doneReading`, the job's own history) or when the next one is due (`dueReading`). |
| Skipped | The Maintenance view's word for the status `Cancelled`; the stored name does not change. |
| Overdue | A computed state of an open job ([section 6](#6-the-due-rules)). |

## 3. What changes in the records

The logbook container, its partition (`/vesselId`), its stores (Cosmos, SQLite, in memory), its ETags and its audit log stay as they are ([logbook, section 3](logbook.md#3-rules-every-operation-follows)). An older project document has no `kind` and is read as a `Project`. A note, a task and an attachment are unchanged.

```json
{
  "id": "0193c1a2…", "vesselId": "nasha", "kind": "Maintenance",
  "title": "Port engine oil and filter", "category": "Engines",
  "status": "Planned", "priority": "Normal",
  "dueDate": "2027-03-12T17:00:00Z",
  "maintenance": {
    "seriesId": "0193b0f4…",
    "meterId": "m-3f9a1c2e",
    "repeatDays": 365, "repeatUsage": 250,
    "remindDays": 14, "remindUsage": 25,
    "dueReading": 4370.5,
    "doneReading": null
  }
}
```

| Where | Field | Rule |
|---|---|---|
| `Project` | `kind` | `Project` (the default) or `Maintenance`; set when created, never changed (a `PUT` that changes it is a 400). |
| `Project` | `maintenance` | Only for `Maintenance` (a `Project` with one is a 400). |
| `maintenance` | `seriesId` | Set by the server: a new id for a first job, the same id for the jobs it creates. |
| `maintenance` | `meterId` | Optional: the id of a **counter** series of Readings. Checked when the job is saved: a series that does not exist, or is a gauge or an event, is a 400 on `maintenance.meterId`. `repeatUsage` and `dueReading` need one. No lock: a series that is deleted later is refused while any job follows it ([section 5](#5-the-api)). |
| `maintenance` | `repeatDays`, `repeatUsage` | Optional whole numbers ([section 8](#8-limits)); both set means whichever comes first. With neither, the job does not repeat. |
| `maintenance` | `renewal` | Optional flag, false when absent: this job is a renewal ([section 6](#6-the-due-rules)). The next job copies it. |
| `maintenance` | `remindDays`, `remindUsage` | Optional whole numbers ([section 8](#8-limits)): **remind me this many days before the due date, and this many units before the due reading.** The job shows "due soon" from then on. Empty `remindDays` uses the setting `Nasha:Maintenance:RemindDays`; empty `remindUsage` means no due soon by the meter (it is overdue at the reading). The next job copies both. |
| request only | `renewedTo`, `notRenewing` | On the `maintenance` part of the update that completes a renewal: the new due date as sent, or that it is not renewing. Never stored. Anywhere else (a create, a job that is not moving to `Complete`, a job that is not a renewal) they are a 400 on `maintenance.renewedTo` or `maintenance.notRenewing`. |
| `maintenance` | `dueReading` | The meter reading at which the job is due. Entered, or worked out when the previous job was completed. |
| `maintenance` | `doneReading` | The meter's reading when the job was done, entered when the job is completed; needed when the job has `repeatUsage` ([section 5](#5-the-api)). It stays on the job as its history and is the base of the next due reading; it is **not written to the series** and no other job reads it. |
| `Project` | `dueDate` | The existing field: the date the job is due. **A job that is open, has `repeatDays` and no due date gets one from the server when it is created or updated:** its start date, else now, plus `repeatDays` on the boat's calendar ([section 6](#6-the-due-rules)). A date the caller sends is never changed, a job with only `repeatUsage` gets none, and removing the rule later keeps the date. |
| `Project` | `completedDate` | The existing field: the date the work was done (not later than today on the boat's calendar). A job saved as Complete with none gets the save time ([logbook section 4](logbook.md#4-dates-blocked-projects-and-categories)). |
| `Project` | `status` | All five statuses. `Blocked` needs its reason, as for any project (waiting for parts, say). `Cancelled` is shown as "Skipped". |
| `ProjectNote` | `cost` | The existing note cost: Money-area data, `null` for Crew, summed into the job's "spent" as for a project. |

- **Cost, parts, vendor, photos and the story of the job** are notes on the job, as for any project: you write "Parts: …, vendor: …" in the note. Search reads them. Nothing about them is a field.
- **A meter's reading now** is not stored on the job. It is the series' latest reading, asked from Readings through `IReadingsReader` each time jobs are read (`currentReading` on the job's answer). A series with no reading yet gives none.

## 4. Who may do what

No new area and no new role.

| Action | Roles |
|---|---|
| Read jobs, their notes and the Maintenance view | Crew, Lookout, Editor, Owner (`Area.Logbook`); the simulated vessel needs an Editor |
| Create, change, complete, skip or delete a job; write notes; attach photos and PDFs | Editor, Owner |
| See a job's cost and spent | Money readers (Editor, Owner); `null` for Crew, as for projects |

- **A refused caller** who is signed in gets **404**, never 403, whether the vessel is unknown or their role is too low (the same as the [inventory](../inventory/inventory.md)); a caller who is not signed in gets 401, which the site turns into its sign-in prompt. This holds for every logbook route a job uses (the project routes with `kind`, search, the dashboard, notes, tasks and attachments), since a job shares them with projects. The vessel and the role are checked before the body is read.
- **A meter follows its series' audience** ([readings section 4](../readings/readings.md#4-who-may-do-what)). A caller who may not read the series sees the job with no `currentReading` and no `meterId`, the job is never overdue or due soon by that meter for them, and naming that series on a save is a 400 on `maintenance.meterId`, the same as a series that does not exist. The Readings routes answer 404 for such a series.
- **The leak test, both ways.** A store contract test creates a project and a maintenance job and asserts that the job is in none of the project views, panels, counts, the dashboard, the recently updated list or the project search, and that the project is in none of the maintenance ones. It runs on every store.

## 5. The API

The existing logbook routes ([logbook, section 2](logbook.md#2-routes)) with a `kind`.

| Method | Route | Change |
|---|---|---|
| GET | `vessels/{v}/projects?view=…` | Gains `kind` (`Project` by default, or `Maintenance`) and `series` (a series id, for one job's past and next times). One pane, its total, and `nextCursor`, as now. |
| GET | `vessels/{v}/logbook/dashboard` | Gains `kind`: the same panels (counts and the first projects) for that kind. For `Maintenance` the Overdue panel is the overdue jobs ([section 6](#6-the-due-rules)). For either kind it also carries `nextRenewals` (the next three open renewals by due date), so the Maintenance view card needs no other call (the Projects view does not draw it). |
| GET | `vessels/{v}/logbook/search?q=` | Gains `kind`; project search is unchanged by default. For `Maintenance` the results are ordered by **the date the work was done** (`completedDate`; a job not yet done uses its `dueDate`), newest first, the id breaking ties, so a search such as "outboard" reads as a timeline of services. |
| POST, PUT | `vessels/{v}/projects[/{id}]` | The body may carry `kind` (create only) and `maintenance` (`repeatDays`, `remindDays`, `renewal`, `meterId`, `repeatUsage`, `remindUsage`, `dueReading` and, on completion, `doneReading`, and for a renewal `renewedTo` or `notRenewing`). Validation as in [section 3](#3-what-changes-in-the-records). |
| PUT | `vessels/{v}/projects/{id}` completing or skipping a job | A `PUT` that moves a maintenance job to `Complete` or `Cancelled` creates the next job when the job has a repeat rule. The request is the same shape as any update; the next due date and reading are worked out by the server, never sent, except a renewal's `renewedTo` ([section 6](#6-the-due-rules)). |
| GET | `vessels/{v}/logbook/settings` | Unchanged apart from `maintenanceRemindDays` (the default of a job's "remind me before" days). The meters to choose from come from `GET /api/readings` (the counter series). |

- **No new route.** The Maintenance page is the projects page with `kind=Maintenance`.
- **Completing and the next job are one write.** The store writes the completed job and the new job together (one Cosmos transactional batch within the vessel partition, one SQLite transaction, one lock in memory). The `PUT` is guarded by the job's ETag and happens only on the status change, so a retry or a double press gets a 412 and cannot create two next jobs.
- **Reopening a completed job** (back to Active) does not delete the job created from it. Completing or skipping the reopened job again saves it but creates **no next job while its series already has an open job** (Planned, Active or Blocked, other than itself). The check is made when the next job is planned, before the one write; it is not atomic with it in any store (it reads the series' open jobs, the ETag guards only the job being saved), so two different open jobs of one series completed in the same instant could still both create one. That window is accepted; the Owner deletes a surplus job.
- **A series made more private than a job's reader.** A job whose series was later restricted to a role above an Editor cannot be saved by that Editor until the Owner changes the series' audience or the job's meter: the series reads as missing (400 on `maintenance.meterId`).
- **Deleting a job** deletes that job only, as for a project; the series continues from the jobs that remain.
- **Audit:** the logbook's actions (`project.create`, `project.update`, `note.create`) name the fields that changed, never their values; a completion that creates the next job also writes `project.create` for it.

```mermaid
sequenceDiagram
    participant U as Editor in the browser
    participant A as LogbookApi
    participant S as Store
    U->>A: POST notes with the text and the cost, the story of the work
    U->>A: PUT project, status Complete, with the date done and, for a meter job, the reading, and If-Match
    A->>A: roles, vessel, body checks (400 on a bad completion)
    A->>S: read the job
    A->>A: MaintenanceRules.NextJob(job, tasks, newId, now, zone)
    A->>S: write the job and its next job together
    alt the job changed meanwhile
        S-->>A: etag mismatch
        A-->>U: 412, reload, nothing was created
    else written
        S-->>A: both documents with new etags
        A->>A: audit project.update and project.create, field names only
        A-->>U: 200 with the job
    end
```

## 6. The due rules

The rules are pure functions in `Libs/NashaLib/Logbook/Domain/Maintenance.cs`, with the clock and the boat's time zone passed in, like `LogbookRules`.

**The next job** (`NextJob(job, tasks, newId, now, zone)` returns a `NextJobPlan`, the new project and its copied tasks, or nothing):
1. A job with no repeat rule creates nothing.
2. **When completed (a service):** the next due date is `completedDate` plus `repeatDays`; the next due reading is `doneReading` plus `repeatUsage`. `doneReading` (the job's own, not the series') is required when the job has `repeatUsage` (400 on `maintenance.doneReading` otherwise).
3. **When skipped:** the next due date is the skipped job's own `dueDate` plus `repeatDays`, and the next due reading its own `dueReading` plus `repeatUsage` (a skipped service does not push the next one later).
4. **A renewal** (`renewal` true; `NextJob(…, renewal)` takes a `RenewalChoice` of the new date and "not renewing"): **skipped, or completed with "not renewing", creates nothing**. Completed, the next due date is `renewedTo` as sent when the request carries it, otherwise the completed job's own `dueDate` plus `repeatDays` on the boat's calendar (its `completedDate`, then now, when it has no due date). It never counts from the day it was done. A renewal needs a repeat rule to create a next job, as a service does.
5. The new job copies the title, category, priority, assignee, tasks (as unchecked, `ToDo`), the meter, the repeat rule and the series id; it is `Planned`, with no notes, no cost and no dates other than the due date. The due date is the source date plus the days on the boat's calendar, keeping the source's time of day (a completed job's `completedDate`, a skipped one's `dueDate`); it is not moved to noon.

**The first due date** (`WithDefaultDueDate(job, now, zone)`, called by `LogbookApi` on create and on update, after the body checks): an open maintenance job with `repeatDays` and no `dueDate` gets `startDate` (else `now`) plus `repeatDays` on the boat's calendar, keeping the time of day, as for the next job. Nothing else is changed: a due date that is set stays, a job with only `repeatUsage` has no date, a closed job is not touched (completing or skipping works out the next date as above). A job needs no meter for any of this: insurance renewal is `repeatDays` alone, with no `meterId`, `dueReading` or `doneReading`, and is overdue and due soon by its date only. A due date cleared in an edit while the rule stays is filled again.

**Overdue** (`StateOf(job, currentReading, calendar, defaultRemindDays)`), never stored:

```mermaid
flowchart TD
    A["Job"] --> B{"Open: Planned, Active or Blocked?"}
    B -- no --> X["Not overdue"]
    B -- yes --> D{"dueDate before today on the boat's calendar?"}
    D -- yes --> O["Overdue"]
    D -- no --> E{"Follows a meter whose series has a reading at or past the job's dueReading?"}
    E -- yes --> O
    E -- no --> K["Not overdue"]
```

- **Due soon** is a chip on an open job whose due date is within its `remindDays` (or, when empty, the setting `RemindDays`, default 14) or whose meter is within its `remindUsage` of `dueReading`. It is a label on the page only; nothing is sent.
- A due date is overdue only once its day has passed on the boat's calendar (`BoatCalendar`), as for tasks.
- A job due by a meter whose series has no reading yet is not overdue by it (it shows "no reading yet"). A reading exactly on the job's `dueReading` is overdue; one just below is not. Overdue and due soon compare the job's own `dueReading` with the series' latest.
- **The Overdue card and view** for `Maintenance` count and list these jobs (for projects the card counts tasks past due). The ordering is the due date, oldest first.
- **Renewals** that are overdue count in the Overdue card like any job; there is no separate renewals count on the Maintenance page (Navin, 2026-12-30: just Overdue is enough).
- Each boundary is a test: due today, exactly at the reading, one day before the soon window, a skipped job, both rules set, no rule, no reading yet.

```mermaid
stateDiagram-v2
    [*] --> Planned: Add a job, or the previous job
    Planned --> Active: started
    Active --> Blocked: waiting for parts
    Blocked --> Active: parts arrived
    Planned --> Complete: done
    Active --> Complete: done
    Planned --> Skipped: skipped
    Active --> Skipped: skipped
    Complete --> [*]: creates the next job (Planned)
    Skipped --> [*]: creates the next job (Planned)
```

## 7. The site

The Maintenance button on `/logbook/` (built, says "coming soon") shows the projects page for the kind `Maintenance`. It is `LogbookHome`/`ProjectsView` with a `kind` input, not a second page.

- **The cards:** Overdue, Active, Planned, Blocked, High priority, Completed and **Skipped**, with the same counts, the same "pressed" behaviour and the "Tasks for" switch. Wording that changes in this view: Cancelled reads "Skipped", "All projects" reads "All jobs", the button reads "Add a job".
- **The list:** the same sortable table and paging, each row showing the job, its category, the due date (and due reading), the meter, the status chip and an overdue or due-soon tag, and the last done date of its series.
- **Search:** the same box, searching jobs (their title, description, tasks and notes) and not projects, within the card that is pressed or all jobs when none is. Results are ordered by the date done, newest first, so choosing **Completed** and searching "outboard" lists every time it was serviced.
- **A job's page** is the project page: status, due date, the repeat rule and "Meter: Port engine hours, now 4,300 h (2 days ago)", its tasks (the checklist) and its notes (the history), the cost for Editor and Owner, and a link "Earlier jobs in this series" (the list with `series`).
- **Complete and Skip are the existing edit.** Completing is the project form with the status set to Complete and the date done; for a meter job a **reading** box (the job's `doneReading`) appears. Skipping is the status set to Skipped, with the reason written as a note. There is no separate dialog. The story of the work, the parts and the vendor, the cost and the photos are the job's notes, written and attached as for any project.
- **Renewals:** the Repeat group of the job form has the checkbox "This is a renewal (the next one counts from the due date)". When an open renewal's status is set to Complete the form shows **New date** (pre-filled with the old due date plus the repeat days, editable) and **Not renewing**; they are sent as `renewedTo` and `notRenewing` ([section 5](#5-the-api)). Skipping needs nothing extra. The **Renewals due** card on the Maintenance view lists the next three open renewals (title, due date, days to go or overdue) above Money, or at the top of the right column; with none it is not drawn.
- **Add a job** is the project form, decluttered (`project/ProjectForm.tsx`). Always visible: Title; Category and Priority; Assigned to and **Due** (empty uses the repeat rule: the server fills the due date from the repeat days); the **Repeat** group, "Repeat every (days)" and "Remind me before (days)". The reminder **comes pre-filled** with the default (`maintenanceRemindDays` from the settings; on an edit, the job's own value or the default when it has none). Clearing it on save sends nothing, and the server uses the default, so an empty value still means "the default".
- **Repeat by a meter** is a disclosure button (`aria-expanded`) for Meter, Due at reading, Repeat every (units), Remind me before (units) and, once a meter job is Complete, "Meter reading when done". **The meter is a dropdown of the counter series** from the Readings answer, each with its unit, and under the choice the series' latest and its age. The button shows only when Readings holds a counter or the job already has a meter; with no counters the form has no meter fields and no hint. It starts open when the job has a meter or usage values.
- **More details** is a second disclosure, closed by default and open on an edit that holds a value in it: Description, Status (a new job stays Planned), Started, Date done and, while Blocked, "Blocked because". A field with an error inside a closed disclosure opens it before it is focused. The Projects form uses the same disclosure for Description, Started and Finished and keeps Status, Due and Budget in view.
- **Add reading** is a button on the Maintenance page for the Editor and the Owner (beside the Projects and Maintenance buttons). It opens the **same Add reading dialog** the Stats tiles use ([Readings, section 7](../readings/readings.md#7-the-site)), filtered to **counters only** (`isCounter` in `readings-model.ts`, passed as the dialog's optional `filter`; the Readings card passes none and keeps every series); after a save the list is read again, so overdue and due soon follow the new reading.
- Light and dark themes, WCAG 2.2 AA, keyboard use and the phone width, like the rest of the logbook.

## 8. Limits

This document owns the numbers (each a `[FixedLimit]` in the code).

| Limit | Value |
|---|---|
| `repeatDays` | 1 to 3650 |
| `repeatUsage` | 1 to 1000000 |
| `remindDays` | 1 to 365 |
| `remindUsage` | 1 to 1000000 |
| `doneReading`, `dueReading` | 0 to 10000000, two decimals |
| Tasks on a job that repeats | 98 (the next job's tasks go in one batch); adding a 99th, or saving a repeat rule on a job with more, is a 400 on `tasks` |
| Notes and attachments per job | the project's limits |

Settings (`Nasha:Maintenance`): `RemindDays` (default 14, 1 to 90) is the default for a job that sets no `remindDays`, reworded to "Remind me before a job is due, by default" (the old text about an alert firing is removed). Each job carries its own rule. The meters are series of Readings, not a setting.

## 9. Not built

- **Notifications.** Nothing is sent when a job is due or overdue, and none is planned: Navin looks at maintenance himself.
- **The equipment register link.** A job's title names its equipment. When the register exists, jobs link to it.
- **A "reading only" update** of a meter without a job.
- **Everything ever done to one piece of equipment across several jobs.** Jobs are found by search and a name that starts with the equipment ("Outboard: oil change"); asking across them is for the AI assistant connector ([features](../../features.md#ai-assistant-connector)), which reads the logbook, and needs no equipment register.
- **A calendar view,** and printing a job list.
- **A starting list of jobs.** No command creates jobs for you; each is added with "Add a job". The Lagoon 42 inspection checklist is a [Captain's Locker](../site/locker.md) guide, not jobs.
- **Public output.** Nothing about maintenance is ever in a public answer.

## 10. Code layout and where the tests go

```text
Libs/NashaLib/Logbook/Domain/Projects.cs              Kind, MaintenanceInfo on Project
Libs/NashaLib/Logbook/Domain/Maintenance.cs      NextJob, StateOf, validation
Libs/NashaLib/Logbook/Domain/ProjectSections.cs       ProjectFilter gains Kind (default Project) and Series
Libs/NashaLib/Logbook/Storage/…                       every store: kind, series and meter in the filter,
                                                       "write the job and its next job together"
Libs/NashaApi/Logbook/LogbookApi.Projects.cs, .Dashboard.cs, .Search.cs   kind on the existing routes; the next job on a completion
Webs/NashaSite/src/components/logbook/project/        LogbookHome and ProjectsView take a kind; wording by kind;
                                                       the meter dropdown, the Add reading button, the reading box on completion
Libs/NashaLib/Settings/Domain/SettingsCatalog.cs      RemindDays reworded (no alert, no alarms.md link)
```

- **Tests** (written last): `Tests/NashaLib.Tests/Logbook/MaintenanceRulesFacts.cs` (NextJob for a completion and a skip, with and without each rule, and every Overdue boundary; renewals: late, early, new date sent or defaulted, not renewing, skipped, no due date, a service unchanged); the **leak test both ways** and the "write the job and its next job together, once" test in the store contract (all three stores); API facts for the validation (kind fixed, `maintenance` on a project, `doneReading` required for a meter job, a future `completedDate`), the role matrix (Crew reads and cannot write, Money redacted, Lookout refused), the 412 on a stale etag with nothing created, and the dashboard and search by kind; `Tests/NashaSite.Tests/unit/` for the kind wording ("Skipped", "All jobs") and the reading box; an e2e spec with every `/api/*` call stubbed (the Maintenance button shows the cards and the list, Complete creates the next job, Skip, an empty state, the phone width, axe in both themes; the New job dialog under axe in both themes with its folds closed and open, and by keyboard: Tab order, Enter and Space on a fold, Escape, focus back on the opener).

## 11. Streams and order of work

The design is whole and built. The meters follow Readings ([Readings, section 10](../readings/readings.md#10-build-phases), phase 3).

1. **The contract** (main session first): the records and enums, the request and response changes, compiled.
2. **Server** (one agent): the rules and their tests, the stores, the API on the existing routes, both hosts, the settings change, the leak, role and "created once" tests.
3. **Site** (one agent, after the contract): the kind input on the projects page, the wording, the repeat and remind fields on the job form, the unit tests and the e2e spec, against stubbed data until the server lands.
4. **Integration** by an integration agent into a demo branch; **a review agent** reads the role and Money code (the role matrix and "a job never leaks into a project view and the reverse").

## 12. What's built

Everything in sections 1 to 8, with renewals. The store's `ReplaceProjectWithNextAsync` writes a completed job and its next job in one write (a Cosmos transactional batch, a SQLite transaction, one lock in memory). `LogbookReadingsUsage` answers Readings' `IReadingsUsage` with one count of the jobs, of any status, that follow a series, so deleting a followed series is refused (409, "used by N maintenance jobs"); `LogbookApi` reads each counter's latest through `IReadingsReader`.

- **Tests** (all run and passing): `Logbook/MaintenanceRulesFacts.cs`; `Logbook/Storage/LogbookStoreContract.Maintenance.cs` (every store), `LogbookDocumentsContract` and `CosmosLogbookContainerFacts`; `Logbook/LogbookApiFacts.Maintenance.cs` and `LogbookApiMaintenanceRoleFacts.cs` (literal statuses for every job call, caller and vessel); `LogbookApiMaintenanceMeterAudienceFacts.cs` (every series audience against every caller for the job list, dashboard, search, detail and save); `LogbookApiMaintenanceReopenFacts.cs` (complete, reopen, complete again leaves one open job, on the in-memory, Cosmos and SQLite stores); `kind` and `series` in `Hosts/LogbookHostFacts.cs` and `LogbookFnTriggerFacts.cs`; RemindDays in `LogbookOptionsFacts.cs`, the meter checks, the series' reading as the current reading and the refused delete in `LogbookApiFacts.Maintenance.cs`; on the site `unit/components/logbook/project/maintenance.test.tsx`, `data/search.test.ts` and `e2e/logbook-maintenance.spec.ts`.
- **The Overdue card** for jobs counts overdue jobs (the panel's total).
- **A series list** shows the kind's tile counts, not the series'.
- **The last done date** of a series has no field in the API, so rows do not show it.
- **An update of a job** must carry its `maintenance` fields (400 on `maintenance` otherwise), so a rule is never wiped by leaving it out.
- **Known, left as is:** a task added while a job is being completed is missed by the copy onto the next job.
- **Renewals (2026-12-30):** the `renewal` flag, `renewedTo` and `notRenewing`, `nextRenewals` on the dashboard and the Renewals due card on the Maintenance view. Tests: the renewal facts in `Logbook/MaintenanceRulesFacts.cs`; on the site `unit/components/logbook/project/maintenance.test.tsx` and one case in `e2e/logbook-maintenance.spec.ts`. The people export does not list the flag.
- **A refused caller:** see [section 4](#4-who-may-do-what).
