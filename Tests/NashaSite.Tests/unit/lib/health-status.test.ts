/*
 * Module Name
 *
 *      health-status.test.ts
 *
 * Abstract
 *
 *      Tests: fetchApiStatus; apiStatusLabel.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import { HEALTH_PATH } from '@site/api/health';
import {
  apiStatusLabel,
  fetchApiStatus,
  type FetchLike,
} from '@site/lib/health-status';

const noWait = { retryDelayMs: 0 };

const healthy = {
  status: 'ok',
  service: 'NashaWeb',
  version: '0.0.0',
  environment: 'Local',
};

function jsonFetch(body: unknown, init?: ResponseInit): FetchLike {
  return () => Promise.resolve(new Response(JSON.stringify(body), init));
}

describe('fetchApiStatus', () => {
  it('reports ok for a healthy response from the health path', async () => {
    let requested = '';
    const fetchFn: FetchLike = (input) => {
      requested = input;
      return Promise.resolve(new Response(JSON.stringify(healthy)));
    };

    expect(await fetchApiStatus(fetchFn, noWait)).toBe('ok');
    expect(requested).toBe(HEALTH_PATH);
  });

  it('reports offline when the request fails', async () => {
    const fetchFn: FetchLike = () =>
      Promise.reject(new TypeError('Failed to fetch'));

    expect(await fetchApiStatus(fetchFn, noWait)).toBe('offline');
  });

  it('reports offline for an HTTP error, even with an ok-looking body', async () => {
    expect(
      await fetchApiStatus(jsonFetch(healthy, { status: 502 }), noWait),
    ).toBe('offline');
  });

  it('reports offline when the body is not JSON', async () => {
    const fetchFn: FetchLike = () =>
      Promise.resolve(new Response('<html>proxy error</html>'));

    expect(await fetchApiStatus(fetchFn, noWait)).toBe('offline');
  });

  it.each([null, 'ok', {}, { ...healthy, status: 'degraded' }])(
    'reports offline for an unexpected body: %j',
    async (body) => {
      expect(await fetchApiStatus(jsonFetch(body), noWait)).toBe('offline');
    },
  );

  // Regression: production showed "API: offline" on the logbook while the API
  // was up, because one slow (cold start) answer outlasted the old single 5 s
  // attempt.
  it('reports ok when a slow first attempt times out but a later one answers', async () => {
    let calls = 0;
    const fetchFn: FetchLike = (_input, init) => {
      calls += 1;
      if (calls > 1) {
        return Promise.resolve(new Response(JSON.stringify(healthy)));
      }
      return new Promise((_resolve, reject) => {
        init?.signal?.addEventListener('abort', () => {
          reject(new DOMException('Timed out', 'TimeoutError'));
        });
      });
    };

    expect(
      await fetchApiStatus(fetchFn, { timeoutMs: 20, retryDelayMs: 0 }),
    ).toBe('ok');
    expect(calls).toBe(2);
  });

  it('reports ok when a failed attempt is followed by a good one', async () => {
    let calls = 0;
    const fetchFn: FetchLike = () => {
      calls += 1;
      return calls === 1
        ? Promise.resolve(new Response('bad gateway', { status: 502 }))
        : Promise.resolve(new Response(JSON.stringify(healthy)));
    };

    expect(await fetchApiStatus(fetchFn, noWait)).toBe('ok');
  });

  it('gives up after the configured attempts', async () => {
    let calls = 0;
    const fetchFn: FetchLike = () => {
      calls += 1;
      return Promise.reject(new TypeError('Failed to fetch'));
    };

    expect(
      await fetchApiStatus(fetchFn, { attempts: 3, retryDelayMs: 0 }),
    ).toBe('offline');
    expect(calls).toBe(3);
  });

  it('reports offline when aborted', async () => {
    const controller = new AbortController();
    const fetchFn: FetchLike = (_input, init) =>
      new Promise((_resolve, reject) => {
        init?.signal?.addEventListener('abort', () => {
          reject(new DOMException('Aborted', 'AbortError'));
        });
      });

    const pending = fetchApiStatus(fetchFn, { signal: controller.signal });
    controller.abort();

    expect(await pending).toBe('offline');
  });
});

describe('apiStatusLabel', () => {
  it('labels each status', () => {
    expect(apiStatusLabel('checking')).toBe('API: checking…');
    expect(apiStatusLabel('ok')).toBe('API: ok');
    expect(apiStatusLabel('offline')).toBe('API: offline');
  });
});
