/*
 * Module Name
 *
 *      tracks-api.ts
 *
 * Abstract
 *
 *      The messages for a failed load. The data call is segments-api.ts.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { ApiFailure } from '../logbook/data/logbook-api';

export function failureMessage(failure: ApiFailure): string {
  switch (failure.kind) {
    case 'unauthorized':
      return 'Sign in to see the track.';
    case 'forbidden':
      return 'The track is for crew and lookouts only.';
    case 'validation':
      return 'The log is too large to show at once.';
    default:
      return failure.timedOut === true
        ? 'The track took too long to load. Try again in a moment.'
        : 'The track could not be loaded. Try again in a moment.';
  }
}

export const MAP_SETUP_FAILED = 'The map is not set up yet.';
