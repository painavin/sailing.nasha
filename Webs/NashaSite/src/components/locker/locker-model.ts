/*
 * Module Name
 *
 *      locker-model.ts
 *
 * Reference
 *
 *      docs/architecture/site/locker.md sections 1 and 3
 *
 * Abstract
 *
 *      The pure rules of the Captain's Locker: the guides in A to Z order by
 *      title, where a guide opens, and what makes a post a guide.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { postHeading } from '../journal/post-format';
import type { PostResponse } from '../journal/post-model';

export const GUIDE_KIND = 'guide';

export function isGuide(post: PostResponse): boolean {
  return post.kind === GUIDE_KIND;
}

export function guideIdHref(postId: string): string {
  return `/locker/guide/?id=${encodeURIComponent(postId)}`;
}

export function guideHref(post: PostResponse): string {
  return guideIdHref(post.postId);
}

// A to Z by title, ignoring case and accents; ties keep the post id order so
// the list never shuffles.
export function sortGuides(posts: readonly PostResponse[]): PostResponse[] {
  return posts
    .filter(isGuide)
    .map((post) => ({ post, title: postHeading(post) }))
    .sort(
      (left, right) =>
        left.title.localeCompare(right.title, undefined, {
          sensitivity: 'base',
        }) || left.post.postId.localeCompare(right.post.postId),
    )
    .map((entry) => entry.post);
}

// The one post of a by-id answer when it is a guide, else null (a post of
// another kind is not found on the sheet page).
export function guideFrom(page: {
  posts: readonly PostResponse[];
}): PostResponse | null {
  const post: PostResponse | undefined = page.posts[0];
  return post !== undefined && isGuide(post) ? post : null;
}

export const NEW_GUIDE_HREF = '/journal/edit/?new=guide';
