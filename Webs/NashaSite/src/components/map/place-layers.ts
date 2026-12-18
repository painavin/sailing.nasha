/*
 * Module Name
 *
 *      place-layers.ts
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md
 *
 * Abstract
 *
 *      The GeoNames places as a vector layer: dots coloured by kind from zoom
 *      11 and names from zoom 13, read by byte range from the GeoNames PMTiles
 *      file.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Used by the Owner's analyzer map and by the site's maps when the Owner
// switches it on; the layer draws what the file holds around the part of the
// world in view and nothing about the boat.
import { DARK_PLACES } from './dark-palette';
import type { MapTheme } from './types';
import {
  kindColourExpression,
  kindFilterExpression,
  type PlaceKindWord,
} from './place-kinds';

export const PLACES_SOURCE = 'geonames';
export const PLACES_DOTS = 'geonames-dots';
export const PLACES_LABELS = 'geonames-labels';
export const PLACES_CREDIT = 'Place names: GeoNames, CC BY 4.0';
// The tile file holds zoom 11 only; the dots show from there and the names from
// 13.
export const PLACES_MIN_ZOOM = 11;
export const PLACE_LABELS_MIN_ZOOM = 13;
// The basemap's glyph folder serves this fontstack.
const LABEL_FONT = 'Noto Sans Regular';

export interface PlacesArchive {
  // The basemap base URL ("/basemap" or the container) and the GeoNames file
  // under it.
  base: string;
  file: string;
}

// The few MapLibre calls used, so the wiring is tested with a recording fake.
export interface PlacesTarget {
  addSource(id: string, source: never): unknown;
  addLayer(layer: never, beforeId?: string): unknown;
  removeLayer(id: string): unknown;
  removeSource(id: string): unknown;
  getSource(id: string): unknown;
  getLayer(id: string): unknown;
  setFilter(id: string, filter: never): unknown;
}

export interface PlacesOptions {
  // Names need the basemap's glyphs; the plain background has none.
  labels: boolean;
  theme: MapTheme;
  // The layer the places go under (the track or the analyzer's own layers),
  // when it exists.
  before?: string;
  // Every kind is shown unless a smaller set is given.
  shown?: ReadonlySet<PlaceKindWord>;
}

export function addPlaces(
  map: PlacesTarget,
  archive: PlacesArchive,
  options: PlacesOptions,
): void {
  const dark = options.theme === 'dark';
  const before =
    options.before !== undefined && map.getLayer(options.before)
      ? options.before
      : undefined;
  if (!map.getSource(PLACES_SOURCE)) {
    map.addSource(PLACES_SOURCE, {
      type: 'vector',
      url: `pmtiles://${archive.base}/${archive.file}`,
      attribution: PLACES_CREDIT,
    } as never);
    map.addLayer(
      {
        id: PLACES_DOTS,
        type: 'circle',
        source: PLACES_SOURCE,
        'source-layer': 'places',
        minzoom: PLACES_MIN_ZOOM,
        paint: {
          'circle-radius': 4.5,
          'circle-color': kindColourExpression(),
          'circle-stroke-color': dark ? DARK_PLACES.halo : '#ffffff',
          'circle-stroke-width': 1.5,
        },
      } as never,
      before,
    );
    if (options.labels) {
      map.addLayer(
        {
          id: PLACES_LABELS,
          type: 'symbol',
          source: PLACES_SOURCE,
          'source-layer': 'places',
          minzoom: PLACE_LABELS_MIN_ZOOM,
          layout: {
            'text-field': ['get', 'name'],
            'text-font': [LABEL_FONT],
            'text-size': 12,
            'text-offset': [0, 0.9],
            'text-anchor': 'top',
          },
          paint: {
            'text-color': dark ? DARK_PLACES.text : '#1b2733',
            'text-halo-color': dark ? DARK_PLACES.halo : '#ffffff',
            'text-halo-width': 1.5,
          },
        } as never,
        before,
      );
    }
  }
  if (options.shown !== undefined) {
    const filter = kindFilterExpression(options.shown) as never;
    for (const id of [PLACES_LABELS, PLACES_DOTS]) {
      if (map.getLayer(id)) {
        map.setFilter(id, filter);
      }
    }
  }
}

export function removePlaces(map: PlacesTarget): void {
  for (const id of [PLACES_LABELS, PLACES_DOTS]) {
    if (map.getLayer(id)) {
      map.removeLayer(id);
    }
  }
  if (map.getSource(PLACES_SOURCE)) {
    map.removeSource(PLACES_SOURCE);
  }
}
