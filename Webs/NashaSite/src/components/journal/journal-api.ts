/*
 * Module Name
 *
 *      journal-api.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 7
 *      docs/architecture/content/posts.md section 5
 *
 * Abstract
 *
 *      The journal's calls to NashaApi over the site's resilient fetch, typed
 *      by the generated schema. Enums are numbers on the wire; post-model.ts
 *      converts them to names here and nowhere else. Every answer is the
 *      logbook's ApiResult.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { NASHA_VESSEL } from '../../api/client';
import {
  createResilientFetch,
  type RequestScope,
} from '../../api/resilient-fetch';
import { settle, type ApiResult } from '../logbook/data/logbook-api';
import type { Schemas } from '../../api/client';
import type { PostMediaApi } from '../../lib/post-media';
import {
  pageFromWire,
  postFromWire,
  writeToWire,
  type PostPageResponse,
  type PostResponse,
  type PostState,
  type PostWriteRequest,
} from './post-model';

// The first call asks for this many complete posts; the reader's later calls
// ask for the same.
export const PAGE_SIZE = 10;

export interface ListQuery {
  kind?: string;
  // Leaves one kind out: the Journal page leaves out guides.
  excludeKind?: string;
  cursor?: string | null;
  limit?: number;
  // Editor and Owner only.
  state?: 'All' | PostState;
  postId?: string;
}

export interface JournalApi {
  list(query: ListQuery): Promise<ApiResult<PostPageResponse>>;
  save(
    postId: string,
    body: PostWriteRequest,
  ): Promise<ApiResult<PostResponse>>;
  remove(postId: string): Promise<ApiResult<null>>;
  // The two calls of a photo upload, for uploadPostPhoto.
  media: PostMediaApi;
}

function journalUrl(query: ListQuery): string {
  const params = new URLSearchParams();
  const pairs: [string, string | undefined][] = [
    ['kind', query.kind],
    ['excludeKind', query.excludeKind],
    ['cursor', query.cursor ?? undefined],
    ['limit', query.limit === undefined ? undefined : String(query.limit)],
    ['state', query.state],
    ['postId', query.postId],
  ];
  for (const [name, value] of pairs) {
    if (value !== undefined && value !== '') {
      params.set(name, value);
    }
  }
  const text = params.toString();
  return `/api/vessels/${NASHA_VESSEL}/journal${text === '' ? '' : `?${text}`}`;
}

function postUrl(postId: string): string {
  return `/api/vessels/${NASHA_VESSEL}/posts/${encodeURIComponent(postId)}`;
}

async function bodyOf(response: Response): Promise<unknown> {
  if (response.status === 204) {
    return undefined;
  }
  const text = await response.text();
  if (text === '') {
    return undefined;
  }
  try {
    return JSON.parse(text) as unknown;
  } catch {
    return text;
  }
}

export function createJournalApi(scope?: RequestScope): JournalApi {
  const send = createResilientFetch(scope === undefined ? {} : { scope });
  const call = <T>(path: string, init?: RequestInit): Promise<ApiResult<T>> =>
    settle<T>(async () => {
      const origin =
        typeof location === 'undefined' ? 'http://localhost' : location.origin;
      const response = await send(new Request(new URL(path, origin), init));
      const body = await bodyOf(response);
      return response.ok
        ? { data: body as T, response }
        : { error: body, response };
    });
  const mapped = async <W, T>(
    result: Promise<ApiResult<W>>,
    convert: (wire: W) => T,
  ): Promise<ApiResult<T>> => {
    const settled = await result;
    return settled.ok ? { ok: true, data: convert(settled.data) } : settled;
  };
  return {
    list: (query) =>
      mapped(
        call<Schemas['PostPageResponse']>(journalUrl(query)),
        pageFromWire,
      ),
    save: (postId, body) =>
      mapped(
        call<Schemas['PostResponse']>(postUrl(postId), {
          method: 'PUT',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(writeToWire(body)),
        }),
        postFromWire,
      ),
    remove: (postId) => call<null>(postUrl(postId), { method: 'DELETE' }),
    media: {
      requestUpload: (postId, body) =>
        call(`${postUrl(postId)}/media`, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(body),
        }),
      completeUpload: (postId, mediaId) =>
        call(
          `${postUrl(postId)}/media/${encodeURIComponent(mediaId)}/complete`,
          {
            method: 'POST',
          },
        ),
    },
  };
}
