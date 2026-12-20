/*
 * Module Name
 *
 *      passage-visibility.ts
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      The Owner's hide-from-the-public call for one passage and the small
 *      state machine the Passage card runs on it. The server is the only
 *      authority: nothing is flipped until it says yes, and a failure keeps the
 *      old state.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Client } from 'openapi-fetch';
import type { paths } from '../../api/schema';
import { settle, type ApiFailure } from '../logbook/data/logbook-api';

export type VisibilityOutcome =
  { ok: true; visible: boolean } | { ok: false; message: string };

export const VISIBILITY_FAILED =
  'The change was not confirmed. Reload the page to check, then try again.';
export const VISIBILITY_SIGNED_OUT =
  'Sign in as the owner again to change this.';

// Plain words only: no id, no status number.
export function failureText(failure: ApiFailure): string {
  // A 409 is "Processing is running": the server's own words say what to do.
  if (failure.status === 409 && failure.problem?.detail) {
    return failure.problem.detail;
  }
  return failure.kind === 'unauthorized' || failure.kind === 'forbidden'
    ? VISIBILITY_SIGNED_OUT
    : VISIBILITY_FAILED;
}

export async function requestVisibility(
  client: Client<paths>,
  segmentId: string,
  visible: boolean,
): Promise<VisibilityOutcome> {
  const result = await settle(() =>
    client.PUT('/api/tracking/passages/{segmentId}/visibility', {
      params: { path: { segmentId } },
      body: { visible },
    }),
  );
  return result.ok
    ? { ok: true, visible: result.data.visible }
    : { ok: false, message: failureText(result) };
}

// What a card says and what its button does, from the state the server last
// gave. "Not hidden" is all the flag says: the delay, the distance rule and the
// privacy zones may still keep a passage from the public.
export const VISIBILITY_ENDS_NOTE =
  'This is this passage only: the places it starts and ends can still show in the passages next to it, and you can hide those too.';

export function visibilityLabel(visible: boolean): string {
  return visible
    ? `Not hidden. The public sees it only when the privacy rules allow. Hide it. ${VISIBILITY_ENDS_NOTE}`
    : `Hidden from the public. Show it. ${VISIBILITY_ENDS_NOTE}`;
}

export interface VisibilityState {
  // The passage with a request in flight; its button is disabled.
  pendingId: string | null;
  // What the server confirmed, over what the page loaded with.
  confirmed: Readonly<Record<string, boolean>>;
  // The passage whose last change failed, and why.
  failed: { id: string; message: string } | null;
}

export type VisibilityAction =
  | { type: 'start'; id: string }
  | { type: 'done'; id: string; visible: boolean }
  | { type: 'failed'; id: string; message: string };

export const INITIAL_VISIBILITY: VisibilityState = {
  pendingId: null,
  confirmed: {},
  failed: null,
};

export function visibilityReducer(
  state: VisibilityState,
  action: VisibilityAction,
): VisibilityState {
  switch (action.type) {
    case 'start':
      // One change at a time: a second click while one is in flight is ignored.
      return state.pendingId === null
        ? { ...state, pendingId: action.id, failed: null }
        : state;
    case 'done':
      return {
        pendingId: null,
        confirmed: { ...state.confirmed, [action.id]: action.visible },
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
