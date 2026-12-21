/*
 * Module Name
 *
 *      readings-api.ts
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 5
 *
 * Abstract
 *
 *      The Readings card's calls, through the generated API client. The
 *      server decides who may do what; the roles read here only choose which
 *      buttons are drawn.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { hasRoleAtLeast } from '../../lib/site-tabs';
import { api, NASHA_VESSEL, type Schemas } from '../../api/client';
import { settle, type ApiFailure } from '../logbook/data/logbook-api';
import { boatTimeZoneOf } from '../logbook/data/model';

export type ReadingsAnswer = Schemas['ReadingsResponse'];
export type SeriesRow = Schemas['SeriesResponse'];
export type SeriesBody = Schemas['SeriesRequest'];

export interface CallerRoles {
  signedIn: boolean;
  crew: boolean;
  editor: boolean;
  owner: boolean;
}

export const NO_ROLES: CallerRoles = {
  signedIn: false,
  crew: false,
  editor: false,
  owner: false,
};

export type Outcome<T> =
  | { ok: true; data: T }
  | {
      ok: false;
      status: number;
      message: string;
      errors: Record<string, string[]>;
    };

export const SAVE_FAILED =
  'The change was not saved. Reload the page to check, then try again.';
export const SIGNED_OUT = 'Sign in again to make this change.';

function failed(failure: ApiFailure): Outcome<never> {
  const detail = failure.problem?.detail ?? null;
  let message = SAVE_FAILED;
  if (failure.kind === 'unauthorized' || failure.kind === 'forbidden') {
    message = SIGNED_OUT;
  } else if (
    (failure.status === 400 ||
      failure.status === 404 ||
      failure.status === 409) &&
    detail !== null
  ) {
    message = detail;
  } else if (failure.status === 429) {
    message = 'Too many changes. Try again in a minute.';
  }
  return {
    ok: false,
    status: failure.status,
    message,
    errors: failure.problem?.errors ?? {},
  };
}

// Roles only choose buttons; every call is checked again on the server.
export async function fetchRoles(): Promise<CallerRoles> {
  const me = await settle(() => api.GET('/api/me'));
  if (!me.ok || !me.data.signedIn) {
    return NO_ROLES;
  }
  const roles: string[] = me.data.roles;
  return {
    signedIn: true,
    crew: hasRoleAtLeast(roles, 'crew'),
    editor: hasRoleAtLeast(roles, 'editor'),
    owner: hasRoleAtLeast(roles, 'owner'),
  };
}

export async function fetchReadings(
  signal?: AbortSignal,
): Promise<Outcome<ReadingsAnswer>> {
  const result = await settle(() =>
    api.GET('/api/readings', signal === undefined ? {} : { signal }),
  );
  return result.ok ? { ok: true, data: result.data } : failed(result);
}

export async function fetchBoatTimeZone(): Promise<string> {
  const settings = await settle(() =>
    api.GET('/api/vessels/{vesselId}/logbook/settings', {
      params: { path: { vesselId: NASHA_VESSEL } },
    }),
  );
  return boatTimeZoneOf(settings.ok ? settings.data : null);
}

export async function addReading(
  seriesId: string,
  value: number,
  at: string,
  acceptLower: boolean,
): Promise<Outcome<SeriesRow>> {
  const result = await settle(() =>
    api.POST('/api/vessels/{vesselId}/readings/series/{seriesId}/readings', {
      params: { path: { vesselId: NASHA_VESSEL, seriesId } },
      body: { value, at, acceptLower },
    }),
  );
  return result.ok ? { ok: true, data: result.data } : failed(result);
}

export async function correctLatest(
  seriesId: string,
  value: number,
): Promise<Outcome<SeriesRow>> {
  const result = await settle(() =>
    api.PUT('/api/vessels/{vesselId}/readings/series/{seriesId}/latest', {
      params: { path: { vesselId: NASHA_VESSEL, seriesId } },
      body: { value },
    }),
  );
  return result.ok ? { ok: true, data: result.data } : failed(result);
}

export async function saveSeries(
  seriesId: string,
  body: SeriesBody,
): Promise<Outcome<SeriesRow>> {
  const result = await settle(() =>
    api.PUT('/api/vessels/{vesselId}/readings/series/{seriesId}', {
      params: { path: { vesselId: NASHA_VESSEL, seriesId } },
      body,
    }),
  );
  return result.ok ? { ok: true, data: result.data } : failed(result);
}

export async function deleteSeries(seriesId: string): Promise<Outcome<null>> {
  const result = await settle(() =>
    api.DELETE('/api/vessels/{vesselId}/readings/series/{seriesId}', {
      params: { path: { vesselId: NASHA_VESSEL, seriesId } },
    }),
  );
  return result.ok ? { ok: true, data: null } : failed(result);
}
