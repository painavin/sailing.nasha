/*
 * Module Name
 *
 *      journal-pages.test.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 1
 *      docs/architecture/site/journal-design.md section 6
 *
 * Abstract
 *
 *      Tests: the addresses the pages read, and that no journal or renderer
 *      file sets HTML directly.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { readFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';
import { targetFromSearch } from '@site/components/journal/editor/EditorApp';
import { idFromSearch } from '@site/components/journal/PostPage';

const SRC = join(
  import.meta.dirname,
  '..',
  '..',
  '..',
  '..',
  '..',
  'Webs',
  'NashaSite',
  'src',
);

function files(dir: string): string[] {
  return readdirSync(dir, { withFileTypes: true }).flatMap((entry) =>
    entry.isDirectory()
      ? files(join(dir, entry.name))
      : [join(dir, entry.name)],
  );
}

describe('journal addresses', () => {
  it('reads the id of a shared link', () => {
    expect(idFromSearch('?id=01JF3K8Z4QXR7T2M9V5WB6NHPD')).toBe(
      '01JF3K8Z4QXR7T2M9V5WB6NHPD',
    );
    expect(idFromSearch('')).toBeNull();
    expect(idFromSearch('?id=%20')).toBeNull();
    // The old address with a slug opens nothing.
    expect(idFromSearch('?slug=refit-part-one-3k8z')).toBeNull();
  });

  it('opens the editor on the list, a new post or one post', () => {
    expect(targetFromSearch('')).toEqual({ name: 'list' });
    expect(targetFromSearch('?new=bogus')).toEqual({ name: 'list' });
    expect(targetFromSearch('?new=recipe', () => 'ID1')).toEqual({
      name: 'new',
      kind: 'recipe',
      postId: 'ID1',
    });
    expect(targetFromSearch('?new=guide', () => 'ID2')).toEqual({
      name: 'new',
      kind: 'guide',
      postId: 'ID2',
    });
    expect(targetFromSearch('?post=P7&new=blog')).toEqual({
      name: 'open',
      postId: 'P7',
    });
  });
});

describe('journal rendering', () => {
  it('never sets HTML: nothing in the journal or its extension list uses dangerouslySetInnerHTML or innerHTML', () => {
    const own = [
      ...files(join(SRC, 'components', 'journal')),
      join(SRC, 'lib', 'post-extensions.ts'),
      join(SRC, 'lib', 'post-text.ts'),
    ];
    const offenders = own.filter((path) =>
      /dangerouslySetInnerHTML|innerHTML|set:html/.test(
        readFileSync(path, 'utf8'),
      ),
    );
    expect(offenders).toEqual([]);
  });

  it('keeps post content out of the built shells: the pages hold no post data', () => {
    for (const page of [
      'index.astro',
      'post/index.astro',
      'edit/index.astro',
    ]) {
      const text = readFileSync(join(SRC, 'pages', 'journal', page), 'utf8');
      expect(text).not.toMatch(/getCollection|fetch\(|\/api\//);
    }
  });
});
