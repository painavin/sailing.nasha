/*
 * Module Name
 *
 *      register-pmtiles.ts
 *
 * Abstract
 *
 *      The one-time MapLibre setup both maps share: the worker URL and the
 *      pmtiles protocol.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { addProtocol, setWorkerUrl } from 'maplibre-gl';
// MapLibre 6 looks for its worker beside the bundle, where Vite doesn't put it,
// so the URL is given explicitly.
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?url';
import { protocol, registerArchive } from './pmtiles-registry';

let protocolRegistered = false;

// MapLibre's protocol table is global, so this runs once per page however many
// maps there are. The archive itself may already exist: the early warm-up
// (basemap-warm.ts) registers it and reads its header first.
export function registerPmtiles(
  base: string,
  tilesFile: string,
  token: string,
): void {
  if (!protocolRegistered) {
    setWorkerUrl(workerUrl);
    addProtocol('pmtiles', protocol.tile);
    protocolRegistered = true;
  }
  registerArchive(base, tilesFile, token);
}
