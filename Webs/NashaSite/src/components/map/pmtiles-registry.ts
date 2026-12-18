/*
 * Module Name
 *
 *      pmtiles-registry.ts
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md
 *
 * Abstract
 *
 *      The PMTiles archives and the newest read token for each basemap base, in
 *      a module of its own so the early warm-up (basemap-warm.ts) can start the
 *      header read without loading the map library, and the map then reuses the
 *      same PMTiles instance, so the header and root directory are fetched
 *      once.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { PMTiles, Protocol } from 'pmtiles';
import { TokenisedSource } from './basemap-access';

export const DEFAULT_TILES_FILE = 'tiles.pmtiles';

export const protocol = new Protocol();

const archives = new Map<string, PMTiles>();
// The newest token for each basemap base, read on every request, so a renewal
// needs no new map.
const currentTokens = new Map<string, string>();

export function setBasemapToken(base: string, token: string): void {
  currentTokens.set(base, token);
}

export function basemapTokenFor(base: string): string {
  return currentTokens.get(base) ?? '';
}

// The key is the plain URL (base plus file), so a renewed token never makes a
// second instance, a new dated file is a new archive, and the GeoNames file
// (same base, same token) is a second archive beside the map's.
export function registerArchive(
  base: string,
  tilesFile: string,
  token: string,
): PMTiles {
  setBasemapToken(base, token);
  const url = `${base}/${tilesFile}`;
  let archive = archives.get(url);
  if (archive === undefined) {
    archive = new PMTiles(
      new TokenisedSource(url, () => basemapTokenFor(base)),
    );
    archives.set(url, archive);
    protocol.add(archive);
  }
  return archive;
}

// Reads the header and root directory now. A failure is left for the map's own
// first read to report: it fetches the same bytes and shows the problem, and
// the library does not cache a failed read.
export function warmArchive(
  base: string,
  tilesFile: string,
  token: string,
): Promise<void> {
  return registerArchive(base, tilesFile, token)
    .getHeader()
    .then(
      () => undefined,
      () => undefined,
    );
}
