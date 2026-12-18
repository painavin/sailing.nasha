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
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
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
import { resetPublicFilesCache } from '@site/lib/public-files';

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

// One global fetch for both kinds of call: the token route (a Request) and the
// PMTiles header read (a url and init).
interface Stubbed {
  tokenCalls: { url: string }[];
  byteCalls: { url: string; range: string | null }[];
}

function stubFetch(
  answer: (callNo: number) => Response | Promise<Response>,
): Stubbed {
  const stubbed: Stubbed = { tokenCalls: [], byteCalls: [] };
  vi.stubGlobal(
    'fetch',
    vi.fn((input: Request | string, init?: { headers: Headers }) => {
      if (typeof input !== 'string') {
        stubbed.tokenCalls.push({
          url: new URL(input.url).pathname + new URL(input.url).search,
        });
        return Promise.resolve(answer(stubbed.tokenCalls.length));
      }
      stubbed.byteCalls.push({
        url: input,
        range: init?.headers.get('range') ?? null,
      });
      return Promise.resolve(
        new Response(new Uint8Array(16384), {
          status: 206,
          headers: { 'Content-Length': '16384' },
        }),
      );
    }),
  );
  return stubbed;
}

// The answer of GET /api/public-files/token for the basemap, from the map's own
// view of it.
function answerOf(value: BasemapAccess): Response {
  return Response.json({
    baseUrl: value.baseUrl,
    token: value.token,
    expiresAt: value.expiresAt,
    files: [],
    selected: { tiles: value.tilesFile },
  });
}

function stubAnswers(...answers: BasemapAccess[]): Stubbed {
  return stubFetch((callNo) =>
    answerOf(
      answers[Math.min(callNo - 1, answers.length - 1)] ??
        answers[0] ??
        access(),
    ),
  );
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

beforeEach(() => {
  vi.stubGlobal('location', { origin: 'http://localhost:7180' });
  resetSharedBasemapAccess();
  resetPublicFilesCache();
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('shouldPreconnect', () => {
  it('connects to the blob host from the live site, never from the same origin or a local host', () => {
    expect(shouldPreconnect(BASEMAP_PRECONNECT_ORIGIN, AZURE_PAGE)).toBe(true);
    expect(shouldPreconnect('https://www.sailingnasha.com', AZURE_PAGE)).toBe(
      false,
    );
    expect(shouldPreconnect(BASEMAP_PRECONNECT_ORIGIN, LOCAL_PAGE)).toBe(false);
    expect(
      shouldPreconnect(BASEMAP_PRECONNECT_ORIGIN, 'http://127.0.0.1:7180/'),
    ).toBe(false);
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
    const { tokenCalls } = stubAnswers(access());

    const [early, island] = await Promise.all([
      sharedBasemapAccess(),
      sharedBasemapAccess(),
    ]);

    expect(tokenCalls).toHaveLength(1);
    expect(tokenCalls[0]?.url).toBe(
      '/api/public-files/token?container=basemap',
    );
    expect(early).toEqual(island);
  });

  it('asks again when the shared token is about to expire', async () => {
    const stale = access({
      expiresAt: new Date(Date.now() + 60 * 1000).toISOString(),
    });
    const { tokenCalls } = stubAnswers(stale, access());

    await sharedBasemapAccess();
    const second = await sharedBasemapAccess();

    expect(tokenCalls).toHaveLength(2);
    expect(second.ok && second.data.expiresAt).not.toBe(stale.expiresAt);
  });

  it('forgets a failure so the next caller asks again', async () => {
    const { tokenCalls } = stubFetch((callNo) =>
      callNo === 1
        ? Response.json({ status: 429 }, { status: 429 })
        : answerOf(access()),
    );

    expect((await sharedBasemapAccess()).ok).toBe(false);
    await Promise.resolve();
    expect((await sharedBasemapAccess()).ok).toBe(true);
    expect(tokenCalls).toHaveLength(2);
  });
});

describe('warmBasemap', () => {
  it('connects to the blob host at once and starts the header read with the token once it is known', async () => {
    const { byteCalls } = stubAnswers(access());
    const { doc, links } = fakeDoc();

    await warmBasemap({ doc, pageUrl: AZURE_PAGE });

    expect(links.map((link) => link.href)).toEqual([BASEMAP_PRECONNECT_ORIGIN]);
    expect(byteCalls).toEqual([
      {
        url: `${BASEMAP_PRECONNECT_ORIGIN}/basemap/tiles-20261209.pmtiles?${TOKEN}`,
        range: 'bytes=0-16383',
      },
    ]);
  });

  it('adds a second connection only if the token names another host', async () => {
    stubAnswers(access({ baseUrl: 'https://other.example/basemap' }));
    const { doc, links } = fakeDoc();

    await warmBasemap({ doc, pageUrl: AZURE_PAGE });

    expect(links.map((link) => link.href)).toEqual([
      BASEMAP_PRECONNECT_ORIGIN,
      'https://other.example',
    ]);
  });

  it('makes no storage request and no preconnect in Local, where the files are same-origin', async () => {
    const { byteCalls } = stubAnswers(
      access({ baseUrl: '/basemap', token: '' }),
    );
    const { doc, links } = fakeDoc();

    await warmBasemap({ doc, pageUrl: LOCAL_PAGE });

    expect(links).toEqual([]);
    expect(byteCalls[0]?.url).toBe(
      'http://localhost:7180/basemap/tiles-20261209.pmtiles',
    );
  });

  it('leaves a failed token request to the map, without throwing', async () => {
    const { byteCalls } = stubFetch(() =>
      Response.json({ status: 500 }, { status: 500 }),
    );

    await warmBasemap({ doc: fakeDoc().doc, pageUrl: AZURE_PAGE });

    expect(byteCalls).toEqual([]);
  });

  it('leaves an answer with no chosen tiles file to the map, without reading anything', async () => {
    const { byteCalls } = stubFetch(() =>
      Response.json({
        baseUrl: '/basemap',
        token: '',
        expiresAt: new Date(Date.now() + 3600_000).toISOString(),
        files: [],
        selected: {},
      }),
    );

    await warmBasemap({ doc: fakeDoc().doc, pageUrl: LOCAL_PAGE });

    expect(byteCalls).toEqual([]);
  });

  it('swallows a failed header read, which the map repeats and reports', async () => {
    stubAnswers(access({ tilesFile: 'tiles-offline.pmtiles' }));
    const answered = vi.mocked(fetch);
    answered.mockImplementation((input: RequestInfo | URL) =>
      typeof input === 'string'
        ? Promise.reject(new Error('offline'))
        : Promise.resolve(
            answerOf(access({ tilesFile: 'tiles-offline.pmtiles' })),
          ),
    );

    await expect(
      warmBasemap({ doc: fakeDoc().doc, pageUrl: AZURE_PAGE }),
    ).resolves.toBeUndefined();
  });
});

describe('registerArchive', () => {
  it('gives the map the same PMTiles instance the warm-up read, and a new one for a new dated file', () => {
    const base = 'https://svnashatest.blob.core.windows.net/basemap';

    const warmed = registerArchive(base, 'tiles-20261209.pmtiles', TOKEN);
    const sameAgain = registerArchive(
      base,
      'tiles-20261209.pmtiles',
      'sv=renewed',
    );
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
    const { tokenCalls, byteCalls } = stubAnswers(access());
    const wrapper = { hidden: true };
    const { doc, links } = fakeDoc(wrapper);

    startEarlyBasemap(doc, AZURE_PAGE);

    expect(links).toEqual([]);
    expect(tokenCalls).toEqual([]);
    expect(byteCalls).toEqual([]);
  });

  it('connects as soon as the crew cards are shown, and only once', () => {
    stubAnswers(access());
    const wrapper = { hidden: true };
    const { doc, links } = fakeDoc(wrapper);
    startEarlyBasemap(doc, AZURE_PAGE);

    wrapper.hidden = false;
    observed?.();
    observed?.();

    expect(links.map((link) => link.href)).toEqual([BASEMAP_PRECONNECT_ORIGIN]);
  });

  it('starts at once when the roles cache already showed the cards', () => {
    stubAnswers(access());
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
