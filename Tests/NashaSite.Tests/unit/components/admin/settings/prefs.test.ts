/*
 * Module Name
 *
 *      prefs.test.ts
 *
 * Abstract
 *
 *      Tests: admin display preferences (this browser only).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  DEFAULT_PREFS,
  PREFS_KEY,
  loadPrefs,
  parsePrefs,
  savePrefs,
} from '@site/components/admin/settings/prefs';

describe('admin display preferences (this browser only)', () => {
  it('start with the pane returning to the top', () => {
    expect(DEFAULT_PREFS.rememberPlace).toBe(false);
    expect(parsePrefs(null)).toEqual(DEFAULT_PREFS);
  });

  it('read a saved choice and ignore anything malformed', () => {
    expect(parsePrefs('{"rememberPlace":true}')).toEqual({
      rememberPlace: true,
    });
    expect(parsePrefs('{"rememberPlace":"yes"}')).toEqual(DEFAULT_PREFS);
    expect(parsePrefs('not json')).toEqual(DEFAULT_PREFS);
    expect(parsePrefs('42')).toEqual(DEFAULT_PREFS);
  });

  it('round-trip through storage and survive a browser with storage blocked', () => {
    const data = new Map<string, string>();
    const storage = {
      getItem: (key: string) => data.get(key) ?? null,
      setItem: (key: string, value: string) => {
        data.set(key, value);
      },
    };
    savePrefs(storage, { rememberPlace: true });
    expect(data.get(PREFS_KEY)).toBe('{"rememberPlace":true}');
    expect(loadPrefs(storage)).toEqual({ rememberPlace: true });

    const blocked = {
      getItem: () => {
        throw new Error('blocked');
      },
      setItem: () => {
        throw new Error('blocked');
      },
    };
    expect(loadPrefs(blocked)).toEqual(DEFAULT_PREFS);
    expect(() => {
      savePrefs(blocked, { rememberPlace: true });
    }).not.toThrow();
    expect(loadPrefs(null)).toEqual(DEFAULT_PREFS);
  });
});
