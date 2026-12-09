import { describe, expect, it } from 'vitest';
import {
  API_ME_PATH,
  describeRoles,
  displayName,
  fetchJson,
  GUEST_MESSAGE,
  isGuest,
  parseApiMe,
  parseAuthMe,
  siteRoles,
  type FetchLike,
} from './_account';

const signedIn = {
  clientPrincipal: {
    identityProvider: 'entra',
    userId: 'd41d8cd98f00b204e9800998ecf8427e',
    userDetails: '00000000-0000-4000-8000-00000000d001',
    userRoles: ['anonymous', 'authenticated', 'owner'],
    claims: [
      { typ: 'oid', val: '00000000-0000-4000-8000-00000000d001' },
      { typ: 'name', val: 'Dev Owner' },
      { typ: 'email', val: 'owner@dev.invalid' },
    ],
  },
};

describe('parseAuthMe', () => {
  it('reads a signed-in principal', () => {
    const principal = parseAuthMe(signedIn);

    expect(principal?.identityProvider).toBe('entra');
    expect(principal?.claims).toHaveLength(3);
  });

  it.each([null, {}, { clientPrincipal: null }, { clientPrincipal: 'x' }, 'text', []])(
    'reads %j as signed out',
    (body) => {
      expect(parseAuthMe(body)).toBeNull();
    },
  );

  it('refuses a principal of the wrong shape', () => {
    const wrong = { clientPrincipal: { ...signedIn.clientPrincipal, userRoles: 'owner' } };

    expect(parseAuthMe(wrong)).toBeNull();
  });

  it('drops malformed claims and tolerates none', () => {
    const odd = { clientPrincipal: { ...signedIn.clientPrincipal, claims: [{ typ: 'name' }, 5] } };
    const none = { clientPrincipal: { ...signedIn.clientPrincipal, claims: undefined } };

    expect(parseAuthMe(odd)?.claims).toEqual([]);
    expect(parseAuthMe(none)?.claims).toEqual([]);
  });
});

describe('displayName', () => {
  it('prefers the name, then the email, then the id', () => {
    const principal = parseAuthMe(signedIn);
    if (principal === null) {
      throw new Error('expected a principal');
    }

    expect(displayName(principal)).toBe('Dev Owner');
    expect(displayName({ ...principal, claims: principal.claims.slice(2) })).toBe(
      'owner@dev.invalid',
    );
    expect(displayName({ ...principal, claims: [] })).toBe('00000000-0000-4000-8000-00000000d001');
  });
});

describe('roles', () => {
  it('leaves out the built-in roles', () => {
    const principal = parseAuthMe(signedIn);

    expect(principal && siteRoles(principal)).toEqual(['owner']);
  });

  it('describes roles for people', () => {
    expect(describeRoles([])).toBe('none');
    expect(describeRoles(['crew', 'lookout', 'owner'])).toBe('Crew, Lookout, Owner');
    expect(describeRoles(['guest'])).toBe('Guest');
    expect(describeRoles(['unknown'])).toBe('unknown');
  });

  it('tells a guest from a person with a role', () => {
    expect(isGuest(['guest'])).toBe(true);
    expect(isGuest([])).toBe(true);
    expect(isGuest(['crew'])).toBe(false);
    expect(isGuest(['guest', 'crew'])).toBe(false);
  });

  it('thanks the guest and says what to do next', () => {
    expect(GUEST_MESSAGE).toBe(
      "Thanks for signing up. You don't have access yet; Navin will give you a role. You can sign out below.",
    );
  });
});

describe('parseApiMe', () => {
  it('reads the API answer, including the account id', () => {
    const id = '6f1c1d1e-0000-4000-8000-000000000001';
    expect(parseApiMe({ signedIn: true, id, roles: ['crew'] })).toEqual({
      signedIn: true,
      id,
      roles: ['crew'],
    });
  });

  it('treats a missing or null id as none', () => {
    expect(parseApiMe({ signedIn: false, roles: [] })).toEqual({
      signedIn: false,
      id: null,
      roles: [],
    });
    expect(parseApiMe({ signedIn: false, id: null, roles: [] })?.id).toBeNull();
  });

  it.each([
    null,
    {},
    { signedIn: 'yes', roles: [] },
    { signedIn: true, roles: [1] },
    { signedIn: true },
    { signedIn: true, id: 5, roles: [] },
  ])('refuses %j', (body) => {
    expect(parseApiMe(body)).toBeNull();
  });
});

describe('fetchJson', () => {
  it('returns the body of a good response', async () => {
    let requested = '';
    const fetchFn: FetchLike = (input) => {
      requested = input;
      return Promise.resolve(new Response(JSON.stringify({ roles: [] })));
    };

    expect(await fetchJson(fetchFn, API_ME_PATH)).toEqual({ roles: [] });
    expect(requested).toBe(API_ME_PATH);
  });

  it('returns null for errors, bad JSON and network failures', async () => {
    expect(
      await fetchJson(() => Promise.resolve(new Response('{}', { status: 500 })), API_ME_PATH),
    ).toBeNull();
    expect(await fetchJson(() => Promise.resolve(new Response('<html>')), API_ME_PATH)).toBeNull();
    expect(await fetchJson(() => Promise.reject(new TypeError('offline')), API_ME_PATH)).toBeNull();
  });
});
