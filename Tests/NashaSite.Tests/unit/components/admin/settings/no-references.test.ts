/*
 * Module Name
 *
 *      no-references.test.ts
 *
 * Abstract
 *
 *      Developer references (decision numbers, requirement ids, "see the
 *      guide") belong in code comments and the docs, never on the page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';
import { sampleChanges, sampleResponse } from './fixtures';

const WORDS =
  /decisions?\s*#?\s*\d|\bdocs?\/|see the (guide|doc|plan)|\bguide\b/i;
// A requirement id (a capital letter or two followed by digits); lower-case
// words with digits (720p) are not.
const REQUIREMENT_ID = /\b[A-Z]{1,2}\d{1,2}\b/;

function strings(value: unknown): string[] {
  if (typeof value === 'string') {
    return [value];
  }
  if (Array.isArray(value)) {
    return value.flatMap(strings);
  }
  if (typeof value === 'object' && value !== null) {
    return Object.values(value).flatMap(strings);
  }
  return [];
}

const isReference = (text: string) =>
  WORDS.test(text) || REQUIREMENT_ID.test(text);

describe('the settings page shows no developer references', () => {
  it('has none in the sample API answers the page and the e2e specs use', () => {
    const shown = [...strings(sampleResponse()), ...strings(sampleChanges)];
    expect(shown.filter(isReference)).toEqual([]);
  });

  it('has none in the text the components render (comments are not text)', () => {
    const dir = join(
      import.meta.dirname,
      '..',
      '..',
      '..',
      '..',
      '..',
      '..',
      'Webs',
      'NashaSite',
      'src',
      'components',
      'admin',
      'settings',
    );
    const files = readdirSync(dir).filter(
      (name) => name.endsWith('.tsx') && name !== 'icons.tsx',
    );
    expect(files.length).toBeGreaterThanOrEqual(3);
    for (const file of files) {
      const code = readFileSync(join(dir, file), 'utf8')
        .replace(/\/\*[\s\S]*?\*\//g, '')
        .replace(/(^|\s)\/\/.*$/gm, '');
      expect(code.match(new RegExp(WORDS.source, 'gi')) ?? [], file).toEqual(
        [],
      );
    }
  });

  it('recognises the patterns it is looking for', () => {
    for (const bad of [
      '(decision ' + '#55)',
      'decision ' + '12',
      'S' + '7',
      'Q' + '9',
      'T' + '6',
      'LP' + '13',
      'see the guide',
      'docs/guides/x.md',
    ]) {
      expect(isReference(bad), bad).toBe(true);
    }
    for (const good of [
      '720p',
      'Public delay after departure',
      'tiles-20261209.pmtiles',
      '2048 MB',
      'East US 2',
      'Change this in the Entra admin center or with NashaApp users.',
    ]) {
      expect(isReference(good), good).toBe(false);
    }
  });
});
