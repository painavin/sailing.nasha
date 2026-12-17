/*
 * Module Name
 *
 *      visit-beacon.ts
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 3
 *      docs/architecture/common/visit-telemetry.md section 6
 *
 * Abstract
 *
 *      The visit beacon: one "open" when a page is shown and one "leave" with
 *      the visible time when it is hidden or
 *      left. The page-view id lives in a variable only; no cookie or browser
 *      storage is read or written.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Do Not Track is ignored on purpose (Navin, 2026-12-17): nothing identifying
// is sent. Every failure is silent.
import type { components, paths } from '../api/schema';

type GeneratedBeacon = components['schemas']['VisitBeacon'];
// The fields a beacon does not use are left out of the body, not sent as null.
type VisitBeacon = Omit<GeneratedBeacon, 'path' | 'visibleMs'> &
  Partial<Pick<GeneratedBeacon, 'path' | 'visibleMs'>>;

const VISIT_ROUTE = '/api/visits' satisfies keyof paths;
// The server's limits (VisitsContracts.cs): a path is cut here, and a page's
// visible time is capped at four hours.
export const VISIT_MAX_PATH_LENGTH = 200;
export const VISIT_MAX_VISIBLE_MS = 4 * 60 * 60 * 1000;

const VISIT_ID_LENGTH = 32;
const VISIT_ID_ALPHABET = 'abcdef0123456789';

export interface VisitBeaconEnv {
  // The page's path, without a query or fragment.
  pathname: () => string;
  // Milliseconds from any steady clock.
  now: () => number;
  isVisible: () => boolean;
  randomBytes: (length: number) => Uint8Array;
  // True when the browser took the body (sendBeacon's own answer).
  sendBeacon: ((url: string, body: Blob) => boolean) | null;
  fetchKeepalive: ((url: string, body: string) => Promise<unknown>) | null;
  onVisibilityHidden: (listener: () => void) => void;
  onPageHide: (listener: () => void) => void;
}

export function makeVisitId(
  randomBytes: (length: number) => Uint8Array,
): string {
  const bytes: Uint8Array = randomBytes(VISIT_ID_LENGTH);
  let visitId = '';
  for (let byteIdx = 0; byteIdx < VISIT_ID_LENGTH; byteIdx += 1) {
    visitId += VISIT_ID_ALPHABET.charAt(
      (bytes[byteIdx] ?? 0) % VISIT_ID_ALPHABET.length,
    );
  }
  return visitId;
}

export function cleanPath(pathname: string): string {
  const cut: string = pathname.split(/[?#]/, 1)[0] ?? '';
  return (cut === '' ? '/' : cut).slice(0, VISIT_MAX_PATH_LENGTH);
}

function post(env: VisitBeaconEnv, beacon: VisitBeacon): void {
  const body: string = JSON.stringify(beacon);
  try {
    const queued: boolean =
      env.sendBeacon?.(
        VISIT_ROUTE,
        new Blob([body], { type: 'application/json' }),
      ) ?? false;
    if (!queued) {
      env.fetchKeepalive?.(VISIT_ROUTE, body).catch(() => undefined);
    }
  } catch {
    // A beacon never breaks or delays a page.
  }
}

// Sends "open" now and "leave" once, the first time the page is hidden or left.
export function startVisitBeacon(env: VisitBeaconEnv): void {
  let visitId: string;
  try {
    visitId = makeVisitId(env.randomBytes);
    post(env, { kind: 'open', visitId, path: cleanPath(env.pathname()) });
  } catch {
    return;
  }
  let visibleMs = 0;
  let visibleSince: number | null = env.isVisible() ? env.now() : null;
  let left = false;

  const leave = (): void => {
    if (visibleSince !== null) {
      visibleMs += Math.max(0, env.now() - visibleSince);
      visibleSince = null;
    }
    if (left) {
      return;
    }
    left = true;
    post(env, {
      kind: 'leave',
      visitId,
      visibleMs: Math.min(Math.round(visibleMs), VISIT_MAX_VISIBLE_MS),
    });
  };

  env.onVisibilityHidden(leave);
  env.onPageHide(leave);
}

// The page's real environment. Nothing here touches cookies or storage.
export function browserVisitEnv(): VisitBeaconEnv {
  return {
    pathname: () => window.location.pathname,
    now: () => performance.now(),
    isVisible: () => document.visibilityState === 'visible',
    randomBytes: (length) => crypto.getRandomValues(new Uint8Array(length)),
    sendBeacon:
      typeof navigator.sendBeacon === 'function'
        ? (url, body) => navigator.sendBeacon(url, body)
        : null,
    fetchKeepalive: (url, body) =>
      fetch(url, {
        method: 'POST',
        body,
        headers: { 'Content-Type': 'application/json' },
        keepalive: true,
      }),
    onVisibilityHidden: (listener) => {
      document.addEventListener('visibilitychange', () => {
        if (document.visibilityState === 'hidden') {
          listener();
        }
      });
    },
    onPageHide: (listener) => {
      window.addEventListener('pagehide', listener);
    },
  };
}

export function startBrowserVisitBeacon(): void {
  try {
    startVisitBeacon(browserVisitEnv());
  } catch {
    // Silent.
  }
}
