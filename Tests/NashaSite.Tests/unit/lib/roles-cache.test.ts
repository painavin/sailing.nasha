/*
 * Module Name
 *
 *      roles-cache.test.ts
 *
 * Abstract
 *
 *      Tests: parseRolesCache; the cache in storage.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  ACCOUNT_HINT_ATTRIBUTE,
  ACCOUNT_WHO_ATTRIBUTE,
  clearRolesCache,
  parseRolesCache,
  readRememberedWho,
  readRolesCache,
  ROLES_CACHE_KEY,
  ROLES_CACHE_TTL_MS,
  ROLES_CHECKED_ATTRIBUTE,
  rolesBootScript,
  rolesDiffer,
  writeRolesCache,
  type RolesCacheStorage,
} from '@site/lib/roles-cache';
import { HIDE_FOR_ATTRIBUTE, ROLES_ATTRIBUTE } from '@site/lib/site-tabs';

const NOW = 1_800_000_000_000;

function entry(roles: unknown, at: unknown, who?: unknown): string {
  return JSON.stringify(who === undefined ? { roles, at } : { roles, at, who });
}

function memoryStorage(
  initial?: string,
): RolesCacheStorage & { value: string | null } {
  const store = {
    value: initial ?? null,
    getItem: () => store.value,
    setItem: (_key: string, value: string) => {
      store.value = value;
    },
    removeItem: () => {
      store.value = null;
    },
  };
  return store;
}

describe('parseRolesCache', () => {
  it('returns the roles of a fresh entry', () => {
    expect(parseRolesCache(entry(['owner', 'crew'], NOW - 1000), NOW)).toEqual([
      'owner',
      'crew',
    ]);
  });

  it('accepts an entry with no roles (signed in, none yet)', () => {
    expect(parseRolesCache(entry([], NOW), NOW)).toEqual([]);
  });

  it('accepts an entry exactly as old as the lifetime, and refuses one a millisecond older', () => {
    expect(
      parseRolesCache(entry(['crew'], NOW - ROLES_CACHE_TTL_MS), NOW),
    ).toEqual(['crew']);
    expect(
      parseRolesCache(entry(['crew'], NOW - ROLES_CACHE_TTL_MS - 1), NOW),
    ).toBeNull();
  });

  it('refuses an entry dated well ahead of the clock, but allows a little skew', () => {
    expect(parseRolesCache(entry(['crew'], NOW + 30_000), NOW)).toEqual([
      'crew',
    ]);
    expect(parseRolesCache(entry(['crew'], NOW + 61_000), NOW)).toBeNull();
  });

  it.each([
    ['nothing stored', null],
    ['not JSON', '{oops'],
    ['a JSON string', '"owner"'],
    ['JSON null', 'null'],
    ['an array', '[]'],
    ['roles missing', JSON.stringify({ at: NOW })],
    ['roles not an array', entry('owner', NOW)],
    ['a role that is not a string', entry([1], NOW)],
    ['an unknown role', entry(['owner', 'root'], NOW)],
    ['a built-in role', entry(['authenticated'], NOW)],
    ['no time', JSON.stringify({ roles: ['owner'] })],
    ['a time that is a string', entry(['owner'], String(NOW))],
    ['a time that is null (NaN)', entry(['owner'], null)],
  ])('ignores %s', (_label, raw) => {
    expect(parseRolesCache(raw, NOW)).toBeNull();
  });
});

describe('the cache in storage', () => {
  it('writes only role names and a time', () => {
    const storage = memoryStorage();

    writeRolesCache(storage, ['owner'], NOW);

    expect(JSON.parse(storage.value ?? '')).toEqual({
      roles: ['owner'],
      at: NOW,
    });
    expect(readRolesCache(storage, NOW + 1000)).toEqual(['owner']);
  });

  it('drops roles it does not know, so it never stores what it would later refuse', () => {
    const storage = memoryStorage();

    writeRolesCache(storage, ['owner', 'authenticated', 'x'], NOW);

    expect(readRolesCache(storage, NOW)).toEqual(['owner']);
  });

  it('clears the entry', () => {
    const storage = memoryStorage(entry(['owner'], NOW));

    clearRolesCache(storage);

    expect(storage.value).toBeNull();
  });

  it('does nothing, and does not throw, with no storage or storage that throws', () => {
    const broken: RolesCacheStorage = {
      getItem: () => {
        throw new Error('denied');
      },
      setItem: () => {
        throw new Error('denied');
      },
      removeItem: () => {
        throw new Error('denied');
      },
    };

    expect(readRolesCache(null, NOW)).toBeNull();
    expect(readRolesCache(broken, NOW)).toBeNull();
    expect(() => {
      writeRolesCache(null, ['owner'], NOW);
      writeRolesCache(broken, ['owner'], NOW);
      clearRolesCache(null);
      clearRolesCache(broken);
    }).not.toThrow();
  });
});

describe('rolesDiffer', () => {
  it('is false for the same roles in any order', () => {
    expect(rolesDiffer(['owner', 'crew'], ['crew', 'owner'])).toBe(false);
    expect(rolesDiffer([], [])).toBe(false);
  });

  it.each([
    [['owner'], []],
    [[], ['crew']],
    [['owner'], ['crew']],
    [['owner', 'crew'], ['owner']],
  ])('is true for %j then %j', (shown, fresh) => {
    expect(rolesDiffer(shown, fresh)).toBe(true);
  });
});

interface FakeElement {
  attributes: Record<string, string>;
  hidden: boolean;
  getAttribute(name: string): string | null;
}

function fakeElement(
  showFor: string,
  attribute: string = ROLES_ATTRIBUTE,
): FakeElement {
  const element: FakeElement = {
    attributes: { [attribute]: showFor },
    hidden: true,
    getAttribute: (name) => element.attributes[name] ?? null,
  };
  return element;
}

// Runs the inline script against a fake page, storage and clock, as the browser
// would.
function runBootScript(options: {
  stored: string | null;
  storageThrows?: boolean;
  checked?: boolean;
  now?: number;
}) {
  const logbook = fakeElement('crew lookout editor owner');
  const admin = fakeElement('owner');
  const standIn = fakeElement('crew lookout editor owner', HIDE_FOR_ATTRIBUTE);
  standIn.hidden = false;
  const listeners: (() => void)[] = [];
  const chipText = { initial: '', name: '' };
  const chip = {
    querySelector: (selector: string) =>
      selector === '[data-who-initial]'
        ? {
            set textContent(value: string) {
              chipText.initial = value;
            },
          }
        : {
            set textContent(value: string) {
              chipText.name = value;
            },
          },
  };
  const rootAttributes = new Set<string>(
    options.checked === true ? [ROLES_CHECKED_ATTRIBUTE] : [],
  );
  const document = {
    documentElement: {
      hasAttribute: (name: string) => rootAttributes.has(name),
      setAttribute: (name: string) => {
        rootAttributes.add(name);
      },
    },
    querySelector: () => chip,
    querySelectorAll: () => [logbook, admin, standIn],
    addEventListener: (_type: string, listener: () => void) => {
      listeners.push(listener);
    },
  };
  const sessionStorage = {
    getItem: (key: string) => {
      if (options.storageThrows === true) {
        throw new Error('SecurityError');
      }
      return key === ROLES_CACHE_KEY ? options.stored : null;
    },
  };
  const clock = { now: () => options.now ?? NOW };
  // eslint-disable-next-line @typescript-eslint/no-implied-eval
  const boot = new Function(
    'document',
    'sessionStorage',
    'Date',
    rolesBootScript,
  ) as (...args: unknown[]) => void;
  boot(document, sessionStorage, clock);
  return {
    logbook,
    admin,
    standIn,
    listeners,
    hinted: rootAttributes.has(ACCOUNT_HINT_ATTRIBUTE),
    whoDrawn: rootAttributes.has(ACCOUNT_WHO_ATTRIBUTE),
    chipText,
  };
}

describe('rolesBootScript', () => {
  it('shows Logbook and Admin for an owner, before the island runs', () => {
    const { logbook, admin } = runBootScript({
      stored: entry(['owner'], NOW - 5000),
    });

    expect(logbook.hidden).toBe(false);
    expect(admin.hidden).toBe(false);
  });

  it('shows Logbook but not Admin for crew', () => {
    const { logbook, admin } = runBootScript({
      stored: entry(['crew'], NOW - 5000),
    });

    expect(logbook.hidden).toBe(false);
    expect(admin.hidden).toBe(true);
  });

  it('hides the public stand-in for crew, lookouts, editors and owners but leaves it for everyone else', () => {
    expect(
      runBootScript({ stored: entry(['crew'], NOW - 5000) }).standIn.hidden,
    ).toBe(true);
    expect(
      runBootScript({ stored: entry(['owner'], NOW - 5000) }).standIn.hidden,
    ).toBe(true);
    expect(
      runBootScript({ stored: entry(['guest'], NOW - 5000) }).standIn.hidden,
    ).toBe(false);
    expect(
      runBootScript({ stored: entry(['lookout'], NOW - 5000) }).standIn.hidden,
    ).toBe(true);
    expect(runBootScript({ stored: null }).standIn.hidden).toBe(false);
  });

  it('marks the page as having a returning signed-in visitor only for a fresh, valid cache', () => {
    expect(runBootScript({ stored: entry(['guest'], NOW) }).hinted).toBe(true);
    expect(
      runBootScript({ stored: entry(['crew'], NOW - ROLES_CACHE_TTL_MS - 1) })
        .hinted,
    ).toBe(false);
    expect(runBootScript({ stored: entry(['pirate'], NOW) }).hinted).toBe(
      false,
    );
    expect(runBootScript({ stored: null }).hinted).toBe(false);
  });

  it('fills the placeholder chip from the remembered name, before first paint', () => {
    const drawn = runBootScript({
      stored: entry(['owner'], NOW, { name: 'Navin Pai', initial: 'N' }),
    });

    expect(drawn.whoDrawn).toBe(true);
    expect(drawn.chipText).toEqual({ initial: 'N', name: 'Navin Pai' });
  });

  it.each([
    ['no name stored', undefined],
    ['a name that is not text', { name: 7, initial: 'N' }],
    ['an empty name', { name: '', initial: 'N' }],
    ['a name over the limit', { name: 'x'.repeat(101), initial: 'N' }],
    ['an initial over the limit', { name: 'Navin', initial: 'NNNNNNNNN' }],
  ])('leaves the chip empty and still hints for %s', (_label, who) => {
    const drawn = runBootScript({ stored: entry(['owner'], NOW, who) });

    expect(drawn.hinted).toBe(true);
    expect(drawn.whoDrawn).toBe(false);
    expect(drawn.chipText).toEqual({ initial: '', name: '' });
  });

  it('shows the logbook but not admin for a lookout', () => {
    const { logbook, admin } = runBootScript({
      stored: entry(['lookout'], NOW),
    });

    expect(logbook.hidden).toBe(false);
    expect(admin.hidden).toBe(true);
  });

  it('shows neither for a guest', () => {
    const { logbook, admin } = runBootScript({ stored: entry(['guest'], NOW) });

    expect(logbook.hidden).toBe(true);
    expect(admin.hidden).toBe(true);
  });

  it('ignores a cache naming the retired shorecontact role', () => {
    expect(parseRolesCache(entry(['shorecontact'], NOW), NOW)).toBeNull();
  });

  it.each([
    ['nothing stored', null],
    ['not JSON', '{oops'],
    ['an unknown role', entry(['owner', 'root'], NOW)],
    ['roles that are not an array', entry('owner', NOW)],
    ['an expired entry', entry(['owner'], NOW - ROLES_CACHE_TTL_MS - 1)],
    ['an entry from the future', entry(['owner'], NOW + 61_000)],
    ['no time', JSON.stringify({ roles: ['owner'] })],
  ])('leaves everything hidden for %s', (_label, stored) => {
    const { logbook, admin } = runBootScript({ stored });

    expect(logbook.hidden).toBe(true);
    expect(admin.hidden).toBe(true);
  });

  it('does not throw when sessionStorage is unavailable', () => {
    const { logbook } = runBootScript({ stored: null, storageThrows: true });

    expect(logbook.hidden).toBe(true);
  });

  it('agrees with parseRolesCache at the edges of the lifetime', () => {
    for (const age of [
      ROLES_CACHE_TTL_MS,
      ROLES_CACHE_TTL_MS + 1,
      -60_000,
      -60_001,
    ]) {
      const stored = entry(['owner'], NOW - age);
      const { admin } = runBootScript({ stored });

      expect(!admin.hidden, `age ${String(age)}`).toBe(
        parseRolesCache(stored, NOW) !== null,
      );
    }
  });

  it('applies again at DOMContentLoaded, but not once a real check has drawn the tabs', () => {
    const early = runBootScript({ stored: entry(['owner'], NOW) });
    early.admin.hidden = true;
    early.listeners.forEach((listener) => {
      listener();
    });
    expect(early.admin.hidden).toBe(false);

    const checked = runBootScript({
      stored: entry(['owner'], NOW),
      checked: true,
    });
    expect(checked.admin.hidden).toBe(true);
  });

  it('is one statement with no newlines, so its hash is stable', () => {
    expect(rolesBootScript).not.toContain('\n');
  });
});

describe('the remembered name', () => {
  it('is stored with the roles and read back while fresh', () => {
    const storage = memoryStorage();
    writeRolesCache(storage, ['owner'], NOW, {
      name: 'Navin Pai',
      initial: 'N',
    });

    expect(readRememberedWho(storage, NOW + 1000)).toEqual({
      name: 'Navin Pai',
      initial: 'N',
    });
    expect(readRolesCache(storage, NOW + 1000)).toEqual(['owner']);
  });

  it('is gone once the entry expires, is cleared, or was never stored', () => {
    const storage = memoryStorage();
    writeRolesCache(storage, ['owner'], NOW, {
      name: 'Navin Pai',
      initial: 'N',
    });
    expect(readRememberedWho(storage, NOW + ROLES_CACHE_TTL_MS + 1)).toBeNull();
    clearRolesCache(storage);
    expect(readRememberedWho(storage, NOW)).toBeNull();
    writeRolesCache(storage, ['owner'], NOW);
    expect(readRememberedWho(storage, NOW)).toBeNull();
  });

  it('refuses an oversized name instead of storing it', () => {
    const storage = memoryStorage();
    writeRolesCache(storage, ['owner'], NOW, {
      name: 'x'.repeat(101),
      initial: 'N',
    });

    expect(readRememberedWho(storage, NOW)).toBeNull();
    expect(readRolesCache(storage, NOW)).toEqual(['owner']);
  });
});
