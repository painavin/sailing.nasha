# Owner settings (the store and its API)

> Status: **DRAFT** (2026-12-10). Decision [#88](../decisions/README.md). Plan and build order: [admin-settings plan](../plan/admin-settings.md). Requirements: A4 (Owner only), A5, S3, S4, S5, N5.

## 1. What it is

Every setting we have thought of, in one **catalog** (`Libs/NashaLib/Settings/Domain/SettingsCatalog.cs`): about 108 records, wired or "Coming soon". A stored value replaces its default; nothing else changes. The page ([plan](../plan/admin-settings.md)) is built on `GET /api/settings`.

## 2. The catalog is the only source of defaults

A [`SettingDefinition`](../../Libs/NashaLib/Settings/Domain/SettingDefinition.cs) holds the key, category, section, label, help text, type, default, range or choices, unit, read and edit roles and these flags:

| Flag | Meaning |
|---|---|
| `Wired` | Something reads the stored value today. Unwired settings show "Coming soon" and **refuse a save**; nothing is invented for them. |
| `Provisional` | The default is the prototype's guess, for the Owner to correct. Values taken from code or docs are not provisional. |
| `Sensitive` | Never logged. The audit entry and the changes list name the setting, never the value. Alarm settings and privacy zones. |
| `Confirmation` | A save must carry `confirm: true` when: `Always` (alarm thresholds and recipients), `OnRemoveOrShrink` (privacy zones, and a stored list that can't be read), `OnDecrease` (any lowering of the public delay, a reset to the default included), `OnZero` (the hold-back distance set to 0). |
| `MinItems` | A list that must not be empty once set (alarm recipients: at least 1). A save below it is refused, and **reading an unset or empty one throws**, never an empty list. |
| `ReadOnly` | Shown, never saved: roles and sign-up (decision #55, section 8). |
| `Publishes` | An edit goes public at once (cruising region, general plans). |
| `Kind` | `Value`, or `Fact`, `Action`, `Link` for rows that show something but hold nothing. |

Types: `bool`, `int`, `decimal`, `text`, `choice`, `duration` (a whole number of its `Unit`), `instant` (ISO 8601 UTC on the wire, epoch milliseconds in the document, decision #83) and `list` (`strings`, `toggles` or `zones`).

**Keys are configuration paths**, so a wired setting overrides its appsettings value: `Nasha:Public:DelayHours`, `Nasha:Stats:Since`, `Nasha:Logbook:BoatTimeZone` and so on. Settings with no `*Options` class use `Nasha:<Area>:<Name>`.

`SettingsCatalogFacts.CatalogDefaultsMatchTheOptionsDefaults` fails if a catalog default and its `*Options` default disagree.

## 3. What is wired today

| Key | Type | Default | Reader |
|---|---|---|---|
| `Nasha:Public:DelayHours` | duration, hours | 24 (24 to 720; the 24 hour floor protects location privacy) | `LifetimeStatsProcessor` and the public passages builder, through `IOptionsMonitor<PublicTrackingOptions>` |
| `Nasha:Public:HoldBackNm` | decimal, nm | 25 (0 to 500) | the public passages builder (not built yet) |
| `Nasha:Public:PrivacyZones` | list of zones | empty | the public passages builder (not built yet) |
| `Nasha:Stats:Since` | instant | 2025-01-01T00:00:00Z | `LifetimeStatsProcessor`, `StatsApi`, through `IOptionsMonitor<LifetimeStatsOptions>` |
| `Nasha:Tracking:Segments:*` (six keys) | duration, decimal | stay 200 m and 30 min, moving 0.5 kn and 10 min, gap 1 h, gate 20 kn (values and ranges in [passage log](passage-log.md)) | `PassageLogProcessor` and `SegmentsApi`, through `IOptionsMonitor<SegmentOptions>` |
| `Nasha:Basemap:TilesFile` | choice | empty | `BasemapApi` (section 6) |
| `Nasha:Alerts:Recipients` and the eight thresholds in `SettingKeys` | list, numbers | empty and provisional values | **not wired: Coming soon.** Nothing reads them yet, so a save would look live and change nothing (a silent weakening in perception). The alarm state machines flip `Wired` when they read them; `SettingsCatalogFacts` lists the consumer of every wired key and fails for a wired key with none. Their confirm and audit path is tested with a catalog that marks them wired |

Everything else (boat name, categories, page sizes, media and token limits and the rest) is in the catalog with its `*Options` default but is **Coming soon** until its consumer reads through the store.

## 4. Storage

One document per area in the `logbook` container, partition `/vesselId`: `type: "setting"`, id `settings:<area>` (`general`, `public`, `map`, `projects`, `media`, `people`, `alerts`, `advanced`), body `{ "values": { "<key>": <value> }, "updatedAt": <epoch ms> }`. `settings:changes` holds the last 20 changes. Local uses the same store over SQLite, or memory (`ISettingsStore`: `CosmosSettingsStore`, `InMemorySettingsStore`). An unknown key in a document (written by a newer build) is left alone.

## 5. Saving

`SettingsService` saves **one setting at a time**:

1. Role: the setting's `EditRole` (Owner). 404 for an unknown key, 400 for a `ReadOnly`, `Fact` or "Coming soon" row.
2. `If-Match`: the setting's own **ETag**, a short hash of its stored value (`"default"` when unset). Saving one setting never stales another's ETag. A stale ETag answers **412** with the current value in the problem body (`current`), so the page can offer "Reload their version" or "Overwrite with mine".
3. Validation against the catalog (type, range, choices, pattern, list shape), then the existing `IValidateOptions<T>` validators of the options section (`ISettingsOptionsCheck`).
4. Confirmation (`confirm: true`) where the catalog asks for it.
5. **Audit first.** An `setting.intent` entry is written before anything is stored; if it can't be written the request fails and **nothing is stored**. Then the value is written (read, change, write, retried on a racing write; a race that lost is a 412, and a `setting.aborted` entry says the intent did not happen). Then the **applied** entry, the change list and a reader refresh. If the applied entry fails the request fails loudly, and the intent entry already names the change.

`DELETE` is **reset to default**: it removes the stored value and is audited. Setting a value equal to what is stored changes and audits nothing.

Audit actions: `setting.intent` and `setting.aborted` (before and instead of the write), then `setting.update`, `setting.reset`; for alarms `setting.alarm.update` and `setting.alarm.reset` (with `confirmed`); for privacy zones `setting.zone.update` with fields such as `zone added: <name>`, `zone removed: <name>`, `zone changed: <name>`. Alarm and delay numbers record `before: 30` and `after: 25` (they are not secret, and the change list shows them); recipients record only a count and a short hash (`recipients after: 2, hash 1a2b3c4d`). **No coordinate and no recipient address is ever written to the audit log, the changes list or a log line**: validation messages for sensitive settings name a position ("Zone 2", "Entry 3"), never the value, because they reach the request log.

## 6. Reading settings from other code

- `ISettingsReader.GetAsync` returns a snapshot (`Get<T>(key)`: the stored value, else the catalog default). It is **cached for 30 seconds** (`SettingsReader.CacheLifetime`) and refreshed at once after a save in the same process. A clock that jumped back counts as stale. The settings page, `GET /api/settings` and the CLI reads all use this cache.
- **`HasLoaded`:** a snapshot says whether the store was ever read. `Current` is the unloaded defaults until then. **`GetAsync` throws if the snapshot never loaded**, and a store failure throws; it never hands back the catalog defaults, which for privacy are the least safe values.
- **Code that publishes must read through the awaited, fail-on-never-loaded path** (`await reader.GetAsync`, or `RefreshAsync` at the top of a run), never through `Current` or a frozen `IOptions<T>`. A CLI run (`NashaApp tracking public`, `tracking stats`) has no refresh service, so it has to call it itself.
- **A stored value is checked as it loads**, not only when saved: a value out of range (a public delay under 24 hours written by a portal edit or an old build) is skipped, so the default applies. A key whose value can't be read (wrong shape) is skipped and **its name, never its value,** is logged; the other settings still load.
- `SettingsRefreshService` (NashaApi) reloads every 30 seconds. A failed load is logged as an error and retried; while the snapshot has never loaded it also logs the fixed critical line "The owner's settings have never loaded..." to alert on, and `HasLoaded` stays false. Last good values stay in use after a later failure.
- `services.AddSettingsBackedOptions<T>(section)` lays stored values over the bound options and re-creates them when a value changes, so an **`IOptionsMonitor<T>` consumer sees a saved value with no code change**. Consumers that still take `IOptions<T>` keep the value from host start. Done for `PublicTrackingOptions`, `LifetimeStatsOptions` and `SegmentOptions`; their consumers now take `IOptionsMonitor<T>`.
- **Basemap file:** `BasemapApi` uses `Nasha:Basemap:TilesFile` when it is set. When it is empty it reads `current.json` in the basemap container as before. **`current.json` stays as a fallback for one release**, then goes. The choices are the dated `tiles-*.pmtiles` files in the container ([`BasemapTilesChoiceSource`](../../Libs/NashaApi/Basemap/BasemapTilesChoiceSource.cs)); Local lists none.

## 7. Privacy zones (S4)

A list setting of `{name, lat, lon, radiusNm}`: radius 0.1 to 500 nm (25 when missing), latitude -90 to 90, longitude -180 to 180, unique non-empty names (at most 60 characters), at most 50 zones, default empty. **Owner only to read and write**; the API never returns zones to another role. Removing a zone, moving it or making its radius smaller needs `confirm`, because it can make positions public. The builder of the public passages reads `Nasha:Public:PrivacyZones`, `Nasha:Public:HoldBackNm` and `Nasha:Public:DelayHours`. Tests use made-up coordinates; the real zone is entered through the page.

## 8. Roles and sign-up stay in Entra

Why: changing roles or the sign-up window needs tenant-wide Microsoft Graph permissions, and Navin chose to keep them out of the app. The settings page therefore shows, read-only, for the Owner and Editor (A5):

- **Who has which role**: names and roles from the sign-in records the app already keeps (decision #43), no emails, former people left out;
- **Roles** and **Sign-up window**: "Managed in Entra" with a link to the Entra admin center. There is no live value, because reading the window needs a Graph permission; none is requested.

These rows are marked `ReadOnly` with the help text "Change this in the Entra admin center or with NashaApp users (decision #55)". There is no write endpoint for them and no "Coming soon" switch; `SettingsApiFacts.NoPutOrDeleteAcceptsTheRoleAndSignUpRows` proves a PUT or DELETE is refused for every caller.

## 9. API

All under `/api`, `no-store`, with `staticwebapp.config.json` allowing the `owner` and `editor` roles on `/api/settings*`; the server checks the role again on every call. Anonymous is 401. Reads need Editor and show only the rows the caller's role may read (every row but the three Entra rows is Owner only); writes need Owner.

| Call | Does |
|---|---|
| `GET /api/settings` | The categories and every readable setting with its effective value, default, ETag and catalog fields |
| `GET /api/settings/{key}` | One setting |
| `PUT /api/settings/{key}` | Body `{ "value": ..., "confirm": false }`, header `If-Match`; 200 with the new view, 400 (validation, "confirm" or "coming soon"), 412 (stale, with `current`) |
| `DELETE /api/settings/{key}?confirm=` | Reset to default; header `If-Match` |
| `GET /api/settings/changes` | The last 20 changes (key, label, time, kind, a plain summary) for the Home page |

`NashaApp settings list|get|set|reset` does the same from a terminal. `set` and `reset` are a dry run that prints the setting's ETag; `--apply --if-match <etag>` saves (a change made meanwhile is a conflict), `--confirm` where the setting needs it, `--env prod` with the production guard. A list value (zones) comes from `--file`, so it never lands in shell history; a bad value is described, never echoed; sensitive lists print as a count. The audit actor is the owner's object id (`NASHA_OWNER_OBJECT_ID`) on Prod and `local:<user>` elsewhere.

**Hosts:** NashaWeb and NashaFn both check the role **before** the body is read, refuse a body over `SettingsApi.MaxRequestBytes` (32 KB, enforced whatever Content-Length says) with 413, and answer 400 for a missing or `*` `If-Match`. `SettingsHostFacts` tests this on both.

## 10. Not done yet

The page ([plan](../plan/admin-settings.md)); wiring the other `*Options` consumers (`IOptionsMonitor`); the alarm state machines reading the alert settings (and flipping their rows to wired); **the public-passages and lifetime-stats processors still take a frozen `IOptions<T>` for the zones, the hold-back and the delay: they must move to `IOptionsMonitor` and await a reader refresh at the start of each run, which comes after the public-passages review fixes merge (review finding 1). Until then a `NashaApp tracking public` run does not see a stored zone, so do not rely on a stored zone for the CLI path.** **Not verified against Azure:** the Cosmos store is tested through the in-memory container fake and SQLite only.
