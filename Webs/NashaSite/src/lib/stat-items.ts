import type { LifetimeStats, PowerToday } from './boat-data';

/** Short unit shown after the value, with its spoken form for screen readers. */
export interface StatUnit {
  readonly short: string;
  readonly spoken: string;
}

export interface StatItem {
  readonly label: string;
  readonly value: string;
  readonly unit?: StatUnit;
}

const numberFormat = new Intl.NumberFormat('en-US', { maximumFractionDigits: 0 });

function nights(count: number): StatUnit {
  const word = count === 1 ? 'night' : 'nights';
  return { short: word, spoken: word };
}

// L9 order: distance first, then passages, the three kinds of night (S8), then countries.
export function statItems(stats: LifetimeStats): readonly StatItem[] {
  return [
    {
      label: 'Miles sailed',
      value: numberFormat.format(stats.milesSailedNm),
      unit: { short: 'nm', spoken: 'nautical miles' },
    },
    { label: 'Passages', value: numberFormat.format(stats.passages) },
    {
      label: 'At anchor',
      value: numberFormat.format(stats.nightsAtAnchor),
      unit: nights(stats.nightsAtAnchor),
    },
    {
      label: 'On moorings',
      value: numberFormat.format(stats.nightsOnMooring),
      unit: nights(stats.nightsOnMooring),
    },
    {
      label: 'In marinas',
      value: numberFormat.format(stats.nightsInMarina),
      unit: nights(stats.nightsInMarina),
    },
    { label: 'Countries visited', value: numberFormat.format(stats.countriesVisited) },
  ];
}

const kwhFormat = new Intl.NumberFormat('en-US', {
  minimumFractionDigits: 1,
  maximumFractionDigits: 1,
});
const KWH: StatUnit = { short: 'kWh', spoken: 'kilowatt hours' };

// S1: today's power on the Stats page, solar first, as the boat's own panel shows it.
export function powerItems(power: PowerToday): readonly StatItem[] {
  return [
    { label: 'Solar today', value: kwhFormat.format(power.solarKwh), unit: KWH },
    { label: 'Power used today', value: kwhFormat.format(power.usedKwh), unit: KWH },
    {
      label: 'Batteries',
      value: numberFormat.format(power.batteryPercent),
      unit: { short: '%', spoken: 'percent' },
    },
  ];
}
