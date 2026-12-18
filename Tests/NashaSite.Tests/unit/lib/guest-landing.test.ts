/*
 * Module Name
 *
 *      guest-landing.test.ts
 *
 * Abstract
 *
 *      Tests: guestLandingTarget; the sign-in marker.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  cameFromSignInUrl,
  guestLandingTarget,
  markSignIn,
  SIGN_IN_ARRIVAL_PATH,
  SIGN_IN_MARKER_KEY,
  SIGN_IN_MARKER_TTL_MS,
  takeSignInMarker,
  type GuestLandingInput,
} from '@site/lib/guest-landing';
import type { RolesCacheStorage } from '@site/lib/roles-cache';
import { SIGN_IN_PATH } from '@site/pages/account/_account';

const NOW = 1_800_000_000_000;

function memory(): RolesCacheStorage & { map: Map<string, string> } {
  const map = new Map<string, string>();
  return {
    map,
    getItem: (key) => map.get(key) ?? null,
    setItem: (key, value) => {
      map.set(key, value);
    },
    removeItem: (key) => {
      map.delete(key);
    },
  };
}

const base: GuestLandingInput = {
  arrivedFromSignIn: true,
  serverAnswered: true,
  roles: ['guest'],
  pathname: '/account/',
};

describe('guestLandingTarget', () => {
  it('sends a Guest arriving from sign-in home', () => {
    expect(guestLandingTarget(base)).toBe('/');
  });

  it('treats no roles at all as a Guest', () => {
    expect(guestLandingTarget({ ...base, roles: [] })).toBe('/');
  });

  it('stays when the Guest opened the page themselves', () => {
    expect(
      guestLandingTarget({ ...base, arrivedFromSignIn: false }),
    ).toBeNull();
  });

  it.each([
    [['owner']],
    [['editor']],
    [['crew']],
    [['lookout']],
    [['owner', 'crew']],
  ])('leaves %j alone', (roles) => {
    expect(guestLandingTarget({ ...base, roles })).toBeNull();
  });

  it('never moves anyone on an unconfirmed answer', () => {
    expect(guestLandingTarget({ ...base, serverAnswered: false })).toBeNull();
  });

  it('never redirects from the home page itself', () => {
    expect(guestLandingTarget({ ...base, pathname: '/' })).toBeNull();
  });
});

describe('the sign-in marker', () => {
  it('is honoured once and then cleared', () => {
    const storage = memory();
    markSignIn(storage, NOW);

    expect(takeSignInMarker(storage, NOW + 5000)).toBe(true);
    expect(storage.map.has(SIGN_IN_MARKER_KEY)).toBe(false);
    expect(takeSignInMarker(storage, NOW + 6000)).toBe(false);
  });

  it('is cleared even when it has expired, and is ignored', () => {
    const storage = memory();
    markSignIn(storage, NOW);

    expect(takeSignInMarker(storage, NOW + SIGN_IN_MARKER_TTL_MS + 1)).toBe(
      false,
    );
    expect(storage.map.size).toBe(0);
  });

  it.each(['', 'soon', 'NaN'])('ignores a corrupt marker %j', (value) => {
    const storage = memory();
    storage.setItem(SIGN_IN_MARKER_KEY, value);

    expect(takeSignInMarker(storage, NOW)).toBe(false);
    expect(storage.map.size).toBe(0);
  });

  it('ignores a marker from the future', () => {
    const storage = memory();
    markSignIn(storage, NOW + 60_000);

    expect(takeSignInMarker(storage, NOW)).toBe(false);
  });

  it('is false with no storage and when storage throws', () => {
    const denied = () => {
      throw new Error('denied');
    };
    const broken: RolesCacheStorage = {
      getItem: denied,
      setItem: denied,
      removeItem: denied,
    };

    expect(takeSignInMarker(null, NOW)).toBe(false);
    expect(takeSignInMarker(broken, NOW)).toBe(false);
    expect(() => {
      markSignIn(broken, NOW);
      markSignIn(null, NOW);
    }).not.toThrow();
  });
});

describe('the arrival URL', () => {
  it('is recognised by from=signin only', () => {
    expect(cameFromSignInUrl('?from=signin')).toBe(true);
    expect(cameFromSignInUrl('?x=1&from=signin')).toBe(true);
    expect(cameFromSignInUrl('')).toBe(false);
    expect(cameFromSignInUrl('?from=menu')).toBe(false);
  });

  it('is what the account page sign-in link returns to', () => {
    const encoded = encodeURIComponent(SIGN_IN_ARRIVAL_PATH).replace(
      /%2F/g,
      '/',
    );
    expect(SIGN_IN_PATH).toBe(
      `/.auth/login/entra?post_login_redirect_uri=${encoded}`,
    );
  });
});
