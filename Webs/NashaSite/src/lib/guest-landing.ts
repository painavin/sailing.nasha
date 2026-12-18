/*
 * Module Name
 *
 *      guest-landing.ts
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      Where a signed-in Guest lands: on the home page, right after signing in.
 *      Nothing here is access control; a Guest has the public's rights, so the
 *      redirect only picks a friendlier first page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { isGuest } from '../pages/account/_account';
import type { RolesCacheStorage } from './roles-cache';

export const HOME_PATH = '/';
// The sign-up email and the account page's own Sign in link return here; the
// query is the arrival marker.
export const SIGN_IN_ARRIVAL_PATH = '/account/?from=signin';
// The header's Sign in link returns to the same page, so it leaves a one-shot
// marker for the next load.
export const SIGN_IN_MARKER_KEY = 'nasha.signin';
export const SIGN_IN_MARKER_TTL_MS = 15 * 60 * 1000;

export function markSignIn(
  storage: RolesCacheStorage | null,
  now: number,
): void {
  try {
    storage?.setItem(SIGN_IN_MARKER_KEY, String(now));
  } catch {
    // Storage blocked: the Guest simply stays where sign-in returned them.
  }
}

// Reads and clears in one step, so a marker is only ever honoured on the first
// load after sign-in.
export function takeSignInMarker(
  storage: RolesCacheStorage | null,
  now: number,
): boolean {
  try {
    const raw = storage?.getItem(SIGN_IN_MARKER_KEY) ?? null;
    storage?.removeItem(SIGN_IN_MARKER_KEY);
    const at = Number(raw);
    return (
      raw !== null &&
      Number.isFinite(at) &&
      now - at >= 0 &&
      now - at <= SIGN_IN_MARKER_TTL_MS
    );
  } catch {
    return false;
  }
}

export function cameFromSignInUrl(search: string): boolean {
  return new URLSearchParams(search).get('from') === 'signin';
}

export interface GuestLandingInput {
  readonly arrivedFromSignIn: boolean;
  // True only when /api/me answered as signed in; a failed check never moves
  // anyone.
  readonly serverAnswered: boolean;
  readonly roles: readonly string[];
  readonly pathname: string;
}

// The path to replace the location with, or null to stay. Never from the home
// page itself, so no loop.
export function guestLandingTarget(input: GuestLandingInput): string | null {
  const send =
    input.arrivedFromSignIn &&
    input.serverAnswered &&
    isGuest(input.roles) &&
    input.pathname !== HOME_PATH;
  return send ? HOME_PATH : null;
}
