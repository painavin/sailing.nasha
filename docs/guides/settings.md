# Owner settings (the store and its API)

> Status: **DRAFT** (2026-12-11). Decision [#88](../decisions/README.md). Plan and build order: [admin-settings plan](../plan/admin-settings.md). Requirements: A4 (Owner only), A5, S3, S4, S5, N5.

## 1. What it is

Every setting we have thought of, in one **catalog** (`Libs/NashaLib/Settings/Domain/SettingsCatalog.cs`): about 108 records, wired or "Coming soon".
A stored value replaces its default; nothing else changes.
The page ([plan](../plan/admin-settings.md)) is built on `GET /api/settings`.

## 2. The catalog is the only source of defaults

A [`SettingDefinition`](../../Libs/NashaLib/Settings/Domain/SettingDefinition.cs) holds the key, category, section, label, help text, type, default, range or choices, unit, read and edit roles and these flags:

| Flag | Meaning |
|---|---|
| `Wired` | Something reads the stored value today. Unwired settings show "Coming soon" and **refuse a save**; nothing is invented for them. |
| `Provisional` | The default is the prototype's guess, for the Owner to correct. Values taken from code or docs are not provisional. |
| `Sensitive` | Never logged. The audit entry and the changes list name the setting, never the value. Alarm settings and privacy zones. |
| `Confirmation` | A save must carry `confirm: true` when: `Always` (alarm thresholds and recipients), `OnRemoveOrShrink` (privacy zones, and a stored list that can't be read), `OnDecrease` (any lowering of the public delay, a reset to the default included; setting it to 0 shows the plain words that the public privacy rules go off), `OnZero` (the hold-back distance set to 0). |
| `MinItems` | A list that must not be empty once set (alarm recipients: at least 1). A save below it is refused, and **reading an unset or empty one throws**, never an empty list. |
| `ReadOnly` | Shown, never saved: roles and sign-up (decision #55, section 8). |
| `Publishes` | An edit goes public at once (cruising region, general plans). |
| `Kind` | `Value`, or `Fact`, `Action`, `Link` for rows that show something but hold nothing. An `Action` is "Coming soon" until `Wired` is set on it, which means an endpoint behind it works; today only **Process positions** (`Nasha:Tracking:ProcessNow`, Map and tracking, Processing) is wired. It draws a Process button, a Rebuild button with the confirmation panel, a running state, the result and a status line instead of a value control ([passage log §9](passage-log.md#9-processing-new-positions-d8)). |

Types: `bool`, `int`, `decimal`, `text`, `choice`, `duration` (a whole number of its `Unit`), `instant` (ISO 8601 UTC on the wire, epoch milliseconds in the document, decision #83) and `list` (`strings`, `toggles` or `zones`).

**Keys are configuration paths**, so a wired setting overrides its appsettings value: `Nasha:Public:DelayMinutes`, `Nasha:Stats:Since`, `Nasha:Logbook:BoatTimeZone` and so on. Settings with no `*Options` class use `Nasha:<Area>:<Name>`.

`SettingsCatalogFacts.CatalogDefaultsMatchTheOptionsDefaults` fails if a catalog default and its `*Options` default disagree.

## 3. What is wired today

| Key | Type | Default | Reader |
|---|---|---|---|
| `Nasha:Public:DelayMinutes` | clock duration, minutes | 1440 (range and meaning: [public passages](public-passages.md#settings-validated-at-startup)) | `LifetimeStatsProcessor` and the public passages builder, through `IOptionsMonitor<PublicTrackingOptions>`. A slider and an hh:mm field; 00:00 shows a notice and asks for a confirmation. |
| `Nasha:Public:HoldBackNm` | decimal, nm | 25 (0 to 500) | the public passages builder ("Keep clear of the boat's current position") |
| `Nasha:Public:PrivacyZones` | list of zones | empty | the public passages builder (not built yet) |
| `Nasha:Stats:Since` | instant | 2025-01-01T00:00:00Z | `LifetimeStatsProcessor`, `StatsApi`, through `IOptionsMonitor<LifetimeStatsOptions>` |
| `Nasha:Tracking:Segments:*` (twelve keys) | duration, decimal, text | stay diameter 400 m, stay candidate 30 min, moving 0.5 kn for 10 min, gap 1 h, gate 20 kn, fewest leg fixes 2, boat time zone `America/New_York`, API range limits (values and ranges in [passage log](passage-log.md)) | `PassageLogProcessor` and `SegmentsApi`, through `IOptionsMonitor<SegmentOptions>` |
| `Nasha:Tracking:Process:*` (`DelayMinutes`, `RunLeaseMinutes`, `RunBudgetSeconds`) | duration | 5 minutes, 5 minutes, 45 seconds (ranges in [passage log](passage-log.md#9-processing-new-positions-d8)) | `ProcessRequests` (the delay) and `ProcessRunner` (the lease and the budget), through `IOptionsMonitor<ProcessOptions>` |
| `Nasha:Basemap:TilesFile` | choice | empty | `BasemapApi` (section 6) |
| `Nasha:Logbook:BoatTimeZone`, `Categories`, `AssignableRoles`, `PlannedPageSize`, `CompletedPageSize`, `OpenSectionLimit`, `MaxPageSize`, `LatestNotes` | text, lists, numbers | today's configured values (time zone `America/New_York`, the default categories and roles, pages of 10, 10, 200 and 100, 5 notes; ranges in the catalog) | `LogbookApi` through `IOptionsMonitor<LogbookOptions>`, read on every request; `ImportProjectsCommand` and `UsersInviteCommand` (boat time zone) refresh the settings at the start of the run |
| `Nasha:Media:UploadUrlMinutes`, `ReadUrlMinutes`, `BlockSizeBytes`, `StalePendingHours` | durations, bytes | 30 minutes, 3 minutes, 4 MiB, 24 hours | the media stores (link lifetimes) and `LogbookApi` (block size), through `IOptionsMonitor<MediaOptions>`; `CleanPendingCommand` and `OrphanScanner` (stale age) refresh the settings at the start of the run |
| `Nasha:Basemap:TokenLifetimeMinutes`, `RenewalMarginMinutes`, `RateLimitPerMinute` | durations, number | 60 minutes, 15 minutes, 60 a minute (ranges in the catalog) | `BasemapApi` through `IOptionsMonitor<BasemapTokenOptions>`; a token already cached keeps the lifetime it was signed with, the next one uses the new value |
| `Nasha:Site:PublicRateLimitPerMinute` | number | 60 (10 to 1000) | `StatsApi` and `PublicPassagesApi` through `IOptionsMonitor<SiteOptions>`: one limit for each anonymous public route, per address and per instance |
| `Nasha:Alerts:Recipients` and the eight thresholds in `SettingKeys` | list, numbers | empty and provisional values | **not wired: Coming soon.** Nothing reads them yet, so a save would look live and change nothing (a silent weakening in perception). The alarm state machines flip `Wired` when they read them; `SettingsCatalogFacts` lists the consumer of every wired key and fails for a wired key with none (facts and links are never wired; the only wired action is the Process button, whose consumer is `ProcessApi`). Their confirm and audit path is tested with a catalog that marks them wired |

Everything else is in the catalog with its `*Options` default but is **Coming soon** until its consumer reads through the store.
Not wired because the site holds its own copy of the value and would need to read it from an API first: the photo and PDF size limits, the photo long edge, the boat name, hailing port, cruising region, general plans, default theme and units, default map view and the page-load call limit.
Everything for alarms, cameras, share links, the public location override, per-passage visibility, analytics, email and recipes has no feature behind it yet.

The wired keys are set in one place in the catalog (`_wiredKeys` in `SettingsCatalog.cs`); `SettingsCatalogFacts` lists the consumer of each, and `SettingsWiringFacts` proves for each that its default is today's value and that a saved value changes the consumer.

## 4. Storage

One document per area in the `logbook` container, partition `/vesselId`: `type: "setting"`, id `settings:<area>` (`general`, `public`, `map`, `projects`, `media`, `people`, `alerts`, `advanced`), body `{ "values": { "<key>": <value> }, "updatedAt": <epoch ms> }`.
`settings:changes` holds the last 20 changes.
Local uses the same store over SQLite, or memory (`ISettingsStore`: `CosmosSettingsStore`, `InMemorySettingsStore`).

An unknown key in a document (written by a newer build) is left alone.

## 5. Saving

`SettingsService` saves **one setting at a time**:

1. Role: the setting's `EditRole` (Owner). 404 for an unknown key, 400 for a `ReadOnly`, `Fact` or "Coming soon" row.
2. `If-Match`: the setting's own **ETag**, a short hash of its stored value (`"default"` when unset).
   - Saving one setting never stales another's ETag.
   - A stale ETag answers **412** with the current value in the problem body (`current`), so the page can offer "Reload their version" or "Overwrite with mine".
3. Validation against the catalog (type, range, choices, pattern, list shape), then the existing `IValidateOptions<T>` validators of the options section (`ISettingsOptionsCheck`).
4. Confirmation (`confirm: true`) where the catalog asks for it.
5. **Audit first.** An `setting.intent` entry is written before anything is stored; if it can't be written the request fails and **nothing is stored**.
   - Then the value is written (read, change, write, retried on a racing write; a race that lost is a 412, and a `setting.aborted` entry says the intent did not happen).
   - Then the **applied** entry, the change list and a reader refresh.
   - If the applied entry fails the request fails loudly, and the intent entry already names the change.

`DELETE` is **reset to default**: it removes the stored value and is audited.
Setting a value equal to what is stored changes and audits nothing.

Audit actions:
- `setting.intent` and `setting.aborted` (before and instead of the write), then `setting.update`, `setting.reset`.
- For alarms `setting.alarm.update` and `setting.alarm.reset` (with `confirmed`).
- For privacy zones `setting.zone.update` with fields such as `zone added: <name>`, `zone removed: <name>`, `zone changed: <name>`.

Alarm and delay numbers record `before: 30` and `after: 25` (they are not secret, and the change list shows them); recipients record only a count and a short hash (`recipients after: 2, hash 1a2b3c4d`).
**No coordinate and no recipient address is ever written to the audit log, the changes list or a log line**: validation messages for sensitive settings name a position ("Zone 2", "Entry 3"), never the value, because they reach the request log.

## 6. Reading settings from other code

- `ISettingsReader.GetAsync` returns a snapshot (`Get<T>(key)`: the stored value, else the catalog default).
  - It is **cached for 30 seconds** (`SettingsReader.CacheLifetime`) and refreshed at once after a save in the same process.
  - A clock that jumped back counts as stale.
  - The settings page, `GET /api/settings` and the CLI reads all use this cache.
- **`HasLoaded`:** a snapshot says whether the store was ever read.
  - `Current` is the unloaded defaults until then.
  - **`GetAsync` throws if the snapshot never loaded**, and a store failure throws; it never hands back the catalog defaults, which for privacy are the least safe values.
- **Code that publishes must read through the awaited, fail-on-never-loaded path** (`await reader.GetAsync`, or `RefreshAsync` at the top of a run), never through `Current` or a frozen `IOptions<T>`.
  - A CLI run (`NashaApp tracking public`, `tracking stats`) has no refresh service, so it calls it itself:
    - **`PublicPassagesProcessor` and `LifetimeStatsProcessor` take `IOptionsMonitor<T>` and `await settings.RefreshAsync` at the start of every run; if the store can't be read (or never loaded) the run throws, and nothing is published, stored or audited.**
    - `PublicPassagesSettingsFacts` runs them in a freshly composed process to prove a stored zone, hold-back, delay and start date change the output.
  - A stored list (zones) replaces an appsettings list rather than adding to it.
- **A stored value is checked as it loads**, not only when saved: a value out of range (a public delay above its range written by a portal edit or an old build; the retired `Nasha:Public:DelayHours` key from an older build is ignored, so the delay is 24:00 until it is set again) is skipped, so the default applies.
  - A key whose value can't be read (wrong shape) is skipped and **its name, never its value,** is logged; the other settings still load.
- `SettingsRefreshService` (NashaApi) reloads every 30 seconds.
  - A failed load is logged as an error and retried; while the snapshot has never loaded it also logs the fixed critical line "The owner's settings have never loaded..." to alert on, and `HasLoaded` stays false.
  - Last good values stay in use after a later failure.
- `services.AddSettingsBackedOptions<T>(section)` lays stored values over the bound options and re-creates them when a value changes, so an **`IOptionsMonitor<T>` consumer sees a saved value with no code change**.
  - Consumers that still take `IOptions<T>` keep the value from host start.
  - Done for `PublicTrackingOptions`, `LifetimeStatsOptions`, `SegmentOptions`, `LogbookOptions`, `MediaOptions`, `SiteOptions` and `BasemapTokenOptions`; their consumers take `IOptionsMonitor<T>`.
- **Two kinds of consumer.** A request handler (`LogbookApi`, `BasemapApi`, `StatsApi`, the media stores) reads `CurrentValue` on every call, so a saved value reaches it within the 30 second cache (the refresh service reloads every 30 seconds, and a save refreshes the process that saved at once).
  - A command or processor (`CleanPendingCommand`, `OrphanScanner`, `ImportProjectsCommand`, `UsersInviteCommand`) is a short run with a reader that has loaded nothing, so it awaits `RefreshAsync` first and fails loudly if the store cannot be read.
- **Name lists.** A stored list of names binds as plain strings; a toggle list (assignable roles) binds as the names switched on.
  - A list with nothing left (no categories, every role off) is refused on save rather than meaning "the defaults".
  - A stored category list always keeps "Imported", so projects from the sheet import stay valid.
- **Ranges.** The options validator and the catalog agree at both ends (`SettingsCatalogFacts.TheCatalogRangesAgreeWithTheOptionsValidators`): section page sizes 1 to 100 and not above the largest page, the largest page and open limit 10 to 1000, latest notes 5 to 100, stale uploads 1 to 168 hours, public rate limit 10 to 1000.
  - A saved value that breaks a cross-check (a renewal margin at or above the token lifetime, a section size above the largest page) is refused with the validator's message.
- **Basemap file:** `BasemapApi` uses `Nasha:Basemap:TilesFile` when it is set.
  - When it is empty it reads `current.json` in the basemap container as before.
  - **`current.json` stays as a fallback for one release**, then goes.
  - The choices are the dated `tiles-*.pmtiles` files in the container ([`BasemapTilesChoiceSource`](../../Libs/NashaApi/Basemap/BasemapTilesChoiceSource.cs)); Local lists none.

## 7. Privacy zones (S4)

A list setting of `{name, lat, lon, radiusNm}`:
- Radius 0.1 to 500 nm (25 when missing).
- Latitude -90 to 90, longitude -180 to 180.
- Unique non-empty names (at most 60 characters).
- At most 50 zones, default empty.

**Owner only to read and write**; the API never returns zones to another role.
Removing a zone, moving it or making its radius smaller needs `confirm`, because it can make positions public.

### The public delay row (`DelayCtl.tsx`, `delay-clock.ts`)

The delay is a `ClockDuration` setting (type `clockduration` on the wire): whole minutes, set with a slider and an hh:mm field that stay in step.
Range and meaning: [public passages](public-passages.md#settings-validated-at-startup).

- **Slider:** linear, "Off" at the left end and 72:00 at the right, 5 minute steps (`DELAY_STEP_MINUTES`; the arrow keys move one step).
  The accessible value is spoken as "24 hours 0 minutes" and shown in a readout under the field.
- **Field:** shows and accepts `hh:mm` (minutes always two digits), any whole minute from 00:00 to 72:00; anything else shows "Use a time from 00:00 to 72:00." and sends nothing.
  A value off a 5 minute step stays in the field and the slider sits on the nearest step.
- **Saving:** typing saves when the field loses focus or Enter is pressed; the slider saves 600 ms after it stops.
  Both go through the one save path (ETag, audit first). The server, not the page, asks for the confirmation at 00:00.
- **Notice:** while the saved value is 0 a status region under the field says the public privacy rules are switched off, in plain words.
- The change history shows the value as hh:mm ("48:00 to 24:00").

### The zone dialog (`ZonesEditor.tsx`, `ZoneDialog.tsx`)

The list shows each zone as name, latitude, longitude and radius, with Edit and Remove.
**Add zone** and **Edit** open a native modal `<dialog>` ("Add privacy zone" or "Edit privacy zone"):

1. A map sits at the top. Click it to place the centre; click again to move it. A circle shows the radius to scale and follows the radius as it changes (a GeoJSON polygon on the map, so it scales with zoom). Editing a zone opens the map fitted to its circle.
2. Under the map are **Name**, **Latitude**, **Longitude** and **Radius (nautical miles)** with a slider. A click fills latitude and longitude (rounded to 4 decimals, about 11 m; a click on a repeated copy of the world is wrapped into -180 to 180). Typing in the fields moves the marker, and the map pans only if the marker has left the view.
3. The radius field and the slider stay in sync. The slider is logarithmic (100 steps from 0.1 to 500 nm, each about 9 per cent), so a 25 nm zone is not squeezed to one edge; type for an exact value. Its spoken value is "25 nautical miles".
4. **Save zone** checks the same rules as before (name 1 to 60 characters and unique, latitude, longitude, radius range) and shows the message in an alert inside the dialog. A good zone goes through the usual save path (`model.save`: ETag, audit-first, `confirm` for a move or shrink); nothing about saving changed.
5. **Cancel** or Escape discards the draft and returns focus to the button that opened the dialog. Tab stays inside the dialog.
6. **Where a new zone's map starts.** For Add zone only (never Edit), once the dialog is open, the page asks the browser where it is (`navigator.geolocation`, low accuracy, 8 second timeout, a cached fix up to 5 minutes old; `map/browser-position.ts`) and centres the map there at a regional zoom. It does not place the marker or fill the fields: the person still clicks. If the browser refuses, times out or has no location, the whole-world view stays and nothing is shown. The position lives in memory for that one call: it is never logged, stored, put in a URL or sent anywhere. The site's `Permissions-Policy` allows geolocation for the site itself only (`geolocation=(self)`; see [site plumbing](../architecture/site-plumbing.md)). A person who has already panned or zoomed is not moved when the answer arrives late.
7. On a phone the dialog fills the screen. Light and dark themes, reduced motion and the keyboard are covered like the other maps ([map component](map-component.md)).

- **The radius limits and default** live in `model.ts` (`ZONE_MIN_RADIUS_NM`, `ZONE_MAX_RADIUS_NM`, `ZONE_DEFAULT_RADIUS_NM`); the dialog, the list check and the slider all read them.
- **The map is lazy.** `MapLibreZonePicker` is loaded only when a dialog opens, and the basemap token is asked for then, never when the page loads. The map only fetches tiles; the zone is never sent anywhere else.
- **If the map cannot load** (token refused, no WebGL, the library fails to start) the dialog says "The map could not load; enter the position as numbers." and the number fields still work. A tile or style piece that fails after the map starts shows "The map could not load all of its pieces. You can still enter the position as numbers."
- **Privacy.** The position is shown only to the signed-in Owner on this page. It is not logged, not in a URL, title or storage, and not in any error text. With no zone yet the map shows the whole world unless the browser gives its position (step 6).
- **The draft logic** is plain functions in `zone-draft.ts` (click, typing, slider mapping, validation) and the circle geometry is `map/zone-geo.ts`, both unit tested.

The builder of the public passages reads `Nasha:Public:PrivacyZones`, `Nasha:Public:HoldBackNm` and `Nasha:Public:DelayMinutes`.
Tests use made-up coordinates; the real zone is entered through the page.

## 8. Roles and sign-up stay in Entra

Why: changing roles or the sign-up window needs tenant-wide Microsoft Graph permissions, and Navin chose to keep them out of the app.
The settings page therefore shows, read-only, for the Owner and Editor (A5):

- **Who has which role**: names and roles from the sign-in records the app already keeps (decision #43), no emails, former people left out; a summary, groups by role, a name search and paging, so 100 or more people stay usable (section 8b);
- **Roles** and **Sign-up window**: "Managed in Entra" with a link to the Entra admin center. There is no live value, because reading the window needs a Graph permission; none is requested.

These rows are marked `ReadOnly` with the help text "Change this in the Entra admin center or with NashaApp users (decision #55)".
There is no write endpoint for them and no "Coming soon" switch; `SettingsApiFacts.NoPutOrDeleteAcceptsTheRoleAndSignUpRows` proves a PUT or DELETE is refused for every caller.

## 9. API

All under `/api`, `no-store`, with `staticwebapp.config.json` allowing the `owner` and `editor` roles on `/api/settings*`; the server checks the role again on every call.
Anonymous is 401.
Reads need Editor and show only the rows the caller's role may read (every row but the three Entra rows is Owner only); writes need Owner.

| Call | Does |
|---|---|
| `GET /api/settings` | The categories and every readable setting with its effective value, default, ETag and catalog fields |
| `GET /api/settings/{key}` | One setting |
| `PUT /api/settings/{key}` | Body `{ "value": ..., "confirm": false }`, header `If-Match`; 200 with the new view, 400 (validation, "confirm" or "coming soon"), 412 (stale, with `current`) |
| `DELETE /api/settings/{key}?confirm=` | Reset to default; header `If-Match` |
| `GET /api/settings/changes` | The last 20 changes (key, label, time, kind, a plain summary) for the Home page |
| `GET /api/settings/choices/time-zones` | The fixed list of time zone ids (section 8a); Editor and Owner; `no-store` |
| `GET /api/settings/people?role=&q=&take=&after=` | The people list: counts for every role and a page of names (section 8b); Editor and Owner; `no-store` |

`NashaApp settings list|get|set|reset` does the same from a terminal.
`set` and `reset` are a dry run that prints the setting's ETag; `--apply --if-match <etag>` saves (a change made meanwhile is a conflict), `--confirm` where the setting needs it, `--env prod` with the production guard.
A list value (zones) comes from `--file`, so it never lands in shell history; a bad value is described, never echoed; sensitive lists print as a count.

The audit actor is the owner's object id (`NASHA_OWNER_OBJECT_ID`) on Prod and `local:<user>` elsewhere.

**Hosts:** NashaWeb and NashaFn both check the role **before** the body is read, refuse a body over `SettingsApi.MaxRequestBytes` (32 KB, enforced whatever Content-Length says) with 413, and answer 400 for a missing or `*` `If-Match`.
`SettingsHostFacts` tests this on both.

## 8a. Time zone settings (a menu, not typing)

`Nasha:Tracking:Segments:BoatTimeZone` ("Time zone for nights", the zone the [passage log](passage-log.md) uses to find local midnights) and `Nasha:Logbook:BoatTimeZone` ("Boat time zone", the zone the site shows times in) are **Choice** settings, built by `SettingsCatalog.TimeZone(...)`.
Nobody types an id.

- **The list** is [`TimeZones`](../../Libs/NashaLib/Settings/Domain/TimeZones.cs): the IANA tz database's `zone.tab` (release 2026f, public domain; one canonical id per country region, so Europe/Amsterdam is there) plus `UTC`, 419 ids, committed.
  - It is fixed so the page and the server agree on every machine; `TimeZonesFacts` checks each id resolves with `TimeZoneInfo.FindSystemTimeZoneById` on the machine running the tests (CI on Linux, macOS here), that none repeats, and that both defaults are in it.
  - To refresh it, regenerate from a newer `zone.tab` and run those tests.
- **Validation:** a save is accepted only if the id is in the list, compared exactly (the platform's own lookup is case-sensitive on Linux and not on macOS, so the list is the one rule).
  - The refusal says "must be picked from the list of time zones".
  - The `LogbookOptions` and `SegmentOptions` validators are unchanged and still check a configured value is a real IANA id.
  - A value stored earlier that is not in the list (an alias such as `US/Eastern`) is skipped like any invalid stored value and the default applies, with the setting key in the log.
- **On the wire** the two rows carry `choices: null` and `choiceList: "time-zones"`; the page fetches the list once from `GET /api/settings/choices/time-zones` (about 8 KB, once per page load).
  - Sending the ids in each row would add about 8 KB to every settings list per time zone row; a shared list in the settings response would add it to every list even when no row needs it.
  - The route is the smaller design.
  - It follows the other settings routes: role checked by `SettingsApi`, `no-store`, in NashaWeb and NashaFn.
- **The menu** (`TimeZoneCtl.tsx`, `time-zones.ts`) is a native labelled `<select>` with one `<optgroup>` per region (Africa, America, Antarctica, Asia, Atlantic, Australia, Europe, Indian, Pacific, then Other for UTC).
  - Each option reads `(UTC-05:00) New York (America/New_York)`, and the value saved is the id.
  - Inside a region options are sorted by offset, then city.
  - The offset is the **current** one, worked out in the browser when the menu is built, so a zone in daylight saving shows its summer offset in summer.
  - A native menu has no search, so a keyboard user types the start of the label (the offset) or scrolls.
- **Later the zone will come from the boat:** the menu is the manual setting until the boat reports its own zone. Nothing else changes: the settings keep the same keys and the same stored value (an IANA id).

## 8b. The people list (summary, groups, search, paging)

Read-only, as in section 8; roles are changed in Entra and there is no write path. The page never needs every person at once.

- **Wording:** a signed-in person with no app role is a **Guest** (decision #61), on the page and in the API's text. The page never says "no role".
- **Query:** `GET /api/settings/people?role=&q=&take=&after=`. `role` is `owner`, `editor`, `crew`, `lookout` or `guest` (empty: every group). `q` is a name search, at most 50 characters, case- and accent-insensitive (`PeopleListings.Fold`). `take` is 1 to 50 (default 10). `after` is the `next` marker of the previous page and needs a `role`. The role check (Editor, Owner) runs first on both hosts, before any query text is read; a bad query is a 400 after that.
- **Answer** (`PeopleList` in `Libs/NashaLib/People/Admin/PeopleListings.cs`): `total`, `matching`, and one group per role with `total`, `matching`, `included`, `people` (`name` and the person's app roles) and `next` (null on the last page). Names only: no email, object id or sign-in time, and nothing about a person is logged. A person with two roles sits once, in the first of Owner, Editor, Crew, Lookout, and the row says "also lookout". Former people are left out.
- **First load:** the `Who has which role` row of `GET /api/settings` carries the answer to an empty query: every count, the first 10 of each working role, and no Guests rows (`included: false`). With a search, Guests rows are included; with `role=guest` only that group comes back.
- **Order and paging:** inside a group by folded name, then a one-way hash of the id, so equal names have a fixed order. `next` encodes that sort key, not an offset, so someone who signs in while you page can't repeat or hide a row. A made-up or oversized marker is a 400.
- **Cost:** the server reads the sign-in records and filters in memory (the store has no name index), so one call costs one read of the list; only the page is sent. With 150 people the first load sends 18 rows (`PeopleListingsFacts`, `SettingsHostFacts`).
- **The page** (`PeopleList.tsx`, `people-list.ts`): a summary line ("17 people: 1 Owner, 0 Editors, 3 Crew, 1 Lookout, 12 Guests", Guests left out when there are none), a labelled search that waits 300 ms after typing, a heading per group ("Nobody yet" when empty), Guests folded behind a button with `aria-expanded` ("12 Guests, show them"), "Show 10 more" with "Showing 20 of 130 Guests", and "3 of 40 match" while searching, when every group with a match is open. The groups sit in a focusable, height-limited region. After "Show 10 more" focus moves to the first new row and a polite live region announces the count. Tests: `people-list.test.ts`, `PeopleList.test.tsx`, `e2e/people-list.spec.ts`.

## 10. Not done yet

The settings the site holds its own copy of (see section 3) need:
- A dedicated anonymous endpoint with a fixed list of keys (never `GET /api/settings`) and a front-end change to read it.
- Or, for the photo and PDF limits, the logbook settings response and the upload code.

Also not done: the alarm state machines reading the alert settings and flipping their rows to wired.

**Not verified against Azure:** the Cosmos store is tested through the in-memory container fake and SQLite only.

## 11. The page (`/admin/`)

Built to Prototype C ([plan](../plan/admin-settings.md)); Owner only (the `/admin*` route rule, then the API again).
Code: `Webs/NashaSite/src/components/admin/settings/`, the page `src/pages/admin/index.astro`.
**`/admin/` is the settings page** (there is no separate intro page); the old address `/admin/settings/` answers 301 to `/admin/` through a role-gated rule in `staticwebapp.config.json` (before `/admin*`, owner only).

Nothing about the boat is in the built page: everything loads from `GET /api/settings` after sign-in (the changes list follows once that has answered, so the page load stays within three calls in flight).

- **Layout.** A sidebar (search field, a Home entry, grouped categories with an icon tile each, Up/Down/Home/End move and select, Escape clears the search) and a right pane.
  - On desktop the box is exactly the height under the sticky header (`100dvh - var(--header-h) - 2rem`); only the category list and the pane scroll, each inside itself, and the normal site footer follows below the box: the document scrolls to reveal it, and scrolling inside the sidebar or the pane never moves the document (`overscroll-behavior: contain`).
  - On a phone the sidebar is a grouped list that drills into a category, with a sticky Back, and the page scrolls normally.
  - Switching category returns the pane to the top unless "Remember my place in each category" is on.
- **Rows.** Label, one-line help and the control.
  - Each row saves **immediately** and shows one of:
    - Saving.
    - "Saved" (or "Saved and published" for public text).
    - An error in plain words with Try again.
    - A confirmation panel (alarm settings, lowering the delay, hold-back 0, removing or moving a zone: the server asks, the page shows its words).
    - The conflict panel "Reload their version / Overwrite with mine" (a 412 carries the current value; overwrite sends its ETag).
  - "Reset to default" is a link under a changed row.
  - Rows nothing reads show a "Coming soon" badge and a disabled control; facts, links and the Entra rows have no badge.
  - Provisional defaults carry a "Placeholder value" mark.
- **Privacy zones.** A list editor: add, change and remove a zone (name, latitude, longitude, radius), checked in the browser as well as by the server.
  - The confirmation comes from the server's `confirm` answer and names the zones concerned.
  - Zones are only ever shown to the Owner.
- **Home.** A tile per category and the recently changed list (jumps to the row and flashes it), plus the "This browser" display preferences.
- **Display preferences are per browser**, not boat settings: `localStorage` key `nasha-admin-prefs`, never sent to the server (`prefs.ts`). Today: "Remember my place in each category" (default off).
- **Words on the page.** Nothing the page can show carries a decision number, a requirement id or a "see the guide" pointer: the API response has no source field (the catalog keeps a developer-only `Source` per entry, dropped by the mapping), and `SettingsTextFacts` and `no-references.test.ts` fail if a reference reaches a label, help text, choice, fact, message or fixture.
  - **This guide keeps its decision references: docs are for developers.**
- **Tests.** `model.test.ts` and `prefs.test.ts` (unit), `zone-draft.test.ts`, `ZoneDialog.test.tsx`, `map/zone-geo.test.ts`, `map/zone-style.test.ts`, `no-references.test.ts`, `e2e/admin-settings.spec.ts` (stubs `/api/settings`, axe in light and dark, desktop and phone), `map/browser-position.test.ts`, `e2e/zone-dialog.spec.ts` (the zone dialog, including the browser-position start view: granted (needs a secure context, so it skips on the serverless host and runs against a localhost server), refused, and Edit never asking: opening from Add and Edit, Escape and focus, slider and field in sync, validation, save and cancel, a real click on the map, the map-failure fallback, axe in both themes at 1280, 1024 and 390 px; the basemap files answer 404, so it proves the dialog and the click, not the tiles) and the built-page rules in `dist-tests`.
  - The e2e specs were written but **not run** in the agent sandbox; the page was exercised in a browser against stubbed responses.
