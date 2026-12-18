/*
 * Module Name
 *
 *      theme.test.ts
 *
 * Abstract
 *
 *      Tests: parseThemePreference; resolveTheme.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  parseThemePreference,
  resolveTheme,
  THEME_STORAGE_KEY,
  themeBootScript,
  type ThemePreference,
} from '@site/lib/theme';

interface FakeRoot {
  classes: Set<string>;
  dataset: { themePreference?: string };
}

// Runs the inline boot script against a fake document, storage and media query.
function runBootScript(
  stored: string | null,
  systemDark: boolean,
  storageThrows = false,
) {
  const root: FakeRoot = { classes: new Set(), dataset: {} };
  const document = {
    documentElement: {
      classList: {
        toggle: (name: string, on: boolean) => {
          if (on) {
            root.classes.add(name);
          } else {
            root.classes.delete(name);
          }
        },
      },
      dataset: root.dataset,
    },
  };
  const localStorage = {
    getItem: (key: string) => {
      if (storageThrows) {
        throw new Error('storage blocked');
      }
      return key === THEME_STORAGE_KEY ? stored : null;
    },
  };
  const matchMedia = (query: string) => ({
    matches: query === '(prefers-color-scheme: dark)' && systemDark,
  });
  // eslint-disable-next-line @typescript-eslint/no-implied-eval
  const boot = new Function(
    'document',
    'localStorage',
    'matchMedia',
    themeBootScript,
  ) as (...globals: unknown[]) => void;
  boot(document, localStorage, matchMedia);
  return root;
}

describe('parseThemePreference', () => {
  it.each([
    ['light', 'light'],
    ['dark', 'dark'],
    ['system', 'system'],
    [null, 'system'],
    [undefined, 'system'],
    ['', 'system'],
    ['DARK', 'system'],
  ] as const)('reads %s as %s', (stored, expected) => {
    expect(parseThemePreference(stored)).toBe(expected);
  });
});

describe('resolveTheme', () => {
  it('follows the device when the preference is system', () => {
    expect(resolveTheme('system', true)).toBe('dark');
    expect(resolveTheme('system', false)).toBe('light');
  });

  it('lets an explicit choice override the device', () => {
    expect(resolveTheme('light', true)).toBe('light');
    expect(resolveTheme('dark', false)).toBe('dark');
  });
});

describe('themeBootScript', () => {
  const cases: [string | null, boolean, 'light' | 'dark', ThemePreference][] = [
    [null, false, 'light', 'system'],
    [null, true, 'dark', 'system'],
    ['light', true, 'light', 'light'],
    ['dark', false, 'dark', 'dark'],
    ['bogus', true, 'dark', 'system'],
  ];

  it.each(cases)(
    'stored %s, device dark %s gives %s',
    (stored, systemDark, theme, preference) => {
      const root = runBootScript(stored, systemDark);
      expect([...root.classes]).toEqual([theme]);
      expect(root.dataset.themePreference).toBe(preference);
      expect(resolveTheme(parseThemePreference(stored), systemDark)).toBe(
        theme,
      );
    },
  );

  it('falls back to the device setting when storage is blocked', () => {
    const root = runBootScript('dark', false, true);
    expect([...root.classes]).toEqual(['light']);
    expect(root.dataset.themePreference).toBe('system');
  });
});
