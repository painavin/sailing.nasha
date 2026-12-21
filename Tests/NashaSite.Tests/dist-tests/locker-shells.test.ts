/*
 * Module Name
 *
 *      locker-shells.test.ts
 *
 * Reference
 *
 *      docs/architecture/site/locker.md section 7
 *
 * Abstract
 *
 *      The two Captain's Locker pages are shells: no guide text is built in,
 *      the sheet page carries the print stylesheet and is kept out of search
 *      engines, the Locker list stays indexable, nothing loads from outside,
 *      and the Boat page links to /locker/. Run after `pnpm build`.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import { builtPages } from './dist-pages';

const pages = builtPages();

function page(name: string): string {
  const found = pages.find((entry) => entry.name === name);
  if (found === undefined) {
    throw new Error(`${name} was not built`);
  }
  return found.html;
}

const LOCKER = ['locker/index.html', 'locker/guide/index.html'];

describe('locker shells', () => {
  it('builds both pages', () => {
    for (const name of LOCKER) {
      expect(page(name)).toContain('<main');
    }
  });

  it('holds no guide in any built page: no card, no sheet, no post text', () => {
    for (const name of LOCKER) {
      const html = page(name);
      expect(html, `${name} has a card`).not.toContain('<article');
      expect(html, `${name} has a post body`).not.toContain(
        'class="post-prose',
      );
      expect(html, `${name} has a sheet`).not.toContain('class="sheet-banner');
    }
  });

  it('carries the print stylesheet on the sheet page only', () => {
    const html = page('locker/guide/index.html');
    expect(html).toContain('@page');
    expect(html).toMatch(/Letter/);
    expect(html).toContain('print-color-adjust');
    expect(page('locker/index.html')).not.toContain('@page');
    expect(page('journal/index.html')).not.toContain('@page');
  });

  it('keeps the sheet page out of the index and the Locker list in it', () => {
    const sheet = page('locker/guide/index.html');
    expect(sheet).toContain('<meta name="robots" content="noindex">');
    expect(sheet).not.toContain('rel="canonical"');
    expect(page('locker/index.html')).toContain('rel="canonical"');
  });

  it('shows the Write a guide link to nobody until the roles are known', () => {
    expect(page('locker/index.html')).toMatch(
      /<p[^>]*data-show-for="editor owner"[^>]*hidden[^>]*>\s*<a[^>]*href="\/journal\/edit\/\?new=guide"/,
    );
  });

  it('loads no outside font, script or image', () => {
    for (const name of LOCKER) {
      const html = page(name);
      // Anything the page fetches: scripts, images, and the stylesheets,
      // fonts and preloads it links (not a canonical or a link to follow).
      const fetched = [
        ...html.matchAll(
          /<(?:script|img|link\b[^>]*rel="(?:stylesheet|preload|modulepreload|icon)")[^>]*>/g,
        ),
      ].map((tag) => tag[0]);
      const loads = fetched.filter((tag) =>
        /(?:src|href)="https?:\/\//.test(tag),
      );
      expect(loads, `${name} loads from outside`).toEqual([]);
    }
  });

  it('puts the Locker card above Equipment and has no refits card', () => {
    const html = page('the-boat/index.html');
    const locker = html.indexOf('id="locker-title"');
    expect(locker).toBeGreaterThan(-1);
    expect(locker).toBeLessThan(html.indexOf('id="equipment-title"'));
    expect(html).not.toMatch(/refit/i);
  });

  it('is linked from the Boat page', () => {
    expect(page('the-boat/index.html')).toMatch(
      /<a[^>]*href="\/locker\/"[^>]*>\s*Open the Captain’s Locker/,
    );
  });
});
