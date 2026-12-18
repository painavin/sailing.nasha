/*
 * Module Name
 *
 *      public-files.test.ts
 *
 * Reference
 *
 *      docs/architecture/site/public-files-site.md section 2
 *
 * Abstract
 *
 *      Tests: the public files client (answer cache, filter and sort, urls,
 *      descriptions, failures).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  describePhoto,
  publicFiles,
  publicFilesAnswer,
  renewDelayMs,
  resetPublicFilesCache,
} from '@site/lib/public-files';

const TOKEN = 'sv=2024-11-04&spr=https&sr=c&sp=r&sig=made-up';
const BASE = 'https://svnashatest.blob.core.windows.net/site';

function answer(files: string[], over: Record<string, unknown> = {}): Response {
  return Response.json({
    baseUrl: BASE,
    token: TOKEN,
    expiresAt: new Date(Date.now() + 60 * 60 * 1000).toISOString(),
    files,
    selected: {},
    ...over,
  });
}

function stub(...responses: (Response | Error)[]) {
  let calls = 0;
  const send = vi.fn<(request: Request) => Promise<Response>>(() => {
    const next: Response | Error | undefined =
      responses[Math.min(calls, responses.length - 1)];
    calls += 1;
    return next instanceof Error
      ? Promise.reject(next)
      : Promise.resolve((next ?? answer([])).clone());
  });
  vi.stubGlobal('fetch', send);
  return send;
}

beforeEach(() => {
  vi.stubGlobal('location', { origin: 'http://localhost:7180' });
  resetPublicFilesCache();
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('publicFiles', () => {
  it('keeps only photos and pdfs, sorted by name whatever they are called', async () => {
    stub(
      answer([
        '10-last.jpg',
        'notes.txt',
        'Zebra.PNG',
        '2-second.webp',
        'a.pdf',
        'b.jpeg',
        'clip.mp4',
      ]),
    );

    const files = await publicFiles('site', 'our-story');

    expect(files.map((file) => file.name)).toEqual([
      '2-second.webp',
      '10-last.jpg',
      'a.pdf',
      'b.jpeg',
      'Zebra.PNG',
    ]);
  });

  it('builds the url from the base, the folder, the name and the token as the query', async () => {
    stub(answer(['one photo.jpg']));

    const files = await publicFiles('site', 'our-story');

    expect(files).toEqual([
      {
        name: 'one photo.jpg',
        url: `${BASE}/our-story/one%20photo.jpg?${TOKEN}`,
      },
    ]);
  });

  it('leaves out the query when the token is empty, as in Local', async () => {
    stub(answer(['a.jpg'], { baseUrl: '/site-files', token: '' }));

    const files = await publicFiles('site', 'our-story/');

    expect(files[0]?.url).toBe('/site-files/our-story/a.jpg');
  });

  it('asks for the container and the folder', async () => {
    const send = stub(answer([]));

    await publicFiles('site', 'our-story');

    const asked = new URL(send.mock.calls[0]?.[0].url ?? '');
    expect(asked.pathname).toBe('/api/public-files/token');
    expect(asked.searchParams.get('container')).toBe('site');
    expect(asked.searchParams.get('folder')).toBe('our-story');
  });

  it('returns an empty list, never throws, on a 404, a 429, a 500, a bad answer or no network', async () => {
    const failures: (Response | Error)[] = [
      Response.json({ status: 404 }, { status: 404 }),
      Response.json({ status: 429 }, { status: 429 }),
      Response.json({ status: 500 }, { status: 500 }),
      new Response('not json'),
      Response.json({ files: 'nope' }),
      new TypeError('offline'),
    ];
    for (const failure of failures) {
      resetPublicFilesCache();
      stub(failure);
      await expect(publicFiles('site', 'our-story')).resolves.toEqual([]);
    }
  });
});

describe('publicFilesAnswer', () => {
  it('shares one request between callers and reuses the answer until near expiry', async () => {
    const send = stub(answer(['a.jpg']));

    await Promise.all([
      publicFilesAnswer('site', 'our-story'),
      publicFilesAnswer('site', 'our-story'),
    ]);
    await publicFilesAnswer('site', 'our-story');

    expect(send).toHaveBeenCalledTimes(1);
  });

  it('keeps a cache per container and folder', async () => {
    const send = stub(answer([]));

    await publicFilesAnswer('site', 'our-story');
    await publicFilesAnswer('site', 'docs');
    await publicFilesAnswer('basemap');

    expect(send).toHaveBeenCalledTimes(3);
  });

  it('asks again once less than 10 minutes remain', async () => {
    const soon = new Date(Date.now() + 9 * 60 * 1000).toISOString();
    const send = stub(answer([], { expiresAt: soon }), answer([]));

    await publicFilesAnswer('site', 'our-story');
    const second = await publicFilesAnswer('site', 'our-story');

    expect(send).toHaveBeenCalledTimes(2);
    expect(second.ok && second.data.expiresAt).not.toBe(soon);
  });

  it('reuses an answer with more than the margin left', async () => {
    const send = stub(
      answer([], {
        expiresAt: new Date(Date.now() + 11 * 60 * 1000).toISOString(),
      }),
    );

    await publicFilesAnswer('site', 'our-story');
    await publicFilesAnswer('site', 'our-story');

    expect(send).toHaveBeenCalledTimes(1);
  });

  it('forgets a failure so the next caller asks again', async () => {
    const send = stub(
      Response.json({ status: 429 }, { status: 429 }),
      answer(['a.jpg']),
    );

    expect((await publicFilesAnswer('site', 'our-story')).ok).toBe(false);
    await Promise.resolve();
    expect((await publicFilesAnswer('site', 'our-story')).ok).toBe(true);
    expect(send).toHaveBeenCalledTimes(2);
  });
});

describe('describePhoto', () => {
  it('drops the extension and a number prefix and turns dashes into spaces', () => {
    expect(describePhoto('02-at-the-helm.jpg')).toBe('at the helm');
    expect(describePhoto('3_sunset_over_water.PNG')).toBe('sunset over water');
    expect(describePhoto('IMG_4821.jpeg')).toBe('IMG 4821');
    expect(describePhoto('galley.webp')).toBe('galley');
  });

  it('uses a plain word when nothing is left', () => {
    expect(describePhoto('01-.jpg')).toBe('Photo');
  });
});

describe('renewDelayMs', () => {
  const now = Date.parse('2026-12-10T12:00:00Z');

  it('asks 10 minutes before expiry', () => {
    expect(renewDelayMs('2026-12-10T13:00:00Z', now)).toBe(50 * 60 * 1000);
  });

  it('never faster than a minute, even when already expired or unreadable', () => {
    expect(renewDelayMs('2026-12-10T12:05:00Z', now)).toBe(60 * 1000);
    expect(renewDelayMs('2026-12-10T11:00:00Z', now)).toBe(60 * 1000);
    expect(renewDelayMs('not a date', now)).toBe(60 * 1000);
  });
});
