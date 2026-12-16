/*
 * Module Name
 *
 *      basemap-access.ts
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md
 *
 * Abstract
 *
 *      The basemap's short-lived read token. The token only keeps the raw blob URL from casual hot-linking; it is
 *      fetched from the API when the page needs the map and is never built into a page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Client } from 'openapi-fetch';
import { FetchSource, type RangeResponse, type Source } from 'pmtiles';
import type { paths } from '../../api/schema';
import { settle, type ApiResult } from '../logbook/data/logbook-api';

export interface BasemapAccess {
  // "/basemap" locally, the blob container's URL in Azure; no trailing slash, no query.
  baseUrl: string;
  // A SAS query string without the "?"; empty locally.
  token: string;
  // ISO time the token stops working.
  expiresAt: string;
  // The archive to read under baseUrl: "tiles.pmtiles" locally, the Owner's chosen "maptiles-20261209.pmtiles" in Azure.
  tilesFile: string;
  // The GeoNames place file chosen in Settings (the Owner's analyzer map only), read with the same token; null or absent when none is chosen.
  geoNamesFile?: string | null;
  // The chosen Seamap seamark file (seamap-yyyymmdd.pmtiles; Local: seamap.pmtiles); null or absent when none is chosen.
  seamapFile?: string | null;
}

// Ask again this long before expiry. The server hands out a fresh token once less than its renewal margin (15 minutes)
// remains, so asking at 10 minutes always gets one.
const RENEW_BEFORE_MS = 10 * 60 * 1000;
// Never faster than this, so a wrong clock can't turn into a loop.
const MIN_RENEW_DELAY_MS = 60 * 1000;

export async function fetchBasemapAccess(client: Client<paths>): Promise<ApiResult<BasemapAccess>> {
  return settle(() => client.GET('/api/basemap/token'));
}

export function renewDelayMs(expiresAt: string, nowMs: number): number {
  const expires = Date.parse(expiresAt);
  return Math.max(
    MIN_RENEW_DELAY_MS,
    Number.isNaN(expires) ? 0 : expires - nowMs - RENEW_BEFORE_MS,
  );
}

// Adds the token to a request under the basemap base (glyphs, sprites); anything else, or no token, is left alone.
export function withBasemapToken(url: string, baseUrl: string, token: string): string {
  if (token === '' || !url.startsWith(`${baseUrl}/`)) {
    return url;
  }
  return `${url}${url.includes('?') ? '&' : '?'}${token}`;
}

// The PMTiles archive, read with the newest token on every request. Its key is the plain URL, so the library's header
// and directory cache survives a renewal.
export class TokenisedSource implements Source {
  private inner: FetchSource | null = null;
  private innerToken: string | null = null;

  constructor(
    private readonly url: string,
    private readonly currentToken: () => string,
  ) {}

  getKey(): string {
    return this.url;
  }

  getBytes(
    offset: number,
    length: number,
    signal?: AbortSignal,
    etag?: string,
  ): Promise<RangeResponse> {
    const token = this.currentToken();
    if (this.inner === null || this.innerToken !== token) {
      this.inner = new FetchSource(token === '' ? this.url : `${this.url}?${token}`);
      this.innerToken = token;
    }
    return this.inner.getBytes(offset, length, signal, etag);
  }
}
