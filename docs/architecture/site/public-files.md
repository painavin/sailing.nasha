# Public files: one token route for every public container

> Feature: [Public files](../../features.md#public-files).
> Last updated: 2027-01-02 (Local site files are in the SQLite file; earlier: status: built; earlier: 2026-12-20 (the carousel has no arrows, by decision; earlier: 2026-12-17; section 4 chart: Local answers before the rate limit). Reviewed by Navin and built (`Libs/NashaApi/PublicFiles/PublicFilesContracts.cs` is the shared contract); the token route and the Our story carousel are live.

## 1. The design in short

- **One anonymous route, `GET /api/public-files/token?container=<name>&folder=<folder>`, serves every container the public pages read straight from blob storage.** The basemap is the first container (the map), the new `site` container is the second (photos for pages and the site's own documentation, first used by the Our story carousel). A later container is an entry in a list, not a new route.
- The answer is `{ baseUrl, token, expiresAt, files, selected }`: a short-lived **read-only** token for the whole container, the **names of the files in the folder** asked for, and for a container with an Owner's choice, the chosen files (`selected`). The browser then loads the files straight from blob storage. No file goes through the API.
- **The container name is checked against an allowlist** in the options. Any other name is a 404, so the route can never sign a token for `media`, `audit`, `raw` or any other container.
- **One shared service** signs the tokens (user delegation key, cached, renewed before it expires) and lists a folder (with the Function's identity, cached 5 minutes). `BasemapApi` goes away: its logic is a **profile** for the `basemap` container (section 4).
- **The basemap moves in this change** (Navin chose one route for everything, with no compatibility guard: the project rebuilds at each major decision). The map client, the settings, the host mapping, the generated types, the tests and the basemap document change with it (section 8).
- **The Owner changes files in Storage Explorer or with `az storage blob`**, signed in as Navin, through a Bicep role on the `site` container (the `basemap` role already exists). No admin screen. Replacing a file with the same name changes the page within the listing cache time.
- **Every page keeps a built-in fallback**: the page works with no files and with the route down.
- **Nothing private goes in a public container.** The token covers the whole container, so everything in it is public to anyone who loads a page that asks for it.
- **Not built:** an admin page to upload files, automatic location stripping (the Owner strips photos before upload), thumbnails or resizing, per-file permissions, a token that can list (the server lists, so the token cannot enumerate the container).

## 2. The containers

| Container | Holds | Folders asked for | Chosen files (`selected`) |
|---|---|---|---|
| `basemap` (exists) | the public map: dated `maptiles-`, `geonames-` and `seamap-` files, fonts, sprites | none (the map reads `selected`, not a list) | `tiles`, `geoNames`, `seamap`: the Owner's chosen dated files (the settings the map already has) |
| `site` (new, private, one Bicep deploy) | photos for pages and the site's documentation | `our-story/`, `docs/`, any folder a later page needs | none |

- **File names in a folder:** any. **A page shows every file the folder holds, whatever it is called**: the server lists the folder, so nothing depends on a file having a particular name, and adding a photo is uploading a file. The files are **sorted by name** (a `01-` prefix is only a way to set the order, never required). The page keeps only `.jpg`, `.jpeg`, `.png`, `.webp` and `.pdf`.
- **Who writes:** the Owner, through the data role (section 7); nothing in the application writes to a public container.
- **Who reads:** anyone, with a token from the route.

## 3. The route

| Item | Value |
|---|---|
| Route | `GET /api/public-files/token?container=<name>&folder=<folder>` (`folder` optional, at most 64 characters of `a-z 0-9 - /`, no `..`) |
| Who | anonymous; the answer is `no-store` |
| 200 | `{ baseUrl, token, expiresAt, files, selected }` |
| 404 | the container is not in the allowlist, or a required choice does not exist (for the basemap: no chosen tiles file, as today) |
| 400 | a folder name that breaks the rule above |
| 429 | the per-address rate limit of that container |

- **`token`** is a user delegation SAS (signed with an Entra delegation key, never an account key) with the **read permission only**, for that container, over HTTPS; it cannot write, delete or list.
- **`files`** is the list of blob names under the folder (names relative to the folder), `[]` when no folder is asked for or none exists.
- **`selected`** is an object of named choices the container's profile makes; `{}` for a container with none.
- **Options** (`Nasha:PublicFiles:`, validated at startup; this document owns the values):

| Option | Default | Meaning |
|---|---|---|
| `Containers` | `basemap`, `site` | The allowlist; each entry has the settings below. |
| `TokenLifetimeMinutes` (per entry) | 60 | How long a token (and its delegation key) is valid. |
| `RenewalMarginMinutes` (per entry) | 15 | A cached token is reused until less than this remains. |
| `RateLimitPerMinute` (per entry) | 60 | Calls per client address per minute. |
| `ListingCacheMinutes` | 5 | How long a folder's list is trusted. |

The lifetime, margin and limit stay Owner settings, now per container (section 8).

## 4. The shared service and the profiles

```mermaid
flowchart TD
    Req["GET public-files/token?container=site&folder=our-story"] --> Allow{"Container in the allowlist?"}
    Allow -- "no" --> NotFound["404"]
    Allow -- "yes" --> Folder{"Folder follows the folder rule?"}
    Folder -- "no" --> Bad["400"]
    Folder -- "yes" --> Local{"Local environment?"}
    Local -- "yes" --> LocalAnswer["baseUrl of the local folder, empty token, the folder's files (no rate limit)"]
    Local -- "no" --> Limit{"Under the rate limit?"}
    Limit -- "no" --> Too["429"]
    Limit -- "yes" --> Sign["Cached read-only token for the container, renewed before it expires"]
    Sign --> List["The folder's file names (cached 5 minutes)"]
    List --> Profile["The container's profile: selected choices"]
    Profile --> Chosen{"A required choice missing?"}
    Chosen -- "yes" --> NotFound
    Chosen -- "no" --> Answer["200: baseUrl, token, expiresAt, files, selected"]
    LocalAnswer --> Answer
```

- **`PublicFilesApi`** (the route) and **`ContainerReadToken`** (signing, key cache, renewal gate, listing cache) are new, in `Libs/NashaApi/PublicFiles/`.
- **A profile** is a small class registered for a container name (`IPublicContainerProfile`): it answers `selected` (and may refuse with a 404). **`BasemapProfile`** holds what `BasemapApi` did: read the Owner's chosen dated tiles, GeoNames and Seamap files from the settings, check each is listed in the container, and answer `{ tiles, geoNames, seamap }`; with no chosen tiles file the answer is a 404, as today. **`SiteProfile`** has no choices.
- **Local (NashaWeb):** the answer carries a same-origin `baseUrl` and an empty token. The `basemap` container keeps serving `/basemap` from the local map files; `site` serves `/site-files` from the `site` blobs of the local SQLite file (empty in a new database; `import` fills it), with each folder's names listed from there.

## 5. How a page uses it

```mermaid
sequenceDiagram
    participant Page as Page (island)
    participant Api as API
    participant Blob as Blob container
    Page->>Api: GET /api/public-files/token?container=site&folder=our-story
    Api->>Api: allowlist, folder rule, rate limit (Azure only), cached read token, cached folder list
    Api-->>Page: baseUrl, token, expiresAt, files, selected (no-store)
    Page->>Page: keep the photo names, sort by name
    Page->>Blob: GET baseUrl/our-story/01-name.jpg?token (img src)
    Note over Page: any failure keeps the built-in photo
    Note over Page: asks again 10 minutes before expiresAt
```

- **`lib/public-files.ts`** (new, replacing `basemap-access.ts`'s token code): `publicFiles(container, folder)` gets the answer (cached until near expiry per container and folder), filters and sorts the names, and returns `{ name, url }` for each. One helper for every page; a failure returns an empty list. The map uses the same helper for its token and `selected`.
- **Storage CORS** already allows the site's origins to GET with a token. **The content security policy** already allows the storage host for images and fetches. No change.

### 5.1 First use: the Our story carousel

- `humans.photo` stays in `site.ts` as the **built-in fallback**. A small island, `SiteCarousel`, replaces the static photo after load when `our-story/` has one or more files.
- The photos are a **Swiper coverflow**: the centre photo large and in front, the previous and next tilted behind it at the sides, pagination dots below, turning by itself about every 5 seconds. A visible **Pause** control (WCAG 2.2.2) stops it, and so does focus inside it; reduced-motion visitors get one photo at a time with no tilt and no turning. **No previous and next arrows** (Navin, 2026-12-20; the arrow keys and the dots work). Details: [public-files-site](public-files-site.md#3-the-carousel).
- **The carousel shows every image file in `our-story/`, whatever its name** (the folder is listed, not a fixed set of names). A photo's description is made from its file name (the extension and an optional number prefix removed, dashes as spaces: `02-at-the-helm.jpg` is "at the helm"). The carousel is announced as a carousel. Light and dark themes, keyboard use for the control, no layout shift (the box keeps the fallback photo's aspect ratio).

### 5.2 Second use: site documentation

A page that lists documents shows the files of `docs/` as links to the read address; the link text is the file name without the extension and the number prefix. No such page exists yet; the helper makes adding one a page and a list component.

## 6. Privacy, safety and cost

- **Everything in a public container is public.** The Owner puts only files meant for the public there; the guide says so.
- **Photos are stripped by the Owner before upload.** The posts' rule (public photos carry no location or camera data) cannot be enforced by the server here, because nothing passes through it. The guide `docs/guides/public-files.md` (written with the build) gives the one command to strip a file.
- **The token is read-only and cannot list**, for one container, with a short life; it cannot write, and the route refuses any container that is not in the allowlist.
- **The listing needs `List` on the container for the Function's identity**, which `svnasha-fn` already has (the basemap code lists today); the `site` container uses the same account-level data role.
- **Egress:** the blob egress alert (`svnasha-egress-alert`, [storage](../common/storage.md)) watches the account, so it covers `site` too. Photos should be web size.
- **No audit entries** (the Owner's writes are in Azure's own activity log).

## 7. Azure and the Owner's role

- `Infra/modules/storage.bicep` declares the `site` container and gives the Owner's Entra object id **Storage Blob Data Contributor on `site`** (the same shape as the audit and basemap roles). One Bicep deploy, with `what-if` and Navin's confirmation, creates both.
- The Function and NashaWeb need no new role.

## 8. What changes for the basemap

| Where | Change |
|---|---|
| `Libs/NashaApi/Basemap/BasemapApi.cs`, `BasemapTokenOptions.cs` | removed; their logic moves to `ContainerReadToken` and `BasemapProfile` |
| `Apps/NashaWeb/Apis/Basemap/BasemapTokenEndpoints.cs`, `Webs/NashaFn/Apis/Http/Basemap/GetBasemapToken.cs` | replaced by the public-files mapping; the local `/basemap` file serving stays |
| `Libs/NashaLib/Settings/Domain/SettingsCatalog.cs` | the three `Nasha:Basemap:Token*`, `RenewalMargin*` and `RateLimit*` settings become per-container `Nasha:PublicFiles:` ones; the generated settings reference is regenerated |
| `Webs/NashaSite/src/components/map/basemap-access.ts`, `types.ts`, `MapLibreTrackMap.tsx`, `MapLibreZonePicker.tsx`, `basemap-warm.ts` | read the token and `selected` through `lib/public-files.ts`; `tilesFile`, `geoNamesFile` and `seamapFile` become `selected.tiles`, `selected.geoNames`, `selected.seamap` |
| `Webs/NashaSite/src/api/openapi.json`, `schema.d.ts` | regenerated once |
| `docs/architecture/mapping/basemap-and-places.md` | the token flow and options sections point here |
| tests | the map's token tests and the e2e specs that stub `/api/basemap/token` stub the new route; the shared service gets the basemap's existing token facts |

## 9. Code layout

```text
Infra/modules/storage.bicep                        the `site` container and the Owner's role on it
Libs/NashaApi/PublicFiles/PublicFilesApi.cs        the route and PublicFilesOptions
Libs/NashaApi/PublicFiles/ContainerReadToken.cs    signing, key cache, listing cache
Libs/NashaApi/PublicFiles/IPublicContainerProfile.cs, BasemapProfile.cs, SiteProfile.cs
Apps/NashaWeb/Apis/PublicFiles/, Webs/NashaFn/Apis/Http/PublicFiles/   the host mapping; NashaWeb also serves the local folders
Webs/NashaSite/src/lib/public-files.ts             the one client for every container
Webs/NashaSite/src/components/landing/SiteCarousel.tsx   the rotating photos (island)
Webs/NashaSite/src/components/landing/Crew.astro   uses the island over the built-in photo
docs/guides/public-files.md                        how the Owner adds, replaces and strips files
```

## 10. Where the tests go

- `Tests/NashaLib.Tests/` (NashaApi tests live there): the allowlist (an unknown container is a 404), the token (read only, lifetime, renewal margin), the folder list and its cache, the folder name rule, the rate limit, options validation, the basemap profile (chosen files, the 404 with none) with the basemap's existing token facts moved, the Local answer.
- `Tests/NashaSite.Tests/unit/lib/public-files.test.ts`: the answer cache and renewal, the filter and sort, the description from the name, failures return an empty list. The map's existing token tests move to it.
- `Tests/NashaSite.Tests/e2e/our-story.spec.ts` and the map specs: every `/api/*` and storage call is stubbed; the fallback when the list is empty or fails, the Pause control, reduced motion.
- A dist-test that the built Our story page holds the fallback photo and no storage address.
- Test headers cite this document and its section; test names never do.

## 11. Streams and order of work

| Stream | Owns | Needs |
|---|---|---|
| Server | `Libs/NashaApi/PublicFiles/**`, removal of `BasemapApi`, the host mapping, the settings catalog and its generated reference, Bicep, the Local serving, OpenAPI and the generated types (the only stream that regenerates them) | the contract |
| Site | `lib/public-files.ts`, the map client changes, the carousel, the Our story page, the guide, the site tests | the contract and the generated types at integration |

Order: this document, Navin's review, **the shared contract (main session): the route constant, the response record and `IPublicContainerProfile`**, two agents each writing a short document first and pausing, the build with tests last, an integration agent, a review agent, the full checks and a demo for Navin. The Bicep deploy is run by Navin after `what-if`.
