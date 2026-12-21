/*
 * Module Name
 *
 *      journal-chunks.test.ts
 *
 * Reference
 *
 *      docs/architecture/site/post-editor.md section 5.4
 *
 * Abstract
 *
 *      Tests the built site: the Journal and the post page load nothing of the
 *      editor's copied TipTap template (its Radix menus, its toolbar, its
 *      styles), and no page but the editor carries the template's variables.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';
import { builtPages, DIST } from './dist-pages';

const pages = builtPages();

function html(name: string): string {
  const found = pages.find((entry) => entry.name === name);
  if (found === undefined) {
    throw new Error(`${name} was not built`);
  }
  return found.html;
}

// The scripts and styles a page loads, and every chunk those import, by their
// built names.
function assetsOf(name: string): string[] {
  const seen = new Set<string>();
  const queue = [
    ...html(name).matchAll(/\/_astro\/([^"')\s]+\.(?:js|css))/g),
  ].map((m) => m[1] ?? '');
  while (queue.length > 0) {
    const file = queue.pop();
    if (file === undefined || seen.has(file)) {
      continue;
    }
    seen.add(file);
    if (file.endsWith('.js')) {
      const text = readFileSync(join(DIST, '_astro', file), 'utf8');
      for (const match of text.matchAll(
        /from\s*"\.\/([^"]+\.js)"|import\("\.\/([^"]+\.js)"\)/g,
      )) {
        const next = match[1] ?? match[2];
        if (next !== undefined) {
          queue.push(next);
        }
      }
    }
  }
  return [...seen];
}

const TEMPLATE_MARKERS = [
  'tiptap-toolbar',
  '--tt-brand-color',
  'data-radix',
  'simple-editor-wrapper',
  // The drag handle and the yjs code that comes with it.
  'simple-editor-drag-handle',
  'RelativePosition',
];

describe('the editor template stays on the editor page', () => {
  it('is not loaded by the Journal, the post page, the Locker pages or the home page', () => {
    for (const name of [
      'journal/index.html',
      'journal/post/index.html',
      'locker/index.html',
      'locker/guide/index.html',
      'index.html',
    ]) {
      for (const file of assetsOf(name)) {
        const text = readFileSync(join(DIST, '_astro', file), 'utf8');
        for (const marker of TEMPLATE_MARKERS) {
          expect(
            text.includes(marker),
            `${name} loads ${file}, which holds ${marker}`,
          ).toBe(false);
        }
      }
    }
  });

  it('is loaded by the editor page, so the check above can fail', () => {
    const files = assetsOf('journal/edit/index.html');
    const holds = files.some((file) =>
      TEMPLATE_MARKERS.some((marker) =>
        readFileSync(join(DIST, '_astro', file), 'utf8').includes(marker),
      ),
    );
    expect(holds).toBe(true);
  });
});
