// The last roles the header saw, kept in sessionStorage so the next page draws the right tabs at first
// paint (decision #50). It only decides which tabs are DRAWN: the route rules and NashaApi enforce
// access on every request (A5, decision #36), and a forged entry reveals nothing the server serves.
import { ROLES_ATTRIBUTE } from './site-tabs';

export const ROLES_CACHE_KEY = 'nasha.roles';
// The logbook's remembered answers (components/logbook/logbook-cache.ts). They leave with the roles, so
// signing out (or learning the person is signed out) can never leave one for the next person.
export const LOGBOOK_SNAPSHOT_KEY = 'nasha.logbook.snapshot';
export const LOGBOOK_SETTINGS_KEY = 'nasha.logbook.settings';
// The one place this lifetime is stated; docs/architecture/site-design.md §7.3 names it.
export const ROLES_CACHE_TTL_MS = 30 * 60 * 1000;
// A saved time this far ahead of the clock is treated as corrupt, not as fresh for longer.
const CLOCK_SKEW_MS = 60 * 1000;

// The site roles (Entra app roles) and 'guest', the implicit no-role identity (decision #61).
// A cache naming anything else is ignored whole.
export const KNOWN_ROLES: readonly string[] = ['crew', 'lookout', 'editor', 'owner', 'guest'];

// Set on <html> once a real check has drawn the tabs, so the boot script's later pass leaves them alone.
export const ROLES_CHECKED_ATTRIBUTE = 'data-roles-checked';
// Set on <html> by the boot script when the cache is fresh, so the header's checking-state link stays
// invisible (same size) instead of flashing "Sign in" at someone who was signed in a moment ago.
export const ACCOUNT_HINT_ATTRIBUTE = 'data-account-hint';

export interface RolesCacheStorage {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
  removeItem(key: string): void;
}

// Null in private mode or when the browser denies storage, where even reading the property can throw.
export function browserStorage(): RolesCacheStorage | null {
  try {
    return window.sessionStorage;
  } catch {
    return null;
  }
}

function isKnownRoles(value: unknown): value is string[] {
  return (
    Array.isArray(value) &&
    value.every((role) => typeof role === 'string' && KNOWN_ROLES.includes(role))
  );
}

// The roles to draw tabs for, or null when there is nothing trustworthy to use.
export function parseRolesCache(raw: string | null, now: number): string[] | null {
  if (raw === null) {
    return null;
  }
  let value: unknown;
  try {
    value = JSON.parse(raw);
  } catch {
    return null;
  }
  if (typeof value !== 'object' || value === null) {
    return null;
  }
  const { roles, at } = value as Record<string, unknown>;
  if (typeof at !== 'number' || !Number.isFinite(at) || !isKnownRoles(roles)) {
    return null;
  }
  const age = now - at;
  return age > ROLES_CACHE_TTL_MS || age < -CLOCK_SKEW_MS ? null : roles;
}

export function readRolesCache(storage: RolesCacheStorage | null, now: number): string[] | null {
  try {
    return parseRolesCache(storage?.getItem(ROLES_CACHE_KEY) ?? null, now);
  } catch {
    return null;
  }
}

// Stores only role names and a time: no name, email or id. A failure is fine, the cache is optional.
export function writeRolesCache(
  storage: RolesCacheStorage | null,
  roles: readonly string[],
  now: number,
): void {
  try {
    const known = roles.filter((role) => KNOWN_ROLES.includes(role));
    storage?.setItem(ROLES_CACHE_KEY, JSON.stringify({ roles: known, at: now }));
  } catch {
    // Storage full or blocked.
  }
}

export function clearRolesCache(storage: RolesCacheStorage | null): void {
  for (const key of [ROLES_CACHE_KEY, LOGBOOK_SNAPSHOT_KEY, LOGBOOK_SETTINGS_KEY]) {
    try {
      storage?.removeItem(key);
    } catch {
      // Nothing more to do; the next check clears it.
    }
  }
}

// True when a fresh answer changes which tabs are drawn, so the page corrects itself.
export function rolesDiffer(shown: readonly string[], fresh: readonly string[]): boolean {
  return shown.length !== fresh.length || shown.some((role) => !fresh.includes(role));
}

// Inlined right after the tab bar, so it runs before first paint (an element can't be reached from
// <head>). Mirrors parseRolesCache and applyRoleVisibility; roles-cache.test.ts runs it against the
// same cases. It never throws and does no I/O beyond sessionStorage.
export const rolesBootScript = `(function(){try{
var c=JSON.parse(sessionStorage.getItem(${JSON.stringify(ROLES_CACHE_KEY)}));
var known=${JSON.stringify(KNOWN_ROLES)};
if(!c||typeof c!=='object'||typeof c.at!=='number'||!isFinite(c.at)||!Array.isArray(c.roles))return;
var age=Date.now()-c.at;
if(age>${String(ROLES_CACHE_TTL_MS)}||age<-${String(CLOCK_SKEW_MS)})return;
for(var roleIdx=0;roleIdx<c.roles.length;roleIdx++){if(typeof c.roles[roleIdx]!=='string'||known.indexOf(c.roles[roleIdx])<0)return}
var root=document.documentElement;
root.setAttribute(${JSON.stringify(ACCOUNT_HINT_ATTRIBUTE)},'');
var apply=function(){
if(root.hasAttribute(${JSON.stringify(ROLES_CHECKED_ATTRIBUTE)}))return;
var gated=document.querySelectorAll('[${ROLES_ATTRIBUTE}]');
for(var gatedIdx=0;gatedIdx<gated.length;gatedIdx++){
var allowed=(gated[gatedIdx].getAttribute(${JSON.stringify(ROLES_ATTRIBUTE)})||'').split(/\\s+/);
gated[gatedIdx].hidden=!allowed.some(function(role){return c.roles.indexOf(role)>=0});
}};
apply();document.addEventListener('DOMContentLoaded',apply);
}catch(e){}})();`.replace(/\n/g, '');
