// The four analyzer routes, with a shallow check that each answer has the shape
// the page relies on.
import type {
  ApiProblem,
  OverrideFields,
  Overview,
  PrefixAnswer,
  PrefixesAnswer,
  WindowAnswer,
} from './types';

const API = '/local/splitter/api';

export type Loaded<T> = { ok: true; value: T } | { ok: false; problem: ApiProblem };

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function hasArrays(value: Record<string, unknown>, names: string[]): boolean {
  return names.every((name) => Array.isArray(value[name]));
}

export function isOverview(value: unknown): value is Overview {
  return (
    isRecord(value) &&
    typeof value.gpsFixCount === 'number' &&
    isRecord(value.thresholds) &&
    hasArrays(value, ['segments'])
  );
}

export function isWindowAnswer(value: unknown): value is WindowAnswer {
  return (
    isRecord(value) &&
    isRecord(value.window) &&
    isRecord(value.counts) &&
    isRecord(value.thresholds) &&
    isRecord(value.diff) &&
    hasArrays(value, ['gpsFixes', 'events', 'segments', 'stored'])
  );
}

export function isPrefixAnswer(value: unknown): value is PrefixAnswer {
  return (
    isRecord(value) &&
    typeof value.k === 'number' &&
    hasArrays(value, ['segments', 'differsFromFinal'])
  );
}

export function isPrefixesAnswer(value: unknown): value is PrefixesAnswer {
  return isRecord(value) && typeof value.accepted === 'number' && hasArrays(value, ['prefixes']);
}

// Problem JSON (400 with errors, 404) becomes one ApiProblem; anything else
// readable as text is shown as it is.
export function toProblem(status: number, body: unknown): ApiProblem {
  const record = isRecord(body) ? body : {};
  const errors: Record<string, string[]> = {};
  if (isRecord(record.errors)) {
    for (const [field, messages] of Object.entries(record.errors)) {
      if (Array.isArray(messages)) {
        errors[field] = messages.filter(
          (message): message is string => typeof message === 'string',
        );
      }
    }
  }
  return {
    status,
    title: typeof record.title === 'string' ? record.title : `HTTP ${String(status)}`,
    detail: typeof record.detail === 'string' ? record.detail : '',
    errors,
  };
}

async function load<T>(
  url: string,
  guard: (value: unknown) => value is T,
  signal?: AbortSignal,
): Promise<Loaded<T>> {
  let response: Response;
  try {
    response = await fetch(url, signal ? { signal } : {});
  } catch (failure) {
    if (failure instanceof DOMException && failure.name === 'AbortError') {
      throw failure;
    }
    return {
      ok: false,
      problem: toProblem(0, { title: 'Cannot reach NashaWeb', detail: String(failure) }),
    };
  }
  const text = await response.text();
  let body: unknown = null;
  try {
    body = JSON.parse(text);
  } catch {
    // Not JSON: the page is not built, or the route is not there; the status
    // says which.
  }
  if (!response.ok) {
    return { ok: false, problem: toProblem(response.status, body ?? { detail: text }) };
  }
  if (!guard(body)) {
    return {
      ok: false,
      problem: toProblem(response.status, {
        title: 'Unexpected answer',
        detail: text.slice(0, 200),
      }),
    };
  }
  return { ok: true, value: body };
}

export type WindowChoice =
  | { kind: 'segment'; segmentId: string; context: number }
  | { kind: 'range'; from: string; to: string };

const OVERRIDE_NAMES = [
  'movingSpeedKn',
  'movingMinutes',
  'stayDiameterM',
  'stayMinMinutes',
  'gapHours',
  'minLegGpsFixes',
] as const;

// The query for a window and the overrides that differ from the settings (blank
// fields and unchanged values are left out).
export function windowQuery(
  choice: WindowChoice,
  fields: OverrideFields,
  settings: OverrideFields,
): URLSearchParams {
  const query = new URLSearchParams();
  if (choice.kind === 'segment') {
    query.set('segment', choice.segmentId);
    query.set('context', String(choice.context));
  } else {
    query.set('from', choice.from);
    query.set('to', choice.to);
  }
  for (const name of OVERRIDE_NAMES) {
    const value = fields[name].trim();
    if (value !== '' && value !== settings[name].trim()) {
      query.set(name, value);
    }
  }
  return query;
}

export const loadOverview = (signal?: AbortSignal) => load(`${API}/overview`, isOverview, signal);

export const loadWindow = (query: URLSearchParams, signal?: AbortSignal) =>
  load(`${API}/window?${query.toString()}`, isWindowAnswer, signal);

export function loadPrefix(query: URLSearchParams, k: number, signal?: AbortSignal) {
  const withK = new URLSearchParams(query);
  withK.set('k', String(k));
  return load(`${API}/prefix?${withK.toString()}`, isPrefixAnswer, signal);
}

export function loadPrefixes(
  query: URLSearchParams,
  range: { fromK: number; toK: number; step: number },
  signal?: AbortSignal,
) {
  const withRange = new URLSearchParams(query);
  withRange.set('fromK', String(range.fromK));
  withRange.set('toK', String(range.toK));
  withRange.set('step', String(range.step));
  return load(`${API}/prefixes?${withRange.toString()}`, isPrefixesAnswer, signal);
}
