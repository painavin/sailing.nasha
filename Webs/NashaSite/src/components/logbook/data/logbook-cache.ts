/*
 * Module Name
 *
 *      logbook-cache.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/site/site-design.md section 8
 *      docs/architecture/logbook/logbook.md section 9
 *
 * Abstract
 *
 *      What the logbook remembers between visits, in sessionStorage (this tab
 *      only): the landing page's last answer (a snapshot) and the settings.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Both hold exactly what the API sent to this role (money already redacted by
// the server), are scoped to the role set, and leave with the roles cache on
// sign-out (roles-cache.ts). They only decide what is drawn first; the real
// answer always replaces them.
import {
  LOGBOOK_SETTINGS_KEY,
  LOGBOOK_SNAPSHOT_KEY,
  readRolesCache,
  type RolesCacheStorage,
} from '../../../lib/roles-cache';
import type { Overview, Pane, ProjectView, Settings } from './logbook-api';

// 2: logbook section 6 renamed the InProgress status to Active, so a snapshot
// kept by the old build is dropped, not drawn.
export const CACHE_VERSION = 2;
// The one place these lifetimes and the size limit are stated; site-design
// section 8 names them.
export const SNAPSHOT_TTL_MS = 5 * 60 * 1000;
export const SETTINGS_TTL_MS = 30 * 60 * 1000;
export const SNAPSHOT_MAX_CHARS = 512 * 1024;
// A saved time this far ahead of the clock is treated as corrupt, not as fresh
// for longer.
const CLOCK_SKEW_MS = 60 * 1000;
// The API cuts a `limit` to this (MaxPageSize).
export const MAX_PAGE_SIZE = 100;

// "editor,owner": the sorted role set, or null when the header hasn't recorded
// one (nothing is trusted then).
export function scopeNow(
  storage: RolesCacheStorage | null,
  now: number,
): string | null {
  const roles = readRolesCache(storage, now);
  return roles === null || roles.length === 0
    ? null
    : [...new Set(roles)].sort().join(',');
}

function mayEdit(scope: string): boolean {
  return scope.split(',').some((role) => role === 'editor' || role === 'owner');
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function isSettings(value: unknown, scope: string): value is Settings {
  if (!isRecord(value)) {
    return false;
  }
  const { canEdit, canSeeMoney, projectStatuses, assignees } = value;
  if (
    typeof canEdit !== 'boolean' ||
    typeof canSeeMoney !== 'boolean' ||
    !Array.isArray(projectStatuses) ||
    !Array.isArray(assignees)
  ) {
    return false;
  }
  // A role that can't edit never gets a copy that says it can, or one with
  // money.
  return mayEdit(scope) || (!canEdit && !canSeeMoney);
}

function isPane(value: unknown): value is Pane {
  if (!isRecord(value) || !Array.isArray(value.items)) {
    return false;
  }
  const { view, total, nextCursor, items } = value;
  return (
    typeof view === 'string' &&
    typeof total === 'number' &&
    (nextCursor === null || typeof nextCursor === 'string') &&
    (items as unknown[]).every(
      (item) =>
        isRecord(item) &&
        isRecord(item.project) &&
        typeof item.project.id === 'string' &&
        Array.isArray(item.tasks),
    )
  );
}

function parse(raw: string): Record<string, unknown> | null {
  try {
    const value: unknown = JSON.parse(raw);
    return isRecord(value) && value.v === CACHE_VERSION ? value : null;
  } catch {
    return null;
  }
}

function fresh(at: unknown, now: number, ttl: number): boolean {
  if (typeof at !== 'number' || !Number.isFinite(at)) {
    return false;
  }
  const age = now - at;
  return age <= ttl && age >= -CLOCK_SKEW_MS;
}

function remove(storage: RolesCacheStorage | null, key: string): void {
  try {
    storage?.removeItem(key);
  } catch {
    // Storage blocked; the cache is optional.
  }
}

function store(
  storage: RolesCacheStorage | null,
  key: string,
  text: string,
): boolean {
  try {
    storage?.setItem(key, text);
    return storage !== null;
  } catch {
    return false;
  }
}

function load(storage: RolesCacheStorage | null, key: string): string | null {
  try {
    return storage?.getItem(key) ?? null;
  } catch {
    return null;
  }
}

// ---- the landing page's snapshot ----

// Remembers the answer for this view and role set. Skipped (and any older copy
// dropped) when the roles are unknown or the copy is too big to be worth
// keeping.
export function writeSnapshot(
  storage: RolesCacheStorage | null,
  now: number,
  view: ProjectView,
  overview: Overview,
): boolean {
  const scope = scopeNow(storage, now);
  if (scope === null) {
    return false;
  }
  const text = JSON.stringify({
    v: CACHE_VERSION,
    key: view,
    at: now,
    scope,
    settings: overview.settings,
    dashboard: overview.dashboard,
    pane: overview.pane,
  });
  if (text.length > SNAPSHOT_MAX_CHARS) {
    remove(storage, LOGBOOK_SNAPSHOT_KEY);
    return false;
  }
  return store(storage, LOGBOOK_SNAPSHOT_KEY, text);
}

// The snapshot for this view, only when it is fresh, well formed and made for
// the current role set. A bad or old one is removed, so it is never looked at
// twice.
export function readSnapshot(
  storage: RolesCacheStorage | null,
  now: number,
  view: ProjectView,
): Overview | null {
  const raw = load(storage, LOGBOOK_SNAPSHOT_KEY);
  if (raw === null) {
    return null;
  }
  const value = parse(raw);
  const scope = scopeNow(storage, now);
  const dashboard = value?.dashboard;
  if (
    value === null ||
    scope === null ||
    value.key !== view ||
    value.scope !== scope ||
    !fresh(value.at, now, SNAPSHOT_TTL_MS) ||
    !isSettings(value.settings, scope) ||
    !isRecord(dashboard) ||
    !Array.isArray(dashboard.panels) ||
    !isPane(value.pane)
  ) {
    remove(storage, LOGBOOK_SNAPSHOT_KEY);
    return null;
  }
  return {
    settings: value.settings,
    pane: value.pane,
    dashboard: dashboard as unknown as Overview['dashboard'],
  };
}

// Whether any snapshot is kept, fresh or not: a page restored from the
// back/forward cache whose snapshot is gone was invalidated by a change (or a
// sign-out), so what it shows is known to be stale.
export function snapshotPresent(storage: RolesCacheStorage | null): boolean {
  return load(storage, LOGBOOK_SNAPSHOT_KEY) !== null;
}

// After any change the person makes, and when a refresh fails: the next visit
// fetches the list afresh.
export function invalidateSnapshot(storage: RolesCacheStorage | null): void {
  remove(storage, LOGBOOK_SNAPSHOT_KEY);
}

// ---- the settings, shared by the landing page and the project page ----

export function writeSettingsCache(
  storage: RolesCacheStorage | null,
  now: number,
  settings: Settings,
): void {
  const scope = scopeNow(storage, now);
  if (scope !== null) {
    store(
      storage,
      LOGBOOK_SETTINGS_KEY,
      JSON.stringify({ v: CACHE_VERSION, at: now, scope, settings }),
    );
  }
}

export function readSettingsCache(
  storage: RolesCacheStorage | null,
  now: number,
): Settings | null {
  const raw = load(storage, LOGBOOK_SETTINGS_KEY);
  if (raw === null) {
    return null;
  }
  const value = parse(raw);
  const scope = scopeNow(storage, now);
  if (
    value === null ||
    scope === null ||
    value.scope !== scope ||
    !fresh(value.at, now, SETTINGS_TTL_MS) ||
    !isSettings(value.settings, scope)
  ) {
    remove(storage, LOGBOOK_SETTINGS_KEY);
    return null;
  }
  return value.settings;
}

export function clearSettingsCache(storage: RolesCacheStorage | null): void {
  remove(storage, LOGBOOK_SETTINGS_KEY);
}

// ---- coming back to where the list was, in one request ----

// How many projects the first request asks for: as many as were loaded, never
// more than the API's cap. What was loaded beyond the cap comes from
// loadUpTo().
export function restoreLimit(loaded: number): number | undefined {
  return Number.isFinite(loaded) && loaded > 0
    ? Math.min(Math.floor(loaded), MAX_PAGE_SIZE)
    : undefined;
}

// Whether a fresh answer differs from what is drawn, so "List updated" is only
// said when it did.
export function sameOverview(shown: Overview, fresher: Overview): boolean {
  return (
    JSON.stringify(shown.settings) === JSON.stringify(fresher.settings) &&
    JSON.stringify(shown.dashboard) === JSON.stringify(fresher.dashboard) &&
    JSON.stringify(shown.pane) === JSON.stringify(fresher.pane)
  );
}
