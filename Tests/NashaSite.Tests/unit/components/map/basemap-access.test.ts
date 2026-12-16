/*
 * Module Name
 *
 *      basemap-access.test.ts
 *
 * Abstract
 *
 *      Tests: withBasemapToken; renewDelayMs.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Client } from 'openapi-fetch';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { paths } from '@site/api/schema';
import {
  fetchBasemapAccess,
  renewDelayMs,
  TokenisedSource,
  withBasemapToken,
  type BasemapAccess,
} from '@site/components/map/basemap-access';

// A made-up token in the shape of a SAS query string; no real signature.
const TOKEN = 'sv=2024-11-04&spr=https&sr=c&sp=r&sig=made-up';
const BASE = 'https://svnashatest.blob.core.windows.net/basemap';

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('withBasemapToken', () => {
  it('adds the token to glyph and sprite requests under the base', () => {
    expect(withBasemapToken(`${BASE}/fonts/Noto Sans Regular/0-255.pbf`, BASE, TOKEN)).toBe(
      `${BASE}/fonts/Noto Sans Regular/0-255.pbf?${TOKEN}`,
    );
    expect(withBasemapToken(`${BASE}/sprites/light@2x.json`, BASE, TOKEN)).toBe(
      `${BASE}/sprites/light@2x.json?${TOKEN}`,
    );
  });

  it('joins with an ampersand when the URL already has a query', () => {
    expect(withBasemapToken(`${BASE}/sprites/light.png?v=1`, BASE, TOKEN)).toBe(
      `${BASE}/sprites/light.png?v=1&${TOKEN}`,
    );
  });

  it('leaves other addresses, look-alike prefixes and an empty token alone', () => {
    expect(withBasemapToken('https://elsewhere.example/a.pbf', BASE, TOKEN)).toBe(
      'https://elsewhere.example/a.pbf',
    );
    expect(withBasemapToken(`${BASE}-copy/sprites/light.json`, BASE, TOKEN)).toBe(
      `${BASE}-copy/sprites/light.json`,
    );
    expect(withBasemapToken('pmtiles://x/tiles.pmtiles/1/2/3', BASE, TOKEN)).toBe(
      'pmtiles://x/tiles.pmtiles/1/2/3',
    );
    expect(
      withBasemapToken(
        'http://localhost:7180/basemap/sprites/light.json',
        'http://localhost:7180/basemap',
        '',
      ),
    ).toBe('http://localhost:7180/basemap/sprites/light.json');
  });
});

describe('renewDelayMs', () => {
  const now = Date.parse('2026-12-10T12:00:00Z');

  it('asks ten minutes before expiry', () => {
    expect(renewDelayMs('2026-12-10T13:00:00Z', now)).toBe(50 * 60 * 1000);
  });

  it('never asks sooner than a minute, even for an expired or unreadable time', () => {
    expect(renewDelayMs('2026-12-10T12:05:00Z', now)).toBe(60 * 1000);
    expect(renewDelayMs('2026-12-10T11:00:00Z', now)).toBe(60 * 1000);
    expect(renewDelayMs('not a time', now)).toBe(60 * 1000);
  });
});

describe('TokenisedSource', () => {
  function stubFetch() {
    const calls: { url: string; range: string | null }[] = [];
    vi.stubGlobal(
      'fetch',
      vi.fn((url: string, init: { headers: Headers }) => {
        calls.push({ url, range: init.headers.get('range') });
        return Promise.resolve(
          new Response(new Uint8Array(4), { status: 206, headers: { 'Content-Length': '4' } }),
        );
      }),
    );
    return calls;
  }

  it('keeps one key without the token, so a renewal does not drop the library cache', () => {
    const source = new TokenisedSource(`${BASE}/tiles.pmtiles`, () => TOKEN);

    expect(source.getKey()).toBe(`${BASE}/tiles.pmtiles`);
  });

  it('sends ranged requests with the newest token each time', async () => {
    const calls = stubFetch();
    let token = TOKEN;
    const source = new TokenisedSource(`${BASE}/tiles.pmtiles`, () => token);

    await source.getBytes(0, 4);
    token = 'sv=2024-11-04&sig=renewed';
    await source.getBytes(16, 4);

    expect(calls).toEqual([
      { url: `${BASE}/tiles.pmtiles?${TOKEN}`, range: 'bytes=0-3' },
      { url: `${BASE}/tiles.pmtiles?sv=2024-11-04&sig=renewed`, range: 'bytes=16-19' },
    ]);
  });

  it('asks for the plain file when there is no token (Local)', async () => {
    const calls = stubFetch();

    await new TokenisedSource('http://localhost:7180/basemap/tiles.pmtiles', () => '').getBytes(
      0,
      4,
    );

    expect(calls[0]?.url).toBe('http://localhost:7180/basemap/tiles.pmtiles');
  });
});

describe('fetchBasemapAccess', () => {
  it('reads the token from the API and returns the answer unchanged', async () => {
    const access: BasemapAccess = {
      baseUrl: BASE,
      token: TOKEN,
      expiresAt: '2026-12-10T13:00:00Z',
      tilesFile: 'tiles-20261209.pmtiles',
    };
    const client = {
      GET: vi.fn(() => Promise.resolve({ data: access, response: new Response('{}') })),
    } as unknown as Client<paths>;

    const result = await fetchBasemapAccess(client);

    expect(result).toEqual({ ok: true, data: access });
    expect(client.GET).toHaveBeenCalledWith('/api/basemap/token');
  });

  it('reports a refusal, including a rate limit, instead of returning an empty token', async () => {
    const client = {
      GET: vi.fn(() =>
        Promise.resolve({
          error: { status: 429, detail: 'Too many map token requests; try again in a minute.' },
          response: new Response('{}', { status: 429 }),
        }),
      ),
    } as unknown as Client<paths>;

    const result = await fetchBasemapAccess(client);

    expect(result.ok).toBe(false);
    expect(result.ok ? 0 : result.status).toBe(429);
  });
});
