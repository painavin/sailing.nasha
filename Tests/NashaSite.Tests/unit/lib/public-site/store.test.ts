/*
 * Module Name
 *
 *      store.test.ts
 *
 * Abstract
 *
 *      Tests: parseStored; an entry past the age limit.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it, vi } from 'vitest';
import {
  CRUISING_REGION_MAX,
  FALLBACK,
  GENERAL_PLANS_MAX,
  PUBLIC_SITE_KEY,
  PUBLIC_SITE_MAX_AGE_MS,
  PUBLIC_SITE_MIN_REFRESH_MS,
  PUBLIC_SITE_SCHEMA,
  REGION_MAX,
  createPublicSiteStore,
  parseAnswer,
  parseStored,
  type PublicSiteAnswer,
  type PublicSiteValues,
  type PublicSiteStoreOptions,
} from '@site/lib/public-site/store';

const NOW = 1_800_000_000_000;

// Every switch off, as the fallback and a server that says nothing about them.
function values(
  text: string,
  over: Partial<PublicSiteValues> = {},
): PublicSiteValues {
  return {
    generalPlans: text,
    cruisingRegion: '',
    region: '',
    geoNamesPublic: false,
    geoNamesPrivate: false,
    seamapPublic: false,
    seamapPrivate: false,
    ...over,
  };
}

function answer(text: string, version = 'aaaa1111'): PublicSiteAnswer {
  return { version, values: values(text) };
}

function stored(text: string, fetchedAt = NOW, version = 'aaaa1111'): string {
  return JSON.stringify({
    schema: PUBLIC_SITE_SCHEMA,
    version,
    fetchedAt,
    values: { generalPlans: text },
  });
}

class FakeEvents {
  private handler: ((event: Event) => void) | null = null;
  addEventListener = vi.fn((_type: string, handler: unknown) => {
    this.handler = handler as (event: Event) => void;
  });
  removeEventListener = vi.fn(() => {
    this.handler = null;
  });
  fire(key: string | null): void {
    this.handler?.({ key } as unknown as Event);
  }
}

function setup(
  initial?: string,
  fetchAnswer?: PublicSiteStoreOptions['fetchAnswer'],
) {
  const data = new Map<string, string>();
  if (initial !== undefined) data.set(PUBLIC_SITE_KEY, initial);
  const clock = { now: NOW };
  const events = new FakeEvents();
  const fetcher = vi.fn(
    fetchAnswer ?? (() => Promise.resolve(answer('from server'))),
  );
  const store = createPublicSiteStore({
    storage: () => ({
      getItem: (key) => data.get(key) ?? null,
      setItem: (key, value) => void data.set(key, value),
    }),
    fetchAnswer: fetcher,
    now: () => clock.now,
    events,
  });
  return { store, data, clock, events, fetcher };
}

describe('parseStored', () => {
  it.each([
    ['not json', '{nope'],
    ['an array', '[]'],
    [
      'another schema',
      JSON.stringify({
        schema: 99,
        version: 'v',
        fetchedAt: 1,
        values: { generalPlans: '' },
      }),
    ],
    [
      'no values',
      JSON.stringify({
        schema: PUBLIC_SITE_SCHEMA,
        version: 'v',
        fetchedAt: 1,
      }),
    ],
    [
      'a number for the text',
      JSON.stringify({
        schema: PUBLIC_SITE_SCHEMA,
        version: 'v',
        fetchedAt: 1,
        values: { generalPlans: 5 },
      }),
    ],
    [
      'no version',
      JSON.stringify({
        schema: PUBLIC_SITE_SCHEMA,
        fetchedAt: 1,
        values: { generalPlans: 'x' },
      }),
    ],
    [
      'no time',
      JSON.stringify({
        schema: PUBLIC_SITE_SCHEMA,
        version: 'v',
        values: { generalPlans: 'x' },
      }),
    ],
    ['an oversized text', stored('x'.repeat(GENERAL_PLANS_MAX + 1))],
    ['an oversized entry', `${stored('x')}${' '.repeat(5000)}`],
  ])('treats %s as empty', (_name, raw) => {
    expect(parseStored(raw)).toBeNull();
  });

  it('drops an entry just over the age limit and keeps one just under, a future time included', () => {
    expect(
      parseStored(stored('x', NOW - PUBLIC_SITE_MAX_AGE_MS), NOW)?.values
        .generalPlans,
    ).toBe('x');
    expect(
      parseStored(stored('x', NOW - PUBLIC_SITE_MAX_AGE_MS - 1), NOW),
    ).toBeNull();
    expect(
      parseStored(stored('x', NOW + 5 * PUBLIC_SITE_MAX_AGE_MS), NOW)?.values
        .generalPlans,
    ).toBe('x');
  });

  it('keeps a good entry, an empty text included', () => {
    expect(parseStored(stored(''))?.values.generalPlans).toBe('');
    expect(
      parseStored(stored('x'.repeat(GENERAL_PLANS_MAX)))?.values.generalPlans,
    ).toHaveLength(GENERAL_PLANS_MAX);
  });
});

describe('an entry past the age limit', () => {
  it('shows the neutral fallback and refreshes at once, whatever the throttle', async () => {
    const { store, fetcher } = setup(
      stored('ancient', NOW - PUBLIC_SITE_MAX_AGE_MS - 1),
    );
    expect(store.getSnapshot()).toEqual({ known: false, values: FALLBACK });
    await store.refresh();
    expect(fetcher).toHaveBeenCalledTimes(1);
    expect(store.getSnapshot().values.generalPlans).toBe('from server');
  });
});

describe('parseAnswer', () => {
  it('rejects anything that is not the expected shape', () => {
    expect(parseAnswer(undefined)).toBeNull();
    expect(parseAnswer({ generalPlans: 1, version: 'v' })).toBeNull();
    expect(parseAnswer({ generalPlans: '', version: '' })).toBeNull();
    expect(parseAnswer({ generalPlans: '', version: 'v' })).toEqual({
      version: 'v',
      values: values(''),
    });
  });

  it('reads the cruising region and the computed region as text, verbatim', () => {
    expect(
      parseAnswer({
        generalPlans: '',
        cruisingRegion: 'Florida and Bahamas',
        region: 'Region A',
        version: 'v',
      }),
    ).toEqual({
      version: 'v',
      values: values('', {
        cruisingRegion: 'Florida and Bahamas',
        region: 'Region A',
      }),
    });
  });

  it('reads a region text that is missing, not text or too long as none', () => {
    expect(parseAnswer({ generalPlans: '', version: 'v' })?.values).toEqual(
      FALLBACK,
    );
    expect(
      parseAnswer({
        generalPlans: '',
        cruisingRegion: 5,
        region: null,
        version: 'v',
      })?.values,
    ).toEqual(FALLBACK);
    expect(
      parseAnswer({
        generalPlans: '',
        cruisingRegion: 'x'.repeat(CRUISING_REGION_MAX + 1),
        region: 'x'.repeat(REGION_MAX + 1),
        version: 'v',
      })?.values,
    ).toEqual(FALLBACK);
    expect(
      parseAnswer({
        generalPlans: '',
        cruisingRegion: 'x'.repeat(CRUISING_REGION_MAX),
        version: 'v',
      })?.values.cruisingRegion,
    ).toHaveLength(CRUISING_REGION_MAX);
  });

  it('starts with no cruising region and no region before any answer', () => {
    expect(FALLBACK.cruisingRegion).toBe('');
    expect(FALLBACK.region).toBe('');
  });

  it('reads the four map switches as booleans and treats anything else as off', () => {
    expect(
      parseAnswer({
        generalPlans: '',
        version: 'v',
        geoNamesPublic: true,
        geoNamesPrivate: 'yes',
        seamapPublic: 1,
        seamapPrivate: true,
      })?.values,
    ).toEqual(values('', { geoNamesPublic: true, seamapPrivate: true }));
    expect(parseAnswer({ generalPlans: '', version: 'v' })?.values).toEqual(
      FALLBACK,
    );
  });
});

describe('a changed cruising region', () => {
  it('reaches the snapshot and is notified even when the plans text is the same', async () => {
    const changed = {
      version: 'v2',
      values: values('same', { cruisingRegion: 'Region B' }),
    };
    const { store, clock } = setup(stored('same'), () =>
      Promise.resolve(changed),
    );
    const listener = vi.fn();
    store.subscribe(listener);
    clock.now += PUBLIC_SITE_MIN_REFRESH_MS + 1;

    await store.refresh();

    expect(store.getSnapshot().values.cruisingRegion).toBe('Region B');
    expect(listener).toHaveBeenCalled();
  });
});

describe('a changed map switch', () => {
  it('reaches the snapshot and is notified even when the plans text is the same', async () => {
    const flipped = {
      version: 'v2',
      values: values('same', { seamapPublic: true }),
    };
    const { store, clock } = setup(stored('same'), () =>
      Promise.resolve(flipped),
    );
    const listener = vi.fn();
    store.subscribe(listener);
    clock.now += PUBLIC_SITE_MIN_REFRESH_MS + 1;

    await store.refresh();

    expect(store.getSnapshot().values.seamapPublic).toBe(true);
    expect(listener).toHaveBeenCalled();
  });
});

describe('the public site store', () => {
  it('has the neutral fallback: no plans text and every map layer off', () => {
    expect(FALLBACK.generalPlans).toBe('');
    expect(FALLBACK).toEqual(values(''));
    expect(setup().store.getSnapshot()).toEqual({
      known: false,
      values: FALLBACK,
    });
  });

  it('shows the cached text at once', () => {
    expect(setup(stored('cached text')).store.getSnapshot()).toEqual({
      known: true,
      values: values('cached text'),
    });
  });

  it('ignores a malformed cache and never writes the fallback', async () => {
    const { store, data } = setup('{broken', () => Promise.resolve(null));
    expect(store.getSnapshot().known).toBe(false);
    await store.refresh();
    expect(store.getSnapshot().known).toBe(false);
    expect(data.get(PUBLIC_SITE_KEY)).toBe('{broken');
  });

  it('caches an empty server text as empty and shows nothing', async () => {
    const { store, data } = setup(undefined, () => Promise.resolve(answer('')));
    await store.refresh();
    expect(store.getSnapshot()).toEqual({ known: true, values: values('') });
    expect(
      parseStored(data.get(PUBLIC_SITE_KEY) ?? null)?.values.generalPlans,
    ).toBe('');
  });

  it('skips the call when the cached answer is under a minute old, and asks again after', async () => {
    const { store, clock, fetcher } = setup(
      stored('old', NOW - PUBLIC_SITE_MIN_REFRESH_MS + 1),
    );
    await store.refresh();
    expect(fetcher).not.toHaveBeenCalled();
    clock.now += 2;
    await store.refresh();
    expect(fetcher).toHaveBeenCalledTimes(1);
  });

  it('does not let a saved time in the future hold a refresh off', async () => {
    const { store, fetcher } = setup(
      stored('old', NOW + 10 * PUBLIC_SITE_MIN_REFRESH_MS),
    );
    await store.refresh();
    expect(fetcher).toHaveBeenCalledTimes(1);
  });

  it('shares one call while one is in flight', async () => {
    let release: (value: PublicSiteAnswer) => void = () => undefined;
    const { store, fetcher } = setup(
      undefined,
      () => new Promise((resolve) => (release = resolve)),
    );
    const first = store.refresh();
    const second = store.refresh();
    release(answer('once'));
    await Promise.all([first, second]);
    expect(fetcher).toHaveBeenCalledTimes(1);
    expect(store.getSnapshot().values.generalPlans).toBe('once');
  });

  it('updates the cache and notifies on a changed version', async () => {
    const { store, data, clock } = setup(
      stored('old', NOW - 5 * PUBLIC_SITE_MIN_REFRESH_MS),
      () => Promise.resolve(answer('new', 'bbbb2222')),
    );
    const listener = vi.fn();
    store.subscribe(listener);
    await store.refresh();
    expect(listener).toHaveBeenCalledTimes(1);
    expect(store.getSnapshot().values.generalPlans).toBe('new');
    expect(parseStored(data.get(PUBLIC_SITE_KEY) ?? null)).toMatchObject({
      version: 'bbbb2222',
      fetchedAt: clock.now,
    });
  });

  it('stores the new time but stays quiet when the version is the same', async () => {
    const { store, data, clock } = setup(
      stored('same', NOW - 5 * PUBLIC_SITE_MIN_REFRESH_MS),
      () => Promise.resolve(answer('same')),
    );
    const listener = vi.fn();
    const before = store.getSnapshot();
    store.subscribe(listener);
    await store.refresh();
    expect(listener).not.toHaveBeenCalled();
    expect(store.getSnapshot()).toBe(before);
    expect(parseStored(data.get(PUBLIC_SITE_KEY) ?? null)?.fetchedAt).toBe(
      clock.now,
    );
  });

  it('keeps the cache and says nothing when the call fails or throws', async () => {
    for (const failure of [
      () => Promise.resolve(null),
      () => Promise.reject(new Error('offline')),
    ]) {
      const { store, data } = setup(
        stored('kept', NOW - 5 * PUBLIC_SITE_MIN_REFRESH_MS),
        failure,
      );
      const listener = vi.fn();
      store.subscribe(listener);
      await expect(store.refresh()).resolves.toBeUndefined();
      expect(listener).not.toHaveBeenCalled();
      expect(store.getSnapshot().values.generalPlans).toBe('kept');
      expect(
        parseStored(data.get(PUBLIC_SITE_KEY) ?? null)?.values.generalPlans,
      ).toBe('kept');
    }
  });

  it('follows another tab through the storage event, and ignores other keys', () => {
    const { store, data, events } = setup(stored('first'));
    const listener = vi.fn();
    const unsubscribe = store.subscribe(listener);
    data.set(PUBLIC_SITE_KEY, stored('second', NOW, 'cccc3333'));
    events.fire('something-else');
    expect(listener).not.toHaveBeenCalled();
    events.fire(PUBLIC_SITE_KEY);
    expect(listener).toHaveBeenCalledTimes(1);
    expect(store.getSnapshot().values.generalPlans).toBe('second');
    unsubscribe();
    expect(events.removeEventListener).toHaveBeenCalled();
  });

  it('works from memory when storage is denied', async () => {
    const store = createPublicSiteStore({
      storage: () => null,
      fetchAnswer: () => Promise.resolve(answer('memory only')),
      now: () => NOW,
    });
    await store.refresh();
    expect(store.getSnapshot().values.generalPlans).toBe('memory only');
  });
});
