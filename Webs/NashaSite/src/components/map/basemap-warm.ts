/*
 * Module Name
 *
 *      basemap-warm.ts
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md
 *      docs/architecture/tracking/gps-fix-serving.md section 2
 *
 * Abstract
 *
 *      Starts the basemap early for crew (basemap-and-places "Warming"): as soon as the page shows the crew cards,
 *      ask for the token and begin the connection and the PMTiles header read, instead of waiting for the map island
 *      to hydrate.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// A signed-out visitor never gets here: nothing runs while the crew wrapper is hidden.
import type { Client } from 'openapi-fetch';
import { createApiClient } from '../../api/client';
import { createRequestScope } from '../../api/resilient-fetch';
import type { paths } from '../../api/schema';
import { CREW_CARDS_ATTRIBUTE } from '../where/layout';
import { fetchBasemapAccess, type BasemapAccess } from './basemap-access';
import { warmArchive } from './pmtiles-registry';
import { resolveBasemapUrl } from './style';
import type { ApiResult } from '../logbook/data/logbook-api';

// The blob host the CSP already allows (astro.config.mjs, staticwebapp.config.json; swa-config.test.ts keeps them
// equal). Using it lets the connection start while the token request is still in flight; the token's own host is
// added too if it ever differs.
export const BASEMAP_PRECONNECT_ORIGIN = 'https://svnashastorage.blob.core.windows.net';

// A token this close to expiry is not worth reusing; the server always hands out one with at least 15 minutes left.
const REUSE_MARGIN_MS = 5 * 60 * 1000;

let shared: Promise<ApiResult<BasemapAccess>> | null = null;

// One token request per page: the early start and the map island both come here, and the second gets the first's
// promise. A failure is forgotten so the next caller asks again.
export function sharedBasemapAccess(client: Client<paths>): Promise<ApiResult<BasemapAccess>> {
  if (shared === null) {
    return refetch(client);
  }
  return shared.then((result) =>
    result.ok && Date.parse(result.data.expiresAt) - Date.now() > REUSE_MARGIN_MS
      ? result
      : refetch(client),
  );
}

function refetch(client: Client<paths>): Promise<ApiResult<BasemapAccess>> {
  const request = fetchBasemapAccess(client);
  shared = request;
  void request.then((result) => {
    if (!result.ok && shared === request) {
      shared = null;
    }
  });
  return request;
}

// Test hook: forget the shared request.
export function resetSharedBasemapAccess(): void {
  shared = null;
}

// The Local host serves the basemap from the same origin, so there is nothing to connect to.
export function shouldPreconnect(origin: string, pageUrl: string): boolean {
  const page = new URL(pageUrl);
  return origin !== page.origin && !['localhost', '127.0.0.1', '[::1]'].includes(page.hostname);
}

export function addPreconnect(doc: Document, origin: string): void {
  const exists = [...doc.head.querySelectorAll('link[rel="preconnect"]')].some(
    (link) => link.getAttribute('href') === origin,
  );
  if (exists) {
    return;
  }
  const link = doc.createElement('link');
  link.rel = 'preconnect';
  link.href = origin;
  link.crossOrigin = '';
  doc.head.append(link);
}

export interface WarmDeps {
  doc: Document;
  pageUrl: string;
  client: Client<paths>;
}

export async function warmBasemap({ doc, pageUrl, client }: WarmDeps): Promise<void> {
  if (shouldPreconnect(BASEMAP_PRECONNECT_ORIGIN, pageUrl)) {
    addPreconnect(doc, BASEMAP_PRECONNECT_ORIGIN);
  }
  const result = await sharedBasemapAccess(client);
  if (!result.ok) {
    // The map's own request asks again and shows the failure; there is nothing to report from here.
    return;
  }
  const base = resolveBasemapUrl(result.data.baseUrl, pageUrl);
  const origin = new URL(base).origin;
  if (shouldPreconnect(origin, pageUrl)) {
    addPreconnect(doc, origin);
  }
  await warmArchive(base, result.data.tilesFile, result.data.token);
}

// Called once from the page: waits for the crew wrapper to be shown (the roles cache shows it before first paint, a
// real check shows it a little later), then warms once.
export function startEarlyBasemap(doc: Document, pageUrl: string): void {
  const wrapper = doc.querySelector<HTMLElement>(`[${CREW_CARDS_ATTRIBUTE}]`);
  if (wrapper === null) {
    return;
  }
  let started = false;
  const begin = () => {
    if (started || wrapper.hidden) {
      return;
    }
    started = true;
    observer.disconnect();
    void warmBasemap({ doc, pageUrl, client: createApiClient(createRequestScope()) });
  };
  const observer = new MutationObserver(begin);
  observer.observe(wrapper, { attributes: true, attributeFilter: ['hidden'] });
  begin();
}
