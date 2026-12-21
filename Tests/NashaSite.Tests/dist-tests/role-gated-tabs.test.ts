/*
 * Module Name
 *
 *      role-gated-tabs.test.ts
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/site/site-design.md section 8
 *
 * Abstract
 *
 *      The role order Public, Crew, Lookout, Editor, Owner on every built
 *      page: the Logbook tab is for Crew and up, Admin for the Owner only.
 *      Run after `pnpm build`.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import { builtPages } from './dist-pages';

const pages = builtPages().filter((entry) => entry.html.includes('<nav'));

function showFor(html: string, href: string): string | undefined {
  const pattern = new RegExp(
    `<li[^>]*data-show-for="([^"]*)"[^>]*><a href="${href}"`,
  );
  return pattern.exec(html)?.[1];
}

describe('role-gated tabs', () => {
  it('has pages with the tabs to check', () => {
    expect(
      pages.some((entry) => showFor(entry.html, '/logbook/') !== undefined),
    ).toBe(true);
  });

  it.each(pages.map((entry) => [entry.name, entry.html] as const))(
    'gates the Logbook tab to Crew and up and Admin to the Owner on %s',
    (_name, html) => {
      const logbook = showFor(html, '/logbook/');
      const admin = showFor(html, '/admin/');
      if (logbook !== undefined) {
        expect(logbook).toBe('crew lookout editor owner');
      }
      if (admin !== undefined) {
        expect(admin).toBe('owner');
      }
    },
  );
});
