/*
 * Module Name
 *
 *      no-local-tools.test.ts
 *
 * Abstract
 *
 *      The local splitter analyzer lives in Apps/NashaWeb/Local and is never
 *      part of the site: no built page, file or link may carry it. Run after
 *      `pnpm build`.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { existsSync, readdirSync, readFileSync, statSync } from 'node:fs';
import { join, relative } from 'node:path';
import { describe, expect, it } from 'vitest';
import { DIST, builtPages } from './dist-pages';

const FORBIDDEN_PATH = /(^|[\\/])(local|splitter)([\\/.-]|$)/i;
const FORBIDDEN_TEXT = [
  '/local/splitter',
  'Splitter analyzer',
  'splitter-analyzer',
  'Apps/NashaWeb/Local',
];

function allFiles(dir: string): string[] {
  return readdirSync(dir).flatMap((name) => {
    const path = join(dir, name);
    return statSync(path).isDirectory() ? allFiles(path) : [path];
  });
}

describe('the local splitter analyzer is not in the built site', () => {
  it('found a built site to check', () => {
    expect(existsSync(DIST)).toBe(true);
    expect(builtPages().length).toBeGreaterThan(0);
  });

  it('has no file or folder named local or splitter', () => {
    const names = allFiles(DIST).map((path) => relative(DIST, path));
    expect(names.filter((name) => FORBIDDEN_PATH.test(name))).toEqual([]);
  });

  describe.each(builtPages().map((page) => [page.name, page.html]))(
    '%s',
    (name, html) => {
      it('does not name the analyzer or its route', () => {
        for (const word of FORBIDDEN_TEXT) {
          expect(html, `${name} contains "${word}"`).not.toContain(word);
        }
      });
    },
  );

  it('has no script or style file that names the analyzer', () => {
    const assets = allFiles(DIST).filter((path) =>
      /\.(js|mjs|css|json|txt|xml)$/i.test(path),
    );
    const offenders = assets
      .filter((path) =>
        FORBIDDEN_TEXT.some((word) =>
          readFileSync(path, 'utf8').includes(word),
        ),
      )
      .map((path) => relative(DIST, path));
    expect(offenders).toEqual([]);
  });
});
