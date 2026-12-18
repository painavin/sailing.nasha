/*
 * Module Name
 *
 *      site-shell.test.ts
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md section 8
 *      docs/architecture/tracking/gps-fix-privacy.md section 1
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/site/public-site-values.md section 1
 *
 * Abstract
 *
 *      The site shell on every built page: the shared header, the tabs, the
 *      account control, and nothing signed-in, personal or precise built into a
 *      static page (CLAUDE.md, gps-fix-privacy section 1 and security section
 *      1).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { createHash } from 'node:crypto';
import { describe, expect, it } from 'vitest';
import { ROLES_CACHE_KEY, rolesBootScript } from '@site/lib/roles-cache';
import {
  activeTabFor,
  ROLES_ATTRIBUTE,
  signInHref,
  SITE_TABS,
} from '@site/lib/site-tabs';
import { builtPages, servedPath } from './dist-pages';

const pages = builtPages();
const TAB_PAGES = [
  '/',
  '/journal/',
  '/where-we-are/',
  '/stats/',
  '/the-boat/',
  '/our-story/',
];
const SITE_DESCRIPTION =
  'A 2020 Lagoon 42 catamaran, crewed by Navin, Shannon and two ship’s cats. Her hailing port is Seattle.';
const PUBLIC_TABS = SITE_TABS.filter((tab) => tab.roles === undefined);
const PRIVATE_TABS = SITE_TABS.filter((tab) => tab.roles !== undefined);

function siteNav(html: string): string {
  return /<nav aria-label="Site"[\s\S]*?<\/nav>/.exec(html)?.[0] ?? '';
}

// The <li> that holds the link to href, with its attributes.
function tabItem(nav: string, href: string): string {
  const items = nav.match(/<li\b[^>]*>[\s\S]*?<\/li>/g) ?? [];
  return items.find((item) => item.includes(`href="${href}"`)) ?? '';
}

function text(html: string, tag: string): string | undefined {
  return new RegExp(`<${tag}>([\\s\\S]*?)</${tag}>`).exec(html)?.[1]?.trim();
}

describe('site pages', () => {
  it.each([...TAB_PAGES, '/admin/'])('builds %s', (path) => {
    expect(pages.map((page) => servedPath(page.name))).toContain(path);
  });

  it('gives every page its own title and description', () => {
    const titles = pages.map((page) => text(page.html, 'title'));
    const descriptions = pages.map(
      (page) =>
        /<meta name="description" content="([^"]*)"/.exec(page.html)?.[1],
    );

    expect(new Set(titles).size).toBe(pages.length);
    // The site's default sentence is also the Where we are description, so
    // exactly those two pages share one.
    const shared = descriptions.filter(
      (description) => description === SITE_DESCRIPTION,
    );
    expect(shared).toHaveLength(2);
    expect(new Set(descriptions).size).toBe(pages.length - 1);
  });

  it('describes the boat on the home and Where we are pages without a cruising region', () => {
    const where = pages.find(
      (page) => servedPath(page.name) === '/where-we-are/',
    );
    const home = pages.find((page) => servedPath(page.name) === '/');

    for (const page of [where, home]) {
      expect(page?.html).toContain(
        `<meta name="description" content="${SITE_DESCRIPTION}"`,
      );
    }
    expect(SITE_DESCRIPTION).not.toMatch(/florida|cruising/i);
  });
});

describe.each(pages.map((page) => [servedPath(page.name), page.html]))(
  '%s',
  (path, html) => {
    const nav = siteNav(html);
    const active = SITE_TABS.find((tab) => tab.id === activeTabFor(path));

    it('uses the shared header with the site tabs', () => {
      expect(html.match(/<header id="site-header"/g)).toHaveLength(1);
      expect(html.match(/<nav aria-label="Site"/g)).toHaveLength(1);
      for (const tab of PUBLIC_TABS) {
        expect(nav, tab.label).toContain(`href="${tab.href}"`);
      }
    });

    it('marks its own tab, and only that one, as the current page', () => {
      const current = [
        ...nav.matchAll(/<a href="([^"]*)" aria-current="page"/g),
      ].map((m) => m[1]);

      expect(current).toEqual(active ? [active.href] : []);
    });

    it('hides Logbook and Admin until sign-in shows a role, except on their own pages', () => {
      for (const tab of PRIVATE_TABS) {
        const item = tabItem(nav, tab.href);
        expect(item, tab.label).not.toBe('');
        if (tab.id === active?.id) {
          expect(item).not.toContain(ROLES_ATTRIBUTE);
        } else {
          expect(item).toMatch(
            new RegExp(`${ROLES_ATTRIBUTE}="${(tab.roles ?? []).join(' ')}"`),
          );
          expect(item).toMatch(/<li\b[^>]*\shidden[\s>]/);
        }
      }
    });

    it('runs the tab-roles boot script after the tabs and inside the CSP', () => {
      const hash = `'sha256-${createHash('sha256').update(rolesBootScript).digest('base64')}'`;
      const policy =
        /<meta http-equiv="content-security-policy" content="([^"]*)"/i.exec(
          html,
        )?.[1];

      // /where-we-are/ runs it once more after its gated cards, so they are
      // settled before first paint.
      expect(html.split(rolesBootScript)).toHaveLength(
        html.includes('data-crew-cards') ? 3 : 2,
      );
      expect(
        html.match(
          new RegExp(`sessionStorage\\.getItem\\("${ROLES_CACHE_KEY}"\\)`, 'g'),
        ),
      ).toHaveLength(html.includes('data-crew-cards') ? 2 : 1);
      // Right after the nav, so it runs before the browser paints the tab bar.
      expect(html.indexOf(rolesBootScript)).toBeGreaterThan(
        html.indexOf('</nav>'),
      );
      expect(html.indexOf(rolesBootScript)).toBeLessThan(
        html.indexOf('</header>'),
      );
      expect(policy ?? '').toContain(hash);
    });

    it('builds every role-gated element hidden', () => {
      const gated = html.match(
        new RegExp(`<[a-z]+\\b[^>]*\\s${ROLES_ATTRIBUTE}="[^"]*"[^>]*>`, 'g'),
      );

      for (const tag of gated ?? []) {
        expect(tag).toMatch(/\shidden[\s>=]/);
      }
    });

    it('is built signed out: a Sign in link that comes back here, and no account menu', () => {
      const signIn =
        /<a href="(\/\.auth\/login\/entra\?[^"]*)"[^>]*>Sign in<\/a>/.exec(
          html,
        )?.[1];

      expect(signIn).toBeDefined();
      if (!path.startsWith('/404')) {
        expect(signIn).toBe(signInHref(path));
      }
      expect(html).not.toContain('Account menu, signed in as');
    });

    it('has no email addresses in it', () => {
      expect(html).not.toMatch(/[\w.+-]+@[\w-]+\.[a-z]{2,}/i);
    });

    // The public sees a region only, so no text reads like a latitude or
    // longitude to 4+ decimals.
    it('has no precise coordinates in its text', () => {
      const visible = html
        .replace(/<(script|style)\b[\s\S]*?<\/\1>/g, ' ')
        .replace(/<[^>]*>/g, ' ');

      expect(visible).not.toMatch(/-?\d{1,3}\.\d{4,}/);
      expect(visible).not.toMatch(/\d{1,3}°\s*\d{1,2}(\.\d+)?′/);
    });
  },
);
