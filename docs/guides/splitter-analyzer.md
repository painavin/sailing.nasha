# Splitter analyzer (local only)

> Last updated: 2026-12-30 (docs review: the site's address `www.svnasha.com`, closed item numbers removed, links and statuses corrected). Earlier: 2026-12-20 (the build output is named as code, not linked; `.prettierignore` skips the lockfile). The server side and the page are built; the page is a local development tool.

A developer tool for looking inside the Leg and Stay splitter ([GPS fix processing §5.3](../architecture/tracking/gps-fix-processing.md#53-the-splitter-legstaysplitter)). It reads the GPS fixes in **your local database**, runs the real `LegStaySplitter` on a window of them with a trace switched on, and answers with the GPS fixes, the splitter's decisions and the segments, as JSON for a page to play back. **It is never deployed, never public and never in the site build.**

## 1. What is built and what is not

| Part | State |
|------|-------|
| Trace hooks in the splitter (`ISplitTrace`, [`SplitTrace.cs`](../../Libs/NashaLib/Tracking/Domain/SplitTrace.cs)) | Built (phase 1) |
| Prefix replay (the splitter run on the first K accepted GPS fixes), live-versus-final comparison | Built (phase 1) |
| Threshold overrides on a copy of the settings, diff against the stored segments | Built (phase 1) |
| JSON routes under `/local/splitter/api/` in [`Apps/NashaWeb/Local/`](../../Apps/NashaWeb/Local/) | Built (phase 1) |
| The page: map, charts, playback, breakpoints, timeline, live-versus-final, threshold form (`Apps/NashaWeb/Local/ui/`) | Built. `pnpm build` there before starting NashaWeb (section 2). |

## 1a. The page

A small React 19 and TypeScript project, [`Apps/NashaWeb/Local/ui/`](../../Apps/NashaWeb/Local/ui/), with its own `package.json`, its own lockfile and its own `pnpm-workspace.yaml` (so the site's pnpm never sees it, and CI neither installs nor builds it; tests guard both). It is plain on purpose: it is for analysing the data, not for looks, and it has no WCAG polish (buttons are buttons and fields have labels, nothing more).

The page's `@site` alias reaches the site's `openapi-fetch`, so `pnpm check` and `pnpm build` need `Webs/NashaSite/node_modules` to exist: run `pnpm install` in `Webs/NashaSite` first (a fresh worktree fails until you do).

```bash
cd Apps/NashaWeb/Local/ui
pnpm install
pnpm build        # type check, then Vite builds into Apps/NashaWeb/Local/page (git-ignored)
pnpm test         # vitest: playback clock, breakpoints, backdate repaint, filters, formatting, answer guards
pnpm lint && pnpm format:check   # .prettierignore skips pnpm-lock.yaml
```

Rebuild NashaWeb (`dotnet build`) after `pnpm build`: a `Content` item copies the built page next to the app. Until the page is built `/local/splitter/` answers 404 and says how to build it. `pnpm dev` serves the page from Vite on port 5183 and proxies `/local/splitter/api` and the basemap routes to a NashaWeb already running on 7183.

### Layout, one screen

**Layout: one screen, a pipeline.** On a window 1100 px wide or more the page is exactly the browser window (100vh, no page scroll).

Input, map and status sit in a row across the top (about 5/8 of the height) and the output is a band below (about 3/8), and every card scrolls on its own when its content is longer, so an opened section never pushes anything off screen.

The map takes whatever space is left in its card and resizes with the window; the playback controls sit directly under it and stay visible. Under 1100 px the cards stack in the order input, map, status, output and the page scrolls.

### GPS fix numbers on the page

**GPS fix numbers.** GPS fix numbers on this page are the 0-based indexes of the accepted GPS fixes in the loaded window, the same as in the API (`firstIdx`, `lastIdx`, `confirmedAtIdx` and so on), written "GPS fix idx 6"; a window of 7 GPS fixes is idx 0 to 6.

A count is always written as a count ("7 GPS fixes"; the `prefix` route's `k` is a count: the first k GPS fixes end at idx k-1).

1. **Input: raw GPS fixes.** From and To date-time inputs (UTC), prefilled from the span of the stored GPS fixes, with "Last day", "Last 3 days" and "All" and a Load button.
   - There is no list of stored segments and none is used to pick a window. On open all the stored GPS fixes are loaded, paused at the first GPS fix; the window route refuses more GPS fixes than its cap (see the limits below), and the page then shows the API's message and asks you to narrow the range and press Load.
   - Under the inputs: the counts line (read, invalid, duplicate, outlier, accepted, gaps) and a scrolling table of the window's GPS fixes (number, time, speed if there is one) that fills the card, with the current one highlighted; clicking a row moves the playhead there.
   - Saved GPS fixes carry a badge (see below). Nothing derived appears here except that badge.
2. **Map**, with the playback controls directly under it: play and pause, back and forward one GPS fix, next event (any notable one or of a kind), speed (GPS fixes per second or real time times N), the scrubber, the follow toggle and the zoom control.
   - Keys: space, left and right (shift for 10), n. Nothing plays until Play is pressed, and the map jumps instead of gliding under reduced motion.
3. **Status: how the GPS fixes are being consumed.** The state of the current GPS fix (cleaner verdict, speed and source against the threshold, gap, label, Unknown, latest backdate, the Stay candidate being tested and the last Stay verdict), the two charts (uPlot) and the breakpoints.
4. **Output: what the splitter builds.** "Built by the final run" (the Legs and Stays closed so far, each row expandable to its saved GPS fixes), "What a live run knows at this GPS fix" (see below), Legs dropped and checkpoints, and the event timeline (filterable, newest first).
   - Collapsed and off by default: comparison with the stored (final) segments (with a checkbox to draw them on the map), the live-versus-final view (the `prefix` route at the playhead, the differences in seconds, and a scan of the whole window), and the threshold what-if (six fields prefilled from the settings, Re-run, an overridden badge, the diff against the stored segments with window-edge flags).
   - Errors from the API are shown as they come (400 with its fields, 404).

### Seamap seamarks switch

**Seamap seamarks (switch under the map).** "Show Seamap seamarks" is off by default and is disabled, with a plain note, when the token answer has no `selected.seamap` (the file is not in the basemap folder) or there is no basemap (the chart's names need its glyphs).

On, [`seamap-layers.ts`](../../Webs/NashaSite/src/components/map/seamap-layers.ts) (shared with the site's maps through the `@site` alias) adds the `seamap` vector source (our `/basemap/seamap.pmtiles`) and the layers of the npm package [`@openwaters/seamap`](https://github.com/openwatersio/seamap/blob/main/style/README.md) (MIT): `areas` under the basemap's land fill (`earth`) and `symbols` under the analyzer's own layers.

The sprite sheet ships in the package (`sprites/dist/`); the build copies it to `seamap-sprites/` beside the page (`vite.config.ts`, also served by `pnpm dev`), because MapLibre appends `.json` and `.png` itself.

Glyphs come from our own fonts folder (Noto Sans Regular, Italic, Medium); the chart's "Medium Italic" (hazard depths) is drawn in Italic, as our folder has no Medium Italic. **Nothing is requested from openwaters.io**: source, sprites and glyphs are all ours.

The map's attribution gains "© Open Waters: Seamap, © OpenStreetMap contributors" while the layer is on (the source carries it). Local only; no public page has it. The wiring is unit-tested without a browser (`seamap-layers.test.ts`: source URL, credit, sprite URL, fonts, draw order, removal).

The local file is `Nasha:Basemap:LocalSeamapFile`; Azure answers the Owner's chosen file, but this analyzer is local only ([basemap guide](../architecture/mapping/basemap-and-places.md#the-seamap-seamark-file)). The site's own maps draw the same layers when the Owner switches them on; the analyzer's checkboxes do not read those switches.

### GeoNames places switch

**GeoNames places (switch under the map).** "Show GeoNames places" is off by default and is disabled, with a plain note, when the token answer has no GeoNames file (none chosen in Settings, or no `Nasha:Places:File` locally).

On, it adds the GeoNames PMTiles file as a second vector source (layer `places`, points) and draws each place as a dot coloured by kind from zoom 11, with its `name` from zoom 13. The file holds zoom 11 only, so nothing shows further out.

- The kinds are marina, anchorage, harbour, bay, island, point, town and other.
- One checkbox per kind sits beside its colour, all ticked by default and disabled while the switch is off.
- Unticking one hides only that kind's dots and names, through a layer filter built from the same table, `kindFilterExpression`.

The kind comes from `class` and `code` through [`place-kinds.ts`](../../Webs/NashaSite/src/components/map/place-kinds.ts) (shared with the site's maps; drawn by `place-layers.ts`), a port of the C# `PlaceKinds` table that `place-kinds.test.ts` checks against [`PlaceKind.cs`](../../Libs/NashaLib/Mapping/GeoNames/Domain/PlaceKind.cs). The labels need the basemap's glyphs, so they are skipped on the plain background.

The layer is on this local page only; no public page has it. How the file reaches the browser: [basemap guide](../architecture/mapping/basemap-and-places.md#the-geonames-file-the-second-archive).

### Theme

**Theme.** The top bar has Theme: System (the device's setting, the default), Light and Dark, kept in `localStorage`. It sets a `light` or `dark` class on `<html>`, which restyles the cards, tables and controls (CSS variables), the uPlot charts (axis and series colours) and, through the site's `useTheme` and style helper, the basemap.

### How the data is built

**How the data is built.** On open only the raw GPS fixes are shown: grey dots and a thin grey line on the map, the first cleaner verdict in the status, empty charts and an empty output.

Everything derived appears only as the playhead reaches it, and what is visible at GPS fix K is a pure function of the trace's events whose GPS fix index is at most K (`visibleAt` in `src/visible.ts`), so stepping or scrubbing back takes it away again:

- labels: the trail behind the playhead is blue when moving and grey when stopped, GPS fixes that are still Unknown (below) are orange dashed, and when a `backdate` event arrives the range it relabels is repainted and highlighted in yellow for a few GPS fixes;
- a Stay candidate: its anchor and a circle of the Stay diameter appear once the candidate has more than its anchor, and its duration, diameter and verdict only when its last GPS fix is reached;
- segments: a Leg (green) or Stay (purple), with its markers, saved GPS fixes and raw-table badges, appears at the GPS fix where the splitter could decide it ("decided at", below), not at its last GPS fix; dropped Legs are counted the same way and the checkpoint when it is taken;
- events: the `segment`, `stopRun`, `stayAttempt` and `legDropped` events appear at the same decided-at GPS fix, and keep their own first and last GPS fix in their text;
- charts: speed (with the moving threshold) and the candidate's distance from its anchor are drawn only up to the playhead.

The stored (final) segments are never drawn unless asked for.

**Decided at.** A closed segment is listed as "idx a to b, decided at idx d".

The final run closes a Stay at its last stopped GPS fix, but it only knows the Stay has ended when what follows is settled, so everything about the segment appears at d. For example a Stay of idx 0 to 5, then a fast GPS fix at idx 6 that starts movement confirmed at idx 11 (after the moving-minutes setting): the Stay is decided at idx 11, not at idx 5, and it is not listed before.

The rule per case, taken from the trace's events:

- a Stay ended by movement: the confirmedAtIdx of the backdate that covers the first GPS fix after it (idx 11 above);
- a Stay ended by a gap whose average speed says the boat was underway: the first GPS fix after the gap, where the gap is seen (the GPS fix before the gap is then already moving);
- a Stay ended by a sat-still gap and a fast GPS fix after it: the Stay's time (the attempt's duration and local last time) runs to that GPS fix, which is not a member and starts the Leg;
- a Stay ended by the diameter breaking: the GPS fix that broke it (`brokenByIdx`);
- a Leg (or a dropped Leg) followed by a Stay: when that Stay is known to be one: the stop is confirmed, it has lasted the Stay minimum and it has spanned a local midnight, whichever comes last, worked out from the GPS fix times and the Stay candidate's zone;
- the last segment of the window, whether Stay or Leg, is never decided: it stays open, and the live-run block shows what is known. A Leg that is only a Leg once its first movement is confirmed shows as Unknown until then.

Where a GPS fix time or zone is missing the page falls back to the segment's last GPS fix.

### The Unknown state

**Unknown.** Unknown is a live state only, never a stored segment kind (those stay Leg and Stay).

A run is Unknown at the start of a window and right after a segment closes, until the data decides: movement that lasts the moving-minutes setting makes it a Leg, a stop inside the Stay diameter that spans a local midnight makes it a Stay ([GPS fix processing §5.3](../architecture/tracking/gps-fix-processing.md#53-the-splitter-legstaysplitter)).

The GPS fixes collected while Unknown get their label backdated when it resolves. A stop in the middle of a Leg is not Unknown.

The page shows it in its own colour on the map (orange dashed, in the legend), in the status row "Unknown" (moving for X of the Y needed) and as the kind of the live run's open segment ("Unknown: moving for 5 min of the 10 min needed, 5 min more").

### Saved GPS fixes

**Saved GPS fixes (what "kept" means).** The splitter does not store the GPS fixes of a segment: they stay in the position log and the segment only counts them into its sums (GPS fix count, distance, moving and stopped time, speeds).

What a segment saves is [`Segment`](../../Libs/NashaLib/Tracking/Domain/Segment.cs)'s positions: the **first** GPS fix (start position and time, "Leg Start" or "Stay Start") and the **last** (end position and time, "Leg End" or "Stay End"), and a Stay also its **centre** ("Stay Centre") (the mean of all its GPS fixes, which is not a GPS fix) with the **radius** to the farthest one.

An open Leg also keeps a **checkpoint** ("Checkpoint") at a settled GPS fix so the next run can carry on from it. The page shows exactly these, taken from the trace's `segment` and `checkpoint` events and the segment itself (no server change):

- **On the map** as markers: Leg Start and Stay Start white, Leg End and Stay End black, each ringed green for a Leg and purple for a Stay; Stay Centre pink; Checkpoint yellow.
- **In the Built so far table** as a row you can expand (GPS fix number, time in UTC and in the zone the splitter looked up, the reason).
- **In the raw table** as small pills with the same words. A GPS fix that ends one segment and starts the next shows both, for example Stay End and Leg Start; the pill's title says what it means.

Each saved row has two buttons: "Go to GPS fix N" moves the playhead, and "Show on map" centres the map there (zooming to 15 if the map was further out) without moving the playhead and turns Follow off so the map stays where you put it; the Stay centre, which is not a GPS fix, has only "Show on map".

They appear when the segment is decided (a checkpoint when it is taken) and go again when you step back. A segment of 253 GPS fixes saves 2 positions and a centre, not the other 251.

Rows keep a stable identity (kind and first GPS fix), so an expanded row stays open as the playhead moves, and the live run's open segment updates in place and is dimmed, not hidden, while the next one loads.

### Overlapping segments

**Overlapping segments.** Neighbouring segments can share one GPS fix, and a Stay can end later than its last GPS fix. The page tells the two apart by the indexes, in `src/overlap.ts`:

- **A shared GPS fix** has the same index as the `lastIdx` of one segment and the `firstIdx` of the next.
  - It is in both rows' ranges, in the raw table's pills (for example Stay End and Leg Start together), and on the map as two markers on one spot (the start marker drawn larger underneath, so both rings show).
  - A checkpoint belongs to the Leg only.
- **An extended Stay end** has the same time but a different index: the Stay's End is the time of the departure GPS fix, which is not a member and starts the next Leg.
  - The page compares the segment's End (or the Stay candidate's duration) with the time of its last GPS fix, and writes "ends at departure GPS fix idx N, which starts the next Leg and is not a member" beside the time (the Built table, the timeline's segment line and the Stay candidate text).
  - It reads fields the API already has, so no server change was needed.
- **Counting.** Under the Built table one line counts GPS fixes by index range: the total counts a shared GPS fix once, the Legs and Stays counts are by kind, and the rows add up to more by the shared ones.
  - A row's own count (and "the other N are only counted") is that segment's, so a shared GPS fix is in both.
- **Decided at, the diff and stored segments.** Decided at works from the trace's events, not from the ranges, so it needs no change for the overlap; segments are ordered by first then last index.
  - Drawing the stored segments cuts a stored Stay at its own GPS fix count, so its extended End is not drawn as a member. The live run's open segment is the closed one only when it is the same kind at the shared GPS fix.
  - The what-if diff compares segments of the same kind only, so a shared boundary and an extended End cannot confuse it.

### Two views of the output

**Two views of the output, and why they can disagree.** "Built by the final run" comes from the trace of the splitter run over the whole window: a segment appears there at its decided-at GPS fix (above), the moment the splitter could know it had ended.

"What a live run knows at this GPS fix" is the real splitter run on the GPS fixes up to the playhead only (the `prefix` route), which has not yet seen enough movement: for a few GPS fixes after a Stay closes it is Unknown, with how much of the moving time the movement has lasted.

Both are the real splitter; they differ in what they have seen.

### Types and shared code

**Types.** [`src/types.ts`](../../Apps/NashaWeb/Local/ui/src/types.ts) is written by hand and mirrors the C# models in `Apps/NashaWeb/Local` and the trace events in `SplitTrace.cs`; change them together.

**The site's map code is reused, not copied**, through a Vite alias `@site` to `Webs/NashaSite/src`: `register-pmtiles` (the PMTiles protocol and worker), `style.ts` (`buildStyle`, `resolveBasemapUrl`: the Protomaps basemap style, with empty track layers), `geo.ts` (`haversineM`, `circleRing`) and `use-environment.ts` (`useTheme`).

The alias files' bare imports are deduplicated to the UI's own copies of `maplibre-gl`, `pmtiles`, `react` and `@protomaps/basemaps`, at the versions the site pins. `basemap-access.ts` is not imported (it reaches the site's API client); the page reads `/api/public-files/token?container=basemap` itself (`selected.tiles`, `selected.geoNames`, `selected.seamap`) and checks that the tiles file is there, else draws a plain background, so nothing is fetched from the internet.

MapLibre is driven directly (not the site's `TrackMap`, which is built for whole passages) with the analyzer's own layers on top. Lint follows the site's rules (strict type-checked, React hooks) without Astro, with numbers allowed in template text.

## 2. Starting it

NashaWeb is the host. The routes exist only when **both** the ASP.NET environment is `Development` and `Nasha:Environment` is `Local`; otherwise they are not mapped and every URL under `/local/splitter` is a 404. From the repo root:

```bash
ASPNETCORE_ENVIRONMENT=Development Nasha__Environment=Local \
  Nasha__Storage__SqlitePath=/path/to/main-checkout/.nasha-data/localdb/nasha.db \
  Nasha__Basemap__Directory=/path/to/main-checkout/.nasha-data/basemap \
  ASPNETCORE_URLS=http://localhost:7183 dotnet run --project Apps/NashaWeb
```

Build the page first (section 1a), then open `http://localhost:7183/local/splitter/`. Use its own port so it does not collide with another NashaWeb (7180 is the usual one, [dev-setup](dev-setup.md)).

- **The basemap** is looked for in `.nasha-data/basemap` under the repo root of the checkout NashaWeb runs from (`Nasha:Basemap:Directory`, [basemap guide](../architecture/mapping/basemap-and-places.md)). A worktree has none, so give `Nasha__Basemap__Directory` as above; without the file the map is a plain background with the raw GPS fixes on it, and the map card says where it looked.
- **The database** is `.nasha-data/localdb/nasha.db` under the repo root by default ([`StorageOptions.DefaultSqlitePath`](../../Libs/NashaLib/Common/Storage/StorageOptions.cs)); `Nasha__Storage__SqlitePath` overrides it with an absolute path. A git worktree has its own empty `.nasha-data/`, so point the override at the main checkout's file.
- The analyzer reads through the app's own stores (`IGpsFixStore.ReadAsync` and `CountAsync`, `ISegmentStore.ListAsync`), opened as NashaWeb opens them.
  - It calls no write method, queues no run, changes no setting and calls no Azure (a guard test searches its code for every write method).
  - A missing file may be created empty by the store, as NashaWeb already does at start-up; the overview then answers 200 with a count of 0 and no segments. The rest of NashaWeb behaves as it always does.
- The thresholds are the saved settings (the same `SplitRulesSource` a processing run uses); a request may override six of them for that request only.
- The data is whatever was imported into the local database. There is no upload and no export.

## 3. The routes

All are `GET`, all JSON, all answer `Cache-Control: no-store`. Every route is in one route group with one filter: the caller must be on the loopback address **and** the `Host` header must name this machine (`localhost` or a loopback address), otherwise 404 with no body. Nothing is logged and no sign-in is involved.

A problem is the standard problem JSON (400 for a bad request with the field in `errors`, 404 for an unknown segment or a missing database).

**Window parameters** (every route but `overview`): either `from` and `to` (ISO 8601 or epoch milliseconds; `from` inclusive, `to` exclusive), or `segment=<stored segment id>` with `context=<0 to 5>` (default 1): that segment's span plus that many stored neighbours each side. `vessel` defaults to `nasha`.

**Override parameters** (any route, all optional): `movingSpeedKn`, `movingMinutes`, `stayDiameterM`, `stayMinMinutes`, `gapHours`, `minLegGpsFixes`. They are applied to a copy of the settings and validated against the same ranges as the settings; out of range is a 400. Nothing is saved.

**Limits** (this guide owns them): a window holds at most **12,000** raw GPS fixes (`SplitterWindows.MaxWindowGpsFixes`), checked before anything is read by summing `IGpsFixStore.CountAsync` for the days the window touches (an upper bound, so a window just under the cap by time can be refused); `prefixes` computes at most **400** prefixes per call (`SplitterReplay.MaxPrefixesPerCall`); a window, its traced run and each prefix result are cached for **10 minutes** in memory.

### `GET /local/splitter/api/overview`

```json
{
  "vesselId": "nasha",
  "gpsFixCount": 541,
  "firstGpsFix": "2030-01-01T12:00:00+00:00",
  "lastGpsFix": "2030-01-04T02:55:00+00:00",
  "thresholds": { "movingSpeedKn": 0.5, "movingMinutes": 10, "stayDiameterM": 400, "stayMinMinutes": 30, "gapHours": 1, "minLegGpsFixes": 2, "overridden": [] },
  "segments": [ { "id": "segment:nasha:stay:1893…", "kind": "Stay", "start": "…", "end": "…", "gpsFixes": 253, "open": false } ]
}
```

`segments` are the stored ones, oldest first, for a page to jump to. The count is the sum of the per-day counts; the first and last times are exact (the first and last days are read). The window parameters are not needed here.

### `GET /local/splitter/api/window`

The traced full run of the window (what a Reprocess of exactly those GPS fixes would give), the stored segments it overlaps and the diff against them.

```json
{
  "window": { "from": "…", "to": "…", "segmentId": null, "rawGpsFixes": 541 },
  "thresholds": { "…": "as above, with the names overridden in the request in overridden" },
  "counts": { "gpsFixesRead": 541, "invalid": 0, "duplicates": 0, "outliers": 0, "accepted": 541, "gaps": 0, "droppedLegs": 0, "droppedLegGpsFixes": 0 },
  "gpsFixes": [ { "idx": 0, "time": "…", "latitude": 1.0, "longitude": -30.0, "sogMps": 0, "id": "inreach-1:0" } ],
  "events": [ { "type": "clean", "…": "see section 4" } ],
  "segments": [ { "id": "…", "kind": "Leg", "start": "…", "end": "…", "firstIdx": 252, "lastIdx": 288, "gpsFixes": 37, "distanceM": 27000, "movingSeconds": 10800, "stoppedSeconds": 0, "open": false, "centre": null, "radiusM": null } ],
  "stored": [ { "id": "…", "kind": "Leg", "start": "…", "end": "…", "gpsFixes": 37, "open": false } ],
  "diff": { "changes": [ { "change": { "change": "EndMoved", "kind": "Leg", "before": { "id": "…", "kind": "Leg", "start": "…", "end": "…", "open": false }, "after": { "…": "…" }, "startMovedSeconds": 0, "endMovedSeconds": 600 }, "atWindowEdge": false } ], "unchanged": 2 }
}
```

- `gpsFixes` are the **accepted** GPS fixes (the cleaner's output) and `idx` is the position every index in the answer refers to (`firstIdx`, `lastIdx`, and every `…Idx` in the events). The cleaner's rejected GPS fixes appear only as `clean` events.
- `diff.changes[].change.change` is `Added`, `Removed`, `StartMoved`, `EndMoved` or `BothMoved`. Segments are matched by kind and start; a leftover pair of the same kind that overlaps in time counts as a move, with `startMovedSeconds` and `endMovedSeconds` as rerun minus stored.
  - `atWindowEdge` is true when the segment touches the window's first or last GPS fix, where the run lacks the context a real run has: a window by stored segment with the default context keeps the segment of interest away from the edge.

### `GET /local/splitter/api/prefix?k=<K>`

What the splitter returns when the data ends at accepted GPS fix K (the real splitter on the first K accepted GPS fixes, `1 <= K <= accepted`). This is what a live run would have shown at that moment, including the known departure limit ([§13](../architecture/tracking/gps-fix-privacy.md#13-known-limits)).

```json
{
  "k": 262, "accepted": 541,
  "counts": { "…": "as above" },
  "segments": [ { "…": "SegmentDto as above" } ],
  "openSegment": { "…": "the last segment when it is open, else null" },
  "differsFromFinal": [ { "change": "EndMoved", "kind": "Stay", "before": { "…": "…" }, "after": { "…": "…" }, "startMovedSeconds": 0, "endMovedSeconds": -2400 } ],
  "unchanged": 0
}
```

`differsFromFinal` compares with the window's full run. An open segment that only has less time than in the final run is not a difference; a segment that ends later than the final one does is.

### `GET /local/splitter/api/prefixes?fromK=&toK=&step=`

A summary per K for a scrubber: `{ "accepted": 541, "prefixes": [ { "k": 50, "segmentCount": 1, "openKind": "Stay", "differences": 0 } ] }`. Each result is computed on first use and cached, so a repeat call is instant. One splitter run on a few thousand GPS fixes takes tens of milliseconds, so a scrub that asks for one K at a time stays responsive.

### `GET /local/splitter/` and `/local/splitter/<file>`

Files of the page from `Apps/NashaWeb/Local/page/` (a git-ignored build output; copied next to the app on build); nothing outside that folder is served.

## 4. The trace events

`events` is the order the splitter emitted them: all the cleaner's, then all of `LabelMotion`'s, then `MarkStays`' and the segments'. Each has a `type` and indexes into the accepted GPS fixes. Times are UTC unless stated.

| `type` | When | Fields |
|--------|------|--------|
| `clean` | once per input GPS fix | `orderedIdx`, `gpsFixId`, `time`, `verdict` (`Kept`, `Invalid`, `Duplicate`, `Outlier`), `reason`, `acceptedIdx` (when kept), `impliedSpeedMps` (from the last accepted GPS fix; null over a gap), `gateMps` |
| `label` | once per accepted GPS fix | `gpsFixIdx`, `time`, `speedMps`, `speedSource` (`Sog` or `Derived`), `thresholdMps`, `fast`, `isGap`, `gapSpeedMps`, `moving` (the label now), `candidateFirstIdx` (-1 when no candidate is running), `candidateSeconds`, `movingSpanSeconds` |
| `backdate` | a candidate is confirmed, so the state is no longer Unknown | `firstIdx`, `confirmedAtIdx`, `moving`: GPS fixes `firstIdx` to `confirmedAtIdx` are relabelled |
| `stopRun` | a stopped stretch is handed to `MarkStays` | `firstIdx`, `lastIdx` |
| `stayAttempt` | once per Stay candidate | `anchorIdx`, `lastIdx`, `brokenByIdx`, `brokenByDistanceM`, `count`, `durationSeconds`, `stayMinSeconds`, `diameterM`, `stayDiameterM`, `midnightTested`, `zoneId`, `localFirst`, `localLast` (local times, with the zone's offset), `spansMidnight`, `verdict` (`Stay`, `TooShort`, `NoMidnight`), `nextAnchorIdx` |
| `segment` | a segment is built | `kind`, `firstIdx`, `lastIdx`, `start`, `end`, `gpsFixes`, `distanceM`, `startTimeZone`, `endTimeZone` (the country and the place name are stored on Stays after the split and are not part of the trace) |
| `legDropped` | a Leg under the minimum is dropped | `firstIdx`, `lastIdx`, `count`, `minLegGpsFixes` |
| `checkpoint` | an open Leg keeps a checkpoint | `settledIdx`, `gpsFixes` |

On the GPS fix after a gap, `isGap` and `gapSpeedMps` are the verdict on the GPS fix before it (its average speed against `thresholdMps`); the GPS fix itself is judged on its own speed. A `label` event's `moving` is the loop's belief at that GPS fix.

While `candidateFirstIdx >= 0` the GPS fixes from there hold the opposite state, so a page paints them as Unknown (a candidate towards moving; a stop in the middle of a Leg is not Unknown), and repaints them when the `backdate` event arrives.

The Stay candidate's growth is one event per anchor attempt (`anchorIdx` to `lastIdx`); a page animates it by index.

The hooks are a pure observer: with none set the splitter allocates nothing extra and returns the same segments ([§5.3](../architecture/tracking/gps-fix-processing.md#53-the-splitter-legstaysplitter)).

## 5. Why it stays local

- The routes are mapped only in `Development` on `Local` data, in one route group with a loopback-and-host filter (404 otherwise), and the code lives in `Apps/NashaWeb/Local/`, which NashaFn never references.
- Positions appear only in the response to a loopback request: nothing is logged, audited or put in a test fixture (the tests use made-up positions near 1N 30W).
- The tests that prove it ([`LocalSplitterHostFacts`](../../Tests/NashaLib.Tests/Hosts/LocalSplitterHostFacts.cs), [`LocalSplitterGuardFacts`](../../Tests/NashaLib.Tests/Hosts/LocalSplitterGuardFacts.cs), [`no-local-tools.test.ts`](../../Tests/NashaSite.Tests/dist-tests/no-local-tools.test.ts)): 404 outside Development, from a non-loopback or missing address and with a foreign `Host`; the database content is identical after the requests; an empty database gives an empty overview; `Webs/NashaFn`, `Libs/NashaApi`, `Libs/NashaLib` and `Infra` name none of the analyzer's code; the built site holds no page, file or text of it.
- The page is not part of `Webs/NashaSite`, so it has no end-to-end spec in `Tests/NashaSite.Tests/e2e/`; its server side is covered by the unit and host tests above.

The code is committed in the (public) repository as development-only code. The data is not: it lives in the git-ignored `.nasha-data/`.

Note (the shared boundary is official): segments now overlap by one GPS fix at a Stay and Leg boundary, so a `segment` event's `firstIdx` of a Leg equals the `lastIdx` of the Stay before it, and its `lastIdx` equals the `firstIdx` of the Stay after it (no sharing across a gap longer than the gap setting).

The page is adapted to this and to the sat-still gap rule; section 1a, "Overlapping segments".
