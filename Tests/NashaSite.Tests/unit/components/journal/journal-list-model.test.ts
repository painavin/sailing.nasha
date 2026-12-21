/*
 * Module Name
 *
 *      journal-list-model.test.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 3
 *
 * Abstract
 *
 *      Tests: the kind filter, merging a page without repeating a post, and the
 *      words of the list.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import type { PostResponse } from '@site/components/journal/post-model';
import {
  emptyText,
  KIND_FILTERS,
  kindOf,
  listQueryFor,
  loadedText,
  mergePosts,
} from '@site/components/journal/journal-list-model';

function post(postId: string): PostResponse {
  return {
    postId,
    kind: 'blog',
    state: 'Published',
    body: '',
    audience: 'Public',
    media: [],
    createdAt: '2026-12-16T00:00:00Z',
    updatedAt: '2026-12-16T00:00:00Z',
  };
}

describe('journal list model', () => {
  it('asks for no kind under All and the kind under the others', () => {
    expect(kindOf('all')).toBeUndefined();
    expect(kindOf('recipe')).toBe('recipe');
  });

  it('never lists guides in the Journal: All leaves the kind out, the others ask for their own', () => {
    expect(listQueryFor('all')).toEqual({ excludeKind: 'guide' });
    expect(listQueryFor('blog')).toEqual({ kind: 'blog' });
    expect(KIND_FILTERS.map((entry) => entry.id)).not.toContain('guide');
  });

  it('appends a page and leaves out a post already shown', () => {
    const merged = mergePosts([post('a'), post('b')], [post('b'), post('c')]);
    expect(merged.map((entry) => entry.postId)).toEqual(['a', 'b', 'c']);
  });

  it('says how many posts were added', () => {
    expect(loadedText(1)).toBe('1 more post loaded.');
    expect(loadedText(10)).toBe('10 more posts loaded.');
  });

  it('words the empty list', () => {
    expect(emptyText('all')).toBe('No posts yet.');
    expect(emptyText('journal')).toBe('No Journal posts yet.');
  });
});
