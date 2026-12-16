# Boat data on the site: the contract and its placeholder

> Feature: [Stats page](../../features.md#stats-page), [Signal K data and charts](../../features.md#signal-k-data-and-charts).
> Last updated: 2026-12-10.
> Sample values until the boat sends live data, for the boat figures on Home and the Stats page. The features are [stats page](../../features.md#stats-page) and [Signal K data](../../features.md#signal-k-data-and-charts).

## 1. One source, one interface

Every screen that shows boat data reads it from **`boatData`** in [`Webs/NashaSite/src/lib/boat-data.ts`](../../../Webs/NashaSite/src/lib/boat-data.ts), typed as `BoatDataSource`.
No component builds its own source or hard-codes numbers.

```ts
interface BoatDataSource {
  readonly sample: Record<'powerToday' | 'regionMap', boolean>; // true → that feature shows "Sample data"
  getPowerToday(signal?: AbortSignal): Promise<PowerToday>;
}
```

| Type | Fields | Requirement |
|---|---|---|
| `PowerToday` | `solarKwh`, `usedKwh` (since local midnight), `batteryPercent` (house bank) | Power use and solar output on the public stats page |

**Lifetime stats are not part of `BoatDataSource`.** They are real: `StatsBar.astro` is built with dashes and fills the eight counters in the browser from `GET /api/stats/lifetime` (`lib/lifetime-stats.ts`, `lib/lifetime-stats-view.ts`), so no built page holds a count (`dist-tests/lifetime-stats.test.ts`) and the bar carries no "Sample data" label.

The tiles, in this order: miles sailed, passages, days sailed, nights underway, nights at anchor, nights on a mooring, nights in a marina and countries visited; each shows its value with the unit ("40 days", "7 nights") and a short label under it (Miles sailed, Passages, Sailed, Underway, At anchor, On moorings, In marinas, Countries visited), two columns on a phone and four from the `sm` breakpoint up (`StatsBar.astro`, `src/lib/stat-items.ts`).

What is counted: [GPS fix processing §7](../tracking/gps-fix-processing.md#7-step-2-the-lifetime-stats); the endpoint: [GPS fix serving §6](../tracking/gps-fix-serving.md#6-the-lifetime-stats-endpoint). The label is per feature (`sampleDataLabel(boatData, 'powerToday')`); power and the region map stay sample. The season track is gone from `boatData`.

Today `boatData` is `PlaceholderBoatData`.
When the boat link is built it becomes a source that reads the public stats from NashaApi; the component (`PowerToday.astro`) doesn't change.
The back end gets its own `PlaceholderBoatData` in `NashaLib/Boat/` behind the same contract when it needs one (the placeholder rules in §2); the front-end class names it in a comment so the two stay paired.

## 2. Placeholder rules, and how the code meets them

| Rule | Where it's met |
|---|---|
| One source, behind the real interface | `boatData` export; `PlaceholderBoatData implements BoatDataSource` |
| Every screen carries a visible **"Sample data"** label | `sampleDataLabel(boatData, feature)` returns `SAMPLE_DATA_LABEL` while `boatData.sample[feature]` is true (details in the list below the table) |
| The position is never the boat's real position, nor near it | The sample track is a **made-up loop in the open South Indian Ocean**, centred on `SAMPLE_TRACK_CENTRE` in `boat-data.ts` (§3), and tested to be far from Seattle and Florida (details in the list below the table) |
| Never feeds alarms, maintenance due dates or exports | The front end has none of these. It reads `boatData` only for display. |

Detail for the first two rows, in the same order:

- **The label.**
  - `PowerToday` renders it as a visible badge next to its heading.
  - The Where we are map no longer does: it shows the real public passages, [GPS fix serving §5](../tracking/gps-fix-serving.md#5-the-anonymous-passages-endpoint).
  - `StatsBar` does not (real data).
  - Tested in `boat-data.test.ts`, `components.test.ts`, `dist-tests/lifetime-stats.test.ts` and `e2e/home.spec.ts`.
- **The position.** `boat-data.test.ts` asserts every point and the track's bounding-box corners are more than 1,000 km from Seattle and from four points spanning Florida.

## 3. Why the South Indian Ocean

The boat is in Florida and its hailing port is Seattle, so the sample track must be far from both, and must not look like a guess at a real anchorage.
A loop in open ocean, roughly halfway between Madagascar and Western Australia:

- is more than 15,000 km from both places, so no rounding or reprojection could bring it close;
- touches no coast, harbour or anchorage, so it can't be read as a real stop;
- is clearly not a passage this boat has sailed, which, together with the label, stops anyone mistaking it for real data.

The loop's shape comes from fixed values, not random ones, so every build draws the same track.

## 4. The components

| Component | What it shows | Accessibility |
|---|---|---|
| [`StatsBar.astro`](../../../Webs/NashaSite/src/components/StatsBar.astro) | The six lifetime counters from `statItems()` ([`stat-items.ts`](../../../Webs/NashaSite/src/lib/stat-items.ts)), with units (nm, nights) | A `<section>` named by its `<h2>`, and a `<dl>` with one `<dt>`/`<dd>` per counter. "nm" is read aloud as "nautical miles". The sample label describes the list (`aria-describedby`). |
| [`PowerToday.astro`](../../../Webs/NashaSite/src/components/PowerToday.astro) | Stats page, "On board today": solar today, power used today, batteries, from `powerItems()` | A `<section>` named by its `<h2>`, and a `<dl>`. "kWh" is read aloud as "kilowatt hours". The sample label describes the list. |
| The season timelapse | **No longer a placeholder**: the card is an island that loads from the API, see [timelapse](../tracking/timelapse.md). It replaced `TimelapseTeaser.astro` and its sample season track. | (see that page) |

They build at build time (`StatsBar` takes an optional `heading`, "Lifetime" on the Stats page; it is on Home and Stats, `PowerToday` on Stats only), and work in light and dark.

## 5. Tests

| File | Covers |
|---|---|
| `unit/lib/boat-data.test.ts` | Sample flag, label rule, the haversine helper ([`geo.ts`](../../../Webs/NashaSite/src/lib/geo.ts)) |
| `unit/lib/stat-items.test.ts` | Counter order, number formatting, units, and the power figures |
| `unit/components/components.test.ts` | Both components render through Astro's container API with the label and list, and no external URLs |
| `e2e/home.spec.ts` | Playwright: see [dev-setup §4](../../guides/dev-setup.md#4-tests-and-checks) |
