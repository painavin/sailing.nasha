import { describe, expect, it } from 'vitest';
import { HEALTH_PATH } from '../api/health';
import { apiStatusLabel, fetchApiStatus, type FetchLike } from './health-status';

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

    expect(await fetchApiStatus(fetchFn)).toBe('ok');
    expect(requested).toBe(HEALTH_PATH);
  });

  it('reports offline when the request fails', async () => {
    const fetchFn: FetchLike = () => Promise.reject(new TypeError('Failed to fetch'));

    expect(await fetchApiStatus(fetchFn)).toBe('offline');
  });

  it('reports offline for an HTTP error, even with an ok-looking body', async () => {
    expect(await fetchApiStatus(jsonFetch(healthy, { status: 502 }))).toBe('offline');
  });

  it('reports offline when the body is not JSON', async () => {
    const fetchFn: FetchLike = () => Promise.resolve(new Response('<html>proxy error</html>'));

    expect(await fetchApiStatus(fetchFn)).toBe('offline');
  });

  it.each([null, 'ok', {}, { ...healthy, status: 'degraded' }])(
    'reports offline for an unexpected body: %j',
    async (body) => {
      expect(await fetchApiStatus(jsonFetch(body))).toBe('offline');
    },
  );

  it('reports offline when aborted', async () => {
    const controller = new AbortController();
    const fetchFn: FetchLike = (_input, init) =>
      new Promise((_resolve, reject) => {
        init?.signal?.addEventListener('abort', () => {
          reject(new DOMException('Aborted', 'AbortError'));
        });
      });

    const pending = fetchApiStatus(fetchFn, controller.signal);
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
