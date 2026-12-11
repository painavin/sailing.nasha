// The range the crew page was asked for, and the messages for a failed load. The data call is segments-api.ts.
import type { ApiFailure } from '../logbook/data/logbook-api';

// The range the page was asked for (?from=&until=); the server checks it and says what is wrong.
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

export function failureMessage(failure: ApiFailure): string {
  switch (failure.kind) {
    case 'unauthorized':
      return 'Sign in to see the track.';
    case 'forbidden':
      return 'The track is for crew and lookouts only.';
    case 'validation':
      return failure.problem?.detail ?? 'That date range was not understood.';
    default:
      return failure.timedOut === true
        ? 'The track took too long to load. Try again in a moment.'
        : 'The track could not be loaded. Try again in a moment.';
  }
}

export const MAP_SETUP_FAILED = 'The map could not be set up. Try again in a moment.';
