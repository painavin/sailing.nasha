# Public site values

> Status: **DRAFT** (2026-12-14; `cruisingRegion` added and the region text rule changed, [decision #138](../decisions/README.md#decision-138); the computed `region` and the four map switches, [decision #133](../decisions/README.md#decision-133)). Open item #72, phase 1; [decision #104](../decisions/README.md#decision-104). The one anonymous read that serves stored settings to the public site, and the browser store that caches it.

Some text on the public site is a **setting the Owner edits** in admin ([admin settings](../guides/admin-settings.md)), not a copy in `content/site.ts`.
Phase 1 had one value: the general plans text on the Where we are season card (`Nasha:General:GeneralPlans`, up to 280 characters, plain text; requirements S1). It now also carries the Owner's cruising region text (`Nasha:General:CruisingRegion`, up to 40 characters), four **display switches** for the maps and one **computed** field, `region` (below).

## 1. The read

`GET /api/public/site`: anonymous, no parameters (the query string is never read), `PublicSiteApi` in `Libs/NashaApi/Settings/PublicSiteApi.cs`, routed by NashaWeb (`PublicSiteEndpoints.cs`) and NashaFn (`GetPublicSite.cs`).

```json
{ "generalPlans": "A sentence or two.", "cruisingRegion": "A region name.", "region": "", "geoNamesPublic": false, "geoNamesPrivate": false, "seamapPublic": false, "seamapPrivate": false, "version": "1f3a9c0e" }
```

- **A fixed record, not a view of `GET /api/settings`.** `PublicSiteResponse` has one field per catalog row that is marked `publishes` **and** wired, the **computed fields** named in `PublicSiteApi.ComputedFields` (only `region`; `cruisingRegion` is a catalog field), plus `version`. `PublicSiteApi.FieldKeys` names the catalog key behind each stored field. The test `PublicSiteApiFacts.TheRecordIsPinnedToTheCatalogRowsThatPublishAndAreWired` fails if the catalog's rows, `FieldKeys`, the computed list and the record's fields disagree, so adding a value is a deliberate change in one place each and a computed field cannot join unnoticed.
- **`cruisingRegion` is the Owner's text, verbatim** ([decision #138](../decisions/README.md#decision-138)): the catalog default until the Owner saves one, and empty only if the stored text is empty. The landing page, the boat intro, the Explore card and the Where we are season card show it (the `PublicText` island, `Webs/NashaSite/src/components/PublicText.tsx`); each shows its empty form (no clause, "Being planned." or "Where we are") until the answer arrives, when it fails, or when the text is empty. It is never used for the Where we are heading.
- **`region` is computed, not a setting.** It is the public region text (the state name for a US place, the English country name everywhere else, else empty; [place index](../guides/place-index.md)) at the **last public GPS fix**, shown as the Where we are heading's "Somewhere in …". It is the newest point of the public passages, taken from `IPublicPassageSource`, the same source and filter the public passages answer uses (after the delay, privacy zones trimmed, hold-back applied, a zero delay following the existing rule), so it can never name a place the public cannot see. No public GPS fix, or no name, gives an empty string. If the public source cannot be read the whole answer fails (the host's fixed 500), never a guessed region. It is in the `version` hash with the rest. **This is a value that can reveal a position (a coarse one), so it needs the location rules and an independent review** (open item #118).
- **The four switches** `geoNamesPublic`, `geoNamesPrivate`, `seamapPublic`, `seamapPrivate` (booleans, off by default; the catalog keys `Nasha:Basemap:GeoNamesPublic`, `GeoNamesPrivate`, `SeamapPublic`, `SeamapPrivate`) say whether the GeoNames places and the Seamap seamarks are drawn on the public map and on the private (crew and Owner) map. **They are display switches, not access control:** the map token is anonymous and already reads the whole container, so nothing is hidden by a switch and "this layer is on" tells nobody anything sensitive. A switch never saved is off (the browser also reads anything but `true` as off), and a switch does nothing until its file is chosen ([basemap guide](../guides/basemap.md)).
- **`version`** is the first 8 hex characters of a SHA-256 over the values. It changes exactly when a value does, so the browser can tell a change without ETag or 304 (the static web app may not pass conditional headers through).
- **Fail closed.** The values are read through `ISettingsReader.GetAsync`, as `PublicPassageSource` does. If the settings never loaded or cannot be read, it throws and the host answers its fixed 500; the catalog default (a sample sentence) is never served. The general plans text never saved is returned **empty** (its catalog default is empty); the cruising region never saved is its catalog default. An empty saved text (the Owner cleared it) is a valid answer, returned empty.
- **No content guard.** The Owner is the only editor and the catalog's maximum length is the only limit. The site shows the text as plain text, never as HTML or links.

## 2. Caches (this section owns these numbers)

| Where | Window | Notes |
|---|---|---|
| In memory per host (`PublicSiteApi.CacheLifetime`) | 60 s | Cleared at once when a setting is saved on that host (`WatchSettings`); a read that began before the clear never puts its older answer back. Failures are never kept. |
| Browser and edge (`PublicSiteApi.CacheControl`) | `public, max-age=60` | Success only. Set by the host; the static web app route rule for `/api/public/site` carries only `"methods": ["GET"]` and sits before the `/api/*` no-store rule, so the host header passes through. |
| Region | the same 60 s | The region is computed on a miss of that memory from the public passages source, so it is as stale as the answer plus the passages' own data; a hide on this host does not clear it, the 60 s does. |
| Rate limit | `PublicSiteApi.RateLimitPerMinute`, per caller address | The shared limiter with its own policy name (`RateLimitPolicies.PublicSite`); the limit is `SiteOptions.PublicRateLimitPerMinute`. A refusal is 429 with no-store. |
| Settings reader | `SettingsReader.CacheLifetime` | The store under it; see [admin settings](../guides/admin-settings.md). |

**When a saved text reaches a visitor (worst cases, this is the one place they are stated).** The windows stack: the settings reader (30 s), the server memory (60 s), `max-age` (60 s) and the client throttle (60 s).
- On the host that saved it: about 2 minutes (the save refreshes the reader and clears that host's memory, then `max-age` and the client throttle remain).
- On another host: 3.5 to 4 minutes.
Docs and the catalog therefore say "within a few minutes".

## 3. The browser store

`Webs/NashaSite/src/lib/public-site/`:

- `store.ts`: `createPublicSiteStore` (tested with fakes) and the shared `publicSiteStore()`. The values are the plans text, the cruising region, the computed region and the four switches (`FALLBACK`: no text, every layer off; a missing or non-boolean switch is off; a region text that is missing, not text or longer than `CRUISING_REGION_MAX` / `REGION_MAX` reads as none). localStorage key `nasha.publicSite`, schema version `PUBLIC_SITE_SCHEMA`. The stored entry is `{ schema, version, fetchedAt, values }` and is **validated on every read**: malformed, oversized or another schema counts as empty. The cache holds **only server answers**, never the fallback.
- **Throttle: `PUBLIC_SITE_MIN_REFRESH_MS` (60 s, in `store.ts`).** A refresh is skipped when the cached answer was fetched less than that long ago, and calls in flight are shared. A saved time in the future never throttles.
- **Cached entries expire: `PUBLIC_SITE_MAX_AGE_MS` (24 hours, in `store.ts`).** Older than that, by `fetchedAt`, the entry is dropped when read: the neutral fallback shows and a refresh starts at once (an empty cache is never throttled). A `fetchedAt` in the future counts as now.
- On a changed `version` it updates the cache and notifies subscribers; on any failure it keeps the cache and says nothing to the visitor. A `storage` event keeps other tabs in step.
- `FALLBACK` is neutral: no plans text at all. The card always shows its heading; until a server answer has been seen the text holds its space, and an empty answer closes the space.
- `use-public-site.ts`: `usePublicSite()` (`useSyncExternalStore`) for islands. `GeneralPlans.tsx` is the island inside `SeasonCard.astro`; the built pages carry no plans text (`dist-tests/no-general-plans.test.ts`), so crawlers and link previews see none.
- `start-refresh.ts`: `BaseLayout.astro` starts the refresh on every page, used or not, so the cache is warm for the next page. It waits for the page's own calls to settle first (at most 3 `/api` calls in flight, [site design](site-design.md)).

## Known limits

- The text is shown as plain text, but the server does not strip bidirectional or zero-width characters from it. Accepted: the Owner is the only editor.

## 4. Adding a value

1. In `SettingsCatalog.cs`: mark the row `publishes: true`, add it to `_wiredKeys` and `_consumers` (consumer `PublicSiteApi`), and to `_consumers` in `SettingsCatalogFacts`.
2. Add the field to `PublicSiteResponse`, to `FieldKeys` and to the hash in `PublicSiteApi.ToResponse`, with the same camelCase name.
3. Run `NASHA_UPDATE_OPENAPI=1 dotnet test -m:1`, `pnpm api:types` and `NashaApp settings docs`.
4. Add the field to `PublicSiteValues`, `FALLBACK` (neutral), `parseAnswer` and the island that shows it. Remove the copy in `content/site.ts`.
5. Update the specs: `e2e/season-card.spec.ts` shows the pattern, and every spec that stubs `/api/public/site`.

A value that can reveal a position (a place name, a coordinate) does not belong here without the location rules of [GPS fix processing](gps-fix-processing.md) and an independent review; the computed `region` is the one such value, and it is taken from the public passages so it follows those rules (it is a stored-setting-free exception to step 1 and 2 above: add a computed field to `PublicSiteApi.ComputedFields` and its test, not to the catalog).

## 5. Tests

`Tests/NashaLib.Tests/Hosts/PublicSiteApiFacts.cs`, `Webs/NashaSite/src/lib/public-site/store.test.ts`, `Webs/NashaSite/e2e/season-card.spec.ts`, `Webs/NashaSite/dist-tests/no-general-plans.test.ts`, and the route rule in `PublicSiteApiFacts` (static web app config).
