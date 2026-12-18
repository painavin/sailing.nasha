/*
 * Module Name
 *
 *      session.ts
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 5
 *      docs/architecture/common/observability.md section 5
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      Browser-side helpers the islands share: the API client, sign-in after a
 *      401, and drafts kept across a sign-in. Nothing here navigates away from
 *      a form (people section 5: sign-in is a full redirect).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { createApiClient, NASHA_VESSEL } from '../../../api/client';
import { installApiReporting } from '../../../api/report';
import { createRequestScope } from '../../../api/resilient-fetch';
import {
  enableClientLog,
  installGlobalErrorReporting,
} from '../../../lib/client-log';
import {
  parseAuthMe,
  AUTH_ME_PATH,
  fetchJson,
} from '../../../pages/account/_account';
import { signInHref } from '../../../lib/site-tabs';
import { describeFailure, type FailureView, type FieldSpec } from './forms';
import { TABS_CHANGED_EVENT } from '../../../lib/site-tabs';
import {
  browserStorage,
  clearRolesCache,
  ROLES_CHECKED_ATTRIBUTE,
} from '../../../lib/roles-cache';
import {
  invalidateSnapshot,
  readSettingsCache,
  writeSettingsCache,
  writeSnapshot,
} from './logbook-cache';
import {
  createLogbookApi,
  type ApiFailure,
  type ApiResult,
  type LogbookApi,
  type Overview,
  type ProjectView,
  type Settings,
} from './logbook-api';

// Every change drops the remembered list, so coming back from an edit never
// shows the old rows. Its reads time out and retry once; abortReads cancels
// them when the page goes.
export function logbookApi(): LogbookApi {
  const scope = createRequestScope();
  const client = createApiClient(scope);
  startDiagnostics(client);
  return createLogbookApi(client, NASHA_VESSEL, {
    onWrite: () => {
      invalidateSnapshot(browserStorage());
    },
    abortReads: () => {
      scope.abortAll();
    },
  });
}

let diagnosticsStarted = false;

// From the first logbook call on, failures the server can't see are reported
// (client-log.ts).
function startDiagnostics(client: ReturnType<typeof createApiClient>): void {
  if (typeof window === 'undefined') {
    return;
  }
  installApiReporting(client);
  if (diagnosticsStarted) {
    return;
  }
  diagnosticsStarted = true;
  enableClientLog();
  installGlobalErrorReporting(window);
}

export type SessionState = 'signedIn' | 'signedOut' | 'unknown';

// For a page restored from the back/forward cache: is the person still signed
// in? A failed check is `unknown`, never "signed out", so being offline doesn't
// send anyone to sign in.
export async function sessionState(): Promise<SessionState> {
  try {
    const response = await fetch(AUTH_ME_PATH, {
      headers: { Accept: 'application/json' },
      credentials: 'same-origin',
    });
    if (!response.ok) {
      return 'unknown';
    }
    return parseAuthMe((await response.json()) as unknown) === null
      ? 'signedOut'
      : 'signedIn';
  } catch {
    return 'unknown';
  }
}

// Signed out: forget everything remembered for the last person and go to sign
// in, back to this page.
export function leaveSignedOutPage(): void {
  clearRolesCache(browserStorage());
  window.location.assign(hereSignInHref());
}

export function hereHref(): string {
  return `${window.location.pathname}${window.location.search}`;
}

export function hereSignInHref(): string {
  return signInHref(hereHref());
}

const REDIRECT_KEY = 'nasha-logbook-sign-in-redirect';
// One automatic trip to sign-in per this long; after that the page shows a Sign
// in link instead.
export const SIGN_IN_REDIRECT_WINDOW_MS = 5 * 60 * 1000;

// Redirect only when signed out for certain, and not again soon after the last
// time: if the API keeps refusing a fresh sign-in, a redirect would loop.
export function mayRedirectToSignIn(
  signedOut: boolean,
  lastRedirect: string | null,
  now: number,
): boolean {
  if (!signedOut) {
    return false;
  }
  const last = lastRedirect === null ? Number.NaN : Number(lastRedirect);
  return (
    Number.isNaN(last) || now - last > SIGN_IN_REDIRECT_WINDOW_MS || last > now
  );
}

async function signedOut(): Promise<boolean> {
  const fetchFn = (input: string, init?: RequestInit) => fetch(input, init);
  return parseAuthMe(await fetchJson(fetchFn, AUTH_ME_PATH)) === null;
}

// A page or list that couldn't load. On a 401 it may send the person to sign
// in, once.
export async function readFailure(failure: ApiFailure): Promise<FailureView> {
  const view = describeFailure(failure, { operation: 'read' });
  if (failure.kind === 'unauthorized') {
    const now = Date.now();
    if (
      mayRedirectToSignIn(
        await signedOut(),
        sessionStorage.getItem(REDIRECT_KEY),
        now,
      )
    ) {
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

// A save or delete that was refused. Never navigates: on a 401 the draft is
// kept for after sign-in.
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

// The draft kept by a refused save, if any; it stays until the save works or is
// cancelled.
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

// How long to wait for the header's check of the roles before fetching the
// settings instead.
const SETTINGS_CONFIRM_MS = 3000;

// The remembered roles are only a guess until the header has checked them
// against /.auth/me this page load, so a copy that could edit or show money is
// used (and new copies are made) only after that.
function rolesVerified(): boolean {
  return document.documentElement.hasAttribute(ROLES_CHECKED_ATTRIBUTE);
}

function afterRolesVerified(run: () => void): void {
  if (rolesVerified()) {
    run();
    return;
  }
  // The header stores the roles right after this event, so look once it has.
  document.addEventListener(
    TABS_CHANGED_EVENT,
    () => {
      window.setTimeout(run, 0);
    },
    { once: true },
  );
}

function whenRolesVerified(timeoutMs: number): Promise<boolean> {
  if (rolesVerified()) {
    return Promise.resolve(true);
  }
  return new Promise((resolve) => {
    const timer = window.setTimeout(() => {
      resolve(false);
    }, timeoutMs);
    afterRolesVerified(() => {
      window.clearTimeout(timer);
      resolve(true);
    });
  });
}

// Settings from this tab's last visit, to stand in for a request. They match
// the remembered roles, which are only a guess until the header has checked
// them; confirmSettings() waits for that before they are drawn.
export function cachedSettings(): Settings | null {
  return readSettingsCache(browserStorage(), Date.now());
}

// Whether remembered settings are still right: when they could edit or show
// money, once the header has checked the roles (it normally has by the time the
// list arrives), they must still match them. Otherwise (a role taken away
// since), the settings are fetched, and nothing wider than the role is drawn.
export async function confirmSettings(
  api: LogbookApi,
  used: Settings,
): Promise<ApiResult<Settings>> {
  if (used.canEdit || used.canSeeMoney) {
    if (!(await whenRolesVerified(SETTINGS_CONFIRM_MS))) {
      return api.settings();
    }
  }
  return cachedSettings() === null ? api.settings() : { ok: true, data: used };
}

export async function withConfirmedSettings(
  api: LogbookApi,
  used: Settings,
  overview: Overview,
): Promise<ApiResult<Overview>> {
  const settings = await confirmSettings(api, used);
  return settings.ok
    ? { ok: true, data: { ...overview, settings: settings.data } }
    : settings;
}

// Keeps a good answer for the next visit: the settings, and the list when
// `view` is given.
export function rememberAnswer(
  view: ProjectView | null,
  overview: Overview,
  withList = true,
): void {
  afterRolesVerified(() => {
    const storage = browserStorage();
    writeSettingsCache(storage, Date.now(), overview.settings);
    if (view !== null && withList) {
      writeSnapshot(storage, Date.now(), view, overview);
    }
  });
}

export function rememberSettings(settings: Settings): void {
  afterRolesVerified(() => {
    writeSettingsCache(browserStorage(), Date.now(), settings);
  });
}
