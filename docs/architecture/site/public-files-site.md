# Public files: the site side

> Feature: [Public files](../../features.md#public-files). Design: [public-files.md](public-files.md) (not restated here; sections 5 and 8 are what this document builds).
> Last updated: 2026-12-17. Built; Navin accepted all four choices in section 6.

## 1. What this stream builds

| Piece | Files |
|---|---|
| The one client | `Webs/NashaSite/src/lib/public-files.ts` (the response type is the generated `Schemas['PublicFilesTokenResponse']`) |
| The map moved onto it | `components/map/basemap-access.ts`, `basemap-warm.ts`, `use-renewed-basemap.ts`, `types.ts` (comment), `MapLibreTrackMap.tsx` and `MapLibreZonePicker.tsx` needed no change (they read the access, see 2.2); the Local splitter UI `Apps/NashaWeb/Local/ui/src/MapView.tsx` reads `selected.*` itself |
| The Our story carousel | `components/landing/SiteCarousel.tsx` (new island), `Crew.astro`; `content/site.ts` keeps `humans.photo` as the fallback |
| The guide | `docs/guides/public-files.md` and its README row |
| Tests | `Tests/NashaSite.Tests/unit/lib/public-files.test.ts`, `unit/components/landing/site-carousel.test.tsx`, the map unit tests (`basemap-access.test.ts`, `basemap-warm.test.ts`), the e2e specs `where-we-are`, `zone-dialog`, `season-timelapse`, a new `e2e/our-story.spec.ts`, and a dist-test |

## 2. The client, `lib/public-files.ts`

### 2.1 Two functions, one cache

```mermaid
flowchart TD
    Page["A page or island"] --> Files["publicFiles container folder"]
    Map["Map access"] --> Answer["publicFilesAnswer container folder"]
    Files --> Answer
    Answer --> Cache{"Cached answer with more than 10 minutes to expiresAt?"}
    Cache -- "yes" --> Reuse["Same answer, same promise"]
    Cache -- "no" --> Get["GET /api/public-files/token"]
    Get --> Ok{"200?"}
    Ok -- "yes" --> Keep["Cache by container and folder"]
    Ok -- "no" --> Forget["Nothing cached, the failure goes to the caller"]
    Keep --> Reuse
    Reuse --> Names["publicFiles only: keep .jpg .jpeg .png .webp .pdf, sort by name, build the url"]
    Forget --> Empty["publicFiles: an empty list"]
```

- **`publicFilesAnswer(container, folder?)`** returns the typed answer or a failure. It is what the map uses (token and `selected`). The cache key is `container` plus `folder`; concurrent callers share one in-flight request; a failure is never cached, so the next caller asks again.
- **`publicFiles(container, folder)`** returns `{ name, url }[]` and **never throws**: any failure (network, 404, 429, a bad answer) is an empty list, so a page keeps its built-in content. `url` is `baseUrl`, the folder, the name, and the token as the query (no `?` when the token is empty: Local). Names are matched by extension case-insensitively and sorted by name with `localeCompare` (numeric, so `2-` before `10-`).
- **`describePhoto(name)`** (same file, pure): drops the extension and an optional number prefix (`02-`, `2_`, `2 `), turns dashes and underscores into spaces: `02-at-the-helm.jpg` is "at the helm". An empty result becomes "Photo".
- **`renewDelayMs`** moves here from `basemap-access.ts` unchanged (10 minutes before expiry, never faster than one minute).
- The request uses the same resilient fetch and request scope as the generated client (`api/resilient-fetch.ts`), typed with the generated `PublicFilesTokenResponse`.

### 2.2 The map

The map's consumers (`WhereView`, `ZoneDialog`, `SeasonTimelapse`, `where-data.ts`, `map-overlays.ts`) read a `BasemapAccess`. **I keep that record as the map's own view** and build it from the new answer, so none of them changes:

| `BasemapAccess` field | From the answer |
|---|---|
| `baseUrl`, `token`, `expiresAt` | the same names |
| `tilesFile` | `selected.tiles` |
| `geoNamesFile` | `selected.geoNames` (absent when not chosen) |
| `seamapFile` | `selected.seamap` (absent when not chosen) |

- `fetchBasemapAccess(client)` becomes `fetchBasemapAccess(scope?)`: it asks `publicFilesAnswer('basemap')` **past the cache** (renewal must always get a fresh answer), maps it as above, and answers an `ApiResult<BasemapAccess>` as today. A 200 with no `selected.tiles` is a failure (the server answers 404 then; this is the guard).
- Kept as they are: the renewal 10 minutes before expiry (`useRenewedBasemap`), the shared early start and `warmArchive` (`basemap-warm.ts`), `withBasemapToken` (the token added to glyph and sprite requests), `TokenisedSource`, Local with an empty token and a same-origin `baseUrl`. The callers' `client` argument goes away from `sharedBasemapAccess`, `warmBasemap` and `fetchBasemapAccess`; every caller is changed in the same patch (`where-data.ts`, `ZoneDialog.tsx`, `SeasonTimelapse.tsx`, `WhereView.tsx` through `useRenewedBasemap`).
- `types.ts` comments name the new route. `style.ts` and the pmtiles files do not use the route and are not touched.

## 3. The carousel

```mermaid
flowchart TD
    Load["Page loads: built-in photo drawn by the server"] --> Island["SiteCarousel hydrates"]
    Island --> List["publicFiles site our-story"]
    List --> Any{"One or more photos?"}
    Any -- "no" --> Stay["Stay on the built-in photo, nothing changes"]
    Any -- "yes" --> Preload["Preload the first photo"]
    Preload --> Loaded{"Loaded?"}
    Loaded -- "no" --> Stay
    Loaded -- "yes" --> Motion{"Reduced motion?"}
    Motion -- "yes" --> First["One photo at a time, no tilt, no turning, no Pause"]
    Motion -- "no" --> Rotate["Coverflow turning every 5 seconds, dots, Pause control"]
```

- **The page stays complete without it.** `Crew.astro` still draws the `Picture` of `humans.photo`; the island wraps it as its child and, only when photos load, draws its own carousel over it. No files, a failed route or a failed first photo: the built-in photo remains and nothing is announced.
- **Every image in the folder, whatever it is called**: the list comes from the server, filtered to the image extensions (a `.pdf` in the folder is not a photo here), sorted by name. No name is looked up.
- **Swiper coverflow (Navin, 2026-12-17: his picture shows a coverflow).** The photos are drawn by **Swiper** (`swiper` 14.5.0, MIT; the React `Swiper` and `SwiperSlide` components with the modules `EffectCoverflow`, `Autoplay`, `Pagination`, `Keyboard` and `A11y`, no others). The centre photo is large and in front; the previous and next sit behind it at the sides, tilted and partly hidden; pagination dots are below; it turns by itself every 5 seconds. Why: Standard First (a maintained library, not our own motion code), and the picture. Its CSS (`swiper/css` and the four modules' files, plus `SiteCarousel.css`) is imported by `SiteCarousel.tsx` only, so only the Our story page loads it. Size added to that page only: about 107 KB of script (32 KB gzipped) and 9.5 KB of styles (2.2 KB gzipped), measured on the build of 2026-12-17.
- **How many photos:** three or more loop (coverflow needs a photo on each side, and the copies Swiper makes are hidden from the count and from screen readers by its own `swiper-slide-duplicate`); two rewind with no loop; one is shown plain with no dots and no Pause.
- **No layout shift:** the box keeps `aspect-[4/3]` and the rounded corners of the built-in photo, which stays in the page flow and so reserves the height; Swiper is drawn absolutely over it on an opaque surface, so the built-in photo never shows through between the tilted photos. Photos are `object-cover` in a slide, so a portrait or a very wide photo is cropped, never stretched.
- **Pause (WCAG 2.2.2):** a visible button at the top right corner, "Pause photos" / "Play photos" (the label itself changes, no `aria-pressed`), at least 44 px, focus ring, on a solid surface chip. It starts and stops Swiper's autoplay. Autoplay also stops while focus is anywhere inside the carousel (the button or a dot). With one photo there is nothing to turn, so no button.
- **Dots:** Swiper's clickable pagination, each dot a keyboard-reachable button named by the A11y module ("Go to slide n"), 12 px with 6 px gaps (centres 24 px apart, WCAG 2.5.8), on a solid surface chip with the ink-muted colour for the others and the accent for the current one, so they read in both themes. There are no arrow buttons; the left and right arrow keys work through the Keyboard module while the carousel is on screen.
- **Reduced motion** (`prefers-reduced-motion: reduce`): the Autoplay and EffectCoverflow modules are not loaded and the speed is 0: one photo at a time, no tilt, no turning, no Pause button; the dots and arrow keys still change the photo, with no animation. It follows a change of the setting while the page is open (Swiper is rebuilt).
- **Announced as a carousel:** the A11y module gives the container `aria-roledescription="carousel"` and `aria-label="Photos of Navin and Shannon"`, and each slide "Photo n of N"; a photo's `alt` is `describePhoto(name)`. Swiper turns off its live region while autoplay runs, so nothing is read out every 5 seconds.
- **Themes:** the chips and dots use the site's surface, ink, line and accent tokens, so contrast holds in light and dark (axe in the e2e spec in both themes).
- **The token expires:** every photo is requested when the island loads, so a later expiry changes nothing for photos already loaded; a reload gets a fresh token. The island does not renew.

## 4. The guide

`docs/guides/public-files.md` covers: what is public (everything in the `site` container, to anyone who loads a page that asks for it), the folder names (`our-story/`, `docs/`), adding, replacing and deleting files in Storage Explorer and with `az storage blob upload`, how the page picks the files and their order, web-size photos (long side about 1600 px, under about 500 KB), and **stripping location before upload**. For that, `exiftool` is **not installed** on this Mac (checked), while `sips` is on every Mac. I will run `sips -s format jpeg in.jpg --out out.jpg` on a test photo carrying GPS and read the result back with `sips -g all` and `mdls` to check what the claim "drops location" really holds, and the guide will state what was and was not verified (for example HEIC, rotation and colour profile).

## 5. Tests (written last)

| Test | What it proves |
|---|---|
| `unit/lib/public-files.test.ts` | cache until 10 minutes before expiry, one request for concurrent callers, a failure not cached, the filter and the sort, the url with and without a token, `describePhoto`, a failure returns `[]`, `renewDelayMs` (moved) |
| `unit/components/landing/site-carousel.test.tsx` | the first paint only (the unit environment has no DOM): the built-in photo, no group, no Pause; rotation, Pause, reduced motion, the group, the alt text and the fallbacks are in `e2e/our-story.spec.ts` |
| `unit/components/map/basemap-access.test.ts`, `basemap-warm.test.ts` | the new route and the mapping from `selected`; a missing `selected.tiles` is a failure; the renewal and warm-up facts unchanged |
| `e2e/where-we-are.spec.ts`, `zone-dialog.spec.ts`, `season-timelapse.spec.ts` | stub `/api/public-files/token` (query `container=basemap`) with `{ baseUrl, token, expiresAt, files: [], selected: { tiles } }` instead of `/api/basemap/token`; their assertions on the token request URL change with it |
| `e2e/our-story.spec.ts` (new) | stubs the route and the photo files: the photos in order with a dot each, turning, Pause and Play by keyboard, focus stopping it, a dot as a button, two photos and one photo, reduced motion, the fallback on an empty list and on a 500, axe in light and dark, keyboard use |
| `dist-tests/our-story-fallback.test.ts` (new) | the built Our story page holds the fallback photo and no storage address outside the content security policy |

The `swa-config.test.ts` match on `basemap-warm.ts`'s storage host is untouched. The e2e specs cannot run in this sandbox except through `NASHA_E2E_SERVERLESS=1 pnpm test:e2e`; I will say what ran.

## 6. Choices for Navin

| Choice | Options | My pick | Navin: comments |
|---|---|---|---|
| How the map reads the answer | (a) keep `BasemapAccess` as the map's view, built from `selected`, so five consumers do not change; (b) change every consumer to read `selected.*` | (a): the same behaviour with the smallest change | |
| A photo that does not fit the 4:3 box | (a) crop to fill like the fallback (`object-cover`); (b) show the whole photo with bars | (a): no layout shift, matches the fallback | |
| The rotation with one photo | (a) show it, no button; (b) keep the built-in photo | (a) | |
| Rotation stops while Pause has keyboard focus | (a) yes; (b) only on the button press | (a): a keyboard user is not moved under their hands | |
