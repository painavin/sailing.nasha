/*
 * Module Name
 *
 *      swa-config.test.ts
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md section 8
 *      docs/architecture/settings/settings.md section 4
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/people/people.md section 3
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/site/journal-design.md section 1
 *      docs/architecture/common/mcp-connector.md section 4
 *
 * Abstract
 *
 *      Rules for public/staticwebapp.config.json that a hand edit could break
 *      silently.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';
import { BASEMAP_PRECONNECT_ORIGIN } from '@site/components/map/basemap-warm';
import { ADMIN_ROLES, LOGBOOK_ROLES } from '@site/lib/site-tabs';

interface Route {
  route: string;
  allowedRoles?: string[];
  redirect?: string;
  rewrite?: string;
  statusCode?: number;
  headers?: Record<string, string>;
}

interface SwaConfig {
  routes: Route[];
  responseOverrides?: Record<
    string,
    { redirect?: string; rewrite?: string; statusCode?: number }
  >;
  globalHeaders?: Record<string, string>;
}

const config = JSON.parse(
  readFileSync(
    join(
      import.meta.dirname,
      '..',
      '..',
      '..',
      '..',
      'Webs',
      'NashaSite',
      'public',
      'staticwebapp.config.json',
    ),
    'utf8',
  ),
) as SwaConfig;

describe('staticwebapp.config.json', () => {
  // A signed-in page must never sit in any cache, whatever the global header
  // says. The one exception is the logbook's static shell: it holds no data, so
  // it is revalidated, not refused, which lets the browser's back/forward cache
  // keep it.
  it.each(
    config.routes.filter(
      (route) => route.allowedRoles && route.route !== '/logbook*',
    ),
  )('marks the role-gated route $route as no-store', (route) => {
    expect(route.headers?.['Cache-Control']).toBe('no-store');
  });

  it('revalidates the logbook shell on every visit and never lets a shared cache keep it', () => {
    const logbook = config.routes.find((route) => route.route === '/logbook*');
    expect(logbook?.headers?.['Cache-Control']).toBe('private, no-cache');
    expect(logbook?.allowedRoles).toEqual([
      'crew',
      'lookout',
      'editor',
      'owner',
    ]);
  });

  // The settings page used to be /admin/settings/; the one address is /admin/.
  // The redirect keeps the owner gate and sits before /admin* so it is the rule
  // that matches.
  it('sends the old /admin/settings address to /admin/, owner only', () => {
    const old = config.routes.findIndex(
      (route) => route.route === '/admin/settings*',
    );
    const admin = config.routes.findIndex((route) => route.route === '/admin*');
    expect(old).toBeGreaterThanOrEqual(0);
    expect(old).toBeLessThan(admin);
    expect(config.routes[old]).toMatchObject({
      allowedRoles: ['owner'],
      redirect: '/admin/',
      statusCode: 301,
    });
    expect(config.routes[admin]?.allowedRoles).toEqual(['owner']);
  });

  // The connector's standard metadata addresses sit outside /api, so a rule
  // sends them to the function; it is public and cached only briefly.
  it('rewrites the OAuth protected-resource addresses to the connector metadata, public and briefly cached', () => {
    const rule = config.routes.find(
      (route) => route.route === '/.well-known/oauth-protected-resource*',
    );
    expect(rule?.rewrite).toBe('/api/mcp/resource-metadata');
    expect(rule?.allowedRoles).toBeUndefined();
    const cacheControl = rule?.headers?.['Cache-Control'] ?? '';
    const maxAge = /max-age=(\d+)/.exec(cacheControl);
    expect(Number(maxAge?.[1])).toBeLessThanOrEqual(300);
  });

  it('marks every API response no-store, since they can be per user', () => {
    const api = config.routes.find((route) => route.route === '/api/*');
    expect(api?.headers?.['Cache-Control']).toBe('no-store');
  });

  // The timelapse URLs answer differently by role (exact Legs for crew, the
  // public passages for everyone else), so no rule may make them cacheable:
  // they fall under the /api/* no-store rule and are open to everyone (no
  // allowedRoles).
  it.each(['/api/timelapse/years', '/api/timelapse/years/2026'])(
    'never caches %s and does not gate it by role',
    (path) => {
      const matching = config.routes.filter(
        (route) =>
          route.route === path ||
          (route.route.endsWith('*') &&
            path.startsWith(route.route.slice(0, -1))),
      );
      expect(matching.map((route) => route.route)).toEqual(['/api/*']);
      expect(matching[0]?.allowedRoles).toBeUndefined();
    },
  );

  // Static Web Apps sends globalHeaders on its own sign-in redirects (the 302s
  // from role-gated routes and /.auth/complete). A cacheable 302 was replayed
  // by the browser after sign-in and looped it (trial 2, test 8a).
  it('keeps the global Cache-Control uncacheable, so sign-in redirects are never replayed', () => {
    const cacheControl = config.globalHeaders?.['Cache-Control'] ?? '';
    expect(cacheControl).toMatch(/\bno-(cache|store)\b/);
    const maxAge = /max-age=(\d+)/.exec(cacheControl);
    expect(maxAge === null || Number(maxAge[1]) === 0).toBe(true);
  });

  it('has at least one role-gated route, so the check above is not vacuous', () => {
    expect(config.routes.some((route) => route.allowedRoles)).toBe(true);
  });

  // Architecture §4's area table.
  it.each([
    ['/logbook*', ['crew', 'lookout', 'editor', 'owner']],
    // The post editor: Editor and Owner.
    ['/journal/edit*', ['editor', 'owner']],
    ['/admin*', ['owner']],
    ['/account*', ['authenticated']],
    ['/alerts/*', ['crew', 'lookout', 'editor', 'owner']],
    ['/api/alerts/pushover/*', ['crew', 'lookout', 'editor', 'owner']],
    ['/api/alerts*', ['owner']],
    // Only the Owner sets a Stay's kind or hides a passage; the server checks
    // the same role (StayKindApi.CheckAccess).
    ['/api/tracking/stays/*', ['owner']],
    ['/api/tracking/passages/*', ['owner']],
  ])('gates %s to %j', (route, roles) => {
    expect(
      config.routes.find((rule) => rule.route === route)?.allowedRoles,
    ).toEqual(roles);
  });

  // Guest holds the public's rights. Only the account page, open to every
  // signed-in person, may admit it; no route may name 'guest'. The Lookout
  // is named wherever Crew is (it includes Crew) and nowhere else.
  it('names no guest anywhere and the lookout exactly where it names crew, so a Guest reaches only what the public and every signed-in person do', () => {
    for (const rule of config.routes) {
      expect(rule.allowedRoles ?? []).not.toContain('guest');
      expect(rule.allowedRoles ?? []).not.toContain('shorecontact');
    }
    expect(
      config.routes
        .filter((rule) => rule.allowedRoles?.includes('lookout'))
        .map((rule) => rule.route),
    ).toEqual([
      '/alerts/*',
      '/logbook*',
      '/api/tracking/segments',
      '/api/tracking/latest',
      '/api/alerts/pushover/*',
    ]);
    expect(
      config.routes
        .filter((rule) => rule.allowedRoles?.includes('crew'))
        .map((rule) => rule.route),
    ).toEqual(
      config.routes
        .filter((rule) => rule.allowedRoles?.includes('lookout'))
        .map((rule) => rule.route),
    );
    const open = config.routes.filter((rule) =>
      rule.allowedRoles?.includes('authenticated'),
    );
    expect(open.map((rule) => rule.route)).toEqual(['/account*']);
  });

  // A signed-in person without the role (a Guest at /logbook) goes home, not to
  // an error page, and the redirect opens no route; the 401 for a signed-out
  // visitor still goes to sign-in.
  it('sends a signed-in person refused a route home with a redirect, not an error page', () => {
    expect(config.responseOverrides?.['403']).toEqual({
      redirect: '/',
      statusCode: 302,
    });
    expect(config.responseOverrides?.['401']?.redirect).toMatch(
      /^\/\.auth\/login\/entra\?/,
    );
  });

  // The header sign-in link and the sign-up email carry the arrival marker to
  // the account page.
  it('keeps /account* the only route open to every signed-in person, so the marker page loads for a Guest', () => {
    const account = config.routes.find((rule) => rule.route === '/account*');
    expect(account?.allowedRoles).toEqual(['authenticated']);
  });

  // The header shows the Logbook and Admin tabs for the same roles the route
  // rules let in.
  it('shows the signed-in tabs to the roles their route rules allow', () => {
    const roles = (route: string) =>
      config.routes.find((rule) => rule.route === route)?.allowedRoles;
    expect([...LOGBOOK_ROLES]).toEqual(roles('/logbook*'));
    expect([...ADMIN_ROLES]).toEqual(roles('/admin*'));
  });

  // Photo and PDF uploads PUT to, and previews read from, our own media
  // container, so both CSP halves allow it.
  it('lets the page upload to and read from the media container, and nowhere else', () => {
    const csp = config.globalHeaders?.['Content-Security-Policy'] ?? '';
    const blobHost = 'https://svnashastorage.blob.core.windows.net';
    expect(csp).toContain(`connect-src 'self' ${blobHost};`);
    expect(csp).toContain(`img-src 'self' data: blob: ${blobHost};`);
  });

  // The early basemap warm-up preconnects to this origin before the token says
  // where the map is (basemap-warm.ts).
  it('allows the origin the basemap warm-up preconnects to', () => {
    const csp = config.globalHeaders?.['Content-Security-Policy'] ?? '';
    expect(csp).toContain(`connect-src 'self' ${BASEMAP_PRECONNECT_ORIGIN};`);
  });

  // The zone dialog asks the browser where it is, once, to start its map there;
  // every other feature stays off.
  it('allows geolocation for this site only and keeps the other features off', () => {
    expect(config.globalHeaders?.['Permissions-Policy']).toBe(
      'camera=(), microphone=(), geolocation=(self), payment=(), usb=(), browsing-topics=()',
    );
  });
});
