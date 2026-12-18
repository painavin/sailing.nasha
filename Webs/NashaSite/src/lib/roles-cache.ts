/*
 * Module Name
 *
 *      roles-cache.ts
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md section 7.3
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/people/people.md section 5
 *
 * Abstract
 *
 *      The last roles the header saw, kept in sessionStorage so the next page
 *      draws the right tabs at first paint.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// It only decides which tabs are DRAWN: the route rules and NashaApi enforce
// access on every request, and a forged entry reveals nothing the server
// serves.
import {
  HIDE_FOR_ATTRIBUTE,
  ROLE_GATED_SELECTOR,
  ROLES_ATTRIBUTE,
} from './site-tabs';

export const ROLES_CACHE_KEY = 'nasha.roles';
// The logbook's remembered answers (components/logbook/logbook-cache.ts). They
// leave with the roles, so signing out (or learning the person is signed out)
// can never leave one for the next person.
export const LOGBOOK_SNAPSHOT_KEY = 'nasha.logbook.snapshot';
export const LOGBOOK_SETTINGS_KEY = 'nasha.logbook.settings';
// The one place this lifetime is stated; site-design §7.3 names it.
export const ROLES_CACHE_TTL_MS = 30 * 60 * 1000;
// A saved time this far ahead of the clock is treated as corrupt, not as fresh
// for longer.
const CLOCK_SKEW_MS = 60 * 1000;

// The site roles (Entra app roles) and 'guest', the implicit no-role identity.
// A cache naming anything else is ignored whole.
export const KNOWN_ROLES: readonly string[] = [
  'crew',
  'lookout',
  'editor',
  'owner',
  'guest',
];

// Set on <html> once a real check has drawn the tabs, so the boot script's
// later pass leaves them alone.
export const ROLES_CHECKED_ATTRIBUTE = 'data-roles-checked';
// Set on <html> by the boot script when the cache is fresh, so the header's
// checking-state link stays invisible (same size) instead of flashing "Sign in"
// at someone who was signed in a moment ago.
export const ACCOUNT_HINT_ATTRIBUTE = 'data-account-hint';
// Set by the boot script when the entry also holds the person's name, so the
// header's placeholder chip (same size as the real account button) is drawn at
// first paint instead of an empty slot.
export const ACCOUNT_WHO_ATTRIBUTE = 'data-account-who';
export const PLACEHOLDER_ATTRIBUTE = 'data-account-placeholder';
export const WHO_NAME_MAX = 100;
export const WHO_INITIAL_MAX = 8;

// What the header chip shows; the person's own name, kept only in this tab's
// sessionStorage.
export interface RememberedWho {
  readonly name: string;
  readonly initial: string;
}

export interface RolesCacheStorage {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
  removeItem(key: string): void;
}

// Null in private mode or when the browser denies storage, where even reading
// the property can throw.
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
    value.every(
      (role) => typeof role === 'string' && KNOWN_ROLES.includes(role),
    )
  );
}

// The roles to draw tabs for, or null when there is nothing trustworthy to use.
export function parseRolesCache(
  raw: string | null,
  now: number,
): string[] | null {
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

function isWho(value: unknown): value is RememberedWho {
  if (typeof value !== 'object' || value === null) {
    return false;
  }
  const { name, initial } = value as Record<string, unknown>;
  return (
    typeof name === 'string' &&
    name.length > 0 &&
    name.length <= WHO_NAME_MAX &&
    typeof initial === 'string' &&
    initial.length > 0 &&
    initial.length <= WHO_INITIAL_MAX
  );
}

// The remembered name and initial, under the same freshness rules as the roles;
// null when absent.
export function readRememberedWho(
  storage: RolesCacheStorage | null,
  now: number,
): RememberedWho | null {
  try {
    const raw = storage?.getItem(ROLES_CACHE_KEY) ?? null;
    if (parseRolesCache(raw, now) === null || raw === null) {
      return null;
    }
    const { who } = JSON.parse(raw) as { who?: unknown };
    return isWho(who) ? who : null;
  } catch {
    return null;
  }
}

export function readRolesCache(
  storage: RolesCacheStorage | null,
  now: number,
): string[] | null {
  try {
    return parseRolesCache(storage?.getItem(ROLES_CACHE_KEY) ?? null, now);
  } catch {
    return null;
  }
}

// Stores role names, a time and the name and initial the header shows; never an
// email or id. A failure is fine, the cache is optional.
export function writeRolesCache(
  storage: RolesCacheStorage | null,
  roles: readonly string[],
  now: number,
  who?: RememberedWho,
): void {
  try {
    const known = roles.filter((role) => KNOWN_ROLES.includes(role));
    const entry =
      who !== undefined && isWho(who)
        ? { roles: known, at: now, who }
        : { roles: known, at: now };
    storage?.setItem(ROLES_CACHE_KEY, JSON.stringify(entry));
  } catch {
    // Storage full or blocked.
  }
}

export function clearRolesCache(storage: RolesCacheStorage | null): void {
  for (const key of [
    ROLES_CACHE_KEY,
    LOGBOOK_SNAPSHOT_KEY,
    LOGBOOK_SETTINGS_KEY,
  ]) {
    try {
      storage?.removeItem(key);
    } catch {
      // Nothing more to do; the next check clears it.
    }
  }
}

// True when a fresh answer changes which tabs are drawn, so the page corrects
// itself.
export function rolesDiffer(
  shown: readonly string[],
  fresh: readonly string[],
): boolean {
  return (
    shown.length !== fresh.length || shown.some((role) => !fresh.includes(role))
  );
}

// Inlined right after the tab bar, so it runs before first paint (an element
// can't be reached from
// <head>). Mirrors parseRolesCache and applyRoleVisibility; roles-cache.test.ts
// runs it against the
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
var who=c.who;
if(who&&typeof who.name==='string'&&who.name.length>0&&who.name.length<=${String(WHO_NAME_MAX)}&&typeof who.initial==='string'&&who.initial.length>0&&who.initial.length<=${String(WHO_INITIAL_MAX)}){
var chip=document.querySelector('[${PLACEHOLDER_ATTRIBUTE}]');
if(chip){chip.querySelector('[data-who-initial]').textContent=who.initial;chip.querySelector('[data-who-name]').textContent=who.name;root.setAttribute(${JSON.stringify(ACCOUNT_WHO_ATTRIBUTE)},'')}}
var apply=function(){
if(root.hasAttribute(${JSON.stringify(ROLES_CHECKED_ATTRIBUTE)}))return;
var gated=document.querySelectorAll(${JSON.stringify(ROLE_GATED_SELECTOR)});
for(var gatedIdx=0;gatedIdx<gated.length;gatedIdx++){
var showFor=gated[gatedIdx].getAttribute(${JSON.stringify(ROLES_ATTRIBUTE)});
var listed=(showFor!==null?showFor:(gated[gatedIdx].getAttribute(${JSON.stringify(HIDE_FOR_ATTRIBUTE)})||'')).split(/\\s+/);
var matches=listed.some(function(role){return c.roles.indexOf(role)>=0});
gated[gatedIdx].hidden=showFor!==null?!matches:matches;
}};
apply();document.addEventListener('DOMContentLoaded',apply);
}catch(e){}})();`.replace(/\n/g, '');
