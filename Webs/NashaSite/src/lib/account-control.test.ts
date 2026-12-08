import { describe, expect, it } from 'vitest';
import {
  accountFrom,
  MENU_CLOSED,
  menuReducer,
  roleLabel,
  rolesOf,
  type MenuEvent,
  type MenuState,
} from './account-control';

function authMe(roles: string[], claims: { typ: string; val: string }[]) {
  return {
    clientPrincipal: {
      identityProvider: 'entra',
      userId: 'd41d8cd98f00b204e9800998ecf8427e',
      userDetails: '00000000-0000-4000-8000-00000000c001',
      userRoles: ['anonymous', 'authenticated', ...roles],
      claims,
    },
  };
}

const crewAuthMe = authMe(['crew'], [{ typ: 'name', val: 'Alex Sample' }]);
const ownerAuthMe = authMe(['owner'], [{ typ: 'name', val: 'Dev Owner' }]);

describe('accountFrom', () => {
  it.each([null, {}, { clientPrincipal: null }, 'text'])('reads %j as signed out', (body) => {
    expect(accountFrom(body, null)).toEqual({ kind: 'signedOut' });
  });

  it('ignores /api/me when /.auth/me says signed out', () => {
    const state = accountFrom(
      { clientPrincipal: null },
      { signedIn: true, id: 'x', roles: ['owner'] },
    );

    expect(state.kind).toBe('signedOut');
    expect(rolesOf(state)).toEqual([]);
  });

  it('reads crew: their name, initial and role, and no Admin role', () => {
    const state = accountFrom(crewAuthMe, { signedIn: true, id: 'c001', roles: ['crew'] });

    expect(state).toEqual({
      kind: 'signedIn',
      name: 'Alex Sample',
      initial: 'A',
      roleLabel: 'Crew',
      roles: ['crew'],
    });
  });

  it('reads the owner', () => {
    const state = accountFrom(ownerAuthMe, { signedIn: true, id: 'd001', roles: ['owner'] });

    expect(state.kind === 'signedIn' && state.roleLabel).toBe('Owner');
    expect(rolesOf(state)).toEqual(['owner']);
  });

  it('trusts the roles the server checks over the ones from sign-in', () => {
    const state = accountFrom(ownerAuthMe, { signedIn: true, id: 'd001', roles: ['crew'] });

    expect(rolesOf(state)).toEqual(['crew']);
  });

  it('falls back to the sign-in roles, without the built-in ones, if /api/me is down', () => {
    expect(rolesOf(accountFrom(ownerAuthMe, null))).toEqual(['owner']);
    expect(rolesOf(accountFrom(ownerAuthMe, { error: 'offline' }))).toEqual(['owner']);
  });

  it('never shows the object id as a name', () => {
    const state = accountFrom(authMe(['crew'], []), null);

    expect(state.kind === 'signedIn' && state.name).toBe('Account');
  });

  it('uses the email when there is no name', () => {
    const state = accountFrom(authMe([], [{ typ: 'email', val: 'sam@example.invalid' }]), null);

    expect(state.kind === 'signedIn' && [state.name, state.initial]).toEqual([
      'sam@example.invalid',
      'S',
    ]);
  });

  it('takes the whole first character of a name, not half of one', () => {
    const state = accountFrom(authMe([], [{ typ: 'name', val: '𝒜lex' }]), null);

    expect(state.kind === 'signedIn' && state.initial).toBe('𝒜');
  });
});

describe('roleLabel', () => {
  it.each([
    [['owner', 'crew'], 'Owner'],
    [['editor'], 'Editor'],
    [['crew'], 'Crew'],
    [['shorecontact'], 'Shore contact'],
    [[], 'No role yet'],
    [['unknown'], 'No role yet'],
  ])('labels %j as %s', (roles, label) => {
    expect(roleLabel(roles)).toBe(label);
  });
});

describe('menuReducer', () => {
  const open: MenuState = { open: true, focus: 'first-item' };

  function run(...events: MenuEvent[]): MenuState {
    return events.reduce(menuReducer, MENU_CLOSED);
  }

  it('starts closed', () => {
    expect(MENU_CLOSED).toEqual({ open: false, focus: null });
  });

  it('opens with focus on the first link', () => {
    expect(run({ type: 'toggle' })).toEqual(open);
  });

  it('closes on a second press, with focus back on the button', () => {
    expect(run({ type: 'toggle' }, { type: 'toggle' })).toEqual({ open: false, focus: 'button' });
  });

  it('closes on Esc, with focus back on the button', () => {
    expect(menuReducer(open, { type: 'escape' })).toEqual({ open: false, focus: 'button' });
  });

  it('leaves Esc alone while closed, so it does not steal focus', () => {
    expect(menuReducer(MENU_CLOSED, { type: 'escape' })).toBe(MENU_CLOSED);
  });

  it.each(['focus-left', 'click-outside'] as const)('closes on %s without moving focus', (type) => {
    expect(menuReducer(open, { type })).toEqual({ open: false, focus: null });
    expect(menuReducer(MENU_CLOSED, { type })).toBe(MENU_CLOSED);
  });
});
