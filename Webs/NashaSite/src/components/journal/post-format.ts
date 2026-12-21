/*
 * Module Name
 *
 *      post-format.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 4
 *
 * Abstract
 *
 *      The words and dates the journal shows: dates in the reader's own browser
 *      time zone (the site's habit), and the plain-words names of kinds,
 *      audiences and states.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { deriveFields } from './post-fields';
import type { PostAudience, PostResponse, PostState } from './post-model';

// An untitled journal note up to this many characters is drawn in full in the
// index.
export const JOURNAL_INLINE_MAX_CHARS = 600;

export function postDate(iso: string): string {
  return new Date(iso).toLocaleDateString(undefined, { dateStyle: 'medium' });
}

export function postDateTime(iso: string): string {
  return new Date(iso).toLocaleString(undefined, {
    dateStyle: 'medium',
    timeStyle: 'short',
  });
}

// The date a reader sees: when it was published, else when it was last saved.
export function shownDate(post: PostResponse): string {
  return post.publishedAt ?? post.updatedAt;
}

export function kindLabel(kind: string): string {
  switch (kind) {
    case 'blog':
      return 'Blog';
    case 'journal':
      return 'Journal';
    case 'recipe':
      return 'Recipe';
    case 'guide':
      return 'Guide';
    default:
      return kind;
  }
}

export const AUDIENCE_LABELS: Record<PostAudience, string> = {
  Public: 'Public',
  Crew: 'Crew',
  Editor: 'Editors',
  Owner: 'Owner only',
};

// Who a post goes to, for the Publish button's words.
export const AUDIENCE_TO: Record<PostAudience, string> = {
  Public: 'everyone (public)',
  Crew: 'the crew',
  Editor: 'editors',
  Owner: 'Owner only',
};

export const AUDIENCES: readonly PostAudience[] = [
  'Public',
  'Crew',
  'Editor',
  'Owner',
];

export function stateLabel(state: PostState): string {
  return state === 'Draft'
    ? 'Draft'
    : state === 'Published'
      ? 'Published'
      : 'Unpublished';
}

// An untitled journal entry is named by its date.
export function postTitle(post: PostResponse): string {
  return deriveFields(post.body).title;
}

export function postSummary(post: PostResponse): string {
  return deriveFields(post.body).summary;
}

export function postHeading(post: PostResponse): string {
  const title = postTitle(post);
  return title === '' ? `Journal entry, ${postDate(shownDate(post))}` : title;
}

export function isUntitled(post: PostResponse): boolean {
  return postTitle(post) === '';
}

export function idHref(postId: string): string {
  return `/journal/post/?id=${encodeURIComponent(postId)}`;
}

export function postHref(post: PostResponse): string {
  return idHref(post.postId);
}

export function editHref(postId: string): string {
  return `/journal/edit/?post=${encodeURIComponent(postId)}`;
}
