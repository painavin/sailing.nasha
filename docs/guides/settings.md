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
| `Confirmation` | `Always` (alarm thresholds and recipients) or `OnRemoveOrShrink` (privacy zones): a save must carry `confirm: true`. |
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
| `Nasha:Basemap:TilesFile` | choice | empty | `BasemapApi` (section 6) |
| `Nasha:Alerts:Recipients` and the eight thresholds in `SettingKeys` | list, numbers | empty and provisional values | **nothing yet**: the alarm state machines will read them; an unset value keeps today's behaviour |

Everything else (boat name, categories, page sizes, media and token limits and the rest) is in the catalog with its `*Options` default but is **Coming soon** until its consumer reads through the store.

## 4. Storage

One document per area in the `logbook` container, partition `/vesselId`: `type: "setting"`, id `settings:<area>` (`general`, `public`, `map`, `projects`, `media`, `people`, `alerts`, `advanced`), body `{ "values": { "<key>": <value> }, "updatedAt": <epoch ms> }`. `settings:changes` holds the last 20 changes. Local uses the same store over SQLite, or memory (`ISettingsStore`: `CosmosSettingsStore`, `InMemorySettingsStore`). An unknown key in a document (written by a newer build) is left alone.

## 5. Saving

`SettingsService` saves **one setting at a time**:

1. Role: the setting's `EditRole` (Owner). 404 for an unknown key, 400 for a `ReadOnly`, `Fact` or "Coming soon" row.
2. `If-Match`: the setting's own **ETag**, a short hash of its stored value (`"default"` when unset). Saving one setting never stales another's ETag. A stale ETag answers **412** with the current value in the problem body (`current`), so the page can offer "Reload their version" or "Overwrite with mine".
3. Validation against the catalog (type, range, choices, pattern, list shape), then the existing `IValidateOptions<T>` validators of the options section (`ISettingsOptionsCheck`).
4. Confirmation (`confirm: true`) where the catalog asks for it.
5. Write (read, change, write, retried on a racing write), then the **audit entry** (names only), the change list and a reader refresh. An edit that can't be audited fails the request.

`DELETE` is **reset to default**: it removes the stored value and is audited. Setting a value equal to what is stored changes and audits nothing.

Audit actions: `setting.update`, `setting.reset`; for alarms `setting.alarm.update` and `setting.alarm.reset` (with `confirmed` in the fields); for privacy zones `setting.zone.update` with fields such as `zone added: <name>`, `zone removed: <name>`, `zone changed: <name>`. **No coordinate and no recipient address is ever written to the audit log, the changes list or a log line.**

## 6. Reading settings from other code

- `ISettingsReader.GetAsync` returns a snapshot (`Get<T>(key)`: the stored value, else the catalog default). It is **cached for 30 seconds** (`SettingsReader.CacheLifetime`) and refreshed at once after a save in the same process. A clock that jumped back counts as stale.
- `SettingsRefreshService` (NashaApi) reloads every 30 seconds. A failed load is logged as an error, retried, and the last good values (or the defaults) stay in use.
- `services.AddSettingsBackedOptions<T>(section)` lays stored values over the bound options and re-creates them when a value changes, so an **`IOptionsMonitor<T>` consumer sees a saved value with no code change**. Consumers that still take `IOptions<T>` keep the value from host start. Done for `PublicTrackingOptions` and `LifetimeStatsOptions`; their consumers now take `IOptionsMonitor<T>`.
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

`NashaApp settings list|get|set|reset` (`--apply` to save, `--confirm` where needed, `--env prod` with the production guard) does the same from a terminal; sensitive lists print as a count.

## 10. Not done yet

The page ([plan](../plan/admin-settings.md)); wiring the other `*Options` consumers (`IOptionsMonitor`); the alarm state machines reading the alert settings; the public passages builder reading the zones. **Not verified against Azure:** the Cosmos store is tested through the in-memory container fake and SQLite only.
