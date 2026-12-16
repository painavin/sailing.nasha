/*
 * Module Name
 *
 *      stay-fixtures.ts
 *
 * Abstract
 *
 *      Made-up open-ocean Stays for the tests; never a real place.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { StayPoint } from '@site/components/map/types';

export function sampleStay(
  id: string,
  startedAt: string,
  overrides: Partial<StayPoint> = {},
): StayPoint {
  return {
    id,
    lon: -29.8,
    lat: 1.2,
    label: 'Stay in a marina',
    kind: 'Marina',
    startedAt,
    endedAt: new Date(Date.parse(startedAt) + 30 * 3_600_000).toISOString(),
    ...overrides,
  };
}
