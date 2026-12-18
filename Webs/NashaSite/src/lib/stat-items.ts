/*
 * Module Name
 *
 *      stat-items.ts
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *      docs/architecture/tracking/gps-fix-processing.md section 7
 *      docs/architecture/boat/boat-data.md section 1
 *
 * Abstract
 *
 *      Exports StatUnit, StatItem, NO_VALUE, statItems.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { PowerToday } from './boat-data';
import type { LifetimeStats } from './lifetime-stats';

/**
 * Short unit shown after the value, with its spoken form for screen readers.
 */
export interface StatUnit {
  readonly short: string;
  readonly spoken: string;
}

export interface StatItem {
  readonly label: string;
  readonly value: string;
  readonly unit?: StatUnit;
}

const numberFormat = new Intl.NumberFormat('en-US', {
  maximumFractionDigits: 0,
});

/** Shown until the numbers arrive, and kept if they never do. */
export const NO_VALUE = '—';

function counted(word: string, count: number | undefined): StatUnit {
  const unit = count === 1 ? word : `${word}s`;
  return { short: unit, spoken: unit };
}

// gps-fix-serving section 6 order: distance, passages, days sailed, then the
// four kinds of night, then countries. With no stats yet (loading, or the load
// failed) every value is the dash, so the built page never holds a number.
export function statItems(stats?: LifetimeStats): readonly StatItem[] {
  const value = (count: number | undefined): string =>
    count === undefined ? NO_VALUE : numberFormat.format(count);
  return [
    {
      label: 'Miles sailed',
      value: value(stats?.milesSailedNm),
      unit: { short: 'nm', spoken: 'nautical miles' },
    },
    { label: 'Passages', value: value(stats?.passages) },
    {
      label: 'Sailed',
      value: value(stats?.daysSailed),
      unit: counted('day', stats?.daysSailed),
    },
    {
      label: 'Underway',
      value: value(stats?.nightsOnPassage),
      unit: counted('night', stats?.nightsOnPassage),
    },
    {
      label: 'At anchor',
      value: value(stats?.nightsAtAnchor),
      unit: counted('night', stats?.nightsAtAnchor),
    },
    {
      label: 'On moorings',
      value: value(stats?.nightsOnMooring),
      unit: counted('night', stats?.nightsOnMooring),
    },
    {
      label: 'In marinas',
      value: value(stats?.nightsInMarina),
      unit: counted('night', stats?.nightsInMarina),
    },
    { label: 'Countries visited', value: value(stats?.countriesVisited) },
  ];
}

const kwhFormat = new Intl.NumberFormat('en-US', {
  minimumFractionDigits: 1,
  maximumFractionDigits: 1,
});
const KWH: StatUnit = { short: 'kWh', spoken: 'kilowatt hours' };

// Today's power on the Stats page, solar first, as the boat's own panel shows
// it.
export function powerItems(power: PowerToday): readonly StatItem[] {
  return [
    {
      label: 'Solar today',
      value: kwhFormat.format(power.solarKwh),
      unit: KWH,
    },
    {
      label: 'Power used today',
      value: kwhFormat.format(power.usedKwh),
      unit: KWH,
    },
    {
      label: 'Batteries',
      value: numberFormat.format(power.batteryPercent),
      unit: { short: '%', spoken: 'percent' },
    },
  ];
}
