import { describe, expect, it } from 'vitest';
import {
  ACCOUNT_HINT_ATTRIBUTE,
  clearRolesCache,
  parseRolesCache,
  readRolesCache,
  ROLES_CACHE_KEY,
  ROLES_CACHE_TTL_MS,
  ROLES_CHECKED_ATTRIBUTE,
  rolesBootScript,
  rolesDiffer,
  writeRolesCache,
  type RolesCacheStorage,
} from './roles-cache';
import { ROLES_ATTRIBUTE } from './site-tabs';

const NOW = 1_800_000_000_000;

function entry(roles: unknown, at: unknown): string {
  return JSON.stringify({ roles, at });
}

function memoryStorage(initial?: string): RolesCacheStorage & { value: string | null } {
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
    expect(parseRolesCache(entry(['owner', 'crew'], NOW - 1000), NOW)).toEqual(['owner', 'crew']);
  });

  it('accepts an entry with no roles (signed in, none yet)', () => {
    expect(parseRolesCache(entry([], NOW), NOW)).toEqual([]);
  });

  it('accepts an entry exactly as old as the lifetime, and refuses one a millisecond older', () => {
    expect(parseRolesCache(entry(['crew'], NOW - ROLES_CACHE_TTL_MS), NOW)).toEqual(['crew']);
    expect(parseRolesCache(entry(['crew'], NOW - ROLES_CACHE_TTL_MS - 1), NOW)).toBeNull();
  });

  it('refuses an entry dated well ahead of the clock, but allows a little skew', () => {
    expect(parseRolesCache(entry(['crew'], NOW + 30_000), NOW)).toEqual(['crew']);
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

    expect(JSON.parse(storage.value ?? '')).toEqual({ roles: ['owner'], at: NOW });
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

function fakeElement(showFor: string): FakeElement {
  const element: FakeElement = {
    attributes: { [ROLES_ATTRIBUTE]: showFor },
    hidden: true,
    getAttribute: (name) => element.attributes[name] ?? null,
  };
  return element;
}

// Runs the inline script against a fake page, storage and clock, as the browser would.
function runBootScript(options: {
  stored: string | null;
  storageThrows?: boolean;
  checked?: boolean;
  now?: number;
}) {
  const logbook = fakeElement('crew editor owner');
  const admin = fakeElement('owner');
  const listeners: (() => void)[] = [];
  const rootAttributes = new Set<string>(options.checked === true ? [ROLES_CHECKED_ATTRIBUTE] : []);
  const document = {
    documentElement: {
      hasAttribute: (name: string) => rootAttributes.has(name),
      setAttribute: (name: string) => {
        rootAttributes.add(name);
      },
    },
    querySelectorAll: () => [logbook, admin],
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
  const boot = new Function('document', 'sessionStorage', 'Date', rolesBootScript) as (
    ...args: unknown[]
  ) => void;
  boot(document, sessionStorage, clock);
  return { logbook, admin, listeners, hinted: rootAttributes.has(ACCOUNT_HINT_ATTRIBUTE) };
}

describe('rolesBootScript', () => {
  it('shows Logbook and Admin for an owner, before the island runs', () => {
    const { logbook, admin } = runBootScript({ stored: entry(['owner'], NOW - 5000) });

    expect(logbook.hidden).toBe(false);
    expect(admin.hidden).toBe(false);
  });

  it('shows Logbook but not Admin for crew', () => {
    const { logbook, admin } = runBootScript({ stored: entry(['crew'], NOW - 5000) });

    expect(logbook.hidden).toBe(false);
    expect(admin.hidden).toBe(true);
  });

  it('marks the page as having a returning signed-in visitor only for a fresh, valid cache', () => {
    expect(runBootScript({ stored: entry(['guest'], NOW) }).hinted).toBe(true);
    expect(runBootScript({ stored: entry(['crew'], NOW - ROLES_CACHE_TTL_MS - 1) }).hinted).toBe(
      false,
    );
    expect(runBootScript({ stored: entry(['pirate'], NOW) }).hinted).toBe(false);
    expect(runBootScript({ stored: null }).hinted).toBe(false);
  });

  it('shows neither for a lookout', () => {
    const { logbook, admin } = runBootScript({ stored: entry(['lookout'], NOW) });

    expect(logbook.hidden).toBe(true);
    expect(admin.hidden).toBe(true);
  });

  it('shows neither for a guest (decision #61)', () => {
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
    for (const age of [ROLES_CACHE_TTL_MS, ROLES_CACHE_TTL_MS + 1, -60_000, -60_001]) {
      const stored = entry(['owner'], NOW - age);
      const { admin } = runBootScript({ stored });

      expect(!admin.hidden, `age ${String(age)}`).toBe(parseRolesCache(stored, NOW) !== null);
    }
  });

  it('applies again at DOMContentLoaded, but not once a real check has drawn the tabs', () => {
    const early = runBootScript({ stored: entry(['owner'], NOW) });
    early.admin.hidden = true;
    early.listeners.forEach((listener) => {
      listener();
    });
    expect(early.admin.hidden).toBe(false);

    const checked = runBootScript({ stored: entry(['owner'], NOW), checked: true });
    expect(checked.admin.hidden).toBe(true);
  });

  it('is one statement with no newlines, so its hash is stable', () => {
    expect(rolesBootScript).not.toContain('\n');
  });
});
