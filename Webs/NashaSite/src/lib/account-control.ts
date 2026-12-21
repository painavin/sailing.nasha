/*
 * Module Name
 *
 *      account-control.ts
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/people/people.md section 3
 *      docs/architecture/site/site-design.md section 7.3
 *
 * Abstract
 *
 *      The header's account control: who is signed in, and the disclosure
 *      menu's rules. Kept out of the React island so Vitest can test it without
 *      a browser.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Nothing here is ever built into a page.
import {
  API_ME_PATH,
  AUTH_ME_PATH,
  displayName,
  fetchJson,
  parseApiMe,
  parseAuthMe,
  siteRoles,
  type ClientPrincipal,
  type FetchLike,
} from '../pages/account/_account';
import { guestLandingTarget } from './guest-landing';
import {
  clearRolesCache,
  readRolesCache,
  rolesDiffer,
  writeRolesCache,
  type RolesCacheStorage,
} from './roles-cache';

export interface SignedInAccount {
  readonly name: string;
  readonly initial: string;
  readonly roleLabel: string;
  // What the tabs and role-gated boxes are shown for; cosmetic only.
  readonly roles: readonly string[];
}

export type AccountState =
  | { readonly kind: 'checking' }
  | { readonly kind: 'signedOut' }
  | ({ readonly kind: 'signedIn' } & SignedInAccount);

// Highest first: the menu names one role, the one that decides the most.
const ROLE_ORDER: readonly (readonly [string, string])[] = [
  ['owner', 'Owner'],
  ['editor', 'Editor'],
  ['lookout', 'Lookout'],
  ['crew', 'Crew'],
  ['guest', 'Guest'],
];

export function roleLabel(roles: readonly string[]): string {
  return ROLE_ORDER.find(([role]) => roles.includes(role))?.[1] ?? 'Guest';
}

// The person's name, never their object id, which means nothing to them.
function headerName(principal: ClientPrincipal): string {
  const name = displayName(principal).trim();
  return name === '' || name === principal.userDetails ? 'Account' : name;
}

// A whole user-perceived character, so an accented or emoji first letter isn't
// cut in half.
function firstCharacter(text: string): string {
  const [first] = new Intl.Segmenter('en', { granularity: 'grapheme' }).segment(
    text,
  );
  return first?.segment ?? '?';
}

// /api/me is what the server checks, so its roles win; /.auth/me's are the
// fallback if it's down.
export function accountFrom(authMe: unknown, apiMe: unknown): AccountState {
  const principal = parseAuthMe(authMe);
  if (principal === null) {
    return { kind: 'signedOut' };
  }
  const api = parseApiMe(apiMe);
  const roles = api?.signedIn ? api.roles : siteRoles(principal);
  const name = headerName(principal);
  return {
    kind: 'signedIn',
    name,
    initial: firstCharacter(name).toLocaleUpperCase('en-US'),
    roleLabel: roleLabel(roles),
    roles,
  };
}

// The one place this limit is stated (site-design §7.3): a hung call reads as
// failed, so the header falls back to the /.auth/me roles (or signed out)
// instead of waiting forever.
export const ACCOUNT_FETCH_TIMEOUT_MS = 10_000;

// Races the call against a timer as well as aborting it, so a fetch that
// ignores its signal still ends.
async function timedFetchJson(
  fetchFn: FetchLike,
  path: string,
): Promise<unknown> {
  const controller = new AbortController();
  let timer: ReturnType<typeof setTimeout> | undefined;
  const timeout = new Promise<null>((resolve) => {
    timer = setTimeout(() => {
      controller.abort();
      resolve(null);
    }, ACCOUNT_FETCH_TIMEOUT_MS);
  });
  try {
    return await Promise.race([
      fetchJson(fetchFn, path, controller.signal),
      timeout,
    ]);
  } finally {
    clearTimeout(timer);
  }
}

// The menu's polite note for a Guest; text only.
export const GUEST_MENU_NOTE = 'Guest: private areas need a role from Navin.';

// What the header chip draws, kept so the next page can draw it before the
// checks answer.
function whoOf(
  state: AccountState,
): { name: string; initial: string } | undefined {
  return state.kind === 'signedIn'
    ? { name: state.name, initial: state.initial }
    : undefined;
}

export function rolesOf(state: AccountState): readonly string[] {
  return state.kind === 'signedIn' ? state.roles : [];
}

export interface AccountCheck {
  readonly fetchFn: FetchLike;
  readonly storage: RolesCacheStorage | null;
  readonly now: () => number;
  // Draws the role-gated tabs for these roles (cosmetic only; the server
  // enforces access, security section 1).
  readonly showTabs: (roles: readonly string[]) => void;
  // The menu: called as soon as /.auth/me answers, and again when /api/me
  // answers with different roles.
  readonly showAccount: (account: AccountState) => void;
  readonly cancelled: () => boolean;
  // Set when this page load is the return from sign-in; a Guest is then sent
  // home.
  readonly arrival?: {
    readonly fromSignIn: boolean;
    readonly pathname: string;
    readonly redirect: (path: string) => void;
  };
}

// Tabs come from /.auth/me as soon as it answers (Static Web Apps serves it, no
// cold Function); /api/me then wins if it disagrees, because it is what the
// server checks. Signed out clears the cache.
export async function checkAccount(check: AccountCheck): Promise<void> {
  // A fresh cache means someone was signed in a moment ago, so start both calls
  // together.
  const apiEarly =
    readRolesCache(check.storage, check.now()) === null
      ? null
      : timedFetchJson(check.fetchFn, API_ME_PATH);
  const authMe = await timedFetchJson(check.fetchFn, AUTH_ME_PATH);
  if (check.cancelled()) {
    return;
  }
  const fromAuth = accountFrom(authMe, null);
  if (fromAuth.kind === 'signedOut') {
    clearRolesCache(check.storage);
    check.showTabs([]);
    check.showAccount(fromAuth);
    return;
  }
  const provisional = rolesOf(fromAuth);
  check.showTabs(provisional);
  writeRolesCache(check.storage, provisional, check.now(), whoOf(fromAuth));
  // Signed in is known now, so say so; /api/me (possibly a cold start) only
  // refines the roles.
  check.showAccount(fromAuth);

  const apiMe = await (apiEarly ?? timedFetchJson(check.fetchFn, API_ME_PATH));
  if (check.cancelled()) {
    return;
  }
  const account = accountFrom(authMe, apiMe);
  const final = rolesOf(account);
  if (rolesDiffer(provisional, final)) {
    check.showTabs(final);
  }
  writeRolesCache(check.storage, final, check.now(), whoOf(account));
  const landing =
    check.arrival === undefined
      ? null
      : guestLandingTarget({
          arrivedFromSignIn: check.arrival.fromSignIn,
          serverAnswered: parseApiMe(apiMe)?.signedIn === true,
          roles: final,
          pathname: check.arrival.pathname,
        });
  if (landing !== null) {
    check.arrival?.redirect(landing);
    return;
  }
  if (rolesDiffer(provisional, final)) {
    check.showAccount(account);
  }
}

// Disclosure menu (not an ARIA menu: its items are ordinary links).
export interface MenuState {
  readonly open: boolean;
  // Where focus goes after this change; null leaves it alone.
  readonly focus: 'first-item' | 'button' | null;
}

export type MenuEvent =
  | { readonly type: 'toggle' }
  | { readonly type: 'escape' }
  | { readonly type: 'focus-left' }
  | { readonly type: 'click-outside' };

export const MENU_CLOSED: MenuState = { open: false, focus: null };

export function menuReducer(state: MenuState, event: MenuEvent): MenuState {
  switch (event.type) {
    case 'toggle':
      return state.open
        ? { open: false, focus: 'button' }
        : { open: true, focus: 'first-item' };
    case 'escape':
      return state.open ? { open: false, focus: 'button' } : state;
    case 'focus-left':
    case 'click-outside':
      // Focus has already gone somewhere the person chose, so don't pull it
      // back.
      return state.open ? MENU_CLOSED : state;
  }
}
