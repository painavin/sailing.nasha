/*
 * Module Name
 *
 *      no-general-plans.test.ts
 *
 * Reference
 *
 *      docs/architecture/boat/boat-data.md section 1
 *
 * Abstract
 *
 *      The general plans text is a setting the Owner edits, fetched in the
 *      browser; no built page may carry it, so crawlers and link previews never
 *      see one. Run after `pnpm build`.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import { builtPages } from './dist-pages';

const pages = builtPages();

// Catches the old sample sentence and a text node marked as plans text in any
// built page. It cannot catch an Owner's text that is typed into a page by
// hand, or the same words without the marker: the text is only ever fetched in
// the browser.
describe('no general plans text in built pages', () => {
  it('found pages to check', () => {
    expect(pages.length).toBeGreaterThan(0);
  });

  describe.each(pages.map((page) => [page.name, page.html]))(
    '%s',
    (name, html) => {
      it('carries neither the old sample sentence nor any plans text', () => {
        expect(html, `${name} has the old sample sentence`).not.toMatch(
          /heading south as the weather allows/i,
        );
        expect(html, `${name} has plans text`).not.toContain(
          'data-testid="general-plans"',
        );
      });
    },
  );

  it('keeps the where we are card as an island, so the text can only arrive in the browser', () => {
    const where = pages.find((page) => page.name === 'where-we-are/index.html');
    expect(where?.html).toContain('season-heading');
  });
});
