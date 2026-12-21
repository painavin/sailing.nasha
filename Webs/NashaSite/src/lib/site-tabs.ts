/*
 * Module Name
 *
 *      site-tabs.ts
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md section 8
 *      docs/architecture/people/people.md section 5
 *
 * Abstract
 *
 *      The site's tabs and the sign-in links in the header. Hiding a tab is
 *      cosmetic only: route rules gate the pages and NashaApi checks the area
 *      and role on every request.
 *
 * Author
 *
 *      Navin Pai
 *
 */

export type TabId =
  | 'home'
  | 'journal'
  | 'where'
  | 'stats'
  | 'boat'
  | 'story'
  | 'logbook'
  | 'admin';

export interface SiteTab {
  readonly id: TabId;
  readonly label: string;
  readonly href: string;
  // Roles that see the tab; undefined means everyone. Same lists as the route
  // rules.
  readonly roles?: readonly string[];
}

// The site roles, lowest first (Public and Guest sit below Crew). Each role
// includes the ones before it; the server's RoleRules is the same order.
export const ROLE_ORDER = ['crew', 'lookout', 'editor', 'owner'] as const;
export type SiteRole = (typeof ROLE_ORDER)[number];

// The role and every role above it.
export function rolesAtLeast(role: SiteRole): readonly SiteRole[] {
  return ROLE_ORDER.slice(ROLE_ORDER.indexOf(role));
}

// True when any of the roles is the given one or above it.
export function hasRoleAtLeast(
  roles: readonly string[],
  role: SiteRole,
): boolean {
  return rolesAtLeast(role).some((allowed) => roles.includes(allowed));
}

export const LOGBOOK_ROLES = rolesAtLeast('crew');
// Who sees the exact position (the crew cards on Where we are): Crew and up.
export const LOCATION_ROLES = rolesAtLeast('crew');
export const ADMIN_ROLES = rolesAtLeast('owner');

export const SITE_TABS: readonly SiteTab[] = [
  { id: 'home', label: 'Home', href: '/' },
  { id: 'journal', label: 'Journal', href: '/journal/' },
  { id: 'where', label: 'Where we are', href: '/where-we-are/' },
  { id: 'stats', label: 'Stats', href: '/stats/' },
  { id: 'boat', label: 'The boat', href: '/the-boat/' },
  { id: 'story', label: 'Our story', href: '/our-story/' },
  { id: 'logbook', label: 'Logbook', href: '/logbook/', roles: LOGBOOK_ROLES },
  { id: 'admin', label: 'Admin', href: '/admin/', roles: ADMIN_ROLES },
];

export const ACCOUNT_PATH = '/account/';
export const SIGN_OUT_PATH = '/.auth/logout?post_logout_redirect_uri=/';
const SIGN_IN_BASE = '/.auth/login/entra?post_login_redirect_uri=';

// Only our own paths come back after sign-in, with at most a plain query
// (/logbook/project/?id=…): no other host, no "//" or "\", no fragment.
// Anything else goes home.
const SAFE_RETURN_PATH = /^\/(?![/\\])[A-Za-z0-9\-._~/]*$/;
const SAFE_RETURN_QUERY = /^\?[A-Za-z0-9\-._~=&%+]*$/;

export function safeReturnPath(returnTo: string): string {
  const queryAt = returnTo.indexOf('?');
  const path = queryAt === -1 ? returnTo : returnTo.slice(0, queryAt);
  const query = queryAt === -1 ? '' : returnTo.slice(queryAt);
  const safe =
    SAFE_RETURN_PATH.test(path) &&
    (query === '' || SAFE_RETURN_QUERY.test(query));
  return safe ? `${path}${query === '?' ? '' : query}` : '/';
}

// Encoded, so the page's own query stays inside the one parameter; slashes are
// left readable.
export function signInHref(returnTo: string): string {
  return (
    SIGN_IN_BASE +
    encodeURIComponent(safeReturnPath(returnTo)).replace(/%2F/g, '/')
  );
}

export function canSeeTab(tab: SiteTab, roles: readonly string[]): boolean {
  return (
    tab.roles === undefined || tab.roles.some((role) => roles.includes(role))
  );
}

// The tab a page belongs to, by its path: /logbook/project/ is in Logbook. Home
// matches only "/".
export function activeTabFor(pathname: string): TabId | undefined {
  const path = pathname.endsWith('/') ? pathname : `${pathname}/`;
  return SITE_TABS.find((tab) =>
    tab.href === '/' ? path === '/' : path.startsWith(tab.href),
  )?.id;
}

// Elements shown only to some roles carry this attribute: a space-separated
// role list.
export const ROLES_ATTRIBUTE = 'data-show-for';

// The opposite: elements shown to everyone except these roles (the public
// stand-in for a crew-only card, same size).
export const HIDE_FOR_ATTRIBUTE = 'data-hide-for';

// Every element either attribute gates.
export const ROLE_GATED_SELECTOR = `[${ROLES_ATTRIBUTE}],[${HIDE_FOR_ATTRIBUTE}]`;

export function rolesFromAttribute(value: string | null): string[] {
  return (value ?? '').split(/\s+/).filter((role) => role !== '');
}

export interface RoleGated {
  getAttribute(name: string): string | null;
  // HTMLElement's own type, which also allows "until-found".
  hidden: boolean | string;
}

// Reveals or hides each role-gated element for the signed-in person's roles
// (signed out: none).
export function applyRoleVisibility(
  elements: Iterable<RoleGated>,
  roles: readonly string[],
): void {
  for (const element of elements) {
    const showFor = element.getAttribute(ROLES_ATTRIBUTE);
    const hideFor = element.getAttribute(HIDE_FOR_ATTRIBUTE);
    const listed = rolesFromAttribute(showFor ?? hideFor);
    const matches = listed.some((role) => roles.includes(role));
    // Neither attribute: nothing says who may see it, so it stays hidden.
    element.hidden = showFor === null && hideFor !== null ? matches : !matches;
  }
}

// Fired on document after the role-gated tabs change, so the tab bar can redo
// its edge fades.
export const TABS_CHANGED_EVENT = 'nasha:tabs-changed';
