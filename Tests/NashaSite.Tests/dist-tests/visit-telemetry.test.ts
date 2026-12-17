/*
 * Module Name
 *
 *      visit-telemetry.test.ts
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 3
 *      docs/architecture/common/visit-telemetry.md section 6
 *
 * Abstract
 *
 *      The visit beacon is on every built page, and no built page holds a
 *      visit, a place count or the Owner's card.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Run after `pnpm build`.
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';
import { builtPages, DIST } from './dist-pages';

const pages = builtPages();

function scriptsOf(html: string): string[] {
  return [...html.matchAll(/<script[^>]*\ssrc="(\/[^"]+\.js)"/g)].flatMap(
    (match) => {
      const src = match[1];
      return src === undefined ? [] : [src];
    },
  );
}

function inlineScriptsOf(html: string): string[] {
  return [
    ...html.matchAll(/<script(?![^>]*\ssrc=)[^>]*>([\s\S]*?)<\/script>/g),
  ].map((match) => match[1] ?? '');
}

// The page's scripts (inline ones too: a small script is inlined) and what they
// import, one level deep.
function codeOf(html: string): string {
  const linked: string[] = scriptsOf(html).map((src) => {
    const file = readFileSync(join(DIST, src), 'utf8');
    const imports = [...file.matchAll(/from"\.\/([^"]+\.js)"/g)].map((match) =>
      readFileSync(join(DIST, '_astro', match[1] ?? ''), 'utf8'),
    );
    return [file, ...imports].join('\n');
  });
  return [...inlineScriptsOf(html), ...linked].join('\n');
}

describe('visit beacon in built pages', () => {
  it('found pages to check', () => {
    expect(pages.length).toBeGreaterThan(0);
  });

  describe.each(pages.map((page) => [page.name, page.html]))(
    '%s',
    (_name, html) => {
      it('loads the beacon script, which posts to /api/visits', () => {
        const code = codeOf(html);
        expect(code).toContain('/api/visits');
        expect(code).toContain('pagehide');
      });

      it('holds no visit data and no Owner card', () => {
        expect(html).not.toContain('data-visits-card');
        expect(html).not.toContain('Visits to this site');
        // The beacon script itself names visibleMs; the page's own markup must
        // not.
        const markup = html.replace(/<script[\s\S]*?<\/script>/g, '');
        expect(markup).not.toMatch(/visibleMs|botVisits|topPlaces|isBot/);
      });

      it('has a beacon that reads no cookie and no storage', () => {
        const beacon = codeOf(html)
          .split('\n')
          .find((code) => code.includes('pagehide'));
        expect(beacon).toBeDefined();
        expect(beacon).not.toMatch(
          /document\.cookie|localStorage|sessionStorage/,
        );
      });
    },
  );
});
