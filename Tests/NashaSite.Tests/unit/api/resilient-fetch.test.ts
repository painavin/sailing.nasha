/*
 * Module Name
 *
 *      resilient-fetch.test.ts
 *
 * Abstract
 *
 *      Tests: resilient reads; the slow notice.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import createClient from 'openapi-fetch';
import type { paths } from '@site/api/schema';
import { createLogbookApi } from '@site/components/logbook/data/logbook-api';
import {
  createRequestScope,
  createResilientFetch,
  createSlowTracker,
  type ResilientFetchOptions,
} from '@site/api/resilient-fetch';

const get = (signal?: AbortSignal) =>
  new Request(
    'http://nasha.test/api/x',
    signal === undefined ? {} : { signal },
  );

// Hangs until its request is aborted, like a stuck server.
const hang = (request: Request): Promise<Response> =>
  new Promise((_resolve, reject) => {
    request.signal.addEventListener('abort', () => {
      reject(request.signal.reason as Error);
    });
  });

function resilient(
  baseFetch: ResilientFetchOptions['baseFetch'],
  extra: ResilientFetchOptions = {},
) {
  return createResilientFetch({
    timeoutMs: 30,
    slowAfterMs: 10,
    tracker: createSlowTracker(),
    ...(baseFetch === undefined ? {} : { baseFetch }),
    ...extra,
  });
}

describe('resilient reads', () => {
  it('passes a good answer through with one call', async () => {
    let calls = 0;
    const fetchIt = resilient(() => {
      calls += 1;
      return Promise.resolve(new Response('ok'));
    });
    expect((await fetchIt(get())).status).toBe(200);
    expect(calls).toBe(1);
  });

  it('retries once after a timeout, and succeeds', async () => {
    let calls = 0;
    const fetchIt = resilient((request) => {
      calls += 1;
      return calls === 1 ? hang(request) : Promise.resolve(new Response('ok'));
    });
    expect((await fetchIt(get())).status).toBe(200);
    expect(calls).toBe(2);
  });

  it('gives up after the second timeout, naming it a timeout', async () => {
    let calls = 0;
    const fetchIt = resilient((request) => {
      calls += 1;
      return hang(request);
    });
    await expect(fetchIt(get())).rejects.toMatchObject({
      name: 'TimeoutError',
    });
    expect(calls).toBe(2);
  });

  it('retries once after a network error', async () => {
    let calls = 0;
    const fetchIt = resilient(() => {
      calls += 1;
      return calls === 1
        ? Promise.reject(new TypeError('Failed to fetch'))
        : Promise.resolve(new Response('ok'));
    });
    expect((await fetchIt(get())).status).toBe(200);
    expect(calls).toBe(2);
  });

  it.each([502, 503, 504])(
    'retries once on %i, then returns the second answer',
    async (status) => {
      let calls = 0;
      const fetchIt = resilient(() => {
        calls += 1;
        return Promise.resolve(
          new Response(null, { status: calls === 1 ? status : 200 }),
        );
      });
      expect((await fetchIt(get())).status).toBe(200);
      expect(calls).toBe(2);
    },
  );

  it('returns a second 503 as it is', async () => {
    let calls = 0;
    const fetchIt = resilient(() => {
      calls += 1;
      return Promise.resolve(new Response(null, { status: 503 }));
    });
    expect((await fetchIt(get())).status).toBe(503);
    expect(calls).toBe(2);
  });

  it.each([400, 401, 403, 404, 412, 500])(
    'never retries a %i',
    async (status) => {
      let calls = 0;
      const fetchIt = resilient(() => {
        calls += 1;
        return Promise.resolve(new Response(null, { status }));
      });
      expect((await fetchIt(get())).status).toBe(status);
      expect(calls).toBe(1);
    },
  );

  it.each(['POST', 'PUT', 'PATCH', 'DELETE'])(
    'never retries or times out a %s',
    async (method) => {
      let calls = 0;
      const fetchIt = resilient(async () => {
        calls += 1;
        await new Promise((resolve) => setTimeout(resolve, 80));
        return new Response(null, { status: 503 });
      });
      const response = await fetchIt(
        new Request('http://nasha.test/api/x', { method, body: '{}' }),
      );
      expect(response.status).toBe(503);
      expect(calls).toBe(1);
    },
  );

  it('does not retry when the caller aborts', async () => {
    let calls = 0;
    const caller = new AbortController();
    const fetchIt = resilient((request) => {
      calls += 1;
      return hang(request);
    });
    const pending = fetchIt(get(caller.signal));
    setTimeout(() => {
      caller.abort();
    }, 5);
    await expect(pending).rejects.toBeDefined();
    expect(calls).toBe(1);
  });

  it('cancels reads in flight when the page’s scope aborts, and works again afterwards', async () => {
    let calls = 0;
    const scope = createRequestScope();
    const fetchIt = resilient(
      (request) => {
        calls += 1;
        return calls === 1
          ? hang(request)
          : Promise.resolve(new Response('ok'));
      },
      { scope, timeoutMs: 5_000 },
    );
    const pending = fetchIt(get());
    setTimeout(() => {
      scope.abortAll();
    }, 5);
    await expect(pending).rejects.toBeDefined();
    expect(calls).toBe(1);
    expect((await fetchIt(get())).status).toBe(200);
  });
});

describe('the slow notice', () => {
  it('turns on after the slow time and off when the read settles', async () => {
    const tracker = createSlowTracker();
    const seen: boolean[] = [];
    tracker.subscribe(() => {
      seen.push(tracker.isSlow());
    });
    const fetchIt = createResilientFetch({
      timeoutMs: 1_000,
      slowAfterMs: 10,
      tracker,
      baseFetch: async () => {
        await new Promise((resolve) => setTimeout(resolve, 40));
        return new Response('ok');
      },
    });
    await fetchIt(get());
    expect(seen).toEqual([true, false]);
    expect(tracker.isSlow()).toBe(false);
  });

  it('stays quiet for a fast read', async () => {
    const tracker = createSlowTracker();
    let changes = 0;
    tracker.subscribe(() => {
      changes += 1;
    });
    await createResilientFetch({
      slowAfterMs: 50,
      tracker,
      baseFetch: () => Promise.resolve(new Response('ok')),
    })(get());
    expect(changes).toBe(0);
  });
});

describe('through the logbook API', () => {
  it('reports a read that never answers as a timed-out failure, with no write retried', async () => {
    let posts = 0;
    const client = createClient<paths>({
      baseUrl: 'http://nasha.test',
      fetch: resilient((request) => {
        if (request.method === 'POST') {
          posts += 1;
          return Promise.resolve(new Response(null, { status: 503 }));
        }
        return hang(request);
      }),
    });
    const api = createLogbookApi(client, 'nasha');
    const read = await api.settings();
    expect(read).toMatchObject({
      ok: false,
      kind: 'failed',
      status: 0,
      timedOut: true,
    });
    const write = await api.createProject({} as never);
    expect(write).toMatchObject({ ok: false, status: 503 });
    expect(posts).toBe(1);
  });

  it('marks a cancelled read as aborted, not as a failure to show', async () => {
    const scope = createRequestScope();
    const client = createClient<paths>({
      baseUrl: 'http://nasha.test',
      fetch: resilient(hang, { scope, timeoutMs: 5_000 }),
    });
    const api = createLogbookApi(client, 'nasha', {
      abortReads: () => {
        scope.abortAll();
      },
    });
    const pending = api.settings();
    setTimeout(() => {
      api.abortReads();
    }, 5);
    expect(await pending).toMatchObject({ ok: false, aborted: true });
  });
});
