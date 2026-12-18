/*
 * Module Name
 *
 *      logbook-cache.test.ts
 *
 * Abstract
 *
 *      Tests: the landing page snapshot; the settings cache.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  LOGBOOK_SETTINGS_KEY,
  LOGBOOK_SNAPSHOT_KEY,
  ROLES_CACHE_KEY,
  clearRolesCache,
  writeRolesCache,
  type RolesCacheStorage,
} from '@site/lib/roles-cache';
import { sampleDashboard, sampleSettings, sampleViewPage } from './fixtures';
import {
  paneOf,
  type Overview,
} from '@site/components/logbook/data/logbook-api';
import {
  MAX_PAGE_SIZE,
  SETTINGS_TTL_MS,
  SNAPSHOT_MAX_CHARS,
  SNAPSHOT_TTL_MS,
  invalidateSnapshot,
  readSettingsCache,
  readSnapshot,
  restoreLimit,
  sameOverview,
  scopeNow,
  snapshotPresent,
  writeSettingsCache,
  writeSnapshot,
} from '@site/components/logbook/data/logbook-cache';

const NOW = 1_800_000_000_000;

function memoryStorage(): RolesCacheStorage & { map: Map<string, string> } {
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

function overviewFor(role: 'owner' | 'crew'): Overview {
  return {
    settings: sampleSettings(role),
    pane: paneOf(sampleViewPage(role, 'Open')),
    dashboard: sampleDashboard(role),
  };
}

function signedInAs(roles: string[]) {
  const storage = memoryStorage();
  writeRolesCache(storage, roles, NOW);
  return storage;
}

describe('the landing page snapshot', () => {
  it('draws back what was written for the same view and roles', () => {
    const storage = signedInAs(['owner']);
    const overview = overviewFor('owner');

    expect(writeSnapshot(storage, NOW, 'Open', overview)).toBe(true);

    const back = readSnapshot(storage, NOW + 1000, 'Open');
    expect(back).not.toBeNull();
    expect(sameOverview(overview, back ?? overviewFor('crew'))).toBe(true);
  });

  it('is fresh for five minutes and not a moment longer', () => {
    const storage = signedInAs(['owner']);
    writeSnapshot(storage, NOW, 'Open', overviewFor('owner'));

    expect(readSnapshot(storage, NOW + SNAPSHOT_TTL_MS, 'Open')).not.toBeNull();
    expect(readSnapshot(storage, NOW + SNAPSHOT_TTL_MS + 1, 'Open')).toBeNull();
    // An expired copy is dropped, not kept to be looked at again.
    expect(snapshotPresent(storage)).toBe(false);
  });

  it('treats a time well ahead of the clock as corrupt', () => {
    const storage = signedInAs(['owner']);
    writeSnapshot(storage, NOW + 10 * 60 * 1000, 'Open', overviewFor('owner'));

    expect(readSnapshot(storage, NOW, 'Open')).toBeNull();
  });

  it('is for one view only', () => {
    const storage = signedInAs(['owner']);
    writeSnapshot(storage, NOW, 'Open', overviewFor('owner'));

    expect(readSnapshot(storage, NOW, 'Completed')).toBeNull();
  });

  it('is never drawn for another role set, so Crew never get an Owner copy', () => {
    const storage = signedInAs(['owner']);
    writeSnapshot(storage, NOW, 'Open', overviewFor('owner'));

    writeRolesCache(storage, ['crew'], NOW + 1000);

    expect(readSnapshot(storage, NOW + 1000, 'Open')).toBeNull();
    expect(snapshotPresent(storage)).toBe(false);
  });

  it('is not drawn when the header has recorded no roles, and not written then either', () => {
    const storage = memoryStorage();

    expect(writeSnapshot(storage, NOW, 'Open', overviewFor('owner'))).toBe(
      false,
    );
    expect(snapshotPresent(storage)).toBe(false);
    expect(scopeNow(storage, NOW)).toBeNull();
  });

  it('refuses a copy that says Crew may edit or see money, whatever its scope says', () => {
    const storage = signedInAs(['crew']);
    // As if hand-edited: Crew's scope with an Owner's settings.
    writeSnapshot(storage, NOW, 'Open', overviewFor('owner'));

    expect(readSnapshot(storage, NOW, 'Open')).toBeNull();
  });

  it.each([
    ['not JSON', 'nope'],
    ['an old version', JSON.stringify({ v: 0 })],
    [
      'the version before the Active rename',
      JSON.stringify({ v: 1, key: 'Open', at: NOW, scope: 'owner', pane: {} }),
    ],
    ['a list', '[]'],
    ['no pane', JSON.stringify({ v: 1, key: 'Open', at: NOW, scope: 'owner' })],
  ])('ignores %s', (_name, raw) => {
    const storage = signedInAs(['owner']);
    storage.setItem(LOGBOOK_SNAPSHOT_KEY, raw);

    expect(readSnapshot(storage, NOW, 'Open')).toBeNull();
    expect(snapshotPresent(storage)).toBe(false);
  });

  it('ignores a pane whose items are the wrong shape', () => {
    const storage = signedInAs(['owner']);
    writeSnapshot(storage, NOW, 'Open', overviewFor('owner'));
    const saved = JSON.parse(storage.getItem(LOGBOOK_SNAPSHOT_KEY) ?? '') as {
      pane: { items: unknown[] };
    };
    saved.pane.items = [{ project: 'x' }];
    storage.setItem(LOGBOOK_SNAPSHOT_KEY, JSON.stringify(saved));

    expect(readSnapshot(storage, NOW, 'Open')).toBeNull();
  });

  it('is not written when it is over the size limit, and an older copy goes too', () => {
    const storage = signedInAs(['owner']);
    writeSnapshot(storage, NOW, 'Open', overviewFor('owner'));
    const big = overviewFor('owner');
    big.settings = {
      ...big.settings,
      categories: ['x'.repeat(SNAPSHOT_MAX_CHARS)],
    };

    expect(writeSnapshot(storage, NOW, 'Open', big)).toBe(false);
    expect(snapshotPresent(storage)).toBe(false);
  });

  it('survives storage that throws', () => {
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

    expect(() => {
      writeSnapshot(broken, NOW, 'Open', overviewFor('owner'));
      readSnapshot(broken, NOW, 'Open');
      invalidateSnapshot(broken);
      invalidateSnapshot(null);
      readSettingsCache(broken, NOW);
    }).not.toThrow();
    expect(readSnapshot(null, NOW, 'Open')).toBeNull();
  });

  it('is dropped by invalidateSnapshot, which every create, edit and delete calls', () => {
    const storage = signedInAs(['owner']);
    writeSnapshot(storage, NOW, 'Open', overviewFor('owner'));

    invalidateSnapshot(storage);

    expect(readSnapshot(storage, NOW, 'Open')).toBeNull();
  });

  it('is cleared with the roles on sign-out, together with the settings', () => {
    const storage = signedInAs(['owner']);
    writeSnapshot(storage, NOW, 'Open', overviewFor('owner'));
    writeSettingsCache(storage, NOW, sampleSettings('owner'));

    clearRolesCache(storage);

    expect([...storage.map.keys()]).toEqual([]);
    expect(storage.getItem(ROLES_CACHE_KEY)).toBeNull();
  });
});

describe('the settings cache', () => {
  it('is kept for thirty minutes', () => {
    const storage = signedInAs(['owner']);
    writeSettingsCache(storage, NOW, sampleSettings('owner'));

    expect(readSettingsCache(storage, NOW + SETTINGS_TTL_MS)).toEqual(
      sampleSettings('owner'),
    );
    expect(readSettingsCache(storage, NOW + SETTINGS_TTL_MS + 1)).toBeNull();
    expect(storage.getItem(LOGBOOK_SETTINGS_KEY)).toBeNull();
  });

  it('outlasts the snapshot', () => {
    expect(SETTINGS_TTL_MS).toBeGreaterThan(SNAPSHOT_TTL_MS);
  });

  it('is not used for another role set or when malformed', () => {
    const storage = signedInAs(['owner']);
    writeSettingsCache(storage, NOW, sampleSettings('owner'));
    writeRolesCache(storage, ['crew'], NOW);

    expect(readSettingsCache(storage, NOW)).toBeNull();

    storage.setItem(LOGBOOK_SETTINGS_KEY, '{"v":1}');
    expect(readSettingsCache(storage, NOW)).toBeNull();
  });

  it('is never written for a person with no recorded roles', () => {
    const storage = memoryStorage();
    writeSettingsCache(storage, NOW, sampleSettings('crew'));

    expect(storage.map.size).toBe(0);
  });
});

describe('restoring a place in one request', () => {
  it.each([
    [0, undefined],
    [-3, undefined],
    [Number.NaN, undefined],
    [10, 10],
    [57, 57],
    [MAX_PAGE_SIZE, MAX_PAGE_SIZE],
    [MAX_PAGE_SIZE + 1, MAX_PAGE_SIZE],
    [250, MAX_PAGE_SIZE],
  ])('asks for %s with a limit of %s', (loaded, limit) => {
    expect(restoreLimit(loaded)).toBe(limit);
  });
});
