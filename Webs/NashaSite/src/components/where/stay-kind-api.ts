/*
 * Module Name
 *
 *      stay-kind-api.ts
 *
 * Abstract
 *
 *      The Owner's call that sets a Stay's kind, and the small state the
 *      Passages list runs on it. The server is the only authority: nothing
 *      changes until it says yes, and a failure puts the old kind back.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Client } from 'openapi-fetch';
import type { paths } from '../../api/schema';
import { settle, type ApiFailure } from '../logbook/data/logbook-api';
import { stayKindOf, stayKindSourceOf } from '../map/stay-kind';
import type { StayKind, ValueSource } from '../map/types';

export type StayKindOutcome =
  | { ok: true; kind: StayKind; source: ValueSource }
  | { ok: false; message: string };

export const STAY_KIND_FAILED =
  'The kind was not saved. Try again in a moment.';
export const STAY_KIND_SIGNED_OUT =
  'Sign in as the owner again to change this.';

// Plain words only: no id, no status number.
export function stayKindFailureText(failure: ApiFailure): string {
  // A 409 is "Processing is running": the server's own words say what to do.
  if (failure.status === 409 && failure.problem?.detail) {
    return failure.problem.detail;
  }
  return failure.kind === 'unauthorized' || failure.kind === 'forbidden'
    ? STAY_KIND_SIGNED_OUT
    : STAY_KIND_FAILED;
}

export async function requestStayKind(
  client: Client<paths>,
  segmentId: string,
  kind: StayKind,
): Promise<StayKindOutcome> {
  const result = await settle(() =>
    client.PUT('/api/tracking/stays/{segmentId}/kind', {
      params: { path: { segmentId } },
      body: { kind },
    }),
  );
  return result.ok
    ? {
        ok: true,
        kind: stayKindOf(result.data.kind),
        source: stayKindSourceOf(result.data.source) ?? 'Owner',
      }
    : { ok: false, message: stayKindFailureText(result) };
}

export interface StayKindState {
  // The Stay with a save in flight, and the kind its radio group shows
  // meanwhile; the old one returns on a failure.
  pending: { id: string; kind: StayKind } | null;
  // What the server confirmed, over what the page loaded with.
  confirmed: Readonly<Record<string, { kind: StayKind; source: ValueSource }>>;
  failed: { id: string; message: string } | null;
}

export type StayKindAction =
  | { type: 'start'; id: string; kind: StayKind }
  | { type: 'done'; id: string; kind: StayKind; source: ValueSource }
  | { type: 'failed'; id: string; message: string };

export const INITIAL_STAY_KIND: StayKindState = {
  pending: null,
  confirmed: {},
  failed: null,
};

export function stayKindReducer(
  state: StayKindState,
  action: StayKindAction,
): StayKindState {
  switch (action.type) {
    case 'start':
      // One save at a time: a second click while one is in flight is ignored.
      return state.pending === null
        ? {
            ...state,
            pending: { id: action.id, kind: action.kind },
            failed: null,
          }
        : state;
    case 'done':
      return {
        pending: null,
        confirmed: {
          ...state.confirmed,
          [action.id]: { kind: action.kind, source: action.source },
        },
        failed: null,
      };
    case 'failed':
      return {
        ...state,
        pending: null,
        failed: { id: action.id, message: action.message },
      };
  }
}
