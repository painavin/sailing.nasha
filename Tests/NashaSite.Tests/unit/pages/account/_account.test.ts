/*
 * Module Name
 *
 *      _account.test.ts
 *
 * Abstract
 *
 *      Tests: parseAuthMe; displayName.
 *
 * Author
 *
 *      Navin Pai
 *
 */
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
  pickEmail,
  siteRoles,
  type ClientPrincipal,
  type FetchLike,
} from '@site/pages/account/_account';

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

  it.each([
    null,
    {},
    { clientPrincipal: null },
    { clientPrincipal: 'x' },
    'text',
    [],
  ])('reads %j as signed out', (body) => {
    expect(parseAuthMe(body)).toBeNull();
  });

  it('refuses a principal of the wrong shape', () => {
    const wrong = {
      clientPrincipal: { ...signedIn.clientPrincipal, userRoles: 'owner' },
    };

    expect(parseAuthMe(wrong)).toBeNull();
  });

  it('drops malformed claims and tolerates none', () => {
    const odd = {
      clientPrincipal: {
        ...signedIn.clientPrincipal,
        claims: [{ typ: 'name' }, 5],
      },
    };
    const none = {
      clientPrincipal: { ...signedIn.clientPrincipal, claims: undefined },
    };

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
    expect(
      displayName({ ...principal, claims: principal.claims.slice(2) }),
    ).toBe('owner@dev.invalid');
    expect(displayName({ ...principal, claims: [] })).toBe(
      '00000000-0000-4000-8000-00000000d001',
    );
  });
});

describe('pickEmail', () => {
  const GUID_NAME = '00000000-0000-4000-8000-00000000d001';
  function principal(
    userDetails: string,
    claims: { typ: string; val: string }[],
  ): ClientPrincipal {
    return { identityProvider: 'entra', userDetails, userRoles: [], claims };
  }

  it('prefers the email claim', () => {
    const found = pickEmail(
      principal('other@example.com', [
        { typ: 'email', val: 'owner@example.com' },
      ]),
    );

    expect(found).toBe('owner@example.com');
  });

  it('reads an emails claim sent as a JSON array', () => {
    expect(
      pickEmail(
        principal(GUID_NAME, [{ typ: 'emails', val: '["a@example.com"]' }]),
      ),
    ).toBe('a@example.com');
  });

  it('reads the long-form email claim', () => {
    const typ =
      'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress';

    expect(
      pickEmail(principal(GUID_NAME, [{ typ, val: 'long@example.com' }])),
    ).toBe('long@example.com');
  });

  it('uses userDetails when it is an address', () => {
    expect(pickEmail(principal('me@example.com', []))).toBe('me@example.com');
  });

  it('never shows a GUID sign-in name at the tenant domain', () => {
    expect(
      pickEmail(principal(`${GUID_NAME}@nashatenant.onmicrosoft.com`, [])),
    ).toBeNull();
    expect(
      pickEmail(principal(`${GUID_NAME}@NASHATENANT.ONMICROSOFT.COM`, [])),
    ).toBeNull();
  });

  it('finds nothing in a bare GUID or no data', () => {
    expect(pickEmail(principal(GUID_NAME, []))).toBeNull();
    expect(pickEmail(principal('', [{ typ: 'email', val: '  ' }]))).toBeNull();
    expect(
      pickEmail(principal(GUID_NAME, [{ typ: 'emails', val: '[' }])),
    ).toBeNull();
  });

  it('trims whitespace and keeps the case it was given', () => {
    expect(
      pickEmail(
        principal(GUID_NAME, [{ typ: 'email', val: '  Navin@Example.COM \n' }]),
      ),
    ).toBe('Navin@Example.COM');
  });

  it('refuses a value that carries markup or is not an address', () => {
    expect(
      pickEmail(
        principal(GUID_NAME, [{ typ: 'email', val: '<b>x</b>@example.com' }]),
      ),
    ).toBeNull();
    expect(
      pickEmail(
        principal(GUID_NAME, [{ typ: 'email', val: 'a b@example.com' }]),
      ),
    ).toBeNull();
    expect(
      pickEmail(principal('Dev Owner', [{ typ: 'email', val: 'nope' }])),
    ).toBeNull();
  });
});

describe('roles', () => {
  it('leaves out the built-in roles', () => {
    const principal = parseAuthMe(signedIn);

    expect(principal && siteRoles(principal)).toEqual(['owner']);
  });

  it('describes roles for people', () => {
    expect(describeRoles([])).toBe('none');
    expect(describeRoles(['crew', 'lookout', 'owner'])).toBe(
      'Crew, Lookout, Owner',
    );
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
      await fetchJson(
        () => Promise.resolve(new Response('{}', { status: 500 })),
        API_ME_PATH,
      ),
    ).toBeNull();
    expect(
      await fetchJson(
        () => Promise.resolve(new Response('<html>')),
        API_ME_PATH,
      ),
    ).toBeNull();
    expect(
      await fetchJson(
        () => Promise.reject(new TypeError('offline')),
        API_ME_PATH,
      ),
    ).toBeNull();
  });
});
