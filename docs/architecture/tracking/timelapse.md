# Season timelapse

> Feature: [Season timelapse](../../features.md#season-timelapse).
> Last updated: 2026-12-21 (share link dropped). Earlier: 2026-12-11. The Season timelapse card on the stats page and the two endpoints behind it.

What is built is under [season timelapse](../../features.md#season-timelapse) in the features. The privacy rules themselves are not repeated here: they are in [GPS fix privacy](gps-fix-privacy.md) (the rules) and [GPS fix serving §5](gps-fix-serving.md#5-the-anonymous-passages-endpoint) (the endpoint).

## 1. What the visitor gets

The card "Season timelapse" on `/stats/` ([`SeasonTimelapse.tsx`](../../../Webs/NashaSite/src/components/timelapse/SeasonTimelapse.tsx)): the title and a **Year** accordion row under it (the shared `components/ui/AccordionPicker.tsx`: the row shows the chosen year and "n of m", it opens inline into the list of years, choosing one puts the list away and loads that year, focus returns to the row; at most 12 rem wide from the sm breakpoint; no put-away option), the map in the middle with the Live panel over its top-left corner, and the Play bar below.

- A **season is a calendar year**: in the boat's time zone (`Nasha:Logbook:BoatTimeZone`, set by the system from the latest processed GPS fix) for crew, in **UTC for the public**.
  - The server groups; the browser never does. A Leg belongs to the year it **started** in. The dropdown lists only years with a passage the caller may see; the newest is the default.
  - With no years the card says "No passages to replay yet." in the same frame, with no controls.
- Only **Legs play**, back to back. The scrubber covers the **time spent sailing**; each Leg's start is ticked on it. The playhead jumps from the end of one Leg to the start of the next and no line joins them (each Leg is its own line). A Stay takes no scrubber time.
- The Live panel ([`LiveCard.tsx`](../../../Webs/NashaSite/src/components/where/LiveCard.tsx), `replay` mode) shows the **real** date and time of the GPS fix at the played point, its position, speed, course and heading, with Follow and the collapse chevron. It is the GPS fix at the played point, never a last known one, so it shows no age.
- The Play bar is the existing [`PlayCard.tsx`](../../../Webs/NashaSite/src/components/where/PlayCard.tsx): play and pause, the speeds, colour by speed and the draggable scrubber, forwards and backwards.
  - On a phone (below lg) the card is hidden and the shared [`PlayRibbon.tsx`](../../../Webs/NashaSite/src/components/where/PlayRibbon.tsx) lies over the bottom of the map instead, driving the same player (see [Where we are](../site/where-we-are.md#on-a-phone-below-lg-1023-px-and-under)); the Year dropdown is the shared `SelectField.tsx`, unchanged to look at.
- The map carries no source badge: the card never tells the visitor which audience view they have (Navin, 2026-12-12).
- Times are in the **boat's zone for crew** and in **the visitor's own zone for the public** (`Intl.DateTimeFormat` with no explicit zone, via `visitorTimeZone()`); the card says "times in your time zone".
  - The boat's zone says roughly where she is, so it never reaches the public: the public answer's `timeZone` is the fixed string `UTC` (the zone its instants are in), the public year grouping ignores the setting (and does not even need it valid), and the public page never shows it.
  - The corner label says which source is on screen: "Crew: exact positions", "Public: past passages, delayed", or the rules-off wording.
- Code: [`timeline.ts`](../../../Webs/NashaSite/src/components/timelapse/timeline.ts) (the sailing clock: `buildTimeline`, `locate`), [`timelapse-api.ts`](../../../Webs/NashaSite/src/components/timelapse/timelapse-api.ts) (the two calls over the generated client). The map is the shared `TrackMap`; the year's Legs go in as one feature each.

## 2. The endpoints

[`TimelapseApi`](../../../Libs/NashaApi/Tracking/TimelapseApi.cs) in NashaApi; routed by NashaWeb ([`TimelapseEndpoints.cs`](../../../Apps/NashaWeb/Apis/Tracking/TimelapseEndpoints.cs)) and NashaFn ([`GetTimelapse.cs`](../../../Webs/NashaFn/Apis/Http/Tracking/GetTimelapse.cs)). Both are open to everyone: the **role picks the source on the server** and the client has no way to ask for one.

| Call | Answer |
|---|---|
| `GET /api/timelapse/years` | `{ years: [2026, 2025] }`, newest first: the years with at least one passage the caller may see. |
| `GET /api/timelapse/years/{year}` | `{ year, source, timeZone, privacyRulesOff, sailingSeconds, distanceNm, geometry, legs }`. `geometry` is a `MultiLineString`, one line per Leg, `[longitude, latitude]`; `legs[i]` (id, `startedAt`, `endedAt`, `distanceNm`, `times`) lines up with `geometry.coordinates[i]` and has one UTC time per point. `source` is `public` or `crew`. A year with no passage the caller may see, or an impossible year, is 404. |

### The code paths that decide what each role sees (for review)

| Caller | Source | Where it is decided |
|---|---|---|
| Anonymous, Guest | The public passages, through the one seam `ITimelapsePublicLegs` ([`PublicPassagesTimelapseLegs`](../../../Libs/NashaApi/Tracking/TimelapseApi.cs) today, which calls `PublicPassagesApi.GetAsync`: the live source computes the Legs at request time, and its rate limit and memory cache apply). It never reads the segment store or a GPS fix; `TimelapseApi` holds none of those stores. | `TimelapseApi.ReadsExactLegs` is `RoleGuard.RequireLocationAccess(principal).IsSuccess`, checked once before anything is read. |
| Lookout, Crew, Editor, Owner | The stored Legs: `SegmentsApi.GetSegmentsAsync` for a year's range and `SegmentsApi.ListLegsAsync` for the years, both under the segments call's own guards (the vessel role, then `RequireLocationAccess`). Stays are dropped. | `SegmentsApi.Authorise`. |

- **No new privacy rule and no filtering of our own.** What the public gets is what `GET /api/public/passages` returns (4-decimal positions, whole-second times, delayed, zones trimmed, hidden passages left out); a test proves every point an anonymous caller gets is in that answer.
  - If the Owner has switched the rules off the public answer says so (`privacyRulesOff`) and nothing else changes. No jitter.
- **Seam for the public source:** `PublicPassagesTimelapseLegs` is the only place the timelapse reaches the public passages; it calls `PublicPassagesApi.GetAsync`, which goes through the live source. A test pins that `TimelapseApi` takes the seam and neither a store, the live source nor `PublicPassagesApi`.
- **Year grouping** is the Leg's `Start`: in the boat's zone for crew (`TimelapseApi.GetYearsAsync` and `CrewYearAsync` call `BoatZone()` only on the crew branch) and in UTC for the public (`TimeZoneInfo.Utc` in `GetYearsAsync` and `PublicYearAsync`), so a Leg that starts 23:30 UTC on 31 December is in the earlier year for the public even where it is already New Year aboard.
  - The crew year asks the segments call for January 1st 00:00 to the next January 1st 00:00 in that zone, which must stay inside `Nasha:Segments:ApiMaxRangeDays` (the segments reference owns it: 366 by default, a year fits).
  - A Leg the splitter gave fewer than two track points is left out of the year.
- **Caching:** none over HTTP. One URL answers differently by role, and a Static Web Apps route rule cannot vary by role, so the host's `no-store` stands (the `/api/*` rule in `staticwebapp.config.json`). The public source still gets the memory cache of the public passages answer (`PublicPassagesApi.CacheLifetime`).
- **After a hide toggle** the public source follows the live source, so the change shows within its cache windows ([GPS fix privacy §10](gps-fix-privacy.md#10-what-changes-the-answer-and-when)); there is no blank list.

## 3. Size

A year is one answer, with no thinning, chunking or stored per-year track. Measured with made-up data (positions near 10.0, 20.0; JSON as the API writes it): **60 legs of 100 points, 4 decimals (the public cap per passage) is 282 KB; 100 legs of 50 points is 241 KB; one 5,000-point crew line at 6 decimals is 249 KB**.

The crew year is bounded by the segments call's simplification to 5,000 points in all; the public year by 100 points per passage. About 47 bytes a point before compression.

## 4. Tests

- .NET: [`TimelapseApiFacts.cs`](../../../Tests/NashaLib.Tests/Hosts/TimelapseApiFacts.cs): the source per role, a year only the other source holds, no read of the segments or GPS fixes for an anonymous caller, every anonymous point in the public passages answer, no Stay for any role, the boat's calendar against UTC, rules-off, the rate limit, and both hosts (the NashaFn triggers and the NashaWeb routes).
- Site: [`timelapse.test.tsx`](../../../Tests/NashaSite.Tests/unit/components/timelapse/timelapse.test.tsx) (the timeline, the two calls, the Play card ticks, the Live panel in replay), `dist-tests/lifetime-stats.test.ts` (the built page holds an empty shell), [`season-timelapse.spec.ts`](../../../Tests/NashaSite.Tests/e2e/season-timelapse.spec.ts) (public, crew, no years, a failed call, both themes with axe, the phone ribbon and the desktop card).

## 5. Not built

A single-passage replay, every track ever sailed, journal entries and photos on the map, speed and wind overlays, an MP4 export, a stored or pre-computed track per year, and a landing-page version. The map draws the Legs with MapLibre and a playhead marker, not the deck.gl `TripsLayer` that [tech stack](../tech-stack.md) proposed.

## 6. Switching years

The voyage on screen stays (dimmed, `aria-busy`) while the next year loads, with the status "Loading <year>…" in the card; the dropdown stays mounted and keeps focus. A failed year shows "That year could not be loaded. Try again in a moment." in the same frame, with the dropdown still usable and no voyage.

## 7. Camera: Follow, Play and Pause

The zoom is the map component's follow zoom (`FOLLOW_ZOOM` in [`MapLibreTrackMap.tsx`](../../../Webs/NashaSite/src/components/map/MapLibreTrackMap.tsx), stated in the [map component guide](../site/where-we-are.md)); the card has no zoom number of its own. The decisions are pure steps in [`camera.ts`](../../../Webs/NashaSite/src/components/timelapse/camera.ts); the map frame carries `data-camera` (`following` or `overview`) and `data-fit-requests` so a spec can see them without a map.

| Action | Follow | Camera |
|---|---|---|
| Play | on | eases in to the follow zoom on the playhead, then keeps it centred (a jump per update, so the step from one Leg to the next never flies across the map) |
| Pause, or playback reaching the end of the last Leg | off | zooms out to the whole year's track |
| Follow button (a toggle: `aria-pressed`) | flips | on: eases in as above, also while paused; off: the map stays where it is |
| Dragging the scrubber while paused | unchanged | moves the Live panel and the marker; the camera moves only if Follow is on |
| Pan, zoom or keys on the map by hand | off | stays where the visitor put it |
| A new year | off | fits the new year |

With reduced motion the camera jumps instead of easing.
