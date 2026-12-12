# Where we are

> Status: **DRAFT** (2026-12-11). The page `/where-we-are/` (Prototype D, approved by Navin as is).
> What is processed, stored and published, and who may see which data, is owned by [GPS fix processing](../architecture/gps-fix-processing.md); this page keeps the page's own behaviour.

One page, one grid, two audiences.
Crew, Editor and Owner see real data; everyone else sees the public view.
Both fill **the same boxes** at every width; only the contents differ, so nothing moves when the audience is decided.

## Cards

| Card | Crew view | Public view |
| --- | --- | --- |
| Season (`SeasonCard.astro`) | Region name from `src/content/site` (built); the general plans text from the setting `Nasha:General:GeneralPlans`, fetched in the browser by the `GeneralPlans.tsx` island and cached there ([public site values](../architecture/public-site-values.md)): the heading is always shown; the text holds its space until an answer is known, and an empty text shows only the heading | Same |
| Map (`WhereCrew.tsx` / `WherePublic.tsx`, `TrackMap`) | Real map: tracks, last-known-GPS-fix arrow, playhead, speed colouring; the Live card sits in its top-left corner | The same real map showing the public passages only (no marker for where the boat is, no Live card); the pill says "Public: past passages, delayed", or "Public: every passage, including the current one" (and the Passage card is titled "Passages") when the answer has `privacyRulesOff` ([public passages](public-passages.md#switching-the-rules-off)) |
| Live (`LiveCard.tsx`) | "Last known GPS fix": time, age, position, and speed, course, heading from the last two points (see the notes below the table) | Not present |
| Passage (`PassageCard.tsx`) | One row per Leg from `GET /api/tracking/segments` (Stays are not rows; they are markers on the map); the picked row has `aria-current` and shows distance, duration, average, from and to. The newest row is open on arrival; **clicking the open row again (or pressing Enter or Space on it) puts it away**, nothing is open, the map fits every passage again and the Play card says "Pick a passage to play it."; clicking another row opens it and the map moves to it (`selection.ts`; both pages). **The Owner alone** also gets an eye button on every Leg card, open or closed (`VisibilityButton.tsx`, `passage-visibility.ts`): on an open card at the right end of the From and To lines (the text keeps clear of it), on a closed card in the bottom right corner below the text; a 36 px rounded box (the icon 18 px, above the 24 px WCAG 2.2 target minimum) that takes the card's rounded-rectangle shape on hover and focus, not a circle; an eye when the Owner has not hidden it (label "Not hidden. The public sees it only when the privacy rules allow. Hide it.": the delay, the distance rule and the privacy zones may still keep it from the public), a slashed eye when hidden ("Hidden from the public. Show it."). It is a real button outside the row button, so a click neither picks nor opens the card; it is disabled while the `PUT` is in flight, a failure keeps the old state and says "The change was not confirmed. Reload the page to check, then try again." (the flag may have been saved and the run request lost); the picture follows the server's answer, never a guess ([GPS fix processing §6.9](../architecture/gps-fix-processing.md#69-hiding-a-passage-s5)). Crew, Lookout and Editor see no eye, and the server sends them no flag | Titled "Past passages": the same rows from `GET /api/public/passages`, in UTC; "No public passages yet." when there are none |
| Play (`PlayCard.tsx`, `use-player.ts`) | Play and pause, speeds 1x, 10x, 100x, 1000x, "Colour by speed", a 1-second-step scrubber in the boat's local time | The same controls over the picked public passage, in UTC; the same plain message when there is none |
| Privacy (`PrivacyCard.astro`) | "How we share our position", four rules in two columns (past passages are real positions after a delay, never the one in progress; places near us now and our home marina are left out) | Same, built |

Notes on the Live card (crew view):

- Opaque navy panel, collapse button (a one-line strip on phones and tablets), Follow button.
- There is no live feed: no live dot, no "silent" state.

Card names for conversation: Season, Privacy, Live, Passage, Map, Play.

## Layout

`components/where/layout.ts` holds the one grid (`GRID`, `SLOT`, `FRAME`) used by the public island (`WherePublic.tsx`) and the crew island (`WhereCrew.tsx`).

- Desktop (lg and up): 12 columns.
  - Left 4 for Season then one tall Passage card down to the bottom of Play (rows scroll inside it).
  - Right 8 for the Map then Play.
  - Privacy full width at the bottom.
- Below lg it is one column in this order: Season, Map, Passage, Play, Privacy; the Passage card is a fixed 26 rem and the Play card a fixed height so the empty public card equals the crew card.

Checked at 1360, 1024, 820 and 390 px: every card's box is identical in the two views (`e2e/where-we-are.spec.ts` repeats the check).

## Which audience, before first paint

The page builds both blocks.

- The public block carries `data-hide-for="crew editor owner"` and `data-public-cards`.
- The crew block (`display: contents`, so its cards are grid items) carries `data-show-for="crew editor owner"`, `data-crew-cards` and `hidden`.

The roles boot script ([roles-cache.ts](../../Webs/NashaSite/src/lib/roles-cache.ts), decision #79) settles both from the remembered roles before first paint, and runs a second time right after the grid.
The header's real check corrects them later (`applyRoleVisibility`), using the same attributes.
The crew island (`client:visible`) fetches nothing until its wrapper is shown, so a signed-out visitor makes no position request.
Hiding is cosmetic; the API checks the role on every call (A5).

## Data

**Public** ([`public-api.ts`](../../Webs/NashaSite/src/components/where/public-api.ts), `WherePublic.tsx`):

- `GET /api/public/passages` (delayed, withheld and trimmed as in [GPS fix processing §6](../architecture/gps-fix-processing.md#6-the-public-passages-computed-at-request-time); the answer's shape is in [public passages](public-passages.md)), then, only if there is at least one passage, the anonymous `GET /api/basemap/token`.
- **A signed-out visitor now makes a basemap request and connects to Azure Storage for the tiles**; the early preconnect and PMTiles header read in `basemap-warm.ts` stay crew only, so a public visit pays the connection when the map starts.
- Nothing else is fetched: no tracks, no latest GPS fix, no settings, no crew route (`e2e/where-we-are.spec.ts` asserts it).
- If the token fails the list and the Play card still work and the map frame says so; if the map cannot start (no WebGL) `MapErrorBoundary` says so and the rest stays up.
- Times are UTC, because the boat's zone comes from settings that are not public.
- Nothing is fetched until the roles check has left the public wrapper shown, and crew never see these cards.

**Crew** (fetched after sign-in, never built into a page):

1. `GET /api/tracking/latest`, `GET /api/vessels/nasha/logbook/settings` (boat time zone) and `GET /api/basemap/token`, in parallel.
   The token request (and a preconnect to the blob host and the PMTiles header read) actually starts earlier, from a script on the page as soon as the crew cards are shown, and the island reuses it: [warming](basemap.md#warming-the-first-map-load).
2. Window: the address's `?from=&until=` if given, else the latest GPS fix back 30 days (`windowFor`, `DEFAULT_WINDOW_DAYS` in `latest-api.ts`, the page's own constant and not the segments API's range setting).
   With no GPS fix at all, the server's default.
3. `GET /api/tracking/segments` for that window ([`segments-api.ts`](../../Webs/NashaSite/src/components/map/segments-api.ts), [passage log](passage-log.md)).
   - **Legs** become the track lines, with each Leg's per-point times, distance and a leg number from their order.
   - **Stays** become markers: every Stay has a centre and a radius, so each is drawn as a marker with a ring of its radius, labelled "Stay" with its dates and duration (no place name exists yet).
   - A Stay found across a tracker gap (`gapCount` above 0) is drawn hollow with a dashed ring and labelled "Stay · tracker off, position approximate".
   - A Stay with no centre is not drawn.
   - Fields relied on: `id`, `kind`, `start`, `end`, `distanceNm`, `gapCount`, `centre`, `radiusM`, `track.geometry.coordinates`, `track.times`; none had to be added.

**Who sees it:** the roles in `LOCATION_ROLES` in `lib/site-tabs.ts`, checked again by the API ([GPS fix processing §8](../architecture/gps-fix-processing.md#8-who-sees-what)); nothing else of the logbook opens to a Lookout.

**Empty state:** when there is no Leg, the Passage and Play cards say "No passages yet." in the same boxes; the Owner alone also sees "Process the positions in Settings, under Map and tracking." with a link to the Admin page (read from the roles the header remembers).

A crew "passage" is a leg until stored passages exist.
Speed per point is derived on the client from distance and time.
Crew times use the boat's zone (Q3).

## Deferred, and why

- **The full public projection** (named regions, real privacy zones, the S5 override text, the stored-passages model): the public view uses the minimal projection of [GPS fix processing §6](../architecture/gps-fix-processing.md#6-the-public-passages-computed-at-request-time) until then.
  No region is shaded.
  No track or point is built into a page (`dist-tests/no-track-data.test.ts`).
- **Nights at anchor and anchorage lists**: the data does not exist (detectors D2 and D3); left out, not faked.
- **Live feed and the live dot**: there is no feed; the card says "Last known GPS fix".
- **Heading** equals the course from the last two points; a real heading arrives with Signal K.

## Tests

`src/components/where/where.test.tsx` (fake coordinates only), `src/components/map/map.test.tsx`, `src/lib/site-tabs.test.ts` and `roles-cache.test.ts` (the hide-for attribute), `public.test.tsx`, `dist-tests/`, `e2e/where-we-are.spec.ts`, API tests in `Tests/NashaLib.Tests/Tracking/TrackingApiFacts.cs` and `Hosts/TrackingHostFacts.cs`.
