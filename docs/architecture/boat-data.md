# Boat data on the site: the contract and its placeholder

> Status: **DRAFT** (2026-12-10).
> Implements [plan §1 point 5](../plan/plan.md#1-principles-for-the-order-of-work) (placeholder values until the boat sends live data) for the boat figures on Home and the Stats page (L8, L9, S1). Requirement text lives in [requirements.md](../product/requirements.md); this doc cites IDs only.

## 1. One source, one interface

Every screen that shows boat data reads it from **`boatData`** in [`Webs/NashaSite/src/lib/boat-data.ts`](../../Webs/NashaSite/src/lib/boat-data.ts), typed as `BoatDataSource`.
No component builds its own source or hard-codes numbers.

```ts
interface BoatDataSource {
  readonly sample: Record<'seasonTrack' | 'powerToday' | 'regionMap', boolean>; // true → that feature shows "Sample data"
  getSeasonTrack(signal?: AbortSignal): Promise<SeasonTrack>; // L8, S9
  getPowerToday(signal?: AbortSignal): Promise<PowerToday>; // S1
}
```

| Type | Fields | Requirement |
|---|---|---|
| `SeasonTrack` | `season`, `points: GeoPoint[]` (`lat`, `lon` in WGS 84 degrees) | L8, S9: the public track, already simplified, delayed and privacy-trimmed by the server (S3–S5) |
| `PowerToday` | `solarKwh`, `usedKwh` (since local midnight), `batteryPercent` (house bank) | S1: power use and solar output on the public stats page |

**Lifetime stats are not part of `BoatDataSource`.**
They are real: `StatsBar.astro` is built with dashes and fills the six counters in the browser from `GET /api/stats/lifetime` (`lib/lifetime-stats.ts`, `lib/lifetime-stats-view.ts`), so no built page holds a count and the bar carries no "Sample data" label.
Definitions, the record and the endpoint: [lifetime stats](../guides/lifetime-stats.md).
The label is per feature (`sampleDataLabel(boatData, 'seasonTrack')`); the season track, power and the region map stay sample.

Today `boatData` is `PlaceholderBoatData`.
In **Phase 4a** it becomes a source that reads the public stats and season track from NashaApi; the components (`TimelapseTeaser.astro`, `PowerToday.astro`) don't change.
The back end gets its own `PlaceholderBoatData` in `NashaLib/Boat/` behind the same contract when it needs one (plan §1 point 5); the front-end class names it in a comment so the two stay paired.

## 2. Placeholder rules, and how the code meets them

| Rule (plan §1 point 5) | Where it's met |
|---|---|
| One source, behind the real interface | `boatData` export; `PlaceholderBoatData implements BoatDataSource` |
| Every screen carries a visible **"Sample data"** label | `sampleDataLabel(boatData, feature)` returns `SAMPLE_DATA_LABEL` while `boatData.sample[feature]` is true (details in the list below the table) |
| The position is never the boat's real position, nor near it | The sample track is a **made-up loop in the open South Indian Ocean**, centred on `SAMPLE_TRACK_CENTRE` in `boat-data.ts` (§3), and tested to be far from Seattle and Florida (details in the list below the table) |
| Never feeds alarms, maintenance due dates or exports | The front end has none of these. It reads `boatData` only for display. |

Detail for the first two rows, in the same order:

- **The label.**
  - `TimelapseTeaser` and `PowerToday` render it as a visible badge next to their heading.
  - The Where we are map no longer does: it shows the real public passages, [public passages](../guides/public-passages.md).
  - `StatsBar` does not (real data).
  - Tested in `boat-data.test.ts`, `components.test.ts`, `dist-tests/lifetime-stats.test.ts` and `e2e/home.spec.ts`.
- **The position.** `boat-data.test.ts` asserts every point and the track's bounding-box corners are more than 1,000 km from Seattle and from four points spanning Florida.

## 3. Why the South Indian Ocean

The boat is in Florida and its hailing port is Seattle, so the sample track must be far from both, and must not look like a guess at a real anchorage.
A loop in open ocean, roughly halfway between Madagascar and Western Australia:

- is more than 15,000 km from both places, so no rounding or reprojection could bring it close;
- touches no coast, harbour or anchorage, so it can't be read as a real stop (S2, S11);
- is clearly not a passage this boat has sailed, which, together with the label, stops anyone mistaking it for real data.

The loop's shape comes from fixed values, not random ones, so every build draws the same track.

## 4. The components

| Component | What it shows | Accessibility (Q13) |
|---|---|---|
| [`StatsBar.astro`](../../Webs/NashaSite/src/components/StatsBar.astro) | The six L9/S8 counters from `statItems()` ([`stat-items.ts`](../../Webs/NashaSite/src/lib/stat-items.ts)), with units (nm, nights) | A `<section>` named by its `<h2>`, and a `<dl>` with one `<dt>`/`<dd>` per counter. "nm" is read aloud as "nautical miles". The sample label describes the list (`aria-describedby`). |
| [`PowerToday.astro`](../../Webs/NashaSite/src/components/PowerToday.astro) | Stats page, "On board today": solar today, power used today, batteries, from `powerItems()` | A `<section>` named by its `<h2>`, and a `<dl>`. "kWh" is read aloud as "kilowatt hours". The sample label describes the list. |
| [`TimelapseTeaser.astro`](../../Webs/NashaSite/src/components/TimelapseTeaser.astro) | The season track as an inline SVG path, drawn once with CSS, and the caption "Season timelapse — coming when the boat's tracker is connected" | `role="img"` with a title and description. **Static when the visitor reduces motion**; otherwise the draw plays once, in 4 s, under WCAG 2.2.2's 5-second limit, so no pause control is needed. |

They build at build time (`StatsBar` takes an optional `heading`, "Lifetime" on the Stats page; it is on Home and Stats, the other two on Stats only), and work in light and dark (decision #25).
The teaser has **no map tiles, scripts or network requests** (Q14); the real timelapse (S9, Phase 4b) replaces it.
`trackToSvgPath()` ([`track-svg.ts`](../../Webs/NashaSite/src/lib/track-svg.ts)) projects points equirectangularly with a cos(latitude) correction, which is fine for one season's extent but not a map projection.

## 5. Tests

| File | Covers |
|---|---|
| `src/lib/boat-data.test.ts` | Sample flag, label rule, the closed and deterministic track, distance from Florida and Seattle, the haversine helper ([`geo.ts`](../../Webs/NashaSite/src/lib/geo.ts)) |
| `src/lib/stat-items.test.ts` | Counter order, number formatting, units, and the power figures |
| `src/lib/track-svg.test.ts` | Path shape, points inside the view box, north at the top |
| `src/components/components.test.ts` | Both components render through Astro's container API with the label, list, SVG and caption, and no external URLs |
| `e2e/home.spec.ts` | Playwright: see [dev-setup §4](../guides/dev-setup.md#4-tests-and-checks) |
