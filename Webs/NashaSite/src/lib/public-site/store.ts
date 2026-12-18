/*
 * Module Name
 *
 *      store.ts
 *
 * Reference
 *
 *      docs/architecture/site/public-site-values.md
 *
 * Abstract
 *
 *      The public site values (GET /api/public/site) kept in localStorage, so
 *      the next page shows them at first paint.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The cache is only ever what the server last said, never a fallback, and is
// checked on every read: anything malformed, oversized or from another schema
// is treated as empty. Rules: public-site-values.
import { api } from '../../api/client';

export const PUBLIC_SITE_KEY = 'nasha.publicSite';
// Bump when the stored shape changes: an entry of another version is ignored.
export const PUBLIC_SITE_SCHEMA = 2;
// The one place this window is stated: a cached answer fetched less
// than this long ago is not asked for again.
export const PUBLIC_SITE_MIN_REFRESH_MS = 60 * 1000;
// A cached entry older than this is dropped, as if there were none: the neutral
// fallback shows and a refresh starts at once.
export const PUBLIC_SITE_MAX_AGE_MS = 24 * 60 * 60 * 1000;
// Same as the catalog's limit for the general plans text; a longer value is not
// ours and is dropped.
export const GENERAL_PLANS_MAX = 280;
// Same as the catalog's limit for the cruising region text.
export const CRUISING_REGION_MAX = 40;
// The computed region is a state or a country name; a longer one is not ours
// and reads as none.
export const REGION_MAX = 80;
const VERSION_MAX = 64;

// The four map switches are display switches only: off unless the server says
// true.
export interface PublicSiteValues {
  readonly generalPlans: string;
  /** The Owner's cruising region text, verbatim; empty when never saved. */
  readonly cruisingRegion: string;
  /**
   * Computed by the server from the last public GPS fix (state for the US, else
   * country); empty when none.
   */
  readonly region: string;
  readonly geoNamesPublic: boolean;
  readonly geoNamesPrivate: boolean;
  readonly seamapPublic: boolean;
  readonly seamapPrivate: boolean;
}

// What a page draws: known is false until a server answer has been seen (then
// show nothing and keep the space).
export interface PublicSiteSnapshot {
  readonly known: boolean;
  readonly values: PublicSiteValues;
}

// Neutral by design: no plans text at all, never the old sample sentence, and
// every map layer off.
export const FALLBACK: PublicSiteValues = {
  generalPlans: '',
  cruisingRegion: '',
  region: '',
  geoNamesPublic: false,
  geoNamesPrivate: false,
  seamapPublic: false,
  seamapPrivate: false,
};
const UNKNOWN: PublicSiteSnapshot = { known: false, values: FALLBACK };

export interface PublicSiteAnswer {
  readonly version: string;
  readonly values: PublicSiteValues;
}

interface StoredEntry extends PublicSiteAnswer {
  readonly schema: number;
  readonly fetchedAt: number;
}

export interface SiteStorage {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
}

export interface PublicSiteStoreOptions {
  /**
   * Null when the browser denies storage; the store then works from memory for
   * the page's life.
   */
  readonly storage: () => SiteStorage | null;
  /**
   * The server's answer, or null when the call failed or the answer was not
   * what we expect.
   */
  readonly fetchAnswer: () => Promise<PublicSiteAnswer | null>;
  readonly now?: () => number;
  /**
   * Where the 'storage' event arrives; other tabs' writes keep this one in
   * step.
   */
  readonly events?: Pick<
    EventTarget,
    'addEventListener' | 'removeEventListener'
  >;
}

export interface PublicSiteStore {
  getSnapshot(): PublicSiteSnapshot;
  subscribe(listener: () => void): () => void;
  refresh(): Promise<void>;
}

function isPlainObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

export function parseAnswer(value: unknown): PublicSiteAnswer | null {
  if (!isPlainObject(value)) {
    return null;
  }
  const { generalPlans, version } = value;
  if (
    typeof generalPlans !== 'string' ||
    generalPlans.length > GENERAL_PLANS_MAX ||
    typeof version !== 'string' ||
    version === '' ||
    version.length > VERSION_MAX
  ) {
    return null;
  }
  // A region text that is missing, not text or too long reads as none; a switch
  // that is missing or not a boolean is off.
  return {
    version,
    values: {
      generalPlans,
      cruisingRegion: boundedText(value.cruisingRegion, CRUISING_REGION_MAX),
      region: boundedText(value.region, REGION_MAX),
      geoNamesPublic: value.geoNamesPublic === true,
      geoNamesPrivate: value.geoNamesPrivate === true,
      seamapPublic: value.seamapPublic === true,
      seamapPrivate: value.seamapPrivate === true,
    },
  };
}

function boundedText(value: unknown, max: number): string {
  return typeof value === 'string' && value.length <= max ? value : '';
}

function sameValues(a: PublicSiteValues, b: PublicSiteValues): boolean {
  return (
    a.generalPlans === b.generalPlans &&
    a.cruisingRegion === b.cruisingRegion &&
    a.region === b.region &&
    a.geoNamesPublic === b.geoNamesPublic &&
    a.geoNamesPrivate === b.geoNamesPrivate &&
    a.seamapPublic === b.seamapPublic &&
    a.seamapPrivate === b.seamapPrivate
  );
}

export function parseStored(
  raw: string | null,
  now: number = Date.now(),
): StoredEntry | null {
  if (raw === null || raw.length > 4096) {
    return null;
  }
  let parsed: unknown;
  try {
    parsed = JSON.parse(raw);
  } catch {
    return null;
  }
  if (!isPlainObject(parsed) || parsed.schema !== PUBLIC_SITE_SCHEMA) {
    return null;
  }
  const answer = parseAnswer({
    ...(isPlainObject(parsed.values) ? parsed.values : {}),
    version: parsed.version,
  });
  const { fetchedAt } = parsed;
  if (
    answer === null ||
    typeof fetchedAt !== 'number' ||
    !Number.isFinite(fetchedAt)
  ) {
    return null;
  }
  // A time in the future counts as now, so a bad clock cannot keep an entry for
  // ever or throw it away.
  if (now - fetchedAt > PUBLIC_SITE_MAX_AGE_MS) {
    return null;
  }
  return { ...answer, schema: PUBLIC_SITE_SCHEMA, fetchedAt };
}

export function createPublicSiteStore(
  options: PublicSiteStoreOptions,
): PublicSiteStore {
  const now = options.now ?? Date.now;
  const listeners = new Set<() => void>();
  let entry: StoredEntry | null = null;
  let loaded = false;
  let snapshot: PublicSiteSnapshot = UNKNOWN;
  let inFlight: Promise<void> | null = null;

  const readStorage = (): StoredEntry | null => {
    try {
      return parseStored(
        options.storage()?.getItem(PUBLIC_SITE_KEY) ?? null,
        now(),
      );
    } catch {
      return null;
    }
  };

  const adopt = (next: StoredEntry | null): boolean => {
    entry = next;
    // The snapshot object changes only with the text, so useSyncExternalStore
    // does not re-render for a refetch of the same answer.
    const changed =
      next === null
        ? snapshot.known
        : !snapshot.known || !sameValues(snapshot.values, next.values);
    if (changed) {
      snapshot = next === null ? UNKNOWN : { known: true, values: next.values };
    }
    return changed;
  };

  const ensureLoaded = (): void => {
    if (!loaded) {
      loaded = true;
      adopt(readStorage());
    }
  };

  const notify = (): void => {
    for (const listener of [...listeners]) {
      listener();
    }
  };

  const onStorage = (event: Event): void => {
    const key = (event as StorageEvent).key;
    if (key !== null && key !== PUBLIC_SITE_KEY) {
      return;
    }
    if (adopt(readStorage())) {
      notify();
    }
  };

  // A saved time ahead of the clock is never throttled, so a bad clock cannot
  // hold a refresh off.
  const throttled = (): boolean => {
    if (entry === null) {
      return false;
    }
    const age = now() - entry.fetchedAt;
    return age >= 0 && age < PUBLIC_SITE_MIN_REFRESH_MS;
  };

  const run = async (): Promise<void> => {
    let answer: PublicSiteAnswer | null;
    try {
      answer = await options.fetchAnswer();
    } catch {
      // Keeps the cache and says nothing to the visitor.
      return;
    }
    if (answer === null) {
      return;
    }
    const versionChanged = entry?.version !== answer.version;
    const next: StoredEntry = {
      ...answer,
      schema: PUBLIC_SITE_SCHEMA,
      fetchedAt: now(),
    };
    try {
      options.storage()?.setItem(PUBLIC_SITE_KEY, JSON.stringify(next));
    } catch {
      // Storage full or denied: the page still shows the answer from memory.
    }
    const changed = adopt(next);
    if (versionChanged || changed) {
      notify();
    }
  };

  return {
    getSnapshot() {
      ensureLoaded();
      return snapshot;
    },
    subscribe(listener) {
      ensureLoaded();
      if (listeners.size === 0) {
        options.events?.addEventListener('storage', onStorage);
      }
      listeners.add(listener);
      return () => {
        listeners.delete(listener);
        if (listeners.size === 0) {
          options.events?.removeEventListener('storage', onStorage);
        }
      };
    },
    refresh() {
      ensureLoaded();
      if (inFlight !== null) {
        return inFlight;
      }
      if (throttled()) {
        return Promise.resolve();
      }
      const call = run().finally(() => {
        inFlight = null;
      });
      inFlight = call;
      return call;
    },
  };
}

// The generated client; an answer that is not the expected shape counts as a
// failure.
export async function fetchPublicSite(): Promise<PublicSiteAnswer | null> {
  const { data } = await api.GET('/api/public/site');
  return parseAnswer(data);
}

function browserStorage(): SiteStorage | null {
  try {
    return window.localStorage;
  } catch {
    return null;
  }
}

let shared: PublicSiteStore | null = null;

// One store per page, so the early refresh in the layout and the island read
// the same one.
export function publicSiteStore(): PublicSiteStore {
  shared ??= createPublicSiteStore({
    storage: browserStorage,
    fetchAnswer: fetchPublicSite,
    events: window,
  });
  return shared;
}

export const SERVER_SNAPSHOT: PublicSiteSnapshot = UNKNOWN;
