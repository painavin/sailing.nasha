/*
 * Module Name
 *
 *      leg-end-api.ts
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *
 * Abstract
 *
 *      The Owner's call that ends the newest Leg where it is, or takes that
 *      back, and the small state the Passages list runs on it. The server is
 *      the only authority: nothing changes until it says yes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Client } from 'openapi-fetch';
import type { paths } from '../../api/schema';
import { settle, type ApiFailure } from '../logbook/data/logbook-api';

export type LegEndOutcome =
  { ok: true; ended: boolean } | { ok: false; message: string };

export const LEG_END_FAILED =
  'The change was not saved. Reload the page to check, then try again.';
export const LEG_END_SIGNED_OUT = 'Sign in as the owner again to change this.';

// Plain words only: no id, no status number.
export function legEndFailureText(failure: ApiFailure): string {
  // A 409 is "Processing is running" and a 400 says the Leg is no longer the
  // newest: the server's own words say what to do.
  if (
    (failure.status === 409 || failure.status === 400) &&
    failure.problem?.detail
  ) {
    return failure.problem.detail;
  }
  return failure.kind === 'unauthorized' ? LEG_END_SIGNED_OUT : LEG_END_FAILED;
}

export async function requestLegEnd(
  client: Client<paths>,
  segmentId: string,
  ended: boolean,
): Promise<LegEndOutcome> {
  const result = await settle(() =>
    client.PUT('/api/tracking/passages/{segmentId}/owner-end', {
      params: { path: { segmentId } },
      body: { ended },
    }),
  );
  return result.ok
    ? { ok: true, ended: result.data.ended }
    : { ok: false, message: legEndFailureText(result) };
}

// The words and the action of the button, from the state the server last gave.
export function legEndLabel(ended: boolean): string {
  return ended ? 'Reopen this Leg' : 'End this Leg here';
}

export interface LegEndState {
  pendingId: string | null;
  // What the server confirmed, over what the page loaded with.
  confirmed: Readonly<Record<string, boolean>>;
  failed: { id: string; message: string } | null;
}

export type LegEndAction =
  | { type: 'start'; id: string }
  | { type: 'done'; id: string; ended: boolean }
  | { type: 'failed'; id: string; message: string };

export const INITIAL_LEG_END: LegEndState = {
  pendingId: null,
  confirmed: {},
  failed: null,
};

export function legEndReducer(
  state: LegEndState,
  action: LegEndAction,
): LegEndState {
  switch (action.type) {
    case 'start':
      // One change at a time: a second click while one is in flight is ignored.
      return state.pendingId === null
        ? { ...state, pendingId: action.id, failed: null }
        : state;
    case 'done':
      return {
        pendingId: null,
        confirmed: { ...state.confirmed, [action.id]: action.ended },
        failed: null,
      };
    case 'failed':
      return {
        ...state,
        pendingId: null,
        failed: { id: action.id, message: action.message },
      };
  }
}
