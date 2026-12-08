// Browser-side helpers the islands share: the API client, sign-in after a 401, and drafts kept
// across a sign-in. Nothing here navigates away from a form (decision #34: sign-in is a full redirect).
import { api, NASHA_VESSEL } from '../../api/client';
import { parseAuthMe, AUTH_ME_PATH, fetchJson } from '../../pages/account/_account';
import { signInHref } from '../../lib/site-tabs';
import { describeFailure, type FailureView, type FieldSpec } from './forms';
import { createLogbookApi, type ApiFailure, type LogbookApi } from './logbook-api';

export function logbookApi(): LogbookApi {
  return createLogbookApi(api, NASHA_VESSEL);
}

export function hereHref(): string {
  return `${window.location.pathname}${window.location.search}`;
}

export function hereSignInHref(): string {
  return signInHref(hereHref());
}

const REDIRECT_KEY = 'nasha-logbook-sign-in-redirect';
// One automatic trip to sign-in per this long; after that the page shows a Sign in link instead.
export const SIGN_IN_REDIRECT_WINDOW_MS = 5 * 60 * 1000;

// Redirect only when signed out for certain, and not again soon after the last time: if the API keeps
// refusing a fresh sign-in, a redirect would loop.
export function mayRedirectToSignIn(
  signedOut: boolean,
  lastRedirect: string | null,
  now: number,
): boolean {
  if (!signedOut) {
    return false;
  }
  const last = lastRedirect === null ? Number.NaN : Number(lastRedirect);
  return Number.isNaN(last) || now - last > SIGN_IN_REDIRECT_WINDOW_MS || last > now;
}

async function signedOut(): Promise<boolean> {
  const fetchFn = (input: string, init?: RequestInit) => fetch(input, init);
  return parseAuthMe(await fetchJson(fetchFn, AUTH_ME_PATH)) === null;
}

// A page or list that couldn't load. On a 401 it may send the person to sign in, once.
export async function readFailure(failure: ApiFailure): Promise<FailureView> {
  const view = describeFailure(failure, { operation: 'read' });
  if (failure.kind === 'unauthorized') {
    const now = Date.now();
    if (mayRedirectToSignIn(await signedOut(), sessionStorage.getItem(REDIRECT_KEY), now)) {
      sessionStorage.setItem(REDIRECT_KEY, String(now));
      window.location.assign(hereSignInHref());
    }
  }
  return view;
}

// A page that loaded fine: the next ended session may redirect again.
export function signInWorked(): void {
  sessionStorage.removeItem(REDIRECT_KEY);
}

// A save or delete that was refused. Never navigates: on a 401 the draft is kept for after sign-in.
export function writeFailure(
  failure: ApiFailure,
  fields: readonly FieldSpec[] = [],
  draft?: { key: string; value: unknown },
): FailureView {
  if (failure.kind === 'unauthorized' && draft !== undefined) {
    saveDraft(draft.key, draft.value);
  }
  return describeFailure(failure, { operation: 'write', fields });
}

const DRAFT_PREFIX = 'nasha-logbook-draft:';

export function saveDraft(key: string, value: unknown): void {
  sessionStorage.setItem(DRAFT_PREFIX + key, JSON.stringify(value));
}

// The draft kept by a refused save, if any; it stays until the save works or is cancelled.
export function loadDraft(key: string): unknown {
  const raw = sessionStorage.getItem(DRAFT_PREFIX + key);
  if (raw === null) {
    return undefined;
  }
  try {
    return JSON.parse(raw) as unknown;
  } catch {
    sessionStorage.removeItem(DRAFT_PREFIX + key);
    return undefined;
  }
}

export function clearDraft(key: string): void {
  sessionStorage.removeItem(DRAFT_PREFIX + key);
}
