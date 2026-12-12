# Public site values

> Status: **DRAFT** (2026-12-11). Open item #72, phase 1; [decision #104](../decisions/README.md#decision-104). The one anonymous read that serves stored settings to the public site, and the browser store that caches it.

Some text on the public site is a **setting the Owner edits** in admin ([admin settings](../guides/admin-settings.md)), not a copy in `content/site.ts`.
Phase 1 has one value: the general plans text on the Where we are season card (`Nasha:General:GeneralPlans`, up to 280 characters, plain text; requirements S1).

## 1. The read

`GET /api/public/site`: anonymous, no parameters (the query string is never read), `PublicSiteApi` in `Libs/NashaApi/Settings/PublicSiteApi.cs`, routed by NashaWeb (`PublicSiteEndpoints.cs`) and NashaFn (`GetPublicSite.cs`).

```json
{ "generalPlans": "A sentence or two.", "version": "1f3a9c0e" }
```

- **A fixed record, not a view of `GET /api/settings`.** `PublicSiteResponse` has one field per catalog row that is marked `publishes` **and** wired, plus `version`. `PublicSiteApi.FieldKeys` names the catalog key behind each field. The test `PublicSiteApiFacts.TheRecordIsPinnedToTheCatalogRowsThatPublishAndAreWired` fails if the catalog's rows, `FieldKeys` and the record's fields disagree, so adding a value is a deliberate change in one place each.
- **`version`** is the first 8 hex characters of a SHA-256 over the values. It changes exactly when a value does, so the browser can tell a change without ETag or 304 (the static web app may not pass conditional headers through).
- **Fail closed.** The values are read through `ISettingsReader.GetAsync`, as `PublicPassageSource` does. If the settings never loaded or cannot be read, it throws and the host answers its fixed 500; the catalog default (a sample sentence) is never served. A text that was never saved is returned **empty**, not the default. An empty saved text (the Owner cleared it) is a valid answer, returned empty.
- **No content guard.** The Owner is the only editor and the catalog's maximum length is the only limit. The site shows the text as plain text, never as HTML or links.

## 2. Caches (this section owns these numbers)

| Where | Window | Notes |
|---|---|---|
| In memory per host (`PublicSiteApi.CacheLifetime`) | 60 s | Cleared at once when a setting is saved on that host (`WatchSettings`); a read that began before the clear never puts its older answer back. Failures are never kept. |
| Browser and edge (`PublicSiteApi.CacheControl`) | `public, max-age=60` | Success only. Set by the host; the static web app route rule for `/api/public/site` carries only `"methods": ["GET"]` and sits before the `/api/*` no-store rule, so the host header passes through. |
| Rate limit | `PublicSiteApi.RateLimitPerMinute`, per caller address | The shared limiter with its own policy name (`RateLimitPolicies.PublicSite`); the limit is `SiteOptions.PublicRateLimitPerMinute`. A refusal is 429 with no-store. |
| Settings reader | `SettingsReader.CacheLifetime` | The store under it; see [admin settings](../guides/admin-settings.md). |

**When a saved text reaches a visitor (worst cases, this is the one place they are stated).** The windows stack: the settings reader (30 s), the server memory (60 s), `max-age` (60 s) and the client throttle (60 s).
- On the host that saved it: about 2 minutes (the save refreshes the reader and clears that host's memory, then `max-age` and the client throttle remain).
- On another host: 3.5 to 4 minutes.
Docs and the catalog therefore say "within a few minutes".

## 3. The browser store

`Webs/NashaSite/src/lib/public-site/`:

- `store.ts`: `createPublicSiteStore` (tested with fakes) and the shared `publicSiteStore()`. localStorage key `nasha.publicSite`, schema version `PUBLIC_SITE_SCHEMA`. The stored entry is `{ schema, version, fetchedAt, values }` and is **validated on every read**: malformed, oversized or another schema counts as empty. The cache holds **only server answers**, never the fallback.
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

A value that can reveal a position (a place name, a coordinate) does not belong here without the location rules of [GPS fix processing](gps-fix-processing.md) and an independent review.

## 5. Tests

`Tests/NashaLib.Tests/Hosts/PublicSiteApiFacts.cs`, `Webs/NashaSite/src/lib/public-site/store.test.ts`, `Webs/NashaSite/e2e/season-card.spec.ts`, `Webs/NashaSite/dist-tests/no-general-plans.test.ts`, and the route rule in `PublicSiteApiFacts` (static web app config).
