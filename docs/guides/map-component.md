# Map component

> Status: **DRAFT** (2026-12-10). Iteration 1: crew-only and local. Decision #86 (map library and basemap) is being added by the main session.

The site draws tracks through one narrow interface, `TrackMap`. GeoJSON and our own types go in; nothing from any map library comes out. MapLibre GL JS is the only implementation today.

## Files (`Webs/NashaSite/src/components/map/`)

| File | What it is |
| --- | --- |
| `types.ts` | `TrackMapProps` and the data types (`TrackCollection`, `TrackFeature`, `StayPoint`, `Bounds`). No library types. |
| `TrackMap.tsx` | The island: picks the implementation (config `PUBLIC_MAP_PROVIDER`, default `maplibre`), lazy-loads it, and renders the text alternative under it. |
| `MapLibreTrackMap.tsx` | The MapLibre implementation: pmtiles protocol (registered once), track layers, selection, popup, fit to bounds, theme swap, reduced motion. |
| `style.ts` | Pure: builds the MapLibre style (Protomaps layers for light or dark, glyphs, sprites, track layers). Tested without a browser. |
| `TrackLegList.tsx` | The text alternative: one button per leg with start, end and distance; it also drives selection. |
| `TracksPanel.tsx`, `tracks-api.ts` | The `/where-we-are` signed-in box: fetch, loading, failure and empty states, the `?from=&until=` pass-through. |
| `geo.ts`, `theme-watch.ts`, `map.css` | Extents, distance and time formatting, the API-to-map mapping; the theme observer; focus rings and contrast. |

## The interface

`TrackMapProps` (full comments in `types.ts`): `tracks` (a FeatureCollection of LineStrings whose properties are `startedAt`, `endedAt`, `times` (ISO, one per coordinate), `legIdx`, optional `distanceM`), optional `stays`, `bounds`, `selectedId` and `onSelect`, `theme` (`light` or `dark`), `basemapUrl`, optional `basemapToken`, `timeZone` (the boat's, Q3), optional `provider` and `label`. The map is controlled: the page owns the selection.

Later iterations add, without changing these props: a live boat marker, playback along `properties.times`, and `stays` as anchorage and marina points.

## Basemap contract

`basemapUrl` is a plain base (no query string; MapLibre appends `.json` and `.png` to the sprite URL) and `basemapToken` is the SAS query string from `GET /api/basemap/token`, empty locally. The same-origin NashaWeb routes (Local) are:

- `GET {base}/tiles.pmtiles` with Range requests (file `~/.nasha-data/basemap/bvi-fll.pmtiles`, zoom 15)
- `GET {base}/fonts/{fontstack}/{range}.pbf`
- `GET {base}/sprites/{light|dark}.json`, `.png` and the `@2x` pair

There is no build-time basemap setting: `TracksPanel` calls `/api/basemap/token` before it creates the map (`fetchBasemapAccess` in `basemap-access.ts`) and again 10 minutes before `expiresAt`, and passes `baseUrl` and `token` down. `MapLibreTrackMap` adds the token with `transformRequest` to glyph and sprite requests whose URL starts with the base, and to PMTiles range requests through `TokenisedSource` (the `pmtiles://` protocol does not go through `transformRequest`). A changed `basemapToken` prop takes effect on the next request with no new map. The token is never in a built page: `dist-tests/no-track-data.test.ts` rejects a `blob.core.windows.net/basemap` address or a `sig=` in any page. Production flow and what the token protects: [basemap guide](basemap.md#in-azure-production). The CSP allows `worker-src 'self' blob:` (`astro.config.mjs` and `public/staticwebapp.config.json`) because MapLibre runs its tile worker from a blob. MapLibre 6 looks for its worker beside the bundle, so `MapLibreTrackMap.tsx` imports it with `?url` and calls `setWorkerUrl`.

Attribution is on the basemap source and shown in full (not collapsed): OpenStreetMap contributors and Protomaps. Do not remove it.

## Tracks API (Crew, Editor, Owner)

`GET /api/tracking/tracks?from=&until=&maxGapHours=` (optional `vessel`, default `nasha`; `sim` needs Editor). Code: `Libs/NashaApi/Tracking/TrackingApi.cs`, route in `TrackingContracts.cs`, hosts `Apps/NashaWeb/Apis/Tracking/TrackingEndpoints.cs` and `Webs/NashaFn/Apis/Http/Tracking/GetTracks.cs`. It is not under `vessels/{vesselId}/` as the logbook routes are; `LogbookFnTriggerFacts.TheListCoversEveryLogbookTrigger` treats every `vessels/` route as a logbook one.

- Roles: Crew and up. Lookout (shore contact), Guest and signed-out callers are refused (403 or 401). Checked in `TrackingApi`, not the UI.
- Limits (this doc owns them; the constants are on `TrackingApi`): default range 30 days; at most 366 days; `maxGapHours` above 0 and up to 720, default 6; over 100,000 fixes in the range is a 400 ("narrow it"); at most 5,000 points in the answer (the simplify tolerance starts at 20 m and doubles until it fits). Bad input is a 400 problem naming the field. A time with no offset counts as UTC.
- Legs: `GapLegDetector.Split` cuts where two fixes are further apart than `maxGapHours`. It is a placeholder for the D0 detector; the real one replaces it behind the same call. A leg of one fix is not a track and is left out.
- Simplifying: our own Douglas-Peucker (`TrackSimplifier`, pure, in `Tracking/Domain`). NetTopologySuite (gps-tracking §3.3a) simplifies bare geometry and would drop each vertex's time, which playback needs, so it was not used; the function is about 40 lines with tests. Distance is haversine, within about 0.5%.
- Logging: counts only, never a position.

## Accessibility (WCAG 2.2 AA)

The leg list is the text alternative and drives selection, so a keyboard or screen-reader user can do everything a pointer user can. The canvas takes the keyboard (arrows pan, plus and minus zoom; rotation is off), the zoom buttons are real buttons, and focus rings are visible (`map.css`). Reduced motion: no animated fit and no fade. Track colours (`TRACK_COLOURS` in `style.ts`) are navy on a white casing in light and pale teal on a navy casing in dark, picked for 3:1 against water and land (WCAG 1.4.11); the MapLibre attribution and popup are pinned to navy on white (13:1). Contrast of the track against the real basemap was **not measured in a browser**; check it when the basemap is served.

## Privacy rules the component relies on

- Everything here is exact position data (S6): Crew and up only, fetched from the API after sign-in, never built into a static page. `Webs/NashaSite/dist-tests/no-track-data.test.ts` fails the build if a built page holds GeoJSON, leg fields or a coordinate pair.
- The island sits in the signed-in box on `/where-we-are`, which carries the roles attribute, and uses `client:visible` so it does nothing for people who are not shown the box.
- The public `RegionMap.astro` is unchanged: a region only, no point or track (S2 to S5).
- Public use needs a separate, delayed, region-only projection (gps-tracking §3.7); this component must not be pointed at it by filtering the private data.
- Tests, fixtures and docs use made-up coordinates in open ocean only.

## Adding a provider

1. Add its name to `MapProviderName` in `types.ts`.
2. Write `<Name>TrackMap.tsx` implementing `TrackMapProps`, with no library type in its props.
3. Add it to `PROVIDERS` in `TrackMap.tsx` as a `lazy(() => import(...))` and set `PUBLIC_MAP_PROVIDER`.
4. Keep what the MapLibre one does: attribution, theme swap, reduced motion, selection by leg id, keyboard use.
5. Add the provider's hosts to the CSP in both places and note them here.

## Checks

`pnpm test` (`map.test.tsx`), `pnpm test:dist` (`no-track-data.test.ts`), `dotnet test` (`TrackLegsFacts`, `TrackingApiFacts`, `TrackingHostFacts`, the OpenAPI snapshot).
