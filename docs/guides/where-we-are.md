# Where we are

> Status: **DRAFT** (2026-12-12). The page `/where-we-are/` (Prototype D, approved by Navin as is).
> What is processed, stored and published, and who may see which data, is owned by [GPS fix processing](../architecture/gps-fix-processing.md); this page keeps the page's own behaviour.

One page, one grid, two audiences.
Crew, Editor and Owner see real data; everyone else sees the public view.
Both fill **the same boxes** at every width; only the contents differ, so nothing moves when the audience is decided.

## Cards

| Card | Crew view | Public view |
| --- | --- | --- |
| Season (`SeasonCard.astro`) | Region name from `src/content/site` (built); the general plans text from the setting `Nasha:General:GeneralPlans`, fetched in the browser by the `GeneralPlans.tsx` island and cached there ([public site values](../architecture/public-site-values.md)): the heading is always shown; the text holds its space until an answer is known, and an empty text shows only the heading | Same |
| Map (`WhereView.tsx`, `TrackMap`) | Real map: tracks, last-known-GPS-fix arrow, playhead, speed colouring; the Live card sits in its top-left corner | The same real map showing the public passages only (no marker for where the boat is, no Live card); the pill says "Public: past passages, delayed", or "Public: every passage, including the current one" (and the Passage card is titled "Passages") when the answer has `privacyRulesOff` ([public passages](public-passages.md#switching-the-rules-off)) |
| Live (`LiveCard.tsx`) | "Last known GPS fix": time, age, position, and speed, course, heading from the last two points (see the notes below the table) | Not present |
| Passage (`PassageCard.tsx`) | One row per Leg and per Stay from `GET /api/tracking/segments`, in time order, newest first (Stays are also markers on the map); the picked row has `aria-current` and shows distance, duration, average, from and to. The newest row is open on arrival; **clicking the open row again (or pressing Enter or Space on it) puts it away**, nothing is open, the map fits every passage again and the Play card says "Pick a passage to play it."; clicking another row opens it and the map moves to it (`selection.ts`; both pages). **The Owner alone** also gets an eye button on every Leg card, open or closed (`VisibilityButton.tsx`, `passage-visibility.ts`): on an open card at the right end of the From and To lines (the text keeps clear of it), on a closed card in the bottom right corner below the text; a 36 px rounded box (the icon 18 px, above the 24 px WCAG 2.2 target minimum) that takes the card's rounded-rectangle shape on hover and focus, not a circle; an eye when the Owner has not hidden it (label "Not hidden. The public sees it only when the privacy rules allow. Hide it.": the delay, the distance rule and the privacy zones may still keep it from the public), a slashed eye when hidden ("Hidden from the public. Show it."). It is a real button outside the row button, so a click neither picks nor opens the card; it is disabled while the `PUT` is in flight, a failure keeps the old state and says "The change was not confirmed. Reload the page to check, then try again." (the flag may have been saved and the run request lost); the picture follows the server's answer, never a guess ([GPS fix processing §6.9](../architecture/gps-fix-processing.md#69-hiding-a-passage-s5)). Crew, Lookout and Editor see no eye, and the server sends them no flag. **A Stay row** is picked the same way (`aria-current`, a second click puts it away; the map marker and ring are drawn heavier and the map fits the Stay's radius, or 400 m around the point where the public answer has no radius, never closer than zoom 15); it says its kind (At anchor, On a mooring or In a marina), its dates, its position and, for crew only, its nights counted in the boat's zone (the public answer carries none). A Stay has nothing to play, so the Play card says so. **The Owner alone** gets the eye on it and, immediately to the left of the eye, a **kind button** (the same Owner-only flag as the eye; `StayKindButton.tsx`): the same 36 px box as the eye (one shared class, `CARD_BUTTON_BOX`), showing the current kind's icon with a small caret, named "Kind of stay: In a marina. Change" (`aria-haspopup="menu"`). It opens a menu of the three kinds, each an icon and its words (At anchor, On a mooring, In a marina) with the current one ticked and `aria-checked`; the menu is the shared `PopupMenu.tsx`, the same component as the logbook note's Attach button, so a click, Enter, Space or ArrowDown opens it with the current kind focused, ArrowUp, ArrowDown, Home and End move, Escape closes and returns focus to the button, Tab or a click outside closes, and each item is 44 px high. One pick saves at once through `PUT /api/tracking/stays/{segmentId}/kind` (picking the kind already set sends nothing); meanwhile the button shows the picked kind, is `aria-busy` and ignores clicks (it stays focusable, so focus is kept), and the small text at the left of the card says "Saving…"; a failure puts the old kind back and says "The kind was not saved. Try again in a moment." The kind's source (Default, Detected, Owner) is stored and sent in the segments answer but is not shown anywhere (`stay-kind-api.ts`). **The three icons** (`components/map/stay-kind-icons.tsx`, one module so the map markers can reuse them later; line drawings on a 24 grid with 2 px round strokes in `currentColor`, like the eye, decorative with `aria-hidden`): an anchor (ring, shaft with stock, curved arms), a mooring buoy (a ball with its band, the line down and a block on the bottom) and a marina (a sailboat hull with mast and sail beside a pier deck on two posts). Everyone else sees the kind as plain text. Map markers name the kind in their label and tooltip ("Stay at anchor") | Titled "Past passages": the same rows from `GET /api/public/passages`, in UTC; "No public passages yet." when there are none |
| Play (`PlayCard.tsx`, `use-player.ts`) | Play and pause, speeds 1x, 10x, 100x, 1000x, "Colour by speed", a 1-second-step scrubber in the boat's local time | The same controls over the picked public passage, in UTC; the same plain message when there is none |
| Privacy (`PrivacyCard.astro`) | "How we share our position", four rules in two columns (past passages are real positions after a delay, never the one in progress; places near us now and our home marina are left out) | Same, built |

Notes on the Live card (crew view):

- Opaque navy panel, collapse button (a one-line strip on phones and tablets), Follow button.
- There is no live feed: no live dot, no "silent" state.

Card names for conversation: Season, Privacy, Live, Passage, Map, Play.

## Layout

`components/where/layout.ts` holds the one grid (`GRID`, `SLOT`, `FRAME`) used by both audiences' island, `WhereView.tsx` (`audience="public"` or `"crew"`, one set of components and one data shape in `where-data.ts`; decision #109).

- Desktop (lg and up): 12 columns.
  - Left 4 for Season then one tall Passage card down to the bottom of Play (rows scroll inside it).
  - Right 8 for the Map then Play.
  - Privacy full width at the bottom.
- Below lg it is one column in this order: Season, Map, Passage, Play, Privacy; the Passage card is a fixed 26 rem and the Play card a fixed height so the empty public card equals the crew card.

Checked at 1360, 1024, 820 and 390 px: every card's box is identical in the two views (`e2e/where-we-are.spec.ts` repeats the check).

### On a phone (below lg, 1023 px and under)

The same breakpoint as `useNarrow` (the Live card's strip). Desktop is not touched: every phone rule is `max-lg:` or `lg:hidden`, or rendered only when `useNarrow()` is true.

- **Play ribbon** (`PlayRibbon.tsx`, region "Voyage controls"): lies over the bottom of the map frame, above the scale bar and attribution. Play and Pause, the Voyage time slider, one speed button that steps through the speeds and the boat time. It drives the same `usePlayer` as the Play card. It shows only while a Leg is picked. Colour by speed is a desktop control only.
- **Play card and Passages list** are hidden below lg (`max-lg:hidden` in `SLOT.passage` and `SLOT.play`).
- **Passage picker** (`PassagePicker.tsx`, built on `components/ui/SelectField.tsx`, the Stats page's Year look): a drop-down at the top right above the map, in the same list order as the list (newest first), labelled "Passages" or "Past passages". Choosing one opens it as a click on its row does. It carries only what the rows already say (Leg number or Stay kind, and the date). The row keeps its height while loading so the map does not move.
- The Owner's eye and Stay kind button live on the list rows, so on a phone they are not available; the Owner uses a wider screen.
- The map's fit keeps `RIBBON_BOTTOM` clear along the bottom while the ribbon shows.

## Which audience, before first paint

The page builds both blocks.

- The public block carries `data-hide-for="crew editor owner"` and `data-public-cards`.
- The crew block (`display: contents`, so its cards are grid items) carries `data-show-for="crew editor owner"`, `data-crew-cards` and `hidden`.

The roles boot script ([roles-cache.ts](../../Webs/NashaSite/src/lib/roles-cache.ts), decision #79) settles both from the remembered roles before first paint, and runs a second time right after the grid.
The header's real check corrects them later (`applyRoleVisibility`), using the same attributes.
The crew island (`client:visible`) fetches nothing until its wrapper is shown, so a signed-out visitor makes no position request.
Hiding is cosmetic; the API checks the role on every call (A5).

## Data

**Public** ([`public-api.ts`](../../Webs/NashaSite/src/components/where/public-api.ts), `WhereView.tsx` with `usePublicData`):

- `GET /api/public/passages` (delayed, withheld and trimmed as in [GPS fix processing §6](../architecture/gps-fix-processing.md#6-the-public-passages-computed-at-request-time); the answer's shape is in [public passages](public-passages.md)), then, only if there is at least one passage, the anonymous `GET /api/basemap/token`.
- **A signed-out visitor now makes a basemap request and connects to Azure Storage for the tiles**; the early preconnect and PMTiles header read in `basemap-warm.ts` stay crew only, so a public visit pays the connection when the map starts.
- The answer's `stays` (id, kind, dates and a point; no radius, no nights, no Owner flag) are mapped to the same `StayPoint` the crew view uses, so the same list rows and markers draw them; the page adds nothing the answer does not carry. Public Stays are not in the season timelapse.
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
   - **Stays** become markers: every Stay has a centre and a radius, so each is drawn as a marker with a ring of its radius, labelled with its kind ("Stay at anchor", "Stay on a mooring", "Stay in a marina") and its dates and duration (no place name exists yet). The kind comes from `stayKind` (an answer with none, or one the page does not know, reads as In a marina, the server's default).
   - A Stay found across a tracker gap (`gapCount` above 0) is drawn hollow with a dashed ring and labelled with its kind and "· tracker off, position approximate".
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

`src/components/where/where.test.tsx` (fake coordinates only), `src/components/map/map.test.tsx`, `src/lib/site-tabs.test.ts` and `roles-cache.test.ts` (the hide-for attribute), `public.test.tsx`, `mobile.test.tsx` (ribbon and picker), `dist-tests/`, `e2e/where-we-are.spec.ts` (phone and desktop), API tests in `Tests/NashaLib.Tests/Tracking/TrackingApiFacts.cs` and `Hosts/TrackingHostFacts.cs`.
