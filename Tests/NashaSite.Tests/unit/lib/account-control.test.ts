/*
 * Module Name
 *
 *      account-control.test.ts
 *
 * Abstract
 *
 *      Tests: accountFrom; roleLabel.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  ACCOUNT_FETCH_TIMEOUT_MS,
  accountFrom,
  checkAccount,
  MENU_CLOSED,
  menuReducer,
  roleLabel,
  rolesOf,
  type MenuEvent,
  type MenuState,
} from '@site/lib/account-control';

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

const NOW = 1_800_000_000_000;
const crewAuthMe = authMe(['crew'], [{ typ: 'name', val: 'Alex Sample' }]);
const ownerAuthMe = authMe(['owner'], [{ typ: 'name', val: 'Dev Owner' }]);

describe('accountFrom', () => {
  it.each([null, {}, { clientPrincipal: null }, 'text'])(
    'reads %j as signed out',
    (body) => {
      expect(accountFrom(body, null)).toEqual({ kind: 'signedOut' });
    },
  );

  it('ignores /api/me when /.auth/me says signed out', () => {
    const state = accountFrom(
      { clientPrincipal: null },
      { signedIn: true, id: 'x', roles: ['owner'] },
    );

    expect(state.kind).toBe('signedOut');
    expect(rolesOf(state)).toEqual([]);
  });

  it('reads crew: their name, initial and role, and no Admin role', () => {
    const state = accountFrom(crewAuthMe, {
      signedIn: true,
      id: 'c001',
      roles: ['crew'],
    });

    expect(state).toEqual({
      kind: 'signedIn',
      name: 'Alex Sample',
      initial: 'A',
      roleLabel: 'Crew',
      roles: ['crew'],
    });
  });

  it('reads the owner', () => {
    const state = accountFrom(ownerAuthMe, {
      signedIn: true,
      id: 'd001',
      roles: ['owner'],
    });

    expect(state.kind === 'signedIn' && state.roleLabel).toBe('Owner');
    expect(rolesOf(state)).toEqual(['owner']);
  });

  it('trusts the roles the server checks over the ones from sign-in', () => {
    const state = accountFrom(ownerAuthMe, {
      signedIn: true,
      id: 'd001',
      roles: ['crew'],
    });

    expect(rolesOf(state)).toEqual(['crew']);
  });

  it('falls back to the sign-in roles, without the built-in ones, if /api/me is down', () => {
    expect(rolesOf(accountFrom(ownerAuthMe, null))).toEqual(['owner']);
    expect(rolesOf(accountFrom(ownerAuthMe, { error: 'offline' }))).toEqual([
      'owner',
    ]);
  });

  it('never shows the object id as a name', () => {
    const state = accountFrom(authMe(['crew'], []), null);

    expect(state.kind === 'signedIn' && state.name).toBe('Account');
  });

  it('uses the email when there is no name', () => {
    const state = accountFrom(
      authMe([], [{ typ: 'email', val: 'sam@example.invalid' }]),
      null,
    );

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
    [['crew', 'lookout'], 'Lookout'],
    [['editor'], 'Editor'],
    [['crew'], 'Crew'],
    [['lookout'], 'Lookout'],
    [['guest'], 'Guest'],
    [[], 'Guest'],
    [['unknown'], 'Guest'],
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
    expect(run({ type: 'toggle' }, { type: 'toggle' })).toEqual({
      open: false,
      focus: 'button',
    });
  });

  it('closes on Esc, with focus back on the button', () => {
    expect(menuReducer(open, { type: 'escape' })).toEqual({
      open: false,
      focus: 'button',
    });
  });

  it('leaves Esc alone while closed, so it does not steal focus', () => {
    expect(menuReducer(MENU_CLOSED, { type: 'escape' })).toBe(MENU_CLOSED);
  });

  it.each(['focus-left', 'click-outside'] as const)(
    'closes on %s without moving focus',
    (type) => {
      expect(menuReducer(open, { type })).toEqual({ open: false, focus: null });
      expect(menuReducer(MENU_CLOSED, { type })).toBe(MENU_CLOSED);
    },
  );
});

describe('checkAccount', () => {
  const apiOwner = { signedIn: true, id: 'x', roles: ['owner'] };
  const apiCrew = { signedIn: true, id: 'x', roles: ['crew'] };

  // A fetch whose answers the test releases by hand, so it can say what is on
  // screen in between.
  function setup(
    options: {
      stored?: string;
      cancelAfterAuth?: boolean;
      arrival?: { fromSignIn: boolean; pathname: string };
    } = {},
  ) {
    const pending = new Map<string, (body: unknown) => void>();
    const requested: string[] = [];
    const events: string[] = [];
    let stored = options.stored ?? null;
    let cancelled = false;
    const fetchFn = (path: string) => {
      requested.push(path);
      return new Promise<Response>((resolve) => {
        pending.set(path, (body) => {
          resolve(
            body === 'fail'
              ? new Response(null, { status: 503 })
              : new Response(JSON.stringify(body), { status: 200 }),
          );
        });
      });
    };
    const done = checkAccount({
      fetchFn,
      storage: {
        getItem: () => stored,
        setItem: (_key, value) => {
          stored = value;
        },
        removeItem: () => {
          stored = null;
        },
      },
      now: () => NOW,
      showTabs: (roles) => events.push(`tabs:${roles.join(',')}`),
      showAccount: (account) =>
        events.push(
          account.kind === 'signedIn'
            ? `account:signedIn:${account.roleLabel}`
            : `account:${account.kind}`,
        ),
      cancelled: () => cancelled,
      ...(options.arrival && {
        arrival: {
          ...options.arrival,
          redirect: (path: string) => {
            events.push(`redirect:${path}`);
          },
        },
      }),
    });
    const answer = async (path: string, body: unknown) => {
      // Let the request be issued before answering it.
      await Promise.resolve();
      pending.get(path)?.(body);
      await new Promise((resolve) => setTimeout(resolve, 0));
    };
    return {
      answer,
      // Answers without real timers, for tests that drive fake ones.
      release: (path: string, body: unknown) => pending.get(path)?.(body),
      done,
      events,
      requested,
      stored: () => stored,
      cancel: () => {
        cancelled = true;
      },
    };
  }

  it('draws the tabs from /.auth/me before /api/me answers, then lets /api/me correct them', async () => {
    const run = setup();

    await run.answer('/.auth/me', ownerAuthMe);
    // The account button is shown from /.auth/me at once, before /api/me has
    // answered.
    expect(run.events).toEqual(['tabs:owner', 'account:signedIn:Owner']);
    expect(run.requested).toEqual(['/.auth/me', '/api/me']);

    await run.answer('/api/me', apiCrew);
    await run.done;

    expect(run.events).toEqual([
      'tabs:owner',
      'account:signedIn:Owner',
      'tabs:crew',
      'account:signedIn:Crew',
    ]);
    expect(JSON.parse(run.stored() ?? '')).toEqual({
      roles: ['crew'],
      at: NOW,
      who: { name: 'Dev Owner', initial: 'D' },
    });
  });

  it('does not redraw the tabs when /api/me agrees', async () => {
    const run = setup();

    await run.answer('/.auth/me', ownerAuthMe);
    await run.answer('/api/me', apiOwner);
    await run.done;

    expect(run.events).toEqual(['tabs:owner', 'account:signedIn:Owner']);
  });

  it('keeps the /.auth/me roles when /api/me fails', async () => {
    const run = setup();

    await run.answer('/.auth/me', crewAuthMe);
    await run.answer('/api/me', 'fail');
    await run.done;

    expect(run.events).toEqual(['tabs:crew', 'account:signedIn:Crew']);
    expect(JSON.parse(run.stored() ?? '{}')).toEqual({
      roles: ['crew'],
      at: NOW,
      who: { name: 'Alex Sample', initial: 'A' },
    });
  });

  it('on a signed-out answer clears the cache, hides the tabs and never calls /api/me', async () => {
    const run = setup({
      stored: JSON.stringify({ roles: ['owner'], at: NOW }),
    });

    await run.answer('/.auth/me', { clientPrincipal: null });
    await run.done;

    expect(run.events).toEqual(['tabs:', 'account:signedOut']);
    expect(run.stored()).toBeNull();
    // With a cache it asked early, but the answer is ignored.
    expect(run.requested).toEqual(['/api/me', '/.auth/me']);
  });

  it('asks /api/me only after /.auth/me when there is no cache, and never for a signed-out visitor', async () => {
    const run = setup();

    await run.answer('/.auth/me', { clientPrincipal: null });
    await run.done;

    expect(run.requested).toEqual(['/.auth/me']);
    expect(run.events).toEqual(['tabs:', 'account:signedOut']);
  });

  it('asks both together when the cache is fresh, and ignores an expired cache', async () => {
    const fresh = setup({
      stored: JSON.stringify({ roles: ['crew'], at: NOW - 1000 }),
    });
    expect(fresh.requested).toEqual(['/api/me', '/.auth/me']);
    await fresh.answer('/.auth/me', crewAuthMe);
    await fresh.answer('/api/me', apiCrew);
    await fresh.done;

    const stale = setup({
      stored: JSON.stringify({
        roles: ['crew'],
        at: NOW - 10 * 60 * 60 * 1000,
      }),
    });
    expect(stale.requested).toEqual(['/.auth/me']);
    await stale.answer('/.auth/me', { clientPrincipal: null });
    await stale.done;
  });

  describe('slow and hung /api/me', () => {
    afterEach(() => {
      vi.useRealTimers();
    });

    it('shows the account from /.auth/me while /api/me is still pending, then updates the roles', async () => {
      const run = setup();

      await run.answer('/.auth/me', ownerAuthMe);
      expect(run.events).toContain('account:signedIn:Owner');
      await run.answer('/api/me', apiCrew);
      await run.done;
      expect(run.events.at(-1)).toBe('account:signedIn:Crew');
    });

    it('falls back to the /.auth/me roles when /api/me hangs past the limit', async () => {
      vi.useFakeTimers();
      const run = setup();

      run.release('/.auth/me', crewAuthMe);
      await vi.advanceTimersByTimeAsync(0);
      await vi.advanceTimersByTimeAsync(ACCOUNT_FETCH_TIMEOUT_MS);
      await run.done;

      expect(run.events).toEqual(['tabs:crew', 'account:signedIn:Crew']);
      expect(JSON.parse(run.stored() ?? '{}')).toEqual({
        roles: ['crew'],
        at: NOW,
        who: { name: 'Alex Sample', initial: 'A' },
      });
    });

    it('treats a hung /.auth/me as signed out, not as checking forever', async () => {
      vi.useFakeTimers();
      const run = setup();

      await vi.advanceTimersByTimeAsync(ACCOUNT_FETCH_TIMEOUT_MS);
      await run.done;

      expect(run.events).toEqual(['tabs:', 'account:signedOut']);
      expect(run.requested).toEqual(['/.auth/me']);
    });

    it('does not redirect a Guest from the provisional roles while /api/me is pending', async () => {
      const run = setup({
        arrival: { fromSignIn: true, pathname: '/account/' },
      });

      await run.answer(
        '/.auth/me',
        authMe([], [{ typ: 'name', val: 'Gus Guest' }]),
      );

      expect(run.events).toEqual(['tabs:', 'account:signedIn:Guest']);
    });

    it('does not redirect a Guest when /api/me hangs, since the roles are unconfirmed', async () => {
      vi.useFakeTimers();
      const run = setup({
        arrival: { fromSignIn: true, pathname: '/account/' },
      });

      run.release('/.auth/me', authMe([], [{ typ: 'name', val: 'Gus Guest' }]));
      await vi.advanceTimersByTimeAsync(0);
      await vi.advanceTimersByTimeAsync(ACCOUNT_FETCH_TIMEOUT_MS);
      await run.done;

      expect(run.events).not.toContain('redirect:/');
    });
  });

  it('changes nothing once the page has gone away', async () => {
    const run = setup();

    run.cancel();
    await run.answer('/.auth/me', ownerAuthMe);
    await run.done;

    expect(run.events).toEqual([]);
    expect(run.stored()).toBeNull();
  });

  describe('the Guest landing', () => {
    const guestAuthMe = authMe([], [{ typ: 'name', val: 'Gus Guest' }]);
    const apiGuest = { signedIn: true, id: 'g', roles: ['guest'] };

    async function arrive(
      fromSignIn: boolean,
      pathname: string,
      auth: unknown,
      api: unknown,
    ) {
      const run = setup({ arrival: { fromSignIn, pathname } });
      await run.answer('/.auth/me', auth);
      await run.answer('/api/me', api);
      await run.done;
      return run.events;
    }

    it('sends a Guest who just signed in to the home page', async () => {
      expect(await arrive(true, '/account/', guestAuthMe, apiGuest)).toEqual([
        'tabs:',
        'account:signedIn:Guest',
        'tabs:guest',
        'redirect:/',
      ]);
    });

    it('also sends a Guest the server reports with no roles at all', async () => {
      const api = { signedIn: true, id: 'g', roles: [] };
      expect(await arrive(true, '/stats/', guestAuthMe, api)).toContain(
        'redirect:/',
      );
    });

    it('leaves a Guest who opened the account page from the menu alone', async () => {
      expect(await arrive(false, '/account/', guestAuthMe, apiGuest)).toEqual([
        'tabs:',
        'account:signedIn:Guest',
        'tabs:guest',
        'account:signedIn:Guest',
      ]);
    });

    it('does not redirect from the home page, so there is no loop', async () => {
      expect(await arrive(true, '/', guestAuthMe, apiGuest)).not.toContain(
        'redirect:/',
      );
    });

    it('leaves an Owner who just signed in where they are', async () => {
      const events = await arrive(true, '/account/', ownerAuthMe, apiOwner);
      expect(events).toEqual(['tabs:owner', 'account:signedIn:Owner']);
    });

    it('does not move anyone when /api/me fails, since the roles are then unconfirmed', async () => {
      expect(await arrive(true, '/account/', guestAuthMe, 'fail')).toEqual([
        'tabs:',
        'account:signedIn:Guest',
      ]);
    });

    it('does not redirect a visitor who turns out to be signed out', async () => {
      const run = setup({
        arrival: { fromSignIn: true, pathname: '/account/' },
      });
      await run.answer('/.auth/me', { clientPrincipal: null });
      await run.done;
      expect(run.events).toEqual(['tabs:', 'account:signedOut']);
    });
  });
});
