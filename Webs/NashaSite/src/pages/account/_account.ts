/*
 * Module Name
 *
 *      _account.ts
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 5
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      Account page logic, kept out of the page so Vitest can test it. The
 *      leading underscore keeps Astro from routing it.
 *
 * Author
 *
 *      Navin Pai
 *
 */

export const AUTH_ME_PATH = '/.auth/me';
export const API_ME_PATH = '/api/me';

// One provider, External ID with an email code; roles are Entra app roles.
export const SIGN_IN_PATH =
  '/.auth/login/entra?post_login_redirect_uri=/account/%3Ffrom%3Dsignin';

const BUILT_IN_ROLES = new Set(['anonymous', 'authenticated']);

export interface Claim {
  typ: string;
  val: string;
}

export interface ClientPrincipal {
  identityProvider: string;
  userDetails: string;
  userRoles: string[];
  claims: Claim[];
}

// What NashaApi says: the app roles Static Web Apps set at sign-in, as the
// server checks them on every request.
export interface ApiMe {
  signedIn: boolean;
  // The caller's own object id, which the Owner can look up in the Entra admin
  // center.
  id: string | null;
  roles: string[];
}

export type FetchLike = (
  input: string,
  init?: RequestInit,
) => Promise<Response>;

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function isStringArray(value: unknown): value is string[] {
  return (
    Array.isArray(value) && value.every((item) => typeof item === 'string')
  );
}

function isClaim(value: unknown): value is Claim {
  if (!isRecord(value)) {
    return false;
  }
  const { typ, val } = value;
  return typeof typ === 'string' && typeof val === 'string';
}

// Null for signed out and for anything not shaped like Static Web Apps' answer.
export function parseAuthMe(body: unknown): ClientPrincipal | null {
  if (!isRecord(body)) {
    return null;
  }
  const { clientPrincipal } = body;
  if (!isRecord(clientPrincipal)) {
    return null;
  }
  const {
    identityProvider,
    userDetails,
    userRoles,
    claims = [],
  } = clientPrincipal;
  if (
    typeof identityProvider !== 'string' ||
    typeof userDetails !== 'string' ||
    !isStringArray(userRoles) ||
    !Array.isArray(claims)
  ) {
    return null;
  }
  return {
    identityProvider,
    userDetails,
    userRoles,
    claims: claims.filter(isClaim),
  };
}

export function parseApiMe(body: unknown): ApiMe | null {
  if (!isRecord(body)) {
    return null;
  }
  const { signedIn, id = null, roles } = body;
  if (
    typeof signedIn !== 'boolean' ||
    !isStringArray(roles) ||
    (id !== null && typeof id !== 'string')
  ) {
    return null;
  }
  return { signedIn, id, roles };
}

function claim(
  principal: ClientPrincipal,
  ...types: string[]
): string | undefined {
  return principal.claims.find(
    (item) => types.includes(item.typ) && item.val.trim() !== '',
  )?.val;
}

const EMAIL_CLAIM_TYPES = [
  'email',
  'emails',
  'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress',
];

// The person's own name or email; userDetails is their object id, which means
// nothing to them.
export function displayName(principal: ClientPrincipal): string {
  return (
    claim(principal, 'name') ??
    claim(principal, ...EMAIL_CLAIM_TYPES) ??
    principal.userDetails
  );
}

const EMAIL_SHAPE = /^[^\s@<>"]+@[^\s@<>"]+\.[^\s@<>"]+$/;

// An `emails` claim can arrive as a JSON array in one string.
function candidates(value: string): string[] {
  const trimmed = value.trim();
  if (trimmed.startsWith('[')) {
    try {
      const parsed: unknown = JSON.parse(trimmed);
      return isStringArray(parsed) ? parsed : [];
    } catch {
      return [];
    }
  }
  return [trimmed];
}

function asEmail(value: string): string | null {
  const trimmed = value.trim();
  return EMAIL_SHAPE.test(trimmed) ? trimmed : null;
}

// The person's own address, from /.auth/me only (people section 1 and
// observability section 1: no API response carries one). userDetails can be a
// GUID sign-in name at the tenant's .onmicrosoft.com domain, which isn't theirs
// to see.
export function pickEmail(principal: ClientPrincipal): string | null {
  for (const item of principal.claims) {
    if (EMAIL_CLAIM_TYPES.includes(item.typ)) {
      for (const candidate of candidates(item.val)) {
        const found = asEmail(candidate);
        if (found !== null) {
          return found;
        }
      }
    }
  }
  const fromDetails = asEmail(principal.userDetails);
  return fromDetails !== null &&
    !fromDetails.toLowerCase().endsWith('.onmicrosoft.com')
    ? fromDetails
    : null;
}

export function siteRoles(principal: ClientPrincipal): string[] {
  return principal.userRoles.filter((role) => !BUILT_IN_ROLES.has(role));
}

const ROLE_LABELS: Record<string, string> = {
  crew: 'Crew',
  lookout: 'Lookout',
  editor: 'Editor',
  owner: 'Owner',
  guest: 'Guest',
};

// Signed in with no app role. 'guest' comes from the server; none at all counts
// too.
export function isGuest(roles: readonly string[]): boolean {
  return roles.every((role) => role === 'guest');
}

export const GUEST_MESSAGE =
  "Thanks for signing up. You don't have access yet; Navin will give you a role. You can sign out below.";

export function describeRoles(roles: readonly string[]): string {
  return roles.length === 0
    ? 'none'
    : roles.map((role) => ROLE_LABELS[role] ?? role).join(', ');
}

// Never throws: a failure (or an abort) reads as null, and the page says it
// couldn't check.
export async function fetchJson(
  fetchFn: FetchLike,
  path: string,
  signal?: AbortSignal,
): Promise<unknown> {
  try {
    const response = await fetchFn(path, {
      headers: { Accept: 'application/json' },
      credentials: 'same-origin',
      ...(signal === undefined ? {} : { signal }),
    });
    return response.ok ? ((await response.json()) as unknown) : null;
  } catch {
    return null;
  }
}
