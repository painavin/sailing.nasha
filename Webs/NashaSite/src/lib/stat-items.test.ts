import { describe, expect, it } from 'vitest';
import type { LifetimeStats } from './lifetime-stats';
import { powerItems, statItems } from './stat-items';

const stats: LifetimeStats = {
  milesSailedNm: 4860,
  passages: 37,
  daysSailed: 1,
  nightsOnPassage: 9,
  nightsAtAnchor: 212,
  nightsOnMooring: 1,
  nightsInMarina: 0,
  countriesVisited: 6,
  pending: [],
};

describe('statItems', () => {
  it('lists the L9 / S8 counters in order', () => {
    expect(statItems(stats).map((item) => item.label)).toEqual([
      'Miles sailed',
      'Passages',
      'Days sailed',
      'Nights underway',
      'Nights at anchor',
      'Nights on a mooring',
      'Nights in a marina',
      'Countries visited',
    ]);
  });

  it('formats thousands and gives miles a spoken unit', () => {
    const [miles] = statItems(stats);

    expect(miles?.value).toBe('4,860');
    expect(miles?.unit).toEqual({ short: 'nm', spoken: 'nautical miles' });
  });

  it('uses the singular for one and the plural otherwise, for days and nights', () => {
    const units = statItems(stats).map((item) => item.unit?.short);

    expect(units.slice(2, 7)).toEqual(['day', 'nights', 'nights', 'night', 'nights']);
  });
});

describe('statItems with no numbers yet', () => {
  it('is a dash for every counter, so a built page can never hold a count', () => {
    const items = statItems();

    expect(items.map((item) => item.value)).toEqual(['—', '—', '—', '—', '—', '—', '—', '—']);
    expect(items.map((item) => item.label)).toEqual(statItems(stats).map((item) => item.label));
    expect(items.map((item) => item.unit?.short)).toEqual([
      'nm',
      undefined,
      'days',
      'nights',
      'nights',
      'nights',
      'nights',
      undefined,
    ]);
  });
});

describe('powerItems', () => {
  it('lists solar, use and batteries with spoken units', () => {
    const items = powerItems({ solarKwh: 3.4, usedKwh: 12, batteryPercent: 86.4 });

    expect(items.map((item) => item.label)).toEqual([
      'Solar today',
      'Power used today',
      'Batteries',
    ]);
    expect(items.map((item) => item.value)).toEqual(['3.4', '12.0', '86']);
    expect(items[0]?.unit).toEqual({ short: 'kWh', spoken: 'kilowatt hours' });
    expect(items[2]?.unit).toEqual({ short: '%', spoken: 'percent' });
  });
});
