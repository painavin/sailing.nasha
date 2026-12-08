// Rules for public/staticwebapp.config.json that a hand edit could break silently.
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';

interface Route {
  route: string;
  allowedRoles?: string[];
  headers?: Record<string, string>;
}

interface SwaConfig {
  routes: Route[];
  globalHeaders?: Record<string, string>;
}

const config = JSON.parse(
  readFileSync(join(import.meta.dirname, '..', '..', 'public', 'staticwebapp.config.json'), 'utf8'),
) as SwaConfig;

describe('staticwebapp.config.json', () => {
  // globalHeaders say `public, max-age=300`; a signed-in page must never sit in a shared cache.
  it.each(config.routes.filter((route) => route.allowedRoles))(
    'marks the role-gated route $route as no-store',
    (route) => {
      expect(route.headers?.['Cache-Control']).toBe('no-store');
    },
  );

  it('marks every API response no-store, since they can be per user', () => {
    const api = config.routes.find((route) => route.route === '/api/*');
    expect(api?.headers?.['Cache-Control']).toBe('no-store');
  });

  // Static Web Apps sends globalHeaders on its own sign-in redirects (the 302s from role-gated routes and
  // /.auth/complete). A cacheable 302 was replayed by the browser after sign-in and looped it (trial 2, test 8a).
  it('keeps the global Cache-Control uncacheable, so sign-in redirects are never replayed', () => {
    const cacheControl = config.globalHeaders?.['Cache-Control'] ?? '';
    expect(cacheControl).toMatch(/\bno-(cache|store)\b/);
    const maxAge = /max-age=(\d+)/.exec(cacheControl);
    expect(maxAge === null || Number(maxAge[1]) === 0).toBe(true);
  });

  it('has at least one role-gated route, so the check above is not vacuous', () => {
    expect(config.routes.some((route) => route.allowedRoles)).toBe(true);
  });
});
