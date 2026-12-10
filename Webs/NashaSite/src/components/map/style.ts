// The MapLibre style for one theme: Protomaps layers over our own PMTiles, glyphs and sprites (decision #86),
// with the track layers on top. Pure data; no map library is loaded here, so it is testable without a browser.
import { layers, namedFlavor } from '@protomaps/basemaps';
import type { StyleSpecification } from 'maplibre-gl';
import type { MapTheme } from './types';

export const BASEMAP_SOURCE = 'basemap';
export const TRACKS_SOURCE = 'tracks';
export const TRACK_LAYERS = {
  casing: 'tracks-casing',
  line: 'tracks-line',
  selected: 'tracks-selected',
} as const;

// Required wherever Protomaps or OpenStreetMap data is shown.
export const ATTRIBUTION =
  '<a href="https://www.openstreetmap.org/copyright" target="_blank" rel="noopener noreferrer">© OpenStreetMap contributors</a> · <a href="https://protomaps.com" target="_blank" rel="noopener noreferrer">Protomaps</a>';

// Track colours chosen for 3:1 against the water and land of each flavour (WCAG 1.4.11); see map-component.md.
export const TRACK_COLOURS = {
  light: { casing: '#ffffff', line: '#153066', selectedCasing: '#153066', selected: '#00b4c5' },
  dark: { casing: '#0a1530', line: '#73cdd9', selectedCasing: '#0a1530', selected: '#ffffff' },
} as const satisfies Record<MapTheme, Record<string, string>>;

// The one shape the tracks source takes: a leg per feature, named by featureId.
export interface TrackGeoJson {
  type: 'FeatureCollection';
  features: {
    type: 'Feature';
    geometry: { type: 'LineString'; coordinates: number[][] };
    properties: { featureId: string };
  }[];
}

// "/basemap" or "https://host/basemap" → absolute with no trailing slash (PMTiles needs an absolute URL).
// A plain base only: MapLibre adds ".json" and ".png" to the sprite URL, so a query token can't ride on it.
export function resolveBasemapUrl(basemapUrl: string, origin: string): string {
  const absolute = new URL(basemapUrl, origin);
  absolute.search = '';
  absolute.hash = '';
  return absolute.toString().replace(/\/+$/, '');
}

export function buildStyle(
  theme: MapTheme,
  base: string,
  tracks: TrackGeoJson,
  selectedId: string | null,
): StyleSpecification {
  const colours = TRACK_COLOURS[theme];
  return {
    version: 8,
    glyphs: `${base}/fonts/{fontstack}/{range}.pbf`,
    sprite: `${base}/sprites/${theme}`,
    sources: {
      [BASEMAP_SOURCE]: {
        type: 'vector',
        url: `pmtiles://${base}/tiles.pmtiles`,
        attribution: ATTRIBUTION,
      },
      [TRACKS_SOURCE]: { type: 'geojson', data: tracks },
    },
    layers: [
      ...layers(BASEMAP_SOURCE, namedFlavor(theme), { lang: 'en' }),
      {
        id: TRACK_LAYERS.casing,
        type: 'line',
        source: TRACKS_SOURCE,
        layout: { 'line-cap': 'round', 'line-join': 'round' },
        paint: { 'line-color': colours.casing, 'line-width': 6 },
      },
      {
        id: TRACK_LAYERS.line,
        type: 'line',
        source: TRACKS_SOURCE,
        layout: { 'line-cap': 'round', 'line-join': 'round' },
        paint: { 'line-color': colours.line, 'line-width': 3 },
      },
      {
        id: TRACK_LAYERS.selected,
        type: 'line',
        source: TRACKS_SOURCE,
        filter: selectionFilter(selectedId),
        layout: { 'line-cap': 'round', 'line-join': 'round' },
        paint: { 'line-color': colours.selected, 'line-width': 6 },
      },
    ],
  };
}

// Matches nothing when nothing is selected.
export function selectionFilter(selectedId: string | null): ['==', ['get', string], string] {
  return ['==', ['get', 'featureId'], selectedId ?? ''];
}

// The tracks as plain GeoJSON for the map's source; featureId lets a click and a filter name a leg.
export function toGeoJson(tracks: {
  features: readonly {
    id: string;
    geometry: { coordinates: readonly (readonly [number, number])[] };
    properties: object;
  }[];
}): TrackGeoJson {
  return {
    type: 'FeatureCollection',
    features: tracks.features.map((feature) => ({
      type: 'Feature',
      geometry: {
        type: 'LineString',
        coordinates: feature.geometry.coordinates.map(([lon, lat]) => [lon, lat]),
      },
      properties: { featureId: feature.id },
    })),
  };
}
