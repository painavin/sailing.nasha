/*
 * Module Name
 *
 *      seamap-layers.ts
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md
 *
 * Abstract
 *
 *      The Seamap seamark chart (@openwaters/seamap): its source, layers and
 *      sprite sheet, all served by us (NashaWeb locally, the basemap container
 *      in Azure), so a visitor's browser never asks openwaters.io.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { layers, sources, sprite } from '@openwaters/seamap';
import { darkSeamapLayers } from './dark-palette';
import type { MapTheme } from './types';

export const SEAMAP_SOURCE = 'seamap';
// The basemap's own credit already names OpenStreetMap, so it is not repeated.
export const SEAMAP_CREDIT = '© Open Waters: Seamap';

// Our basemap fonts folder has Noto Sans Regular, Italic and Medium but no
// Medium Italic (hazard depths), so those use Italic.
const FONT_FALLBACK: Readonly<Record<string, string>> = {
  'Noto Sans Medium Italic': 'Noto Sans Italic',
};

export function seamapFont(name: string): string {
  return FONT_FALLBACK[name] ?? name;
}

// The fonts our basemap folder serves, which the mapped chart layers may use.
export const SERVED_FONTS: readonly string[] = [
  'Noto Sans Regular',
  'Noto Sans Italic',
  'Noto Sans Medium',
];

// The chart's draw order around the base map: areas under the land fill,
// symbols above everything of the base map. SYMBOLS_BEFORE is the analyzer's
// first own layer; a site map passes its first overlay layer instead.
export const AREAS_BEFORE = 'earth';
export const SYMBOLS_BEFORE = 'raw-line';
// The name of the sprite sheet under a sprite base (the package's sheet is
// freenauticalchart.{json,png}).
export const SEAMAP_SPRITE_NAME = 'freenauticalchart';

export interface SeamapParts {
  source: Record<string, unknown>;
  areas: { id: string }[];
  symbols: { id: string }[];
  sprite: { id: string; url: string };
}

// `base` is where the files are served ("/basemap" or the container),
// `spriteBase` the folder holding the sprite sheet.
export function seamapParts(
  base: string,
  file: string,
  spriteBase: string,
  theme: MapTheme = 'light',
): SeamapParts {
  const chart = layers({ font: seamapFont });
  // The chart is drawn for a light map; the dark map recolours its text, lines
  // and halos.
  const dark = theme === 'dark';
  const areas = dark ? darkSeamapLayers(chart.areas) : chart.areas;
  const symbols = dark ? darkSeamapLayers(chart.symbols) : chart.symbols;
  const source = sources({ url: `pmtiles://${base}/${file}` });
  const vector = source[SEAMAP_SOURCE] as Record<string, unknown>;
  return {
    source: { ...vector, attribution: SEAMAP_CREDIT },
    areas,
    symbols,
    sprite: sprite(spriteBase),
  };
}

// The few MapLibre calls used, so the wiring can be tested with a recording
// fake.
export interface SeamapTarget {
  addSource(id: string, source: never): unknown;
  addLayer(layer: never, beforeId?: string): unknown;
  addSprite(id: string, url: string): unknown;
  removeSprite(id: string): unknown;
  removeLayer(id: string): unknown;
  removeSource(id: string): unknown;
  getSource(id: string): unknown;
  getLayer(id: string): unknown;
}

export function addSeamap(
  map: SeamapTarget,
  parts: SeamapParts,
  symbolsBefore: string = SYMBOLS_BEFORE,
): void {
  if (map.getSource(SEAMAP_SOURCE)) {
    return;
  }
  map.addSprite(parts.sprite.id, parts.sprite.url);
  map.addSource(SEAMAP_SOURCE, parts.source as never);
  const before = (id: string): string | undefined =>
    map.getLayer(id) ? id : undefined;
  for (const layer of parts.areas) {
    map.addLayer(layer as never, before(AREAS_BEFORE));
  }
  for (const layer of parts.symbols) {
    map.addLayer(layer as never, before(symbolsBefore));
  }
}

export function removeSeamap(map: SeamapTarget, parts: SeamapParts): void {
  if (!map.getSource(SEAMAP_SOURCE)) {
    return;
  }
  for (const layer of [...parts.symbols, ...parts.areas]) {
    if (map.getLayer(layer.id)) {
      map.removeLayer(layer.id);
    }
  }
  map.removeSource(SEAMAP_SOURCE);
  map.removeSprite(parts.sprite.id);
}
