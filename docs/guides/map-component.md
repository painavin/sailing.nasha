# Map component

> Status: **DRAFT** (2026-12-11). Crew-only (the zone picker is Owner-only); markers, speed colouring, follow and an overlay-aware fit added for the [Where we are page](where-we-are.md). Decision #86 (map library and basemap) is being added by the main session.

The site draws tracks through one narrow interface, `TrackMap`.
GeoJSON and our own types go in; nothing from any map library comes out.
MapLibre GL JS is the only implementation today.

## Files (`Webs/NashaSite/src/components/map/`)

| File | What it is |
| --- | --- |
| `types.ts` | `TrackMapProps` and the data types (`TrackCollection`, `TrackFeature`, `StayPoint`, `Bounds`). No library types. |
| `TrackMap.tsx` | The island: picks the implementation (config `PUBLIC_MAP_PROVIDER`, default `maplibre`), lazy-loads it, and renders the text alternative under it. |
| `MapLibreTrackMap.tsx` | The MapLibre implementation: pmtiles protocol (registered once), track layers, selection, popup, fit to bounds, theme swap, reduced motion. |
| `style.ts` | Pure: builds the MapLibre style (Protomaps layers for light or dark, glyphs, sprites, track layers). Tested without a browser. |
| `TrackLegList.tsx` | The text alternative: one button per leg with start, end and distance; it also drives selection. |
| `tracks-api.ts`, `use-renewed-basemap.ts` | The tracks call, the `?from=&until=` pass-through, failure messages; the hook that renews the basemap token. The page that uses them is [Where we are](where-we-are.md). |
| `ZonePickerMap.tsx`, `MapLibreZonePicker.tsx`, `zone-geo.ts`, `zone-style.ts`, `register-pmtiles.ts` | The privacy-zone picker (see below): the lazy island, the MapLibre map, the pure circle geometry and style, and the one-time pmtiles setup both maps share. |
| `geo.ts`, `theme-watch.ts`, `map.css` | Extents, distance, bearing and per-step speed, time formatting, the API-to-map mapping; the theme observer; focus rings and contrast. |

## The interface

`TrackMapProps` (full comments in `types.ts`):

- `tracks`: a FeatureCollection of LineStrings whose properties are `startedAt`, `endedAt`, `times` (ISO, one per coordinate), `legIdx`, optional `distanceM`.
- Optional `stays`, `bounds`, `selectedId` and `onSelect`.
- `theme` (`light` or `dark`).
- `basemapUrl`, optional `basemapToken`.
- Optional `basemapTilesFile` (the token response's `tilesFile`; default `tiles.pmtiles`; a new name restyles the map).
- Optional `overlays` (`MapOverlays`: the GeoNames places file and the Seamap seamark file to draw, each null for off; worked out by `chosenOverlays` from the Owner's display switches and the token answer, [basemap guide](basemap.md)). They are drawn under the Stays and tracks, with their credits in the attribution while on.
- `timeZone` (the boat's, Q3).
- Optional `provider` and `label`.

The map is controlled: the page owns the selection.

Added for the Where we are page (all optional, none of them a library type):

| Prop | Meaning |
| --- | --- |
| `markers` | `MapMarker[]`: `id`, `kind` (`boat` arrow for the last known GPS fix, `playhead` dot), `lon`, `lat`, `headingDeg`. DOM markers, hidden from assistive technology (the page's text carries the same facts); coloured by the theme tokens in `map.css`. |
| `colorBy` | `none` or `speed`. `speed` colours the picked leg (every leg when none is picked) from the speed of each step (see the notes below the table). |
| `follow` | `{ markerId, requestId }`: each time `requestId` changes the view eases to that marker (zoom 11, no animation under reduced motion). |
| `tracking` | `{ markerId, on, onUserMove }`: while `on` the view eases in to the marker at the same follow zoom as `follow` (no animation under reduced motion), then keeps it centred with a jump per update (never a fly across the map); a drag, wheel, pinch or key move by the visitor calls `onUserMove`, and the page turns `on` off. Used by the season timelapse. |
| `fitRequestId` | Each time it changes the view fits every leg again (zoom out). 0 means no request yet. |
| `padding` | Pixels kept clear on each side for every fit (first fit, new range, picked leg); the view is fitted again when it changes. The page uses it to keep the track out from under the Live card. |
| `popups` | Default true. The page turns the leg popup off because its Passage card names the leg. |
| `fill`, `bare` | `fill` takes the parent's height with no border of its own; `bare` (on `TrackMap`) leaves out the leg list and keyboard hint because the page supplies them. |

Notes on `colorBy`:

- The speed of each step is worked out from the leg's own distances and times (`segmentSpeedsKn`).
- The ramp is the brand teal and navy (`SPEED_RAMP`, `SPEED_STOPS_KN` in `style.ts`).
- The track is simplified, so speeds are approximate.

`stays` (`StayPoint`: `id`, `lon`, `lat`, `label`, `startedAt`, `endedAt`, optional `radiusM` and `approximate`) are drawn as a button marker each plus a ring of the radius (solid, or dashed and hollow when `approximate`), under the tracks; the marker opens a popup with the label, dates and duration.
The crew page feeds them from the segments route (`segments-api.ts`); `tracks-api.ts` keeps the range and failure-message helpers and no longer calls `tracks`.
Unpicked legs are drawn at half opacity once one is picked.

## Basemap contract

`basemapUrl` is a plain base (no query string; MapLibre appends `.json` and `.png` to the sprite URL) and `basemapToken` is the SAS query string from `GET /api/basemap/token`, empty locally.
The same-origin NashaWeb routes (Local) are:

- `GET {base}/{tilesFile}` (`tiles.pmtiles` locally) with Range requests (file `.nasha-data/basemap/bvi-fll.pmtiles`, zoom 15)
- `GET {base}/fonts/{fontstack}/{range}.pbf`
- `GET {base}/sprites/{light|dark}.json`, `.png` and the `@2x` pair

How the map gets its basemap:

- There is no build-time basemap setting: the page's crew island calls `/api/basemap/token` before it creates the map (`fetchBasemapAccess` in `basemap-access.ts`) and again 10 minutes before `expiresAt`, and passes `baseUrl`, `token` and `tilesFile` down (the archive URL is `baseUrl/tilesFile`, so the dated file the Owner chose is read without a deploy: [basemap guide](basemap.md#dated-map-files)); with no valid choice the call answers 404 and the page shows "The map is not set up yet.".
- For crew the token request, a preconnect to the blob host and the PMTiles header read start earlier than the island, from `startEarlyBasemap` in `basemap-warm.ts`, and the island reuses that in-flight request and the same archive from `pmtiles-registry.ts` ([warming](basemap.md#warming-the-first-map-load)).
- `MapLibreTrackMap` adds the token with `transformRequest` to glyph and sprite requests whose URL starts with the base, and to PMTiles range requests through `TokenisedSource` (the `pmtiles://` protocol does not go through `transformRequest`).
- A changed `basemapToken` prop takes effect on the next request with no new map.
- The token is never in a built page: `dist-tests/no-track-data.test.ts` rejects a `blob.core.windows.net/basemap` address or a `sig=` in any page.
- Production flow and what the token protects: [basemap guide](basemap.md#in-azure-production).
- The CSP allows `worker-src 'self' blob:` (`astro.config.mjs` and `public/staticwebapp.config.json`) because MapLibre runs its tile worker from a blob.
- MapLibre 6 looks for its worker beside the bundle, so `MapLibreTrackMap.tsx` imports it with `?url` and calls `setWorkerUrl`.

Attribution is on the basemap source and shown in full (not collapsed): OpenStreetMap contributors and Protomaps.
Do not remove it.

## Track data (Crew, Lookout, Editor, Owner)

The map is fed by `GET /api/tracking/segments` ([passage log §7](passage-log.md#7-api)): each Leg carries its simplified line as a GeoJSON Feature of a LineString with one time per coordinate.
The old `GET /api/tracking/tracks` and its gap-based leg placeholder were removed on 2026-12-11; legs now come from the stored segments only.
Code: `Libs/NashaApi/Tracking/SegmentsApi.cs`; the shared limits are constants on `TrackingApi` (which now serves only `GET /api/tracking/latest`), listed in [GPS fix processing §10](../architecture/gps-fix-processing.md#10-constants-in-code).

- Roles: who may call it and where the check is are in [GPS fix processing §8](../architecture/gps-fix-processing.md#8-who-sees-what); checked in `SegmentsApi`, not the UI.
- Limits: too many GPS fixes in the range is a 400 ("narrow it"), and the number of points across all Legs in the answer is capped by simplifying with a doubling tolerance; the values are in [GPS fix processing §10](../architecture/gps-fix-processing.md#10-constants-in-code). The range limits are the segments settings ([GPS fix processing §9](../architecture/gps-fix-processing.md#9-settings)).
  A time with no offset counts as UTC.
- Simplifying: our own Douglas-Peucker (`TrackSimplifier`, pure, in `Tracking/Domain`).
  NetTopologySuite (gps-tracking §3.3a) simplifies bare geometry and would drop each vertex's time, which playback needs, so it was not used; the function is about 40 lines with tests.
  Distance is haversine, within about 0.5%.
- Logging: counts only, never a position.

### Latest GPS fix (Crew, Lookout, Editor, Owner)

`GET /api/tracking/latest` (optional `vessel`): the newest valid GPS fix as `{ time, latitude, longitude }`, 404 when there is none.
Guarded by `RoleGuard.RequireLocationAccess` (Crew, Lookout, Editor or Owner, A8, S6) plus the vessel's read role, `no-store`, nothing logged but the fact.
`TrackingApi.GetLatestAsync` finds the newest day with `IGpsFixStore.CountAsync`, then reads that day (it tries a few of the newest days with GPS fixes, in case the newest hold only invalid ones; the count is in [GPS fix processing §10](../architecture/gps-fix-processing.md#10-constants-in-code)); there is no new store method.

The page uses it for the Live card and to choose its default window.
Hosts: `TrackingEndpoints.cs`, `GetLatestGpsFix.cs`.

## Zone picker (Owner, settings page)

A second, smaller map for placing a privacy zone's centre ([admin settings](admin-settings.md#privacy-zones-s4)).
It reuses the same basemap, token (`GET /api/basemap/token`, renewed by `use-renewed-basemap.ts`) and theme swap; no new library or tile source.

- Props are `ZonePickerProps` in `types.ts`: `centre`, `radiusNm`, `onPick(lon, lat)`, `onProblem(fatal)`, plus the basemap and theme props. The caller owns the position; a click is only reported.
- `zone-geo.ts` builds the circle as a great-circle ring (96 steps) with unwrapped longitudes, so a circle over the antimeridian is one piece, and latitudes clamped to the Web Mercator limit (a circle over a pole is drawn clamped). `zone-style.ts` adds the fill, outline and centre layers to the Protomaps style, using the track colours that already clear 3:1.
- `startView` (the browser's position, from `browser-position.ts`) sets where an empty map starts, at zoom 8, instead of the whole world. It only sets the view: no marker, no fields. It is used in memory only, never stored or sent, ignored once a centre is set or the person has panned, and a refusal leaves the world view. The wrapper's `data-start-view` says `browser` or `world` (never a coordinate), for tests.
- With no centre and no start view the map shows the whole world; with one it fits the circle. It refits only when the circle leaves the view, and respects reduced motion.
- `onProblem(true)` means the map could not start (no WebGL); `false` means a tile or style piece failed. The dialog turns either into plain words and keeps the number fields.

## Accessibility (WCAG 2.2 AA)

The leg list is the text alternative and drives selection, so a keyboard or screen-reader user can do everything a pointer user can.
The canvas takes the keyboard (arrows pan, plus and minus zoom; rotation is off), the zoom buttons are real buttons, and focus rings are visible (`map.css`).

Reduced motion: no animated fit and no fade.
Track colours (`TRACK_COLOURS` in `style.ts`) are navy on a white casing in light and pale teal on a navy casing in dark, picked for 3:1 against water and land (WCAG 1.4.11); the MapLibre attribution and popup are pinned to navy on white (13:1).
Contrast of the track against the real basemap was **not measured in a browser**; check it when the basemap is served.

## Privacy rules the component relies on

- Everything here is exact position data (S6): Crew and up only, fetched from the API after sign-in, never built into a static page.
  `Webs/NashaSite/dist-tests/no-track-data.test.ts` fails the build if a built page holds GeoJSON, leg fields or a coordinate pair.
- The island sits in the signed-in box on `/where-we-are`, which carries the roles attribute, and uses `client:visible` so it does nothing for people who are not shown the box.
- The public Where we are page uses this same component, fed by `GET /api/public/passages` ([public passages](public-passages.md)): a separate, delayed projection computed at request time that is never made by filtering the crew data, and it passes no marker for the boat's position.
  The old made-up `RegionMap.astro` is gone.
- Tests, fixtures and docs use made-up coordinates in open ocean only.

## Adding a provider

1. Add its name to `MapProviderName` in `types.ts`.
2. Write `<Name>TrackMap.tsx` implementing `TrackMapProps`, with no library type in its props.
3. Add it to `PROVIDERS` in `TrackMap.tsx` as a `lazy(() => import(...))` and set `PUBLIC_MAP_PROVIDER`.
4. Keep what the MapLibre one does: attribution, theme swap, reduced motion, selection by leg id, keyboard use.
5. Add the provider's hosts to the CSP in both places and note them here.

## Checks

`pnpm test` (`map.test.tsx`, `zone-geo.test.ts`, `zone-style.test.ts`), `pnpm test:dist` (`no-track-data.test.ts`), `dotnet test` (`SegmentsApiFacts`, `TrackingApiFacts`, `TrackingHostFacts`, the OpenAPI snapshot).
