# Where we are

> Status: **DRAFT** (2026-12-10). The page `/where-we-are/` (Prototype D, approved by Navin as is).

One page, one grid, two audiences. Crew, Editor and Owner see real data; everyone else sees the public view. Both fill **the same boxes** at every width; only the contents differ, so nothing moves when the audience is decided.

## Cards

| Card | Crew view | Public view |
| --- | --- | --- |
| Season (`SeasonCard.astro`) | Region name and general plans from `src/content/site` | Same, built |
| Map (`WhereCrew.tsx`, `TrackMap`) | Real map: tracks, last-known-fix arrow, playhead, speed colouring; the Live card sits in its top-left corner | The existing sample region map (`RegionMap.astro`) in the same slot |
| Live (`LiveCard.tsx`) | "Last known fix": time, age, position, and speed, course, heading from the last two points. Opaque navy panel, collapse button (a one-line strip on phones and tablets), Follow button. There is no live feed: no live dot, no "silent" state | Not present |
| Passage (`PassageCard.tsx`) | One row per leg from `GET /api/tracking/tracks`; the picked row has `aria-current` and shows distance, duration, average, from and to | Empty state: "Past passages appear here once they are public, after a 24-hour delay." |
| Play (`PlayCard.tsx`, `use-player.ts`) | Play and pause, speeds 1x, 10x, 100x, 1000x, "Colour by speed", a 1-second-step scrubber in the boat's local time | Same empty state |
| Privacy (`PrivacyCard.astro`) | "How we share our position", four rules in two columns | Same, built |

Card names for conversation: Season, Privacy, Live, Passage, Map, Play.

## Layout

`components/where/layout.ts` holds the one grid (`GRID`, `SLOT`, `FRAME`) used by the Astro public cards and the React crew cards. Desktop (lg and up): 12 columns; left 4 for Season then one tall Passage card down to the bottom of Play (rows scroll inside it); right 8 for the Map then Play; Privacy full width at the bottom. Below lg it is one column in this order: Season, Map, Passage, Play, Privacy; the Passage card is a fixed 26 rem and the Play card a fixed height so the empty public card equals the crew card. Checked at 1360, 1024, 820 and 390 px: every card's box is identical in the two views (`e2e/where-we-are.spec.ts` repeats the check).

## Which audience, before first paint

The page builds both blocks. The public block carries `data-hide-for="crew editor owner"`; the crew block (`display: contents`, so its cards are grid items) carries `data-show-for="crew editor owner"`, `data-crew-cards` and `hidden`. The roles boot script ([roles-cache.ts](../../Webs/NashaSite/src/lib/roles-cache.ts), decision #79) settles both from the remembered roles before first paint, and runs a second time right after the grid. The header's real check corrects them later (`applyRoleVisibility`), using the same attributes. The crew island (`client:visible`) fetches nothing until its wrapper is shown, so a signed-out visitor makes no position request. Hiding is cosmetic; the API checks the role on every call (A5).

## Data (crew only, fetched after sign-in, never built into a page)

1. `GET /api/tracking/latest`, `GET /api/vessels/nasha/logbook/settings` (boat time zone) and `GET /api/basemap/token`, in parallel. The token request (and a preconnect to the blob host and the PMTiles header read) actually starts earlier, from a script on the page as soon as the crew cards are shown, and the island reuses it: [warming](basemap.md#warming-the-first-map-load).
2. Window: the address's `?from=&until=` if given, else the latest fix back 30 days (`windowFor`, `DEFAULT_WINDOW_DAYS` in `latest-api.ts`). With no fix at all, the server's default.
3. `GET /api/tracking/tracks` for that window ([map component](map-component.md)).

A "passage" is a leg until stored passages exist. Speed per point is derived on the client from distance and time. Times use the boat's zone (Q3).

## Deferred, and why

- **Public projection** (regions, the 24-hour delay, trimming, privacy zones, per-passage visibility): safety-critical and separate. Until it exists the public view shows the sample region map and the empty states, and no track, point or position reaches it (`dist-tests/no-track-data.test.ts`).
- **Nights at anchor, stays and anchorage lists**: the data does not exist (detector D0 to D3); left out, not faked.
- **Live feed and the live dot**: there is no feed; the card says "Last known fix".
- **Heading** equals the course from the last two points; a real heading arrives with Signal K.

## Tests

`src/components/where/where.test.tsx` (fake coordinates only), `src/components/map/map.test.tsx`, `src/lib/site-tabs.test.ts` and `roles-cache.test.ts` (the hide-for attribute), `dist-tests/`, `e2e/where-we-are.spec.ts`, API tests in `Tests/NashaLib.Tests/Tracking/TrackingApiFacts.cs` and `Hosts/TrackingHostFacts.cs`.
