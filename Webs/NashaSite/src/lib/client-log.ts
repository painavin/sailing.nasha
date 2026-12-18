/*
 * Module Name
 *
 *      client-log.ts
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      Tells the server about failures it can't see: a blob write refused, a
 *      photo that wouldn't shrink, a network error.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Every field is checked here against the same rules as POST /api/client-log
// and dropped if it doesn't fit, so no free text, URL query, file name or
// location can leave the page. Fire and forget: it never throws and never
// blocks.

export const CLIENT_LOG_PATH = '/api/client-log';
// Per page load; more than this is a loop, not information.
export const MAX_EVENTS_PER_PAGE = 20;

export type ClientEventName =
  | 'upload.failed'
  | 'upload.link-renew-failed'
  | 'photo.failed'
  | 'page.error'
  | 'api.call-failed';

export type ClientStep =
  | 'request'
  | 'put'
  | 'block'
  | 'commit'
  | 'renew'
  | 'complete'
  | 'discard'
  | 'exif'
  | 'decode'
  | 'encode'
  | 'too-large'
  | 'error'
  | 'unhandledrejection'
  | 'network'
  | 'timeout'
  | 'aborted'
  | 'server-error'
  | 'blocked';

export interface ClientEvent {
  event: ClientEventName;
  step?: ClientStep;
  // "METHOD /route/{template}", never a real address.
  operation?: string;
  status?: number;
  // Azure Storage's x-ms-error-code.
  errorCode?: string;
  errorName?: string;
  blockIndex?: number;
  blockCount?: number;
  bytes?: number;
  attempt?: number;
  durationMs?: number;
  reference?: string;
  fingerprint?: string;
  contentType?: 'image/jpeg' | 'image/webp' | 'application/pdf';
  serverTiming?: boolean;
  coldStart?: boolean;
}

type Wire = ClientEvent & {
  page?: string;
  browser?: string;
  os?: string;
  online?: boolean;
};

const EVENTS: readonly string[] = [
  'upload.failed',
  'upload.link-renew-failed',
  'photo.failed',
  'page.error',
  'api.call-failed',
];
const STEPS: readonly string[] = [
  'request',
  'put',
  'block',
  'commit',
  'renew',
  'complete',
  'discard',
  'exif',
  'decode',
  'encode',
  'too-large',
  'error',
  'unhandledrejection',
  'network',
  'timeout',
  'aborted',
  'server-error',
  'blocked',
];
const CONTENT_TYPES: readonly string[] = [
  'image/jpeg',
  'image/webp',
  'application/pdf',
];

const OPERATION = /^[A-Z]{3,7} \/[A-Za-z0-9/_{}-]{1,100}$/;
const TOKEN = /^[A-Za-z0-9]{1,48}$/;
const PAGE = /^\/[A-Za-z0-9/_.-]{0,80}$/;
const REFERENCE = /^[0-9a-f]{8,32}$/;
const FINGERPRINT = /^[0-9a-f]{8}$/;

export interface ClientLogEnv {
  // The page path with no query or fragment.
  path: () => string;
  userAgent: () => string;
  saveData: () => boolean;
  online: () => boolean | undefined;
  sendBeacon?: (url: string, data: Blob) => boolean;
  fetch?: (url: string, init: RequestInit) => Promise<unknown>;
}

export interface ClientLog {
  report: (event: ClientEvent) => void;
  // Reports are dropped until this is called, so tests and static pages never
  // send anything.
  enable: () => void;
}

const integer = (
  value: number | undefined,
  min: number,
  max: number,
): number | undefined =>
  typeof value === 'number' &&
  Number.isInteger(value) &&
  value >= min &&
  value <= max
    ? value
    : undefined;

const matching = (
  value: string | undefined,
  pattern: RegExp,
): string | undefined =>
  typeof value === 'string' && pattern.test(value) ? value : undefined;

// SDK codes such as REQUEST_SEND_ERROR lose their underscores; anything left
// over that isn't a plain token is dropped.
const token = (value: string | undefined): string | undefined =>
  typeof value === 'string'
    ? matching(value.replace(/[^A-Za-z0-9]/g, '').slice(0, 48), TOKEN)
    : undefined;

// The first 8 hex characters of an FNV-1a hash, so repeats of one error group
// together without sending its text.
export function fingerprint(text: string): string {
  let hash = 0x811c9dc5;
  for (let charIdx = 0; charIdx < text.length; charIdx += 1) {
    hash ^= text.charCodeAt(charIdx);
    hash = Math.imul(hash, 0x01000193) >>> 0;
  }
  return hash.toString(16).padStart(8, '0');
}

// A JavaScript error class (TypeError, AbortError); anything else is just
// "Error".
export function errorNameOf(error: unknown): string {
  const name = error instanceof Error ? error.name : '';
  return TOKEN.test(name) ? name : 'Error';
}

export function browserFamily(userAgent: string): string {
  if (/Edg(e|A|iOS)?\//.test(userAgent)) {
    return 'edge';
  }
  if (/Firefox\/|FxiOS\//.test(userAgent)) {
    return 'firefox';
  }
  if (/Chrome\/|CriOS\//.test(userAgent)) {
    return 'chrome';
  }
  return userAgent.includes('Safari/') ? 'safari' : 'other';
}

export function osFamily(userAgent: string): string {
  if (/iPhone|iPad|iPod/.test(userAgent)) {
    return 'ios';
  }
  if (userAgent.includes('Android')) {
    return 'android';
  }
  if (userAgent.includes('Windows')) {
    return 'windows';
  }
  if (/Mac OS X|Macintosh/.test(userAgent)) {
    return 'macos';
  }
  return /Linux|X11/.test(userAgent) ? 'linux' : 'other';
}

// Null when the event itself isn't one the server accepts; any other bad field
// is dropped.
export function scrub(event: ClientEvent, env: ClientLogEnv): Wire | null {
  if (!EVENTS.includes(event.event)) {
    return null;
  }
  const userAgent = env.userAgent();
  const wire: Wire = { event: event.event };
  const set = <K extends keyof Wire>(
    key: K,
    value: Wire[K] | undefined,
  ): void => {
    if (value !== undefined) {
      wire[key] = value;
    }
  };
  set(
    'step',
    event.step !== undefined && STEPS.includes(event.step)
      ? event.step
      : undefined,
  );
  set('operation', matching(event.operation, OPERATION));
  set('status', integer(event.status, 0, 599));
  set('errorCode', token(event.errorCode));
  set('errorName', token(event.errorName));
  set('blockIndex', integer(event.blockIndex, 0, 100_000));
  set('blockCount', integer(event.blockCount, 0, 100_000));
  set('bytes', integer(event.bytes, 0, 10_000_000_000));
  set('attempt', integer(event.attempt, 0, 100));
  set('durationMs', integer(event.durationMs, 0, 86_400_000));
  set('reference', matching(event.reference, REFERENCE));
  set('fingerprint', matching(event.fingerprint, FINGERPRINT));
  set(
    'contentType',
    event.contentType !== undefined && CONTENT_TYPES.includes(event.contentType)
      ? event.contentType
      : undefined,
  );
  set(
    'serverTiming',
    typeof event.serverTiming === 'boolean' ? event.serverTiming : undefined,
  );
  set(
    'coldStart',
    typeof event.coldStart === 'boolean' ? event.coldStart : undefined,
  );
  set('page', matching(env.path(), PAGE));
  wire.browser = browserFamily(userAgent);
  wire.os = osFamily(userAgent);
  set('online', env.online());
  return wire;
}

function dedupeKey(wire: Wire): string {
  return [
    wire.event,
    wire.step,
    wire.operation,
    wire.status,
    wire.errorCode,
    wire.errorName,
    wire.blockIndex,
    wire.fingerprint,
  ].join('|');
}

export function createClientLog(env: ClientLogEnv): ClientLog {
  let enabled = false;
  let sent = 0;
  const seen = new Set<string>();

  const deliver = (body: string): void => {
    const blob = new Blob([body], { type: 'application/json' });
    if (env.sendBeacon?.(CLIENT_LOG_PATH, blob) === true) {
      return;
    }
    if (env.fetch !== undefined) {
      void Promise.resolve(
        env.fetch(CLIENT_LOG_PATH, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body,
          keepalive: true,
          credentials: 'same-origin',
        }),
      ).catch(() => undefined);
    }
  };

  return {
    enable: () => {
      enabled = true;
    },
    report: (event) => {
      try {
        if (!enabled || sent >= MAX_EVENTS_PER_PAGE || env.saveData()) {
          return;
        }
        const wire = scrub(event, env);
        if (wire === null) {
          return;
        }
        // The same failure twice on one page (every block of a dead link) is
        // one report.
        const key = dedupeKey(wire);
        if (seen.has(key)) {
          return;
        }
        seen.add(key);
        sent += 1;
        deliver(JSON.stringify(wire));
      } catch {
        // Reporting must never break the page.
      }
    },
  };
}

interface NavigatorLike {
  userAgent?: string;
  sendBeacon?: (url: string, data?: BodyInit | null) => boolean;
  connection?: { saveData?: boolean };
  onLine?: boolean;
}

export function browserEnv(): ClientLogEnv {
  const nav = (
    typeof navigator === 'undefined' ? {} : navigator
  ) as NavigatorLike;
  return {
    path: () => (typeof location === 'undefined' ? '' : location.pathname),
    userAgent: () => nav.userAgent ?? '',
    saveData: () =>
      nav.connection?.saveData === true ||
      (typeof matchMedia === 'function' &&
        matchMedia('(prefers-reduced-data: reduce)').matches),
    online: () => nav.onLine,
    ...(typeof nav.sendBeacon === 'function'
      ? {
          sendBeacon: (url: string, data: Blob) =>
            nav.sendBeacon?.(url, data) === true,
        }
      : {}),
    ...(typeof fetch === 'function'
      ? { fetch: (url, init) => fetch(url, init) }
      : {}),
  };
}

const shared = createClientLog(browserEnv());

// Called once the logbook mounts (session.ts), so only signed-in logbook pages
// ever report.
export function enableClientLog(): void {
  shared.enable();
}

export function reportClientEvent(event: ClientEvent): void {
  shared.report(event);
}

interface ErrorTarget {
  addEventListener(type: 'error', listener: (event: ErrorEvent) => void): void;
  addEventListener(
    type: 'unhandledrejection',
    listener: (event: PromiseRejectionEvent) => void,
  ): void;
}

// window 'error' and 'unhandledrejection': the error class and a hash of its
// message, never the text or the stack.
export function installGlobalErrorReporting(
  target: ErrorTarget,
  report: (event: ClientEvent) => void = reportClientEvent,
): void {
  target.addEventListener('error', (event) => {
    report({
      event: 'page.error',
      step: 'error',
      errorName: errorNameOf(event.error as unknown),
      fingerprint: fingerprint(event.message),
    });
  });
  target.addEventListener('unhandledrejection', (event) => {
    const reason: unknown = event.reason;
    report({
      event: 'page.error',
      step: 'unhandledrejection',
      errorName: errorNameOf(reason),
      fingerprint: fingerprint(reason instanceof Error ? reason.message : ''),
    });
  });
}
