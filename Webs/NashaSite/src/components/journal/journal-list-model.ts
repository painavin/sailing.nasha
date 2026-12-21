/*
 * Module Name
 *
 *      journal-list-model.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 3
 *
 * Abstract
 *
 *      The pure rules of the post list: the kind filter, merging a page into
 *      the posts already shown without repeating one, and the words of the live
 *      line.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { PostResponse } from './post-model';

export const KIND_FILTERS = [
  { id: 'all', label: 'All', kind: undefined },
  { id: 'blog', label: 'Blog', kind: 'blog' },
  { id: 'journal', label: 'Journal', kind: 'journal' },
  { id: 'recipe', label: 'Recipe', kind: 'recipe' },
] as const;

export type KindFilterId = (typeof KIND_FILTERS)[number]['id'];

// What the Journal asks the route for: one kind, or everything but guides
// (the Locker lists those).
export function listQueryFor(filter: KindFilterId): {
  kind?: string;
  excludeKind?: string;
} {
  const kind: string | undefined = kindOf(filter);
  return kind === undefined ? { excludeKind: 'guide' } : { kind };
}

export function kindOf(filter: KindFilterId): string | undefined {
  return KIND_FILTERS.find((entry) => entry.id === filter)?.kind;
}

export function filterLabel(filter: KindFilterId): string {
  return KIND_FILTERS.find((entry) => entry.id === filter)?.label ?? 'All';
}

// Appends a page, leaving out any post already shown (a new post can shift a
// page's edge).
export function mergePosts(
  shown: readonly PostResponse[],
  incoming: readonly PostResponse[],
): PostResponse[] {
  const seen = new Set(shown.map((post) => post.postId));
  return [...shown, ...incoming.filter((post) => !seen.has(post.postId))];
}

export function loadedText(added: number): string {
  return added === 1
    ? '1 more post loaded.'
    : `${String(added)} more posts loaded.`;
}

export function emptyText(filter: KindFilterId): string {
  return filter === 'all'
    ? 'No posts yet.'
    : `No ${filterLabel(filter)} posts yet.`;
}
