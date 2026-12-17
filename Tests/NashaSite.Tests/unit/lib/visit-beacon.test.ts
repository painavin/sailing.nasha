/*
 * Module Name
 *
 *      visit-beacon.test.ts
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 3
 *      docs/architecture/common/visit-telemetry.md section 6
 *
 * Abstract
 *
 *      Tests: the visit beacon sends open once and leave once, sums only
 *      visible time, stores nothing in the
 *      browser and fails silently.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { readFileSync } from 'node:fs';
import { describe, expect, it, vi } from 'vitest';
import {
  cleanPath,
  makeVisitId,
  startVisitBeacon,
  VISIT_MAX_PATH_LENGTH,
  VISIT_MAX_VISIBLE_MS,
  type VisitBeaconEnv,
} from '@site/lib/visit-beacon';

interface Sent {
  url: string;
  body: Record<string, unknown>;
}

interface Fake {
  env: VisitBeaconEnv;
  blobs: { url: string; blob: Blob }[];
  fetched: string[];
  clock: { now: number; visible: boolean };
  hide: () => void;
  pageHide: () => void;
}

async function bodyOf(blob: Blob): Promise<Record<string, unknown>> {
  return JSON.parse(await blob.text()) as Record<string, unknown>;
}

function fake(overrides: Partial<VisitBeaconEnv> = {}): Fake {
  const blobs: { url: string; blob: Blob }[] = [];
  const fetched: string[] = [];
  const clock = { now: 1000, visible: true };
  const hiddenListeners: (() => void)[] = [];
  const pageHideListeners: (() => void)[] = [];
  const env: VisitBeaconEnv = {
    pathname: () => '/our-story/',
    now: () => clock.now,
    isVisible: () => clock.visible,
    randomBytes: (length) =>
      Uint8Array.from({ length }, (_, byteIdx) => byteIdx * 7),
    sendBeacon: (url, blob) => {
      blobs.push({ url, blob });
      return true;
    },
    fetchKeepalive: (_url, body) => {
      fetched.push(body);
      return Promise.resolve();
    },
    onVisibilityHidden: (listener) => hiddenListeners.push(listener),
    onPageHide: (listener) => pageHideListeners.push(listener),
    ...overrides,
  };
  const result: Fake = {
    env,
    blobs,
    fetched,
    clock,
    hide: () => {
      hiddenListeners.forEach((listener) => {
        listener();
      });
    },
    pageHide: () => {
      pageHideListeners.forEach((listener) => {
        listener();
      });
    },
  };
  return result;
}

async function flush(f: Fake): Promise<Sent[]> {
  return Promise.all(
    f.blobs.map(async (item) => ({
      url: item.url,
      body: await bodyOf(item.blob),
    })),
  );
}

describe('visit beacon', () => {
  it('sends open with the path only and a valid page-view id', async () => {
    const f = fake();
    startVisitBeacon(f.env);
    const [open, ...rest] = await flush(f);
    expect(rest).toEqual([]);
    expect(open?.url).toBe('/api/visits');
    expect(open?.body).toMatchObject({ kind: 'open', path: '/our-story/' });
    expect(String(open?.body.visitId)).toMatch(/^[A-Za-z0-9-]{8,40}$/);
    expect(Object.keys(open?.body ?? {}).sort()).toEqual([
      'kind',
      'path',
      'visitId',
    ]);
  });

  it('sends leave once, with the visible time', async () => {
    const f = fake();
    startVisitBeacon(f.env);
    f.clock.now += 41_230;
    f.hide();
    f.clock.now += 5000;
    f.pageHide();
    f.hide();
    const sent = await flush(f);
    expect(sent.map((item) => item.body.kind)).toEqual(['open', 'leave']);
    expect(sent[1]?.body).toMatchObject({ kind: 'leave', visibleMs: 41_230 });
    expect(sent[1]?.body.visitId).toBe(sent[0]?.body.visitId);
  });

  it('leaves on pagehide when the page was never hidden', async () => {
    const f = fake();
    startVisitBeacon(f.env);
    f.clock.now += 2000;
    f.pageHide();
    expect((await flush(f))[1]?.body).toMatchObject({
      kind: 'leave',
      visibleMs: 2000,
    });
  });

  it('counts nothing for a page that was never visible', async () => {
    const f = fake();
    f.clock.visible = false;
    startVisitBeacon(f.env);
    f.clock.now += 90_000;
    f.pageHide();
    expect((await flush(f))[1]?.body.visibleMs).toBe(0);
  });

  it('caps the visible time at the contract maximum', async () => {
    const f = fake();
    startVisitBeacon(f.env);
    f.clock.now += VISIT_MAX_VISIBLE_MS * 3;
    f.pageHide();
    expect((await flush(f))[1]?.body.visibleMs).toBe(VISIT_MAX_VISIBLE_MS);
  });

  it('never sends a negative time when the clock steps back', async () => {
    const f = fake();
    startVisitBeacon(f.env);
    f.clock.now -= 5000;
    f.pageHide();
    expect((await flush(f))[1]?.body.visibleMs).toBe(0);
  });

  it('falls back to fetch keepalive without sendBeacon', () => {
    const refusing = fake({ sendBeacon: () => false });
    startVisitBeacon(refusing.env);
    refusing.pageHide();
    expect(
      refusing.fetched.map(
        (body) => (JSON.parse(body) as { kind: string }).kind,
      ),
    ).toEqual(['open', 'leave']);
    const missing = fake({ sendBeacon: null });
    startVisitBeacon(missing.env);
    expect(missing.fetched).toHaveLength(1);
  });

  it('fails silently when every send throws or rejects', () => {
    const throwing = fake({
      sendBeacon: () => {
        throw new Error('blocked');
      },
      fetchKeepalive: () => Promise.reject(new Error('offline')),
    });
    expect(() => {
      startVisitBeacon(throwing.env);
      throwing.pageHide();
    }).not.toThrow();
    const noRandom = fake({
      randomBytes: () => {
        throw new Error('no crypto');
      },
    });
    expect(() => {
      startVisitBeacon(noRandom.env);
    }).not.toThrow();
  });

  it('touches no cookie and no browser storage', () => {
    const cookie = vi.fn();
    const storage = vi.fn();
    vi.stubGlobal('document', {
      get cookie() {
        cookie();
        return '';
      },
      set cookie(_value: string) {
        cookie();
      },
    });
    vi.stubGlobal(
      'localStorage',
      new Proxy({}, { get: storage, set: storage }),
    );
    vi.stubGlobal(
      'sessionStorage',
      new Proxy({}, { get: storage, set: storage }),
    );
    const f = fake();
    startVisitBeacon(f.env);
    f.pageHide();
    vi.unstubAllGlobals();
    expect(cookie).not.toHaveBeenCalled();
    expect(storage).not.toHaveBeenCalled();
  });

  it('has no mention of cookies or storage in its source', () => {
    const source = readFileSync(
      new URL(
        '../../../../Webs/NashaSite/src/lib/visit-beacon.ts',
        import.meta.url,
      ),
      'utf8',
    ).replace(/\/\*[\s\S]*?\*\//, '');
    expect(source).not.toMatch(
      /document\.cookie|localStorage\.|sessionStorage\.|navigator\.doNotTrack/,
    );
  });
});

describe('cleanPath and makeVisitId', () => {
  it('drops a query and a fragment and cuts to the limit', () => {
    expect(cleanPath('/a/b/?x=1#top')).toBe('/a/b/');
    expect(cleanPath('')).toBe('/');
    expect(cleanPath(`/${'x'.repeat(500)}`)).toHaveLength(
      VISIT_MAX_PATH_LENGTH,
    );
  });

  it('makes a 32 character id from the random bytes', () => {
    const visitId = makeVisitId((length) =>
      Uint8Array.from({ length }, () => 255),
    );
    expect(visitId).toMatch(/^[0-9a-f]{32}$/);
  });
});
