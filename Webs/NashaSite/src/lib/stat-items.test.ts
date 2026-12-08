import { describe, expect, it } from 'vitest';
import type { LifetimeStats } from './boat-data';
import { statItems } from './stat-items';

const stats: LifetimeStats = {
  milesSailedNm: 4860,
  passages: 37,
  nightsAtAnchor: 212,
  nightsOnMooring: 1,
  nightsInMarina: 0,
  countriesVisited: 6,
};

describe('statItems', () => {
  it('lists the L9 / S8 counters in order', () => {
    expect(statItems(stats).map((item) => item.label)).toEqual([
      'Miles sailed',
      'Passages',
      'At anchor',
      'On moorings',
      'In marinas',
      'Countries visited',
    ]);
  });

  it('formats thousands and gives miles a spoken unit', () => {
    const [miles] = statItems(stats);

    expect(miles?.value).toBe('4,860');
    expect(miles?.unit).toEqual({ short: 'nm', spoken: 'nautical miles' });
  });

  it('uses "night" for one and "nights" otherwise', () => {
    const units = statItems(stats).map((item) => item.unit?.short);

    expect(units.slice(2, 5)).toEqual(['nights', 'night', 'nights']);
  });
});
