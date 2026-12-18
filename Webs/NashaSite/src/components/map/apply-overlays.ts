/*
 * Module Name
 *
 *      apply-overlays.ts
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md
 *
 * Abstract
 *
 *      Draws or removes the Owner's extra layers on a site map (GeoNames
 *      places, Seamap seamarks) from the overlays the page worked out
 *      (map-overlays.ts).
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Kept apart from the map component so it is tested with a recording fake and
// no browser.
import { NO_OVERLAYS, type MapOverlays } from './map-overlays';
import { addPlaces, removePlaces, type PlacesTarget } from './place-layers';
import {
  addSeamap,
  removeSeamap,
  seamapParts,
  type SeamapTarget,
} from './seamap-layers';
import type { MapTheme } from './types';

export type OverlayTarget = PlacesTarget & SeamapTarget;

export interface OverlayRequest {
  overlays: MapOverlays | undefined;
  // The resolved basemap base URL, the read token and the theme the map shows.
  base: string;
  token: string;
  theme: MapTheme;
  // The layer the extra layers go under, so the boat's own lines stay on top.
  before: string;
}

// `register` makes the archive known to the map's pmtiles protocol with the
// token (register-pmtiles.ts).
export function applyOverlays(
  map: OverlayTarget,
  request: OverlayRequest,
  register: (base: string, file: string, token: string) => void,
): void {
  const wanted = request.overlays ?? NO_OVERLAYS;
  // The chart's sprite sheet and glyphs are under the same base, never another
  // site.
  const parts = seamapParts(
    request.base,
    wanted.seamap ?? '',
    `${request.base}/sprites`,
    request.theme,
  );
  if (wanted.geoNames === null) {
    removePlaces(map);
  } else {
    register(request.base, wanted.geoNames, request.token);
    addPlaces(
      map,
      { base: request.base, file: wanted.geoNames },
      { labels: true, theme: request.theme, before: request.before },
    );
  }
  if (wanted.seamap === null) {
    removeSeamap(map, parts);
  } else {
    register(request.base, wanted.seamap, request.token);
    addSeamap(map, parts, request.before);
  }
}
