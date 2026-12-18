/*
 * Module Name
 *
 *      style.ts
 *
 * Reference
 *
 *      docs/architecture/site/where-we-are.md#the-interface
 *
 * Abstract
 *
 *      The MapLibre style for one theme: Protomaps layers over our own PMTiles,
 *      glyphs and sprites, with the track layers on top. Pure data; no map
 *      library is loaded here, so it is testable without a browser.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { basemapLayers } from './dark-palette';
import type { StyleSpecification } from 'maplibre-gl';
import { segmentSpeedsKn } from './geo';
import { circleRing } from './geo';
import type { ColorBy, MapTheme, StayPoint, TrackFeature } from './types';

export const BASEMAP_SOURCE = 'basemap';
export const TRACKS_SOURCE = 'tracks';
export const SPEED_SOURCE = 'tracks-speed';
export const STAYS_SOURCE = 'stays';
export const STAY_LAYERS = {
  fill: 'stays-fill',
  solid: 'stays-solid',
  dashed: 'stays-dashed',
} as const;

// A Stay with no known radius is drawn at least this big, so its circle is not
// a dot under its marker.
export const MIN_STAY_RADIUS_M = 30;

export interface StaysGeoJson {
  type: 'FeatureCollection';
  features: {
    type: 'Feature';
    geometry: { type: 'Polygon'; coordinates: number[][][] };
    properties: { stayId: string; approximate: boolean; selected: boolean };
  }[];
}

export function toStaysGeoJson(
  stays: readonly StayPoint[],
  selectedId: string | null = null,
): StaysGeoJson {
  return {
    type: 'FeatureCollection',
    features: stays.map((stay) => ({
      type: 'Feature',
      geometry: {
        type: 'Polygon',
        coordinates: [
          circleRing(
            stay.lon,
            stay.lat,
            Math.max(stay.radiusM ?? 0, MIN_STAY_RADIUS_M),
          ),
        ],
      },
      properties: {
        stayId: stay.id,
        approximate: stay.approximate === true,
        selected: stay.id === selectedId,
      },
    })),
  };
}
export const TRACK_LAYERS = {
  casing: 'tracks-casing',
  line: 'tracks-line',
  selected: 'tracks-selected',
  speed: 'tracks-speed',
} as const;

// Speed colouring: brand teal and navy ramps only (page 4), slow to fast, as
// knots at each stop. A cruising catamaran spends most of its time between the
// first and last stop.
export const SPEED_STOPS_KN = [2.5, 5.5, 8] as const;
export const SPEED_RAMP = {
  light: ['#73cdd9', '#0066a1', '#153066'],
  dark: ['#283d91', '#00b4c5', '#e8f2f5'],
} as const satisfies Record<MapTheme, readonly [string, string, string]>;

// A leg that isn't the picked one is dimmed so the picked one reads at a
// glance; nothing picked, all full.
export function lineOpacity(selectedId: string | null): number {
  return selectedId === null ? 1 : 0.5;
}

// Required wherever Protomaps or OpenStreetMap data is shown.
export const ATTRIBUTION =
  '<a href="https://www.openstreetmap.org/copyright" target="_blank" rel="noopener noreferrer">© OpenStreetMap contributors</a> · <a href="https://protomaps.com" target="_blank" rel="noopener noreferrer">Protomaps</a>';

// Track colours chosen for 3:1 against the water and land of each flavour (WCAG
// 1.4.11); see where-we-are.
export const TRACK_COLOURS = {
  light: {
    casing: '#ffffff',
    line: '#153066',
    selectedCasing: '#153066',
    selected: '#00b4c5',
  },
  dark: {
    casing: '#0a1530',
    line: '#73cdd9',
    selectedCasing: '#0a1530',
    selected: '#ffffff',
  },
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

// The picked leg (or every leg when none is picked) as one short segment per
// step, each with its speed in knots.
export interface SpeedGeoJson {
  type: 'FeatureCollection';
  features: {
    type: 'Feature';
    geometry: { type: 'LineString'; coordinates: number[][] };
    properties: { sog: number };
  }[];
}

export function toSpeedGeoJson(
  features: readonly TrackFeature[],
  selectedId: string | null,
): SpeedGeoJson {
  const shown =
    selectedId === null
      ? features
      : features.filter((leg) => leg.id === selectedId);
  return {
    type: 'FeatureCollection',
    features: shown.flatMap((leg) => {
      const speeds = segmentSpeedsKn(leg);
      return speeds.flatMap((sog, stepIdx) => {
        const from = leg.geometry.coordinates[stepIdx];
        const to = leg.geometry.coordinates[stepIdx + 1];
        return from === undefined || to === undefined
          ? []
          : [
              {
                type: 'Feature' as const,
                geometry: {
                  type: 'LineString' as const,
                  coordinates: [[...from], [...to]],
                },
                properties: { sog },
              },
            ];
      });
    }),
  };
}

// "/basemap" or "https://host/basemap" → absolute with no trailing slash
// (PMTiles needs an absolute URL). A plain base only: MapLibre adds ".json" and
// ".png" to the sprite URL, so a query token can't ride on it.
export function resolveBasemapUrl(basemapUrl: string, origin: string): string {
  const absolute = new URL(basemapUrl, origin);
  absolute.search = '';
  absolute.hash = '';
  return absolute.toString().replace(/\/+$/, '');
}

export interface StyleOptions {
  tracks: TrackGeoJson;
  speed: SpeedGeoJson;
  selectedId: string | null;
  colorBy: ColorBy;
  stays?: StaysGeoJson;
}

export function buildStyle(
  theme: MapTheme,
  base: string,
  tilesFile: string,
  options: StyleOptions,
): StyleSpecification {
  const { tracks, speed, selectedId, colorBy } = options;
  const stays = options.stays ?? toStaysGeoJson([]);
  const colours = TRACK_COLOURS[theme];
  const ramp = SPEED_RAMP[theme];
  const speeding = colorBy === 'speed';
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
      [TRACKS_SOURCE]: { type: 'geojson', data: tracks },
      [SPEED_SOURCE]: { type: 'geojson', data: speed },
      [STAYS_SOURCE]: { type: 'geojson', data: stays },
    },
    layers: [
      ...basemapLayers(BASEMAP_SOURCE, theme),
      {
        id: STAY_LAYERS.fill,
        type: 'fill',
        source: STAYS_SOURCE,
        paint: {
          'fill-color': colours.line,
          'fill-opacity': ['case', ['get', 'selected'], 0.3, 0.12],
        },
      },
      {
        id: STAY_LAYERS.solid,
        type: 'line',
        source: STAYS_SOURCE,
        filter: ['==', ['get', 'approximate'], false],
        paint: {
          'line-color': colours.line,
          'line-width': ['case', ['get', 'selected'], 5, 2],
        },
      },
      {
        id: STAY_LAYERS.dashed,
        type: 'line',
        source: STAYS_SOURCE,
        filter: ['==', ['get', 'approximate'], true],
        paint: {
          'line-color': colours.line,
          'line-width': ['case', ['get', 'selected'], 5, 2],
          'line-dasharray': [2, 2],
        },
      },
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
        paint: {
          'line-color': colours.line,
          'line-width': 3,
          'line-opacity': lineOpacity(selectedId),
        },
      },
      {
        id: TRACK_LAYERS.selected,
        type: 'line',
        source: TRACKS_SOURCE,
        filter: selectionFilter(selectedId),
        layout: {
          'line-cap': 'round',
          'line-join': 'round',
          visibility: speeding ? 'none' : 'visible',
        },
        paint: { 'line-color': colours.selected, 'line-width': 6 },
      },
      {
        id: TRACK_LAYERS.speed,
        type: 'line',
        source: SPEED_SOURCE,
        layout: {
          'line-cap': 'butt',
          visibility: speeding ? 'visible' : 'none',
        },
        paint: {
          'line-width': 6,
          'line-color': [
            'interpolate',
            ['linear'],
            ['get', 'sog'],
            SPEED_STOPS_KN[0],
            ramp[0],
            SPEED_STOPS_KN[1],
            ramp[1],
            SPEED_STOPS_KN[2],
            ramp[2],
          ],
        },
      },
    ],
  };
}

// Matches nothing when nothing is selected.
export function selectionFilter(
  selectedId: string | null,
): ['==', ['get', string], string] {
  return ['==', ['get', 'featureId'], selectedId ?? ''];
}

// The tracks as plain GeoJSON for the map's source; featureId lets a click and
// a filter name a leg.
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
        coordinates: feature.geometry.coordinates.map(([lon, lat]) => [
          lon,
          lat,
        ]),
      },
      properties: { featureId: feature.id },
    })),
  };
}
