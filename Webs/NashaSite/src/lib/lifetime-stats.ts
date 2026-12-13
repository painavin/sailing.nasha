// L9 lifetime counters from GET /api/stats/lifetime. Public and anonymous, fetched in the browser; never built into a page.
// Meaning of each field and of "pending": docs/guides/lifetime-stats.md.
import type { Client } from 'openapi-fetch';
import type { paths } from '../api/schema';
import { settle, toNumber, type ApiResult } from '../components/logbook/data/logbook-api';

export interface LifetimeStats {
  readonly milesSailedNm: number;
  readonly passages: number;
  readonly daysSailed: number;
  readonly nightsOnPassage: number;
  readonly nightsAtAnchor: number;
  readonly nightsOnMooring: number;
  readonly nightsInMarina: number;
  readonly countriesVisited: number;
  /** Counters with no detector yet: their 0 means "not counted yet", not "none". */
  readonly pending: readonly string[];
}

export const LIFETIME_FAILED = 'The numbers could not be loaded.';

export const PENDING_NOTE = 'Some of these are still being counted, so they read zero for now.';

const PENDING = 'pending';

export async function fetchLifetimeStats(client: Client<paths>): Promise<ApiResult<LifetimeStats>> {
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
      pending: Object.entries(body.sources)
        .filter(([, source]) => source === PENDING)
        .map(([counter]) => counter)
        .sort(),
    },
  };
}
