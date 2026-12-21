/*
 * Module Name
 *
 *      post-model.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 7
 *      docs/architecture/content/posts.md section 5
 *
 * Abstract
 *
 *      The journal's post types, built on the generated schema. The wire
 *      carries enums as numbers (Audience Public 0 to Owner 3, State Draft 0,
 *      Published 1, Unpublished 2, MediaStatus Pending 0, Ready 1); the pages
 *      work with their names, and these two functions are the only place that
 *      converts.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Schemas } from '../../api/client';

export type PostState = 'Draft' | 'Published' | 'Unpublished';
export type PostAudience = 'Public' | 'Crew' | 'Editor' | 'Owner';
export type PostMediaStatus = 'Pending' | 'Ready';

export type PostKind = 'blog' | 'journal' | 'recipe' | 'guide';

const STATES: readonly PostState[] = ['Draft', 'Published', 'Unpublished'];
const AUDIENCES: readonly PostAudience[] = [
  'Public',
  'Crew',
  'Editor',
  'Owner',
];
const MEDIA_STATUSES: readonly PostMediaStatus[] = ['Pending', 'Ready'];

export type PostMediaResponse = Omit<Schemas['PostMediaResponse'], 'status'> & {
  status: PostMediaStatus;
};

export type PostResponse = Omit<
  Schemas['PostResponse'],
  'state' | 'audience' | 'media'
> & {
  state: PostState;
  audience: PostAudience;
  media: PostMediaResponse[];
};

export interface PostPageResponse {
  posts: PostResponse[];
  nextCursor?: string | null;
}

export type PostWriteRequest = Omit<
  Schemas['PostWriteRequest'],
  'state' | 'audience'
> & {
  state: PostState;
  audience: PostAudience;
};

function nameOf<T extends string>(
  names: readonly T[],
  value: number | string,
  fallback: T,
): T {
  return names[Number(value)] ?? fallback;
}

export function mediaFromWire(
  wire: Schemas['PostMediaResponse'],
): PostMediaResponse {
  return { ...wire, status: nameOf(MEDIA_STATUSES, wire.status, 'Pending') };
}

export function postFromWire(wire: Schemas['PostResponse']): PostResponse {
  return {
    ...wire,
    state: nameOf(STATES, wire.state, 'Draft'),
    audience: nameOf(AUDIENCES, wire.audience, 'Owner'),
    media: wire.media.map(mediaFromWire),
  };
}

export function pageFromWire(
  wire: Schemas['PostPageResponse'],
): PostPageResponse {
  return { posts: wire.posts.map(postFromWire), nextCursor: wire.nextCursor };
}

export function writeToWire(
  request: PostWriteRequest,
): Schemas['PostWriteRequest'] {
  return {
    ...request,
    state: STATES.indexOf(request.state),
    audience: AUDIENCES.indexOf(request.audience),
  };
}
