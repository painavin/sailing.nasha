// The header's account control: who is signed in, and the disclosure menu's rules. Kept out of the
// React island so Vitest can test it without a browser. Nothing here is ever built into a page.
import {
  displayName,
  parseApiMe,
  parseAuthMe,
  siteRoles,
  type ClientPrincipal,
} from '../pages/account/_account';

export interface SignedInAccount {
  readonly name: string;
  readonly initial: string;
  readonly roleLabel: string;
  // What the tabs and role-gated boxes are shown for; cosmetic only (A5).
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
  ['crew', 'Crew'],
  ['shorecontact', 'Shore contact'],
];

export function roleLabel(roles: readonly string[]): string {
  return ROLE_ORDER.find(([role]) => roles.includes(role))?.[1] ?? 'No role yet';
}

// The person's name, never their object id, which means nothing to them.
function headerName(principal: ClientPrincipal): string {
  const name = displayName(principal).trim();
  return name === '' || name === principal.userDetails ? 'Account' : name;
}

// A whole user-perceived character, so an accented or emoji first letter isn't cut in half.
function firstCharacter(text: string): string {
  const [first] = new Intl.Segmenter('en', { granularity: 'grapheme' }).segment(text);
  return first?.segment ?? '?';
}

// /api/me is what the server checks, so its roles win; /.auth/me's are the fallback if it's down.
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

export function rolesOf(state: AccountState): readonly string[] {
  return state.kind === 'signedIn' ? state.roles : [];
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
      return state.open ? { open: false, focus: 'button' } : { open: true, focus: 'first-item' };
    case 'escape':
      return state.open ? { open: false, focus: 'button' } : state;
    case 'focus-left':
    case 'click-outside':
      // Focus has already gone somewhere the person chose, so don't pull it back.
      return state.open ? MENU_CLOSED : state;
  }
}
