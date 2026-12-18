/*
 * Module Name
 *
 *      file-headers.test.ts
 *
 * Abstract
 *
 *      Every TypeScript and TSX file of the site and of its tests starts with
 *      the standard header (Module Name, Abstract, Author), and every .astro
 *      file with a frontmatter carries it at the top of that frontmatter.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { readFileSync, readdirSync } from 'node:fs';
import { join, relative } from 'node:path';
import { describe, expect, it } from 'vitest';

const REPO = join(import.meta.dirname, '..', '..', '..');
const ROOTS = [
  join(REPO, 'Webs', 'NashaSite', 'src'),
  join(REPO, 'Tests', 'NashaSite.Tests'),
];
const GENERATED = ['src/api/schema.d.ts'];
const SKIPPED_FOLDERS = ['node_modules', 'test-results'];

function sourceFiles(dir: string): string[] {
  return readdirSync(dir, { withFileTypes: true }).flatMap((entry) => {
    const path = join(dir, entry.name);
    if (entry.isDirectory()) {
      return SKIPPED_FOLDERS.includes(entry.name) ? [] : sourceFiles(path);
    }
    return /\.(tsx?|astro)$/.test(entry.name) ? [path] : [];
  });
}

function startsWithHeader(text: string, astro: boolean): boolean {
  const lines = text.split('\n');
  const first = astro ? 1 : 0;
  if (astro && lines[0] !== '---') {
    return true;
  }
  const head = lines.slice(first, first + 40).join('\n');
  return (
    lines[first] === '/*' &&
    head.includes(' * Module Name') &&
    head.includes(' * Abstract') &&
    head.includes(' * Author')
  );
}

describe('file headers', () => {
  it('starts every site and test file with the standard header', () => {
    const missing = ROOTS.flatMap(sourceFiles)
      .filter(
        (path) => !GENERATED.some((generated) => path.endsWith(generated)),
      )
      .filter(
        (path) =>
          !startsWithHeader(
            readFileSync(path, 'utf8'),
            path.endsWith('.astro'),
          ),
      )
      .map((path) => relative(REPO, path));
    expect(missing).toEqual([]);
  });
});
