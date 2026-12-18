/*
 * Module Name
 *
 *      visits-api.ts
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 5
 *
 * Abstract
 *
 *      The Stats visits card's calls: who is signed in, the Owner's visit
 *      numbers and the boat's time zone.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { api, NASHA_VESSEL } from '../../api/client';
import { settle } from '../logbook/data/logbook-api';
import { boatTimeZoneOf } from '../logbook/data/model';
import {
  toVisitLatestPage,
  toVisitStats,
  type VisitLatestPage,
  type VisitStatsResponse,
} from './visits-model';

export type VisitStatsOutcome =
  | { kind: 'ready'; stats: VisitStatsResponse }
  // 404: the route answers that for everyone but the Owner.
  | { kind: 'none' }
  | { kind: 'failed' }
  | { kind: 'aborted' };

// True only for a signed-in Owner; the server checks the role again on the
// stats route.
export async function isSignedInOwner(): Promise<boolean> {
  const me = await settle(() => api.GET('/api/me'));
  return me.ok && me.data.signedIn && me.data.roles.includes('owner');
}

export async function fetchVisitStats(
  signal: AbortSignal,
): Promise<VisitStatsOutcome> {
  try {
    const result = await api.GET('/api/stats/visits', { signal });
    if (result.response.status === 404) {
      return { kind: 'none' };
    }
    return result.data === undefined
      ? { kind: 'failed' }
      : { kind: 'ready', stats: toVisitStats(result.data) };
  } catch {
    return signal.aborted ? { kind: 'aborted' } : { kind: 'failed' };
  }
}

export type VisitLatestOutcome =
  | { kind: 'ready'; page: VisitLatestPage }
  | { kind: 'failed' }
  | { kind: 'aborted' };

// The next page of older visits; before is the previous page's next.
export async function fetchVisitLatest(
  before: string,
  signal: AbortSignal,
): Promise<VisitLatestOutcome> {
  try {
    const result = await api.GET('/api/stats/visits/latest', {
      params: { query: { before } },
      signal,
    });
    return result.data === undefined
      ? { kind: 'failed' }
      : { kind: 'ready', page: toVisitLatestPage(result.data) };
  } catch {
    return signal.aborted ? { kind: 'aborted' } : { kind: 'failed' };
  }
}

// The zone the card's times are shown in; the logbook's fallback when the
// settings cannot be read.
export async function fetchBoatTimeZone(): Promise<string> {
  const settings = await settle(() =>
    api.GET('/api/vessels/{vesselId}/logbook/settings', {
      params: { path: { vesselId: NASHA_VESSEL } },
    }),
  );
  return boatTimeZoneOf(settings.ok ? settings.data : null);
}
