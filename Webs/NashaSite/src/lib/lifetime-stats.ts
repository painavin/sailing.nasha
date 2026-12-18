/*
 * Module Name
 *
 *      lifetime-stats.ts
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *      docs/architecture/tracking/gps-fix-processing.md section 7
 *
 * Abstract
 *
 *      gps-fix-serving section 6 lifetime counters from GET
 *      /api/stats/lifetime. Public and anonymous, fetched in the browser; never
 *      built into a page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Meaning of each field: gps-fix-processing section 7.
import type { Client } from 'openapi-fetch';
import type { paths } from '../api/schema';
import {
  settle,
  toNumber,
  type ApiResult,
} from '../components/logbook/data/logbook-api';

export interface LifetimeStats {
  readonly milesSailedNm: number;
  readonly passages: number;
  readonly daysSailed: number;
  readonly nightsOnPassage: number;
  readonly nightsAtAnchor: number;
  readonly nightsOnMooring: number;
  readonly nightsInMarina: number;
  readonly countriesVisited: number;
}

export const LIFETIME_FAILED = 'The numbers could not be loaded.';

export async function fetchLifetimeStats(
  client: Client<paths>,
): Promise<ApiResult<LifetimeStats>> {
  const result = await settle(() => client.GET('/api/stats/lifetime'));
  if (!result.ok) {
    return result;
  }
  const body = result.data;
  return {
    ok: true,
    data: {
      milesSailedNm: toNumber(body.milesSailed),
      passages: toNumber(body.passages),
      daysSailed: toNumber(body.daysSailed),
      nightsOnPassage: toNumber(body.nightsOnPassage),
      nightsAtAnchor: toNumber(body.nightsAtAnchor),
      nightsOnMooring: toNumber(body.nightsOnMooring),
      nightsInMarina: toNumber(body.nightsInMarina),
      countriesVisited: toNumber(body.countriesVisited),
    },
  };
}
