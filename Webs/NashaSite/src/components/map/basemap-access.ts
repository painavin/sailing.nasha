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
 *      The basemap's short-lived read token. The token only keeps the raw blob
 *      URL from casual hot-linking; it is fetched from the API when the page
 *      needs the map and is never built into a page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { FetchSource, type RangeResponse, type Source } from 'pmtiles';
import type { RequestScope } from '../../api/resilient-fetch';
import { fetchPublicFilesAnswer, renewDelayMs } from '../../lib/public-files';
import type { ApiResult } from '../logbook/data/logbook-api';

export { renewDelayMs };

export interface BasemapAccess {
  // "/basemap" locally, the blob container's URL in Azure; no trailing slash,
  // no query.
  baseUrl: string;
  // A SAS query string without the "?"; empty locally.
  token: string;
  // ISO time the token stops working.
  expiresAt: string;
  // The archive to read under baseUrl: "tiles.pmtiles" locally, the Owner's
  // chosen "maptiles-20261209.pmtiles" in Azure.
  tilesFile: string;
  // The GeoNames place file chosen in Settings (the Owner's analyzer map only),
  // read with the same token; null or absent when none is chosen.
  geoNamesFile?: string | null;
  // The chosen Seamap seamark file (seamap-yyyymmdd.pmtiles; Local:
  // seamap.pmtiles); null or absent when none is chosen.
  seamapFile?: string | null;
}

// Asked past the cache: a renewal must get a fresh token. A 200 with no chosen
// tiles file is a failure, as the server's 404 is.
export async function fetchBasemapAccess(
  scope?: RequestScope,
): Promise<ApiResult<BasemapAccess>> {
  const result = await fetchPublicFilesAnswer('basemap', undefined, scope);
  if (!result.ok) {
    return result;
  }
  const { baseUrl, token, expiresAt, selected } = result.data;
  if (typeof selected.tiles !== 'string' || selected.tiles === '') {
    return { ok: false, kind: 'notFound', status: 404, problem: null };
  }
  return {
    ok: true,
    data: {
      baseUrl,
      token,
      expiresAt,
      tilesFile: selected.tiles,
      geoNamesFile: selected.geoNames ?? null,
      seamapFile: selected.seamap ?? null,
    },
  };
}

// Adds the token to a request under the basemap base (glyphs, sprites);
// anything else, or no token, is left alone.
export function withBasemapToken(
  url: string,
  baseUrl: string,
  token: string,
): string {
  if (token === '' || !url.startsWith(`${baseUrl}/`)) {
    return url;
  }
  return `${url}${url.includes('?') ? '&' : '?'}${token}`;
}

// The PMTiles archive, read with the newest token on every request. Its key is
// the plain URL, so the library's header and directory cache survives a
// renewal.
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
      this.inner = new FetchSource(
        token === '' ? this.url : `${this.url}?${token}`,
      );
      this.innerToken = token;
    }
    return this.inner.getBytes(offset, length, signal, etag);
  }
}
