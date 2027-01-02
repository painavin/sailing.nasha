# Admin settings: how the settings system works

> Feature: [Owner settings](../../features.md#owner-settings).
> Last updated: 2027-01-02 (settings that depend on the new site are set by hand: flagged in the catalog, left out of export and import; earlier: disabled people are left out of the people list; earlier: 2026-12-31 (the boat time zone note no longer mentions a stats-only run; earlier: no item number in the text; earlier: 2026-12-25 (section 11: the file verbs are now `export settings` and `import settings`, owned by the [export design](../export/export-and-backups.md#11-settings-export-and-import-built-refactored-into-the-archive)); earlier: 2026-12-21 (the role order Public, Crew, Lookout, Editor, Owner; earlier: the float plan overdue alarm is dropped; earlier: 2026-12-20 (the .nasha-data paths follow its folder layout; earlier 2026-12-19: a save of a setting a run reads takes the run lock; the run lease setting is gone; the alert list check shared by the page, `settings set` and import; the visitor analytics setting removed; 2026-12-16 the settings search described; 2026-12-11: section 11 export and import; section 9 the Who is alerted card). This is the guide: how the settings store, API and page work. Every setting and its default is in the generated [settings reference](../../guides/settings-reference.md).

## 1. What it is

Every setting we have thought of is one record in the **catalog** (`Libs/NashaLib/Settings/Domain/SettingsCatalog.cs`), wired or "Coming soon".
A stored value replaces its default; nothing else changes.
The page (section 10) is built on `GET /api/settings`.

**The catalog is the only source of defaults, and [settings-reference.md](../../guides/settings-reference.md) is generated from it** (`NashaApp settings docs`; a unit test fails when the two differ).
Never write a default, a range or a "wired" list in another doc: link the setting's entry in the reference, for example `settings-reference.md#nasha-public-holdbacknm` (the anchor is the key in lower case with every non-alphanumeric character replaced by `-`).

**Not verified against Azure:** the Cosmos store is tested through the in-memory container fake and SQLite only.

## 2. The catalog

A [`SettingDefinition`](../../../Libs/NashaLib/Settings/Domain/SettingDefinition.cs) holds the key, category, section, label, help text, type, default, range or choices, unit, read and edit roles and these flags:

| Flag | Meaning |
|---|---|
| `Wired` | Something reads the stored value today. Unwired settings show "Coming soon" and **refuse a save**; nothing is invented for them. |
| `Provisional` | The default is the prototype's guess, for the Owner to correct. Values taken from code or docs are not provisional. |
| `Sensitive` | Never logged. The audit entry and the changes list name the setting, never the value. Alarm settings and privacy zones; the reference prints no sensitive default (their defaults are empty). |
| `Confirmation` | A save must carry `confirm: true` when: `Always` (alarm thresholds and recipients), `OnRemoveOrShrink` (privacy zones, and a stored list that can't be read), `OnDecrease` (any lowering of the public delay, a reset to the default included; setting it to 0 shows the plain words that the public privacy rules go off), `OnZero` (the hold-back distance set to 0). |
| `MinItems` | A list that must not be empty once set (alarm recipients: at least 1). A save below it is refused, and **reading an unset or empty one throws**, never an empty list. |
| `ReadOnly` | Shown, never saved: roles and sign-up (section 8). |
| `Publishes` | The value goes to the public site. Once wired, it is served by the one anonymous read `GET /api/public/site` ([public site values](../site/public-site-values.md)); today that is the general plans only, and an edit reaches visitors within the cache windows stated there. |
| `Kind` | `Value`, or `Fact`, `Action`, `Link` for rows that show something but hold nothing. An `Action` is "Coming soon" until `Wired` is set on it, which means an endpoint behind it works; today only **Process positions** (`Nasha:Tracking:ProcessNow`) is wired. It draws a Process button and a Reprocess button with the confirmation panel (each press queues the work and says it was triggered; the card then follows it by reading the last run about every 5 seconds: queued, going, the result; a Reprocess that fails is aborted, never retried, shown once as an error and then cleared) and a status line instead of a value control ([GPS fix processing §3.7](../tracking/gps-fix-processing.md#37-the-process-positions-card-and-its-routes)). |
| `Consumer` | The class that reads a wired key; shown in the reference's "Used by" column. |

Types: `bool`, `int`, `decimal`, `text`, `choice`, `duration` (a whole number of its `Unit`), `instant` (ISO 8601 UTC on the wire, epoch milliseconds in the document) and `list` (`strings`, `toggles` or `zones`).

**Keys are configuration paths**, so a wired setting overrides its appsettings value (`Nasha:Public:DelayMinutes`, `Nasha:Logbook:BoatTimeZone`). Settings with no `*Options` class use `Nasha:<Area>:<Name>`.

**The wired-key rule.** The wired keys are set in one place (`_wiredKeys` in `SettingsCatalog.cs`) with the consumer of each beside it (`_consumers`).

`SettingsCatalogFacts` lists the consumer type of every wired key and fails for a wired key with none or a consumer name that is not a real class; facts and links are never wired; the only wired action is Process positions, whose consumer is `ProcessApi`.

`SettingsWiringFacts` proves for each wired key that its default is today's value and that a saved value changes the consumer. `SettingsCatalogFacts.CatalogDefaultsMatchTheOptionsDefaults` fails if a catalog default and its `*Options` default disagree, and `TheCatalogRangesAgreeWithTheOptionsValidators` does the same for ranges.

The alarm rows stay "Coming soon" until the alarm state machines read them: a save would look live and change nothing, a silent weakening in perception. Their confirm and audit path is tested with a catalog that marks them wired.

## 3. Adding a setting

A limit that is **not** a setting (a constant fixed in the code) gets `[FixedLimit(area, meaning, unit)]` on the constant instead, so the settings reference lists it under "Constants (not settings)" with its value read from the code; then run `NashaApp settings docs`.

1. Add the entry to `SettingsCatalog.cs` with the helper for its type. Take the default from the `*Options` constant (never retype it) and put the architecture document and section (or the options class) in `Source`; the reference shows it in its Design column.
2. A setting with an `*Options` class: its validator and the catalog range must agree (the two facts above).
3. To wire it: read it through `IOptionsMonitor<T>` (`AddSettingsBackedOptions<T>`, section 6) or `ISettingsReader`; add the key to `_wiredKeys` and `_consumers` in the catalog, and to the consumer table in `SettingsCatalogFacts`; add a case to `SettingsWiringFacts`.
4. Tests: the validator, the confirm path if it has a `Confirmation`, and for a new control the page unit tests and the e2e spec.
5. Run `NashaApp settings docs` and commit `settings-reference.md` (`NASHA_UPDATE_SETTINGS_DOCS=1 dotnet test -m:1` does the same). Link the feature's docs to its entry instead of restating the default.

## 4. Storage

One document per area in the `logbook` container, partition `/vesselId`: `type: "setting"`, id `settings:<area>` (`general`, `public`, `map`, `projects`, `media`, `people`, `alerts`, `advanced`), body `{ "values": { "<key>": <value> }, "updatedAt": <epoch ms> }`.
`settings:changes` holds the last 20 changes.
Local uses the same store over SQLite, or memory (`ISettingsStore`: `CosmosSettingsStore`, `InMemorySettingsStore`).
An unknown key in a document (written by a newer build) is left alone.

## 5. Saving

`SettingsService` saves **one setting at a time**:

1. Role: the setting's `EditRole`. 404 for an unknown key, 400 for a `ReadOnly`, `Fact` or "Coming soon" row.
2. `If-Match`: the setting's own **ETag**, a short hash of its stored value (`"default"` when unset).
   - Saving one setting never stales another's ETag.
   - The hash is of the **normalised** value (`SettingsCodec.Accept`: decoded, then run through `SettingValidator`), the same form the page shows.
     - The list, the save check, the re-check inside the write and the returned state all use it, so a value stored in another spelling (padded text, reordered properties, a missing zone radius) still saves.
     - A stored value that fails validation is skipped and counts as unset: the default applies and its ETag is `"default"`.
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

Alarm and delay numbers record `before` and `after` (they are not secret, and the change list shows them); recipients record only a count and a short hash (`recipients after: 2, hash 1a2b3c4d`).
**No coordinate and no recipient address is ever written to the audit log, the changes list or a log line**: validation messages for sensitive settings name a position ("Zone 2", "Entry 3"), never the value, because they reach the request log.

## 6. Reading settings from other code

- `ISettingsReader.GetAsync` returns a snapshot (`Get<T>(key)`: the stored value, else the catalog default).
  - It is **cached for `SettingsReader.CacheLifetime`** and refreshed at once after a save in the same process.
  - A clock that jumped back counts as stale.
  - The settings page, `GET /api/settings` and the CLI reads all use this cache.
- **`HasLoaded`:** a snapshot says whether the store was ever read.
  - `Current` is the unloaded defaults until then.
  - **`GetAsync` throws if the snapshot never loaded**, and a store failure throws; it never hands back the catalog defaults, which for privacy are the least safe values.
- **Code that publishes must read through the awaited, fail-on-never-loaded path** (`await reader.GetAsync`, or `RefreshAsync` at the top of a run), never through `Current` or a frozen `IOptions<T>`.
  - A CLI run (`tracking stats`) and the public source have no refresh service, so they call it themselves: **`PublicPassageSource` and `LifetimeStatsProcessor` take `IOptionsMonitor<T>` and `await settings.RefreshAsync` at the start of every run; if the store can't be read (or never loaded) the run throws, and nothing is published, stored or audited.**
  - `PublicPassagesSettingsFacts` runs them in a freshly composed process to prove a stored zone, hold-back, delay and start date change the output.
  - A stored list (zones) replaces an appsettings list rather than adding to it.
- **A stored value is checked as it loads**, not only when saved: a value out of range (a public delay above its range written by a portal edit or an old build; the retired `Nasha:Public:DelayHours` key from an older build is ignored, so the default delay applies until it is set again) is skipped, so the default applies.
  - A key whose value can't be read (wrong shape) is skipped and **its name, never its value,** is logged; the other settings still load.
- `SettingsRefreshService` (NashaApi) reloads every `SettingsReader.CacheLifetime`.
  - A failed load is logged as an error and retried; while the snapshot has never loaded it also logs the fixed critical line "The owner's settings have never loaded..." to alert on, and `HasLoaded` stays false.
  - Last good values stay in use after a later failure.
- `services.AddSettingsBackedOptions<T>(section)` lays stored values over the bound options and re-creates them when a value changes, so an **`IOptionsMonitor<T>` consumer sees a saved value with no code change**.
  - Consumers that still take `IOptions<T>` keep the value from host start.
  - Done for `PublicTrackingOptions`, `LifetimeStatsOptions`, `SegmentOptions`, `ProcessOptions`, `LogbookOptions`, `MediaOptions`, `SiteOptions` and `PublicFilesOptions`; their consumers take `IOptionsMonitor<T>`.
- **Two kinds of consumer.** A request handler (`LogbookApi`, `ContainerReadToken`, `StatsApi`, the media stores) reads `CurrentValue` on every call, so a saved value reaches it within the 30 second cache (a save refreshes the process that saved at once).
  - A command or processor (`CleanPendingCommand`, `OrphanScanner`) is a short run with a reader that has loaded nothing, so it awaits `RefreshAsync` first and fails loudly if the store cannot be read.
  - A basemap token already cached keeps the lifetime it was signed with; the next one uses the new value.
- **A save of a setting a processing run reads takes the run lock** (`SettingsCatalog.RunReadKeys`: the splitter rules, the boat time zone, the GeoNames file, the stats start). `SettingsService.ChangeAsync` finds the setting with the caller's roles first (a role outside the list gets Forbidden), then takes the lock of every vessel for 60 seconds, does the audit entries and the store write, and releases it; while a run or another edit holds it the answer is Busy (409). The lease is a constant, not a setting (the lease row is gone from the catalog, and a value saved for it is ignored). See [GPS fix processing, While a run is going](../tracking/gps-fix-processing.md#while-a-run-is-going-design-rule-navin-2026-12-18).
- **Name lists.** A stored list of names binds as plain strings; a toggle list (assignable roles) binds as the names switched on.
  - A list with nothing left (no categories, every role off) is refused on save rather than meaning "the defaults".
- **Ranges.** The options validator and the catalog agree at both ends. A saved value that breaks a cross-check (a renewal margin at or above the token lifetime, a section page size above the largest page) is refused with the validator's message.
- **Basemap file and GeoNames file**: `BasemapProfile` uses `Nasha:Basemap:TilesFile` and the country lookup uses `Nasha:Places:GeoNamesFile`; there is no fallback for either.
  - The choices are the dated `maptiles-<yyyymmdd>.pmtiles` and `geonames-<yyyymmdd>.pmtiles` files in the container ([`DatedFileChoiceSource`](../../../Libs/NashaApi/Basemap/DatedFileChoiceSource.cs)); Local lists none.
  - The setting view carries a `notice` (text, warning, locked) that the page shows under the row: a disabled menu with a plain line when the container has no files, a warning when nothing is chosen or the chosen file is gone, and "Local reads ..." in Local.
  - **Companion settings:** a row can name other settings in `companions` (`SettingDefinition.Companions`, sent as `SettingView.companions`).
    - The page draws each companion as a switch inside the parent row, under its control, as wide as the control with the word at the left and the switch at the right edge (the word is the companion's short `companionLabel`, "Public" or "Private"; the full label stays in the catalog, the search and the settings reference), and lists no row of its own for it; it is still a setting of its own, saved on its own and published as before.
    - The "GeoNames file in use" row holds the two GeoNames place switches (public map, private map) and "Seamap file in use" the two Seamap switches; a missing value is off. Search finds the parent row when a companion matches.
  - **Unit text** (minutes, hours and so on) sits under the number, centred under the number box, so the minus, number and plus stay on one line on a phone; the number box is described by it for a screen reader.

## 7. API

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
| `GET /api/settings/people?role=&q=&take=&after=` | The people list: counts for every role and a page of names (section 9); Editor and Owner; `no-store` |

**CLI.** `NashaApp settings list|get|set|reset` does the same from a terminal; `export` and `import` move all of them as one file ([section 11](#11-export-and-import)).

`set` and `reset` are a dry run that prints the setting's ETag; `--apply --if-match <etag>` saves (a change made meanwhile is a conflict); the dry run says when a change loosens an alarm or privacy setting and `--apply` accepts it; `--env prod` with the production guard.

A list value (zones) comes from `--file`, so it never lands in shell history; a bad value is described, never echoed; sensitive lists print as a count. The audit actor is the owner's object id (`NASHA_OWNER_OBJECT_ID`) on Prod and `local:<user>` elsewhere.

**`NashaApp settings docs`** writes `docs/guides/settings-reference.md` from the in-code catalog (no `--env`, no database); `--check` writes nothing and exits non-zero when the committed file is stale; `--output <file>` writes elsewhere.

**Hosts:** NashaWeb and NashaFn both check the role **before** the body is read, refuse a body over `SettingsApi.MaxRequestBytes` (enforced whatever Content-Length says) with 413, and answer 400 for a missing or `*` `If-Match`.
`SettingsHostFacts` tests this on both.

## 8. Roles and sign-up stay in Entra

Why: changing roles or the sign-up window needs tenant-wide Microsoft Graph permissions, and Navin chose to keep them out of the app.
The settings page therefore shows, read-only, for the Owner and Editor:

- **Who has which role**: names and roles from the sign-in records the app already keeps, no emails, disabled people left out; a summary, groups by role, a name search and paging, so 100 or more people stay usable (the people list, section 9);
- **Roles** and **Sign-up window**: "Managed in Entra" with a link to the Entra admin center. There is no live value, because reading the window needs a Graph permission; none is requested.

These rows are marked `ReadOnly` with the help text "Change this in the Entra admin center or with NashaApp users".
There is no write endpoint for them and no "Coming soon" switch; `SettingsApiFacts.NoPutOrDeleteAcceptsTheRoleAndSignUpRows` proves a PUT or DELETE is refused for every caller.

## 9. Special controls

### Privacy zones

A list setting of `{name, lat, lon, radiusNm}`. The radius, latitude and longitude ranges, the unique non-empty names, the name length and the most zones allowed are checked by `PrivacyZones.cs`; the default is empty ([reference entry](../../guides/settings-reference.md#nasha-public-privacyzones)).

**Owner only to read and write**; the API never returns zones to another role.
Removing a zone, moving it or making its radius smaller needs `confirm`, because it can make positions public.
The builder of the public passages reads the zones, the hold-back and the delay (what each does: [GPS fix privacy §14](../tracking/gps-fix-privacy.md#14-settings-of-privacy)).
Tests use made-up coordinates; the real zone is entered through the page.

**The zone dialog (`ZonesEditor.tsx`, `ZoneDialog.tsx`).** The list shows each zone as name, latitude, longitude and radius, with Edit and Remove.
**Add zone** and **Edit** open a native modal `<dialog>` ("Add privacy zone" or "Edit privacy zone"):

1. A map sits at the top. Click it to place the centre; click again to move it. A circle shows the radius to scale and follows the radius as it changes (a GeoJSON polygon on the map, so it scales with zoom). Editing a zone opens the map fitted to its circle.
2. Under the map are **Name**, **Latitude**, **Longitude** and **Radius (nautical miles)** with a slider.
   - A click fills latitude and longitude (rounded to 4 decimals, about 11 m; a click on a repeated copy of the world is wrapped into -180 to 180).
   - Typing in the fields moves the marker, and the map pans only if the marker has left the view.
3. The radius field and the slider stay in sync. The slider is logarithmic across the radius limits, so a mid-sized zone is not squeezed to one edge; type for an exact value. Its spoken value is "25 nautical miles".
4. **Save zone** checks the same rules as the server (name, latitude, longitude, radius range) and shows the message in an alert inside the dialog. A good zone goes through the usual save path (`model.save`: ETag, audit-first, `confirm` for a move or shrink).
5. **Cancel** or Escape discards the draft and returns focus to the button that opened the dialog. Tab stays inside the dialog.
6. **Where a new zone's map starts.** For Add zone only (never Edit), once the dialog is open, the page asks the browser where it is (`navigator.geolocation`, low accuracy, 8 second timeout, a cached position up to 5 minutes old; `map/browser-position.ts`) and centres the map there at a regional zoom.
   - It does not place the marker or fill the fields: the person still clicks. If the browser refuses, times out or has no location, the whole-world view stays and nothing is shown.
   - The position lives in memory for that one call: it is never logged, stored, put in a URL or sent anywhere. The site's `Permissions-Policy` allows geolocation for the site itself only (`geolocation=(self)`; see [site plumbing](../site/site-plumbing.md)).
   - A person who has already panned or zoomed is not moved when the answer arrives late.
7. On a phone the dialog fills the screen. Light and dark themes, reduced motion and the keyboard are covered like the other maps ([map component](../site/where-we-are.md)).

- **The radius limits and default** live in `model.ts` (`ZONE_MIN_RADIUS_NM`, `ZONE_MAX_RADIUS_NM`, `ZONE_DEFAULT_RADIUS_NM`); the dialog, the list check and the slider all read them.
- **The map is lazy.** `MapLibreZonePicker` is loaded only when a dialog opens, and the basemap token is asked for then, never when the page loads. The map only fetches tiles; the zone is never sent anywhere else.
- **If the map cannot load** (token refused, no WebGL, the library fails to start) the dialog says "The map could not load; enter the position as numbers." and the number fields still work.
  - A tile or style piece that fails after the map starts shows "The map could not load all of its pieces. You can still enter the position as numbers."
- **Privacy.** The position is shown only to the signed-in Owner on this page. It is not logged, not in a URL, title or storage, and not in any error text. With no zone yet the map shows the whole world unless the browser gives its position (step 6).
- **The draft logic** is plain functions in `zone-draft.ts` (click, typing, slider mapping, validation) and the circle geometry is `map/zone-geo.ts`, both unit tested.

### The boat time zone follows the boat

`Nasha:Logbook:BoatTimeZone` ("Boat time zone": the zone the site shows times to the crew in; the splitter ([GPS fix processing §5.3](../tracking/gps-fix-processing.md#53-the-splitter-legstaysplitter)) finds local midnights in the zone where the boat is and uses this one only when no zone can be found from a position) is **written by the system**, never by a person.

- **How it is derived:** [`BoatTimeZoneDeriver`](../../../Libs/NashaLib/Tracking/BoatTimeZoneDeriver.cs) is called by `ProcessRunner` once, after a passage log step that finished and handled new GPS fixes.
  - It takes the **last valid GPS fix the run handled** (`SegmentsRun.LastGpsFix`, internal so a position is never serialised) and does one `IPositionZones` lookup (the lookup the splitter uses), however many GPS fixes the run handled.
  - It writes only when that zone differs from the stored one. The same zone, a position the lookup cannot place (open sea answers a fixed-offset `Etc/` zone, which counts as no answer) and a run with no new GPS fix (a kind change, an end-of-Leg mark, nothing new) all write nothing and keep the stored zone.
    - A Reprocess handles every GPS fix, so it re-derives from the newest one.
  - It runs for the real boat only, never the simulated vessel. If nothing was ever stored the default applies (`LogbookOptions.DefaultBoatTimeZone`, a code constant).
- **Where it lives:** the row stays in the catalog (so the reader and `IOptionsMonitor<LogbookOptions>` carry it to every consumer) as a read-only, system-written row (`SettingDefinition.SystemWritten`, `ReadOnly`). The write goes through `ISettingsStore.UpdateAsync` into the General document.
  - A save or reset through the API or the CLI is refused as read-only, an import file naming it is refused, and an export leaves it out.
  - The audit entries (`setting.intent`, then `setting.update`, or `setting.aborted`) name the field only, with the actor `system`; never the zone or a position.
- **On the page** the row is shown as information (its `kind` on the wire is `fact`) with the stored zone; there is no control.
- **Privacy:** the zone says roughly where the boat is now, so it is crew-only. It is in the signed-in logbook settings response (`boatTimeZone`) and never in a public answer; the public sees UTC. A test pins that no public type has a time zone property.

### The people list (summary, groups, search, paging)

Read-only, as in section 8; roles are changed in Entra and there is no write path. The page never needs every person at once.

- **Wording:** a signed-in person with no app role is a **Guest**, on the page and in the API's text. The page never says "no role".
- **Query:** `GET /api/settings/people?role=&q=&take=&after=`. `role` is `owner`, `editor`, `crew`, `lookout` or `guest` (empty: every group).
  - `q` is a name search, at most 50 characters, case- and accent-insensitive (`PeopleListings.Fold`). `take` is 1 to 50 (default 10). `after` is the `next` marker of the previous page and needs a `role`.
  - The role check (Editor, Owner) runs first on both hosts, before any query text is read; a bad query is a 400 after that.
- **Answer** (`PeopleList` in `Libs/NashaLib/People/Admin/PeopleListings.cs`): `total`, `matching`, and one group per role with `total`, `matching`, `included`, `people` (`name` and the person's app roles) and `next` (null on the last page).
  - Names only: no email, object id or sign-in time, and nothing about a person is logged. A person with two roles sits once, in the highest of Owner, Editor, Lookout, Crew, and the row says "also crew".
  - Disabled people are left out.
- **First load:** the `Who has which role` row of `GET /api/settings` carries the answer to an empty query: every count, the first 10 of each working role, and no Guests rows (`included: false`). With a search, Guests rows are included; with `role=guest` only that group comes back.
- **Order and paging:** inside a group by folded name, then a one-way hash of the id, so equal names have a fixed order. `next` encodes that sort key, not an offset, so someone who signs in while you page can't repeat or hide a row. A made-up or oversized marker is a 400.
- **Cost:** the server reads the sign-in records and filters in memory (the store has no name index), so one call costs one read of the list; only the page is sent. With 150 people the first load sends 18 rows (`PeopleListingsFacts`, `SettingsHostFacts`).
- **The page** (`PeopleList.tsx`, `people-list.ts`):
  - a summary line ("17 people: 1 Owner, 0 Editors, 1 Lookout, 3 Crew, 12 Guests", Guests left out when there are none)
  - a labelled search that waits 300 ms after typing
  - a heading per group ("Nobody yet" when empty)
  - Guests folded behind a button with `aria-expanded` ("12 Guests, show them")
  - "Show 10 more" with "Showing 20 of 130 Guests"
  - and "3 of 40 match" while searching
  - when every group with a match is open.
  - The groups sit in a focusable, height-limited region. After "Show 10 more" focus moves to the first new row and a polite live region announces the count. Tests: `people-list.test.ts`, `PeopleList.test.tsx`, `e2e/people-list.spec.ts`.

### The "Who is alerted" card (alarm recipients and the Pushover token)

The **Alarm recipients, in order** row (`Nasha:Alerts:Recipients`) is not a list of words: it holds **person ids** in escalation order and is drawn as a card (`AlertPeopleCard.tsx`). The people, their channels and the masked email come from `GET /api/alerts/people`; the key and an unmasked email are never sent. The full flow, routes and rules are in [alarm delivery](../notify/alarm-delivery.md); in short:

- **The list:** Move up, Move down and Remove from list save the setting, so they ask for the alarm confirmation and are audited like every alarm setting. **Add to the alert list** offers anyone who has subscribed and is not yet on it; the server refuses anyone else, on the page, on `settings set` and on an import. Removing someone from the list does not unsubscribe them.
- **Per person:** the Pushover state and since when, the masked alert email (add, replace, remove), and **Remove subscriber**, which clears their stored key and says plainly that it does not unsubscribe them at Pushover.
- **Your own Pushover alarms:** the same Subscribe or Unsubscribe as the Account page.
- **Check subscribers:** asks Pushover about every stored key (nothing is sent), removes the ones it no longer accepts and says so per person.
- **Pushover application token:** a password field that is never prefilled and is cleared after saving; it shows only "Set on <date>" or "Not set". It is a secret, so it is not a catalog setting: it goes through `ISecretStore` and is never returned, logged or audited.
- **Pushover subscription address** (`Nasha:Alerts:PushoverSubscriptionUrl`) is the ordinary text row below the card, with the alarm confirmation. Without it nobody can subscribe.

Tests: `alert-people.test.ts`, `e2e/alert-people.spec.ts`, and the facts listed in [alarm delivery §17](../notify/alarm-delivery.md#17-tests).

## 10. The page (`/admin/`)

Owner only (the `/admin*` route rule, then the API again).
Code: `Webs/NashaSite/src/components/admin/settings/`, the page `src/pages/admin/index.astro`.
**`/admin/` is the settings page** (there is no separate intro page); the old address `/admin/settings/` answers 301 to `/admin/` through a role-gated rule in `staticwebapp.config.json` (before `/admin*`, owner only).

### The page: design choices and categories

What Navin decided (2026-12-10), and what it means for the page:

- **The look.** The page works like the macOS System Settings and Windows 11 Settings apps: a sidebar of categories with a search box, grouped rows (label, one-line description, control), and a save per row.
- **Every setting we have thought of is on the page, even when the backend is not built.** An unwired setting is greyed out with a "Coming soon" badge, and search finds all of them.
- **Saves are immediate, per row.** Public text publishes without a Publish step: the general plans text is saved, audited like any setting write, and served to visitors within the cache windows of [public site values](../site/public-site-values.md); the cruising region is served the same way (`cruisingRegion`) and shown verbatim on the landing page and the season card.
- **Prototype C was chosen** after layout prototypes A (macOS style) and B (Windows style) were built and compared. The real page is built to C and the prototype pages are deleted. C means:
  - A's left navigation and search.
  - A **Home** entry at the top of the navigation, with B's category tiles and recently changed list.
  - Windows-style scrolling: the navigation stays in view and only the right pane scrolls.
  - On a phone, an iOS-style drill-in list with a sticky Back.
  - A's inset grouped rows. An edit conflict offers "Reload their version" or "Overwrite with mine".
- **Display preferences are per browser**, not boat settings: they live in the browser, not the settings store.
- **All settings live in one store**, including the basemap file name ([basemap guide](../mapping/basemap-and-places.md); section 6).
- **Roles and sign-up stay in Entra** (section 8).
- **Secrets and Bicep values are never stored** in the settings store; the About category only shows read-only facts about the Azure setup.

**The categories.** The group and category names come from [`SettingDefinition.cs`](../../../Libs/NashaLib/Settings/Domain/SettingDefinition.cs) (`SettingCategory` and its `Group`); the counts per category are in the [settings reference](../../guides/settings-reference.md).

| Group | Category | Holds |
|---|---|---|
| The boat | General | Boat time zone, cruising region and general plans (the season card), and the contact form address |
| | Public and privacy | The public delay, keeping clear of the boat's current position, the public location override, privacy zones, the public passages list (per-passage visibility: this row stays "Coming soon"; the Owner hides one passage with the eye on its card instead, [GPS fix privacy §9](../tracking/gps-fix-privacy.md#9-hiding-a-passage)), the AIS reminder, share-link defaults, public camera rules, and the fact that photo locations are always removed |
| | Map and tracking | The basemap file in use and its refresh, the default map view, the passage detector (legs, stays, tracks), position processing and its timing, the lifetime stats start, and timelapse overlays |
| The logbook | Projects | Project categories, who can be assigned tasks, page sizes and limits, and due-date reminders |
| | Media | Upload and read link lifetimes, upload block size, the stale-upload age, the photo and PDF size limits and the photo long edge |
| People and alerts | People and access | Read-only: roles and the sign-up window (links to Entra) and who has which role. Coming soon: invitations, crew access by dates aboard, and the audit log link |
| | Alerts and devices | Alarm recipients and escalation (wired), the **Test alarm** row (a button that rings everyone on the list, with live status and the last results; the weekly test stays "Coming soon"), quiet hours, alarm thresholds, offline rules, and the boat devices allowed to check in |
| System | Advanced | Tunable limits (basemap token lifetime and rate limit, the public rate limit, page maxima, newest notes), the simulated-vessel switch, export and reset |
| | About | Version, build, environment and read-only facts about the Azure setup |

### How the page works

Nothing about the boat is in the built page: everything loads from `GET /api/settings` after sign-in (the changes list follows once that has answered, so the page load stays within three calls in flight).
Settings the site holds its own copy of (for example the contact form address) stay "Coming soon" until the site reads them from an anonymous endpoint with a fixed list of keys, never `GET /api/settings`.

- **Layout.** A sidebar (search field, a Home entry, grouped categories with an icon tile each, Up/Down/Home/End move and select, Escape clears the search) and a right pane.
  - On desktop the box is exactly the height under the sticky header (`100dvh - var(--header-h) - 2rem`); only the category list and the pane scroll, each inside itself, and the normal site footer follows below the box: the document scrolls to reveal it, and scrolling inside the sidebar or the pane never moves the document (`overscroll-behavior: contain`).
  - On a phone the sidebar is a grouped list that drills into a category, with a sticky Back, and the page scrolls normally.
  - Switching category returns the pane to the top unless "Remember my place in each category" is on.
- **Search** (`matchesQuery` and `searchSettings` in `Webs/NashaSite/src/components/admin/settings/model.ts`). It runs in the browser over the settings already loaded; there is no server call.
  - The query is lowercased and split on spaces. Every word must appear in the setting, in any order, as a substring ("zon" finds "zone").
  - It looks at the label, the help text, the section, the category label, the unit and the catalog's `keywords` (the place to add a synonym).
  - Unwired ("Coming soon") settings are found too. There is no ranking and no typo tolerance: results come in catalog order, grouped as on a normal page, under "Results for ..." with a screen-reader count.
  - An empty or blank query shows the normal page; starting or clearing a search scrolls the pane to the top.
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
- **Privacy zones.** A list editor with the dialog above, checked in the browser as well as by the server. The confirmation comes from the server's `confirm` answer and names the zones concerned. Zones are only ever shown to the Owner.
- **Home.** A tile per category and the recently changed list (jumps to the row and flashes it), plus the "This browser" display preferences.
- **Display preferences are per browser**, not boat settings: `localStorage` key `nasha-admin-prefs`, never sent to the server (`prefs.ts`). Today: "Remember my place in each category".
- **Words on the page.** Nothing the page can show carries a decision number, a requirement id or a "see the guide" pointer: the API response has no design field (the catalog keeps a developer-only design reference, `Source`, per entry, dropped by the mapping), and `SettingsTextFacts` and `no-references.test.ts` fail if a reference reaches a label, help text, choice, fact, message or fixture.
  - **This guide keeps its decision references: docs are for developers.** The generated reference lists `Source` for the same reason.
- **Tests.**
  - `model.test.ts` and `prefs.test.ts` (unit), `zone-draft.test.ts`, `ZoneDialog.test.tsx`, `map/zone-geo.test.ts`, `map/zone-style.test.ts`, `no-references.test.ts`.
  - `e2e/admin-settings.spec.ts` (stubs `/api/settings`, axe in light and dark, desktop and phone) and `map/browser-position.test.ts`.
  - `e2e/zone-dialog.spec.ts`, the zone dialog, including the browser-position start view: granted (needs a secure context, so it skips on the serverless host and runs against a localhost server), refused, and Edit never asking.
    - It covers opening from Add and Edit, Escape and focus, slider and field in sync, validation, save and cancel, a real click on the map, the map-failure fallback, axe in both themes at three widths.
    - The basemap files answer 404, so it proves the dialog and the click, not the tiles.
  - The built-page rules in `dist-tests`, and `SettingsReferenceFacts` (the generated reference).
  - The e2e specs run in the agent sandbox with `NASHA_E2E_SERVERLESS=1` (see [e2e specs](../../guides/e2e-specs.md)); the page was exercised in a browser against stubbed responses.

## 11. Export and import

Every setting that can be changed moves in and out of one JSON file, so a new site can be configured from a file and a lost configuration can be restored. They cover the settings that are wired, of kind Value and not read-only; facts, actions, links, "coming soon" rows and read-only rows are skipped, and the export says how many. This section owns the **file format** and the import rules; the **verbs** (`NashaApp export settings`, `NashaApp import settings <file>`, and the same step inside a whole-archive `export` and `import`) are owned by the [export and backups design, section 11](../export/export-and-backups.md#11-settings-export-and-import-built-refactored-into-the-archive). The old `settings export` and `settings import` verbs no longer exist. Code: [`SettingsFile.cs`](../../../Libs/NashaLib/Settings/Domain/SettingsFile.cs) (format), [`SettingsTransfer.cs`](../../../Libs/NashaLib/Export/Settings/SettingsTransfer.cs) (plan and apply), [`SettingsExporter.cs`](../../../Libs/NashaLib/Export/Settings/SettingsExporter.cs) and [`SettingsImporter.cs`](../../../Libs/NashaLib/Export/Settings/SettingsImporter.cs) (the part).

```bash
NashaApp export settings [--out <path>] [--template] [--env local|prod]
NashaApp import settings <path> [--apply] [--env local|prod]
```

- **export** writes the current effective values (the stored value, or the default when nothing is stored).
  - `--template` writes the catalog defaults instead and reads no stored value. The default path is `<repo root>/.nasha-data/settings/settings-<env>.json`.
  - On prod it needs the typed `prod` **and** the owner sign-in check, like an apply, because the file holds real zones and emails (`settings list` still needs only the typed word). Any `--out` path is accepted.
- **import** is a **dry run unless `--apply`**: it prints a diff and writes nothing.
  - On prod, the dry run and `--apply` both need the typed `prod` and the owner sign-in check. **Environment check:** the file's `exportedFrom` must match `--env`; if it differs the dry run prints a warning (and `--apply` still goes ahead: it is the confirmation).
  - A file with no `exportedFrom` (the short form) is not checked. The audit actor is the owner's object id on prod and `local:<user>` elsewhere.

### The file

UTF-8 without a BOM, LF line endings, 2-space indentation, a trailing newline, written with `System.Text.Json`. Areas, sections and keys appear in the order of the [settings reference](../../guides/settings-reference.md) and use its area slugs (`general`, `public`, `map`, ...) and section titles, so the two cannot disagree (a test compares them).

```json
{
  "format": "nasha-settings",
  "exportedFrom": "local",
  "areas": {
    "public": {
      "When places become public": {
        "Nasha:Public:DelayMinutes": {
          "label": "Public delay after departure",
          "value": 1440,
          "default": 1440,
          "unit": "minutes",
          "range": "0 to 4320"
        }
      }
    }
  }
}
```

Import reads **only** `value`; `label`, `default`, `unit`, `range` and `exportedFrom` are for the reader. An entry written in the long form with no `value` is an error (it names the key, so it can never mean "absent"). A hand-written file may use the short form, `"Nasha:Public:DelayMinutes": 1440`.

Anything unknown is an error, never skipped: a top-level property, area, section, key, a property inside an entry, a repeated key, a key under the wrong area or section. The largest file import reads is the constant `SettingsFile.MaxImportBytes`, listed in the [reference](../../guides/settings-reference.md).

### What import does

1. **Validate everything first, write nothing until all is valid.** Every entry goes through the same validation as `set` (type, range, patterns, list item rules, read-only, wired), and the options validators are run over the whole set. One invalid entry refuses the whole file; the message names the key and the reason and never the value.
2. **Loosenings are marked, not gated**: an alarm setting, lowering the public delay or setting it to 0, setting the hold-back to 0, removing or shrinking a privacy zone.
   - The dry run marks each one "loosens an alarm or privacy setting" and counts them; `--apply` alone saves them. An empty or invalid alarm recipient list is refused (a read of unset recipients throws), and so is a list that adds anyone who has not subscribed ([alarm-delivery 6.2](../notify/alarm-delivery.md#62-who-is-alerted)).
3. **Unchanged keys write nothing.** A key whose file value equals the value in force is "unchanged".
4. **Only the keys in the file are written.** There is no reset-everything option; a key the file leaves out is left alone.
5. **Concurrency.** The plan records each key's ETag, and each key is saved through `SettingsService` with that ETag, exactly like `set --if-match`.
   - A key changed since the plan is refused with "run the dry run again". Writes go **one key at a time**, tightening changes first (`SettingsTransfer.IsTightening`: a delay or hold-back that is not lowered, compared as numbers, or zones only added or grown) and everything else after in catalog order, so a run that reads the settings between two writes never sees a looser delay without its zone; a change that cannot be classified counts as loosening.
   - Each with its own intent and applied audit entries (names and counts only, as for `set`); the first failure stops the run, the output says what was written and what was not, and the command exits with an error.
6. **No sensitive value is ever shown.** The diff shows old and new values for ordinary settings. For anything marked sensitive (alarm recipients and thresholds, privacy zones, the contact address) it shows only the kind of change and counts. Nothing logs a value.

Example (dry run on a made-up file):

```text
  change   Nasha:Public:DelayMinutes: 2160 -> 1500, loosens an alarm or privacy setting
  change   Nasha:Public:HoldBackNm: 25 -> 40
  change   Nasha:Public:PrivacyZones: 1 entries -> 0 entries, loosens an alarm or privacy setting
Totals: 3 changed, 30 unchanged, 2 loosening, 0 invalid.
Dry run: nothing was written. Add --apply to save these changes. Lines marked "loosens" lower an alarm or privacy protection; --apply saves them too.
```

### Settings set by hand in a new site

A setting can carry `SetByHand`, a one-line reason in [`SettingDefinition`](../../../Libs/NashaLib/Settings/Domain/SettingDefinition.cs), when its value depends on the new site's own state. A setting is carried unless flagged, so a new setting is never dropped quietly. Flagged today: `Nasha:Alerts:Recipients` (only people who subscribed to Pushover can be listed, and a new site has none) and `Nasha:Basemap:TilesFile`, `Nasha:Basemap:SeamapFile`, `Nasha:Places:GeoNamesFile` (their choices can only be listed by the running site, and a new site has no map files yet). The alert rule itself is unchanged: the settings page, `settings set` and any file still refuse a list with anyone who has not subscribed.

- **Export** leaves flagged settings out (counted with the skipped rows) and names them with their reasons.
- **Import** never checks or writes a flagged setting, even when an older file or archive holds one, and never fails because of one. The dry run ends with `Set these by hand on the settings page: <key> (<reason>); ...`. The other settings are validated and applied as above, and one bad value among them still refuses the whole file.
- One code path serves `export settings`, `import settings <file>` and the settings part of a whole archive (`SettingsTransfer`). A test in `SettingsCatalogFacts` requires the flag on any setting with a `ChoiceSource` and on the alert recipients, so the next setting like these cannot pass quietly. The [settings reference](../../guides/settings-reference.md) shows the flag in the Notes column.

### The file holds personal data

An export holds real locations (privacy zones) and email addresses. The verbs accept any path; the default is `<repo root>/.nasha-data/` (git-ignored), and the export says to keep the file there or outside the repository. A new export file is created owner-only (mode 0600) where the system supports it. Never commit it, paste it, or put it in a ticket.

Writes are not locked against the process runner; the order above is the mitigation. Not done yet: the short 0644 window on an existing export, a bounded read of special files, marking invitation emails sensitive, and one audit marker per import.

Today only two alarm settings are wired, the recipients and the escalation time (`Nasha:Alerts:Recipients`, `Nasha:Alerts:EscalateMinutes`; read by the test alarm, [alarm delivery](../notify/alarm-delivery.md)), so only those two can be in the file; the other `Nasha:Alerts:*` rows are not wired and the rules above are already in force for when they are.
