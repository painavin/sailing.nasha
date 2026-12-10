// The tracks call over the generated client (decision #37), mapped to the map's own types. Crew and up; the answer is
// exact position data (S6), so it is fetched after sign-in and never cached or built into a page.
import type { Client } from 'openapi-fetch';
import type { paths } from '../../api/schema';
import { settle, type ApiResult } from '../logbook/data/logbook-api';
import { toTrackCollection } from './geo';
import type { ApiFailure } from '../logbook/data/logbook-api';
import type { TrackCollection } from './types';

// The range the page was asked for (?from=&until=&maxGapHours=); the server checks it and says what is wrong.
export interface TrackRange {
  from?: string;
  until?: string;
  maxGapHours?: string;
}

const RANGE_KEYS = ['from', 'until', 'maxGapHours'] as const;

export function rangeFromSearch(search: string): TrackRange {
  const params = new URLSearchParams(search);
  const range: TrackRange = {};
  for (const key of RANGE_KEYS) {
    const value = params.get(key);
    if (value !== null && value !== '') {
      range[key] = value;
    }
  }
  return range;
}

export async function fetchTracks(
  client: Client<paths>,
  range: TrackRange,
): Promise<ApiResult<TrackCollection>> {
  const result = await settle(() =>
    client.GET('/api/tracking/tracks', { params: { query: range } }),
  );
  return result.ok ? { ok: true, data: toTrackCollection(result.data) } : result;
}

export function failureMessage(failure: ApiFailure): string {
  switch (failure.kind) {
    case 'unauthorized':
      return 'Sign in to see the track.';
    case 'forbidden':
      return 'The track is for crew only.';
    case 'validation':
      return failure.problem?.detail ?? 'That date range was not understood.';
    default:
      return failure.timedOut === true
        ? 'The track took too long to load. Try again in a moment.'
        : 'The track could not be loaded. Try again in a moment.';
  }
}

export const MAP_SETUP_FAILED = 'The map could not be set up. Try again in a moment.';
