/*
 * Module Name
 *
 *      journal-api.test.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 7
 *      docs/architecture/content/posts.md section 5
 *
 * Abstract
 *
 *      Tests: the journal's calls over a fake fetch: the query string, the PUT
 *      body, no If-Match, and what 404, 400 and a lost connection come back as.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { afterEach, describe, expect, it, vi } from 'vitest';
import { createJournalApi } from '@site/components/journal/journal-api';

function at<T>(list: readonly T[], index: number): T {
  const found = list.at(index);
  if (found === undefined) {
    throw new Error(`Nothing at position ${String(index)}.`);
  }
  return found;
}

function json(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

function stub(answer: (request: Request) => Response | Promise<Response>) {
  const seen: Request[] = [];
  vi.stubGlobal('fetch', (input: Request) => {
    seen.push(input);
    return Promise.resolve(answer(input));
  });
  return seen;
}

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('journal api', () => {
  it('lists with the filters in the query string', async () => {
    const seen = stub(() => json(200, { posts: [], nextCursor: 'c2' }));
    const result = await createJournalApi().list({
      kind: 'recipe',
      cursor: 'c1',
      limit: 10,
    });
    expect(result.ok && result.data.nextCursor).toBe('c2');
    const url = new URL(at(seen, 0).url);
    expect(url.pathname).toBe('/api/vessels/nasha/journal');
    expect(url.searchParams.get('kind')).toBe('recipe');
    expect(url.searchParams.get('cursor')).toBe('c1');
    expect(url.searchParams.get('limit')).toBe('10');
    expect(url.searchParams.has('state')).toBe(false);
  });

  it('leaves one kind out with excludeKind', async () => {
    const seen = stub(() => json(200, { posts: [] }));
    await createJournalApi().list({ excludeKind: 'guide', limit: 10 });
    const url = new URL(at(seen, 0).url);
    expect(url.searchParams.get('excludeKind')).toBe('guide');
    expect(url.searchParams.has('kind')).toBe(false);
  });

  it('asks for one post by id, with or without a state', async () => {
    const seen = stub(() => json(200, { posts: [] }));
    const api = createJournalApi();
    await api.list({ postId: 'P2' });
    await api.list({ postId: 'P1', state: 'All' });
    expect(new URL(at(seen, 0).url).searchParams.get('postId')).toBe('P2');
    expect(new URL(at(seen, 0).url).searchParams.has('slug')).toBe(false);
    expect(new URL(at(seen, 1).url).searchParams.get('postId')).toBe('P1');
    expect(new URL(at(seen, 1).url).searchParams.get('state')).toBe('All');
  });

  it('saves with PUT, the whole post, Create on the first save and no If-Match', async () => {
    const seen = stub(() =>
      json(201, { postId: 'P1', state: 0, audience: 3, media: [] }),
    );
    await createJournalApi().save('P1', {
      kind: 'journal',
      body: 'hi',
      audience: 'Owner',
      state: 'Draft',
      create: true,
    });
    const request = at(seen, 0);
    expect(request.method).toBe('PUT');
    expect(new URL(request.url).pathname).toBe('/api/vessels/nasha/posts/P1');
    expect(request.headers.has('If-Match')).toBe(false);
    // The wire carries enums as numbers: Draft 0, Owner 3.
    expect(await request.json()).toMatchObject({
      create: true,
      state: 0,
      audience: 3,
      body: 'hi',
    });
  });

  it('turns the numbers of an answer into names', async () => {
    stub(() =>
      json(200, {
        posts: [
          {
            postId: 'P1',
            state: 1,
            audience: 1,
            media: [{ mediaId: 'M1', status: 1 }],
          },
        ],
        nextCursor: null,
      }),
    );
    const result = await createJournalApi().list({});
    const post = result.ok ? result.data.posts[0] : undefined;
    expect([post?.state, post?.audience, post?.media[0]?.status]).toEqual([
      'Published',
      'Crew',
      'Ready',
    ]);
  });

  it('answers a 404 as notFound and a 400 with its field messages', async () => {
    stub(() => json(404, { title: 'Not found' }));
    const missing = await createJournalApi().list({ postId: 'x' });
    expect(!missing.ok && missing.kind).toBe('notFound');
    stub(() =>
      json(400, { title: 'Invalid', errors: { Body: ['Write some text.'] } }),
    );
    const bad = await createJournalApi().save('P1', {
      kind: 'blog',
      body: '',
      audience: 'Owner',
      state: 'Published',
    });
    expect(!bad.ok && bad.kind).toBe('validation');
    expect(!bad.ok && bad.problem?.errors.Body).toEqual(['Write some text.']);
  });

  it('reports a lost connection as a failure, never as success', async () => {
    vi.stubGlobal('fetch', () => Promise.reject(new TypeError('offline')));
    const result = await createJournalApi().remove('P1');
    expect(result.ok).toBe(false);
    expect(!result.ok && result.status).toBe(0);
  });

  it('deletes with DELETE and reads a 204 as success', async () => {
    const seen = stub(() => new Response(null, { status: 204 }));
    const result = await createJournalApi().remove('P1');
    expect(result.ok).toBe(true);
    expect(at(seen, 0).method).toBe('DELETE');
  });

  it('gives uploadPostPhoto the two upload calls', async () => {
    const seen = stub(() => json(200, { media: {}, upload: {} }));
    const api = createJournalApi();
    await api.media.requestUpload('P1', {
      fileName: 'a.jpg',
      contentType: 'image/jpeg',
      sizeBytes: 1,
    });
    await api.media.completeUpload('P1', 'M1');
    expect(new URL(at(seen, 0).url).pathname).toBe(
      '/api/vessels/nasha/posts/P1/media',
    );
    expect(new URL(at(seen, 1).url).pathname).toBe(
      '/api/vessels/nasha/posts/P1/media/M1/complete',
    );
  });
});
