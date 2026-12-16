/*
 * Module Name
 *
 *      basemap-warm.test.ts
 *
 * Abstract
 *
 *      Tests: shouldPreconnect; addPreconnect.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Client } from 'openapi-fetch';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { paths } from '@site/api/schema';
import type { BasemapAccess } from '@site/components/map/basemap-access';
import {
  addPreconnect,
  BASEMAP_PRECONNECT_ORIGIN,
  resetSharedBasemapAccess,
  shouldPreconnect,
  sharedBasemapAccess,
  startEarlyBasemap,
  warmBasemap,
} from '@site/components/map/basemap-warm';
import { registerArchive } from '@site/components/map/pmtiles-registry';

const AZURE_PAGE = 'https://www.sailingnasha.com/where-we-are/';
const LOCAL_PAGE = 'http://localhost:7180/where-we-are/';
const TOKEN = 'sv=2024-11-04&spr=https&sr=c&sp=r&sig=made-up';

function access(overrides: Partial<BasemapAccess> = {}): BasemapAccess {
  return {
    baseUrl: `${BASEMAP_PRECONNECT_ORIGIN}/basemap`,
    token: TOKEN,
    expiresAt: new Date(Date.now() + 60 * 60 * 1000).toISOString(),
    tilesFile: 'tiles-20261209.pmtiles',
    ...overrides,
  };
}

function clientReturning(...answers: BasemapAccess[]) {
  const get = vi.fn(() => {
    const answer = answers[Math.min(get.mock.calls.length - 1, answers.length - 1)];
    return Promise.resolve({ data: answer, response: new Response('{}') });
  });
  return { client: { GET: get } as unknown as Client<paths>, get };
}

interface FakeLink {
  rel: string;
  href: string;
  crossOrigin: string | null;
}

function fakeDoc(wrapper: { hidden: boolean } | null = null) {
  const links: FakeLink[] = [];
  const doc = {
    head: {
      querySelectorAll: () =>
        links.map((link) => ({
          getAttribute: (name: string) => (name === 'href' ? link.href : null),
        })),
      append: (link: FakeLink) => links.push(link),
    },
    createElement: () => ({ rel: '', href: '', crossOrigin: null }) as FakeLink,
    querySelector: () => wrapper,
  };
  return { doc: doc as unknown as Document, links };
}

function stubFetchBytes() {
  const calls: { url: string; range: string | null }[] = [];
  vi.stubGlobal(
    'fetch',
    vi.fn((url: string, init: { headers: Headers }) => {
      calls.push({ url, range: init.headers.get('range') });
      return Promise.resolve(
        new Response(new Uint8Array(16384), {
          status: 206,
          headers: { 'Content-Length': '16384' },
        }),
      );
    }),
  );
  return calls;
}

beforeEach(() => {
  resetSharedBasemapAccess();
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('shouldPreconnect', () => {
  it('connects to the blob host from the live site, never from the same origin or a local host', () => {
    expect(shouldPreconnect(BASEMAP_PRECONNECT_ORIGIN, AZURE_PAGE)).toBe(true);
    expect(shouldPreconnect('https://www.sailingnasha.com', AZURE_PAGE)).toBe(false);
    expect(shouldPreconnect(BASEMAP_PRECONNECT_ORIGIN, LOCAL_PAGE)).toBe(false);
    expect(shouldPreconnect(BASEMAP_PRECONNECT_ORIGIN, 'http://127.0.0.1:7180/')).toBe(false);
  });
});

describe('addPreconnect', () => {
  it('adds one anonymous preconnect link per origin', () => {
    const { doc, links } = fakeDoc();

    addPreconnect(doc, BASEMAP_PRECONNECT_ORIGIN);
    addPreconnect(doc, BASEMAP_PRECONNECT_ORIGIN);

    expect(links).toEqual([
      { rel: 'preconnect', href: BASEMAP_PRECONNECT_ORIGIN, crossOrigin: '' },
    ]);
  });
});

describe('sharedBasemapAccess', () => {
  it('makes one request for the early start and the map island together', async () => {
    const { client, get } = clientReturning(access());

    const [early, island] = await Promise.all([
      sharedBasemapAccess(client),
      sharedBasemapAccess(client),
    ]);

    expect(get).toHaveBeenCalledTimes(1);
    expect(early).toEqual(island);
  });

  it('asks again when the shared token is about to expire', async () => {
    const stale = access({ expiresAt: new Date(Date.now() + 60 * 1000).toISOString() });
    const { client, get } = clientReturning(stale, access());

    await sharedBasemapAccess(client);
    const second = await sharedBasemapAccess(client);

    expect(get).toHaveBeenCalledTimes(2);
    expect(second.ok && second.data.expiresAt).not.toBe(stale.expiresAt);
  });

  it('forgets a failure so the next caller asks again', async () => {
    const failing = {
      GET: vi
        .fn()
        .mockResolvedValueOnce({
          error: { status: 429 },
          response: new Response('{}', { status: 429 }),
        })
        .mockResolvedValue({ data: access(), response: new Response('{}') }),
    };
    const client = failing as unknown as Client<paths>;

    expect((await sharedBasemapAccess(client)).ok).toBe(false);
    await Promise.resolve();
    expect((await sharedBasemapAccess(client)).ok).toBe(true);
    expect(failing.GET).toHaveBeenCalledTimes(2);
  });
});

describe('warmBasemap', () => {
  it('connects to the blob host at once and starts the header read with the token once it is known', async () => {
    const calls = stubFetchBytes();
    const { client } = clientReturning(access());
    const { doc, links } = fakeDoc();

    await warmBasemap({ doc, pageUrl: AZURE_PAGE, client });

    expect(links.map((link) => link.href)).toEqual([BASEMAP_PRECONNECT_ORIGIN]);
    expect(calls).toEqual([
      {
        url: `${BASEMAP_PRECONNECT_ORIGIN}/basemap/tiles-20261209.pmtiles?${TOKEN}`,
        range: 'bytes=0-16383',
      },
    ]);
  });

  it('adds a second connection only if the token names another host', async () => {
    stubFetchBytes();
    const { client } = clientReturning(access({ baseUrl: 'https://other.example/basemap' }));
    const { doc, links } = fakeDoc();

    await warmBasemap({ doc, pageUrl: AZURE_PAGE, client });

    expect(links.map((link) => link.href)).toEqual([
      BASEMAP_PRECONNECT_ORIGIN,
      'https://other.example',
    ]);
  });

  it('makes no storage request and no preconnect in Local, where the files are same-origin', async () => {
    const { client } = clientReturning(access({ baseUrl: '/basemap', token: '' }));
    const calls = stubFetchBytes();
    const { doc, links } = fakeDoc();

    await warmBasemap({ doc, pageUrl: LOCAL_PAGE, client });

    expect(links).toEqual([]);
    expect(calls[0]?.url).toBe('http://localhost:7180/basemap/tiles-20261209.pmtiles');
  });

  it('leaves a failed token request to the map, without throwing', async () => {
    const client = {
      GET: vi.fn(() =>
        Promise.resolve({ error: { status: 500 }, response: new Response('{}', { status: 500 }) }),
      ),
    } as unknown as Client<paths>;
    const calls = stubFetchBytes();

    await warmBasemap({ doc: fakeDoc().doc, pageUrl: AZURE_PAGE, client });

    expect(calls).toEqual([]);
  });

  it('swallows a failed header read, which the map repeats and reports', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(() => Promise.reject(new Error('offline'))),
    );
    const { client } = clientReturning(access({ tilesFile: 'tiles-offline.pmtiles' }));

    await expect(
      warmBasemap({ doc: fakeDoc().doc, pageUrl: AZURE_PAGE, client }),
    ).resolves.toBeUndefined();
  });
});

describe('registerArchive', () => {
  it('gives the map the same PMTiles instance the warm-up read, and a new one for a new dated file', () => {
    const base = 'https://svnashatest.blob.core.windows.net/basemap';

    const warmed = registerArchive(base, 'tiles-20261209.pmtiles', TOKEN);
    const sameAgain = registerArchive(base, 'tiles-20261209.pmtiles', 'sv=renewed');
    const rolledBack = registerArchive(base, 'tiles-20261001.pmtiles', TOKEN);

    expect(sameAgain).toBe(warmed);
    expect(rolledBack).not.toBe(warmed);
  });
});

describe('startEarlyBasemap', () => {
  let observed: (() => void) | null = null;

  beforeEach(() => {
    observed = null;
    vi.stubGlobal(
      'MutationObserver',
      class {
        constructor(callback: () => void) {
          observed = callback;
        }
        observe = vi.fn();
        disconnect = vi.fn();
      },
    );
  });

  it('does nothing while the crew cards are hidden, so a signed-out visitor makes no request', () => {
    const calls = stubFetchBytes();
    const wrapper = { hidden: true };
    const { doc, links } = fakeDoc(wrapper);

    startEarlyBasemap(doc, AZURE_PAGE);

    expect(links).toEqual([]);
    expect(calls).toEqual([]);
  });

  it('connects as soon as the crew cards are shown, and only once', () => {
    stubFetchBytes();
    const wrapper = { hidden: true };
    const { doc, links } = fakeDoc(wrapper);
    startEarlyBasemap(doc, AZURE_PAGE);

    wrapper.hidden = false;
    observed?.();
    observed?.();

    expect(links.map((link) => link.href)).toEqual([BASEMAP_PRECONNECT_ORIGIN]);
  });

  it('starts at once when the roles cache already showed the cards', () => {
    stubFetchBytes();
    const { doc, links } = fakeDoc({ hidden: false });

    startEarlyBasemap(doc, AZURE_PAGE);

    expect(links.map((link) => link.href)).toEqual([BASEMAP_PRECONNECT_ORIGIN]);
  });

  it('does nothing on a page without the crew wrapper', () => {
    const { doc, links } = fakeDoc(null);

    startEarlyBasemap(doc, AZURE_PAGE);

    expect(links).toEqual([]);
  });
});
