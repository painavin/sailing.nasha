/*
 * Module Name
 *
 *      zone-style.ts
 *
 * Abstract
 *
 *      The MapLibre style for the zone picker: the same Protomaps basemap as the track map (style.ts), with the
 *      zone's circle and centre on top. Pure data, so it is testable without a browser.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { layers, namedFlavor } from '@protomaps/basemaps';
import type { StyleSpecification } from 'maplibre-gl';
import { ATTRIBUTION, BASEMAP_SOURCE, TRACK_COLOURS } from './style';
import type { MapTheme } from './types';
import type { ZoneGeoJson } from './zone-geo';

export const ZONE_SOURCE = 'zone';
export const ZONE_LAYERS = { fill: 'zone-fill', line: 'zone-line', centre: 'zone-centre' } as const;

export function buildZoneStyle(
  theme: MapTheme,
  base: string,
  tilesFile: string,
  zone: ZoneGeoJson,
): StyleSpecification {
  // Colours that already clear 3:1 on the water and land of each flavour (track map, WCAG 1.4.11).
  const colours = TRACK_COLOURS[theme];
  return {
    version: 8,
    glyphs: `${base}/fonts/{fontstack}/{range}.pbf`,
    sprite: `${base}/sprites/${theme}`,
    sources: {
      [BASEMAP_SOURCE]: {
        type: 'vector',
        url: `pmtiles://${base}/${tilesFile}`,
        attribution: ATTRIBUTION,
      },
      [ZONE_SOURCE]: { type: 'geojson', data: zone },
    },
    layers: [
      ...layers(BASEMAP_SOURCE, namedFlavor(theme), { lang: 'en' }),
      {
        id: ZONE_LAYERS.fill,
        type: 'fill',
        source: ZONE_SOURCE,
        filter: ['==', ['geometry-type'], 'Polygon'],
        paint: { 'fill-color': colours.line, 'fill-opacity': 0.18 },
      },
      {
        id: ZONE_LAYERS.line,
        type: 'line',
        source: ZONE_SOURCE,
        filter: ['==', ['geometry-type'], 'Polygon'],
        paint: { 'line-color': colours.line, 'line-width': 3 },
      },
      {
        id: ZONE_LAYERS.centre,
        type: 'circle',
        source: ZONE_SOURCE,
        filter: ['==', ['geometry-type'], 'Point'],
        paint: {
          'circle-radius': 7,
          'circle-color': colours.selected,
          'circle-stroke-color': colours.selectedCasing,
          'circle-stroke-width': 3,
        },
      },
    ],
  };
}
