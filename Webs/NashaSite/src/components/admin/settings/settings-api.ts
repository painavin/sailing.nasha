// The settings page's calls to NashaApi (docs/guides/admin-settings.md section 7), over the generated client.
import { api } from '../../../api/client';
import type { Schemas } from '../../../api/client';
import { parseProblem, settle, type ApiResult, type Problem } from '../../logbook/data/logbook-api';
import type { Json, SettingView } from './model';

export type SettingsResponse = Schemas['SettingsResponse'];
export type ChangesResponse = Schemas['SettingChangesResponse'];

export function listSettings(): Promise<ApiResult<SettingsResponse>> {
  return settle(() => api.GET('/api/settings'));
}

export function listChanges(): Promise<ApiResult<ChangesResponse>> {
  return settle(() => api.GET('/api/settings/changes'));
}

export type TimeZoneChoices = Schemas['TimeZoneChoicesResponse'];

// The one shared list behind every time zone row (about 8 KB), fetched once per page load.
export function listTimeZones(): Promise<ApiResult<TimeZoneChoices>> {
  return settle(() => api.GET('/api/settings/choices/time-zones'));
}

export interface PeopleQuery {
  role?: string;
  q?: string;
  take?: string;
  after?: string;
}

// One answer of the people list (docs/guides/admin-settings.md, the people list): the counts for every role and a page of names.
export function listPeople(query: PeopleQuery): Promise<ApiResult<Schemas['PeopleList']>> {
  return settle(() => api.GET('/api/settings/people', { params: { query } }));
}

export type SaveOutcome =
  | { ok: true; setting: SettingView }
  // A stale ETag: what is stored now, for "Reload their version".
  | { ok: false; kind: 'conflict'; current: SettingView | null }
  | { ok: false; kind: 'confirm'; message: string }
  | {
      ok: false;
      kind: 'invalid' | 'forbidden' | 'notFound' | 'unauthorized' | 'failed';
      problem: Problem | null;
      status: number;
    };

function currentOf(body: unknown): SettingView | null {
  return typeof body === 'object' &&
    body !== null &&
    'current' in body &&
    typeof body.current === 'object'
    ? (body.current as SettingView | null)
    : null;
}

async function outcomeOf(
  call: () => Promise<{ data?: SettingView; error?: unknown; response: Response }>,
): Promise<SaveOutcome> {
  let result: { data?: SettingView; error?: unknown; response: Response };
  try {
    result = await call();
  } catch (error) {
    // No answer is reported, never swallowed: the row says it wasn't saved.
    const detail = error instanceof Error ? error.message : String(error);
    return { ok: false, kind: 'failed', problem: { title: null, detail, errors: {} }, status: 0 };
  }
  const { response, data, error } = result;
  if (response.ok && data) {
    return { ok: true, setting: data };
  }
  const problem = parseProblem(error);
  switch (response.status) {
    case 412:
      return { ok: false, kind: 'conflict', current: currentOf(error) };
    case 400: {
      const confirm = problem?.errors.confirm?.[0];
      return confirm === undefined
        ? { ok: false, kind: 'invalid', problem, status: 400 }
        : { ok: false, kind: 'confirm', message: confirm };
    }
    case 401:
      return { ok: false, kind: 'unauthorized', problem, status: 401 };
    case 403:
      return { ok: false, kind: 'forbidden', problem, status: 403 };
    case 404:
      return { ok: false, kind: 'notFound', problem, status: 404 };
    default:
      return { ok: false, kind: 'failed', problem, status: response.status };
  }
}

export function saveSetting(
  key: string,
  value: Json,
  eTag: string,
  confirm: boolean,
): Promise<SaveOutcome> {
  return outcomeOf(() =>
    api.PUT('/api/settings/{key}', {
      params: { path: { key }, header: { 'If-Match': eTag } },
      body: { value, confirm },
    }),
  );
}

export function resetSetting(key: string, eTag: string, confirm: boolean): Promise<SaveOutcome> {
  return outcomeOf(() =>
    api.DELETE('/api/settings/{key}', {
      params: { path: { key }, query: { confirm }, header: { 'If-Match': eTag } },
    }),
  );
}
