/*
 * Module Name
 *
 *      prefs.ts
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md section 4
 *
 * Abstract
 *
 *      Display preferences for this browser only: they are not boat settings
 *      and are never sent to the server.
 *
 * Author
 *
 *      Navin Pai
 *
 */
export const PREFS_KEY = 'nasha-admin-prefs';

export interface AdminPrefs {
  // Off: the pane returns to the top when you switch category (the default).
  rememberPlace: boolean;
}

export const DEFAULT_PREFS: AdminPrefs = { rememberPlace: false };

export function parsePrefs(raw: string | null): AdminPrefs {
  if (raw === null) {
    return DEFAULT_PREFS;
  }
  try {
    const parsed: unknown = JSON.parse(raw);
    return typeof parsed === 'object' &&
      parsed !== null &&
      'rememberPlace' in parsed &&
      parsed.rememberPlace === true
      ? { rememberPlace: true }
      : DEFAULT_PREFS;
  } catch {
    return DEFAULT_PREFS;
  }
}

export function loadPrefs(
  storage: Pick<Storage, 'getItem'> | null,
): AdminPrefs {
  try {
    return parsePrefs(storage?.getItem(PREFS_KEY) ?? null);
  } catch {
    // Storage can be blocked (private mode); the defaults then hold for this
    // visit.
    return DEFAULT_PREFS;
  }
}

export function savePrefs(
  storage: Pick<Storage, 'setItem'> | null,
  prefs: AdminPrefs,
): void {
  try {
    storage?.setItem(PREFS_KEY, JSON.stringify(prefs));
  } catch {
    // Blocked storage: the choice lasts until the page closes.
  }
}
