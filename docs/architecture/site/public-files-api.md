# Public files: the server side

> Feature: [Public files](../../features.md#public-files). The design: [public files](public-files.md) (not repeated here).
> Last updated: 2027-01-02 (Local site files are in the SQLite file; earlier: status: built; earlier: 2026-12-16. Built; written before the code.

This document says how the server stream builds what [public-files.md](public-files.md) decided: the shared service, the route, the profiles, the removal of `BasemapApi`, the settings, the Local answers and Bicep. Contract file (not changed): `Libs/NashaApi/PublicFiles/PublicFilesContracts.cs`.

## 1. The pieces

```mermaid
flowchart TD
    Host["NashaWeb endpoint or NashaFn trigger"] --> Api["PublicFilesApi.GetTokenAsync"]
    Api --> Check{"Container in Containers?"}
    Check -- "no" --> NotFound["404, nothing signed"]
    Check -- "yes" --> Folder{"Folder rule ok?"}
    Folder -- "no" --> Bad["400"]
    Folder -- "yes" --> Local{"Local?"}
    Local -- "yes" --> LocalAnswer["LocalPublicFiles: same-origin baseUrl, empty token, names read from disk"]
    Local -- "no" --> Rate{"ContainerReadToken.TryAcquire under the container limit?"}
    Rate -- "no" --> Too["429"]
    Rate -- "yes" --> Profile["profile.SelectAsync (basemap: chosen files checked against the listing)"]
    Profile --> Fail{"Profile refused?"}
    Fail -- "yes" --> NotFound
    Fail -- "no" --> Sign["ContainerReadToken.GetAsync: cached read-only SAS, renewal gate"]
    Sign --> List["ListAsync of the folder prefix (cached)"]
    List --> Answer["200: baseUrl, token, expiresAt, files, selected"]
```

| File (all new unless noted) | What it holds |
|---|---|
| `Libs/NashaApi/PublicFiles/PublicFilesApi.cs` | The route operation, the allowlist check, the folder rule, the rate limit, the order in the chart. `PublicFilesOptions` and `PublicContainerOptions` with their validator. |
| `Libs/NashaApi/PublicFiles/ContainerReadToken.cs` | Signing, delegation key and token cache with the renewal gate, the listing cache and its gate, the clock skew. Implements `IPublicContainerListing` for a container. |
| `Libs/NashaApi/PublicFiles/BasemapProfile.cs`, `SiteProfile.cs` | The profiles. `SiteProfile` is not written: a container with no profile answers `Selected` `{}` (a class with nothing in it would be dead code). |
| `Libs/NashaApi/PublicFiles/LocalPublicFiles.cs` | The Local answer (section 5). |
| `Libs/NashaApi/PublicFiles/PublicFilesWarmUpService.cs` | Replaces `BasemapWarmUpService`. |
| `Apps/NashaWeb/Apis/PublicFiles/PublicFilesEndpoints.cs`, `SiteFilesEndpoints.cs`; `Webs/NashaFn/Apis/Http/PublicFiles/GetPublicFilesToken.cs` | The host mapping and the Local file serving. |
| `Libs/NashaApi/Common/Http/RateLimitPolicy.cs` (edited) | `RateLimitPolicies.Basemap` is removed; the limiter takes one policy per container (section 3). |

## 2. `ContainerReadToken`

- **One instance per allowlisted container**, built by a small `ContainerReadTokens` registry (a singleton holding a dictionary name to instance, created from `PublicFilesOptions` on first use). The route never builds a client from a request value: only a name found in the dictionary reaches `BlobServiceClient.GetBlobContainerClient`.
- **Kept from `BasemapApi`:** the user delegation key with `StartsOn = now - ClockSkew` (`ClockSkew`, 5 minutes, stays a `[FixedLimit]` constant, now `ContainerReadToken.ClockSkew`); `BlobContainerSasPermissions.Read` only, `Resource = "c"`, HTTPS only; one cached token reused until less than the renewal margin remains; a `SemaphoreSlim` renewal gate with a second check inside it; a signing failure is infrastructure and throws (the host answers 500); the `Lazy<BlobServiceClient>` so Local needs no Azure client.
- **Lifetime, margin and rate limit are read on every call** from `IOptionsMonitor<PublicFilesOptions>` (the entry for that container), so an Owner's saved value reaches the next call, as today.
- **Listing cache:** `ListAsync(prefix)` lists blob names starting with the prefix through the Function's identity and keeps the answer for `ListingCacheMinutes`, keyed by prefix, behind a gate with a second check; a clock jump backwards counts as stale. `ListingCacheLifetime` as a constant goes away (it becomes the option; `docs/guides/settings-reference.md` loses the row).
- **Folder listing is of the direct children only** (a name with a further `/` after the folder is left out, the answer carries names relative to the folder). The cache holds at most 64 prefixes; when full, expired entries go first, then the oldest, so strangers asking for made-up folders cannot grow it (see choice 3).
- **Host start warm-up** (Azure only): `PublicFilesWarmUpService` does what `BasemapWarmUpService` did, for every container: sign the first token, and for `basemap` run the profile so the chosen file is checked once and the first real call is a cache hit. It yields first, logs a failure as an error and never stops the host.
- **The one warning per cache lifetime** about no chosen basemap file stays, in `BasemapProfile` (it keeps `_warnedAt`).

## 3. Options, the allowlist and the rate limit

```text
Nasha:PublicFiles:ListingCacheMinutes            5
Nasha:PublicFiles:Containers:basemap:TokenLifetimeMinutes   60   (RenewalMarginMinutes 15, RateLimitPerMinute 60)
Nasha:PublicFiles:Containers:site:TokenLifetimeMinutes      60   (the same three)
```

- `Containers` is a `Dictionary<string, PublicContainerOptions>` whose **key is the blob container name** and the allowlist. A dictionary, not a list, so a value stored by the Owner binds by name (`Containers:site:RateLimitPerMinute`) and not by position; the defaults of both entries are the property initialiser. The validator refuses a name that is not a blob container name, an empty `Containers`, and the same lifetime, margin and limit ranges the basemap options had.
- Nothing outside `Containers` is ever signed: `PublicFilesApi` looks the name up with an ordinal comparison and answers 404 on a miss before any limiter, listing or client is touched.
- **The rate limit is per container.** `IRateLimiter.TryAcquire` takes a `RateLimitPolicy`; the route builds one per container (`new("public-files-" + name, 1 minute)`, cached in the registry) instead of the single `RateLimitPolicies.Basemap`. Policy names stay few because they come only from the allowlist.
- The limiter runs after the allowlist and the folder rule, so an unknown name or a bad folder costs no limiter slot and signs nothing; Local never limits (as today).
- **Folder rule** (`PublicFilesRoutes.MaxFolderLength`, a-z 0-9 - and /, no `..`): also no leading or trailing `/`, no `//`. A folder is turned into the prefix `<folder>/`. Empty or missing means no listing and `files` is `[]`.

## 4. The basemap profile and the map

`BasemapProfile` reads the Owner settings exactly as `BasemapApi` did (`SettingKeys.BasemapTilesFile`, `PlacesGeoNamesFile`, `BasemapSeamapFile`; each checked against `DatedFiles.IsMatch` and the container listing for its prefix) and answers:

| Choice | Selected key | Missing, misnamed or not listed |
|---|---|---|
| tiles | `tiles` | refuses: `Error.NotFound` with the same three messages as today (404 for the route) |
| GeoNames | `geoNames` | left out of `Selected` |
| Seamap | `seamap` | left out of `Selected` |

**How the map keeps working:** the response fields `tilesFile`, `geoNamesFile` and `seamapFile` become `selected.tiles`, `selected.geoNames` and `selected.seamap`; `geoNames` and `seamap` are absent from `selected` (not null) when none applies. `baseUrl`, `token` and `expiresAt` are unchanged. The request becomes `GET /api/public-files/token?container=basemap` (no folder). The generated type is `components["schemas"]["PublicFilesTokenResponse"]`, with `files: string[]` (`[]` for the map) and `selected: { [key: string]: string }`. Local answers the same fields (section 5), so the map needs no Local branch. The old `/api/basemap/token` is a 404 afterwards: no compatibility.

The `DatedFileChoiceSource` registrations in `NashaApiServices.cs` keep their container name, read now from `PublicFilesRoutes.BasemapContainer` instead of `BasemapTokenOptions.ContainerName`; the Settings page lists the same files.

## 5. Local

`LocalPublicFiles` (no Azure client, no limiter) answers for both containers with `expiresAt = now + TokenLifetime` and an empty token:

| Container | `baseUrl` | `selected` | `files` |
|---|---|---|---|
| `basemap` | `/basemap` | `tiles` = `tiles.pmtiles`; `geoNames` = `geonames.pmtiles` and `seamap` = `seamap.pmtiles` only when those local files exist (what `BasemapApi` answered) | `[]` |
| `site` | `/site-files` | none | the direct children of the folder in the database's `site` blobs, sorted by name |

- `/basemap/**` stays as it is in `BasemapEndpoints.cs` (edited only to take the three file-name constants from `LocalPublicFiles` instead of `BasemapApi`).
- **`/site-files/{folder}/{file}`** (`SiteFilesEndpoints.cs`, `ExcludeFromDescription`, Local only) serves the `site` container of the SQLite blobs table (`ILocalSiteFiles`, `SqliteSiteFiles`, names `<folder>/<file>`; filled by `import`, empty in a new database; with the Memory provider there are none). The folder gets the same rule as the token route and the file is opened by exact name, so nothing can leave the container; the stream is seekable, so ranges work; only the allowed extensions (`.jpg .jpeg .png .webp .pdf`) are served. An empty folder gives `files: []`, so the page keeps its built-in photo.

## 6. Settings catalog

Read: `SettingsCatalog` keys are strings, `_wiredKeys` and `_consumers` are checked by `SettingsCatalogFacts`, defaults must equal the options defaults, and `docs/guides/settings-reference.md` is the catalog rendered (`NASHA_UPDATE_SETTINGS_DOCS=1`).

- The three `Nasha:Basemap:Token*`, `RenewalMargin*`, `RateLimit*` entries are **removed** and six are added, section Advanced, category "Public file tokens": `Nasha:PublicFiles:Containers:basemap:TokenLifetimeMinutes`, `...:RenewalMarginMinutes`, `...:RateLimitPerMinute` and the same three for `site`. Same labels with the container in them ("Map token lifetime", "Site files token lifetime"), same ranges, `Wired`, consumer `ContainerReadToken`.
- `ListingCacheMinutes` is **not** an Owner setting (the design lists only the three as settings); it is an appsettings option.
- `AddSettingsBackedOptions<PublicFilesOptions>("Nasha:PublicFiles")` replaces the basemap one; the options check validates a saved value (the margin below the lifetime) as before.
- `SettingsCatalogFacts`, `SettingsWiringFacts`, `SettingsProcess`, `RateLimiterFacts` and `DatedFilesFacts` change with the types; the old keys are gone from the catalog, the facts and the generated reference.

## 7. Bicep

`Infra/modules/storage.bicep` (edited, not deployed): `siteContainer` (`name: 'site'`, `publicAccess: 'None'`), `ownerSiteRole` (Storage Blob Data Contributor for `ownerPrincipalId` scoped to the container, `if (!empty(ownerPrincipalId))`, the shape of `ownerBasemapRole`), `output siteContainerName`. The basemap comment that names `GET /api/basemap/token` is updated. No new role for the Function (it already has the account-level data role). Checked with `az bicep build` only, if the tool is allowed in the sandbox; otherwise said in the report.

## 8. Hosts, OpenAPI and docs

- NashaWeb `MapPublicFilesApi` (`WithName("GetPublicFilesToken")`, tag `PublicFiles`, `ProducesProblem` 400, 404, 429, `no-store`); NashaFn `GetPublicFilesToken` (anonymous HTTP trigger). Both are thin: client address in, `Result` out through the existing `ApiProblems` and `LogbookHttp` mapping.
- `openapi.json` is rewritten with `NASHA_UPDATE_OPENAPI=1` (`OpenApiSnapshotFacts`), then `pnpm api:types` writes `schema.d.ts`. Only the server stream regenerates them.
- Docs changed in the same change: `basemap-and-places.md` (the token flow and options now link here, the choices and the 404 stay there), `common/storage.md` (the `site` container row, the basemap row's route), `settings/settings.md` and `common/rate-limiting.md` where they name `BasemapApi`, `docs/guides/settings-reference.md` (generated), the README row of this document, and `public-files.md` section 9 if the file names differ.

## 9. Tests (written last)

All under `Tests/NashaLib.Tests/PublicFiles/`, headers citing this document and `public-files.md` section 10. A fake `BlobServiceClient` is not available, so the signing and listing run against a small `ContainerSource` seam inside `ContainerReadToken` (a delegate pair: get key, list names) that the production registration fills with the blob client; the tests fill it with counters. Cases: unknown container is a 404 and the seam is never called; token is read only, starts 5 minutes early, lifetime and margin per container; renewal inside the margin and none outside it; two callers renewing at once sign once; listing cache hit, expiry, a clock jump back, the 64-entry cap; folder rule (`..`, uppercase, 65 characters, leading slash, double slash, empty); 429 per container, independent between containers; options validation; the basemap profile (chosen files, missing tiles is a 404, optional files left out, a misnamed name, one warning per lifetime) with the facts moved from `BasemapApiFacts`; the Local answers for both containers and `/site-files` serving, including a traversal attempt. `BasemapApiFacts.cs` is deleted after its facts move.

## 10. Choices for Navin

| # | Choice | Options | My pick | Navin: comments |
|---|---|---|---|---|
| 1 | How `Containers` is shaped | a dictionary keyed by container name (Owner settings bind by name) / a list of entries (bind by position, so a saved value depends on order) | the dictionary | |
| 2 | Per-container Owner settings | six catalog entries (the three for each container) / only the three for `basemap` and fixed values for `site` | six | |
| 3 | A folder the Owner never made | answer 200 with `files: []` and cache that / answer 404 | 200 with `[]`, which keeps pages simple; the listing cache holds at most 64 prefixes so made-up folders cannot grow memory (the per-address limit already bounds the storage calls) | |
| 4 | Delegation key | one key per container (as `BasemapApi` did) / one key per account shared by both | one per container, the same behaviour as today and the two lifetimes can differ | |
| 5 | `SiteProfile` | write an empty class as the design lists / write none, because no profile means `{}` | none | |
| 6 | Testability seam | a small delegate seam inside `ContainerReadToken` / a public interface over the blob client | the delegate seam, kept internal to the class | |
