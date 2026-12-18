/*
 * Module Name
 *
 *      dark-palette.ts
 *
 * Reference
 *
 *      docs/architecture/site/where-we-are.md#dark-map-colours
 *
 * Abstract
 *
 *      The dark colours of every site map: one plain-data palette, the
 *      Protomaps flavour and the coast line made from it, and the dark colours
 *      of the Seamap chart and the GeoNames places. Pure data; the light theme
 *      is not here.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { layers, namedFlavor, type Flavor } from '@protomaps/basemaps';
import type { LayerSpecification } from 'maplibre-gl';
import type { MapTheme } from './types';

export interface Hsl {
  h: number;
  s: number;
  l: number;
}

// The colours Navin chose, as hue, saturation and lightness; `sea` is the
// lightness of the chart's text and lines.
export const DARK_HSL = {
  land: { h: 216, s: 25, l: 34 },
  water: { h: 211, s: 66, l: 19 },
  coast: { h: 207, s: 48, l: 87 },
  road: { h: 215, s: 19, l: 45 },
  roadMajor: { h: 214, s: 20, l: 55 },
  label: { h: 0, s: 0, l: 100 },
  ocean: { h: 202, s: 52, l: 75 },
  halo: { h: 214, s: 31, l: 16 },
  sea: 90,
} as const;

export function hslToHex({ h, s, l }: Hsl): string {
  const sat = Math.min(100, Math.max(0, s)) / 100;
  const light = Math.min(100, Math.max(0, l)) / 100;
  const hue = (((h % 360) + 360) % 360) / 360;
  const chroma = sat * Math.min(light, 1 - light);
  const channel = (offset: number): string => {
    const k = (offset + hue * 12) % 12;
    const value = light - chroma * Math.max(-1, Math.min(k - 3, 9 - k, 1));
    return Math.round(value * 255)
      .toString(16)
      .padStart(2, '0');
  };
  return `#${channel(0)}${channel(8)}${channel(4)}`;
}

function shifted(colour: Hsl, lightness: number): string {
  return hslToHex({ ...colour, l: colour.l + lightness });
}

const hsl = DARK_HSL;

// Colours with no value of their own follow another: land use, buildings and
// road casings the land, the minor labels the label.
export const DARK_PALETTE = {
  land: hslToHex(hsl.land),
  water: hslToHex(hsl.water),
  landuse: shifted(hsl.land, -2),
  coast: hslToHex(hsl.coast),
  building: shifted(hsl.land, -4),
  road: hslToHex(hsl.road),
  roadMajor: hslToHex(hsl.roadMajor),
  roadCasing: shifted(hsl.land, -6),
  boundary: hslToHex(hsl.coast),
  label: hslToHex(hsl.label),
  labelMinor: shifted(hsl.label, -8),
  halo: hslToHex(hsl.halo),
  ocean: hslToHex(hsl.ocean),
  // The Seamap chart is drawn for a light chart; these replace its dark text
  // and lines.
  seaLine: hslToHex({ h: 210, s: 25, l: hsl.sea }),
  seaGrey: hslToHex({ h: 205, s: 15, l: hsl.sea - 12 }),
  seaDanger: '#ffb3b3',
} as const;

const p = DARK_PALETTE;

// The stock dark flavour with every colour that shows on the map replaced.
export function darkFlavor(): Flavor {
  return {
    ...namedFlavor('dark'),
    background: p.water,
    earth: p.land,
    water: p.water,
    park_a: p.landuse,
    park_b: p.landuse,
    hospital: p.landuse,
    industrial: p.landuse,
    school: p.landuse,
    wood_a: p.landuse,
    wood_b: p.landuse,
    scrub_a: p.landuse,
    scrub_b: p.landuse,
    glacier: p.landuse,
    sand: p.landuse,
    beach: p.landuse,
    pedestrian: p.landuse,
    aerodrome: p.landuse,
    zoo: p.landuse,
    military: p.landuse,
    runway: p.road,
    tunnel_other_casing: p.roadCasing,
    tunnel_minor_casing: p.roadCasing,
    tunnel_link_casing: p.roadCasing,
    tunnel_major_casing: p.roadCasing,
    tunnel_highway_casing: p.roadCasing,
    tunnel_other: p.road,
    tunnel_minor: p.road,
    tunnel_link: p.road,
    tunnel_major: p.road,
    tunnel_highway: p.road,
    pier: p.roadMajor,
    buildings: p.building,
    minor_service_casing: p.roadCasing,
    minor_casing: p.roadCasing,
    link_casing: p.roadCasing,
    major_casing_late: p.roadCasing,
    highway_casing_late: p.roadCasing,
    major_casing_early: p.roadCasing,
    highway_casing_early: p.roadCasing,
    other: p.road,
    minor_service: p.road,
    minor_a: p.road,
    minor_b: p.road,
    link: p.roadMajor,
    major: p.roadMajor,
    highway: p.roadMajor,
    railway: p.road,
    boundaries: p.boundary,
    bridges_other_casing: p.roadCasing,
    bridges_minor_casing: p.roadCasing,
    bridges_link_casing: p.roadCasing,
    bridges_major_casing: p.roadCasing,
    bridges_highway_casing: p.roadCasing,
    bridges_other: p.road,
    bridges_minor: p.road,
    bridges_link: p.roadMajor,
    bridges_major: p.roadMajor,
    bridges_highway: p.roadMajor,
    roads_label_minor: p.labelMinor,
    roads_label_minor_halo: p.halo,
    roads_label_major: p.label,
    roads_label_major_halo: p.halo,
    ocean_label: p.ocean,
    subplace_label: p.labelMinor,
    subplace_label_halo: p.halo,
    city_label: p.label,
    city_label_halo: p.halo,
    state_label: p.labelMinor,
    state_label_halo: p.halo,
    country_label: p.label,
    address_label: p.labelMinor,
    address_label_halo: p.halo,
    landcover: {
      grassland: p.landuse,
      barren: p.landuse,
      urban_area: p.landuse,
      farmland: p.landuse,
      glacier: p.landuse,
      scrub: p.landuse,
      forest: p.landuse,
    },
  };
}

// The base map's layers for a theme. The dark map also gets a coast line along
// the edge of the land (the base map draws land and sea with no outline), just
// above the water.
export function basemapLayers(
  source: string,
  theme: MapTheme,
): LayerSpecification[] {
  if (theme === 'light') {
    return layers(source, namedFlavor('light'), { lang: 'en' });
  }
  const base = layers(source, darkFlavor(), { lang: 'en' });
  const coast: LayerSpecification = {
    id: 'dark-coast',
    type: 'line',
    source,
    'source-layer': 'earth',
    layout: { 'line-join': 'round' },
    paint: {
      'line-color': p.coast,
      'line-width': [
        'interpolate',
        ['linear'],
        ['zoom'],
        4,
        0.8,
        10,
        1.3,
        15,
        2,
      ],
    },
  };
  const waterIdx = base.findIndex((layer) => layer.id === 'water');
  base.splice(waterIdx + 1, 0, coast);
  return base;
}

// The Seamap layers' light-chart colours, as @openwaters/seamap writes them,
// mapped to the dark ones.
const SEAMAP_DARK: Readonly<Record<string, string>> = {
  '#333': p.seaLine,
  '#3d3d3d': p.seaLine,
  '#666': p.seaGrey,
  '#768c97': p.seaGrey,
  '#000': p.seaDanger,
  black: p.seaLine,
  gray: p.seaGrey,
  green: '#5ddc7a',
  '#ec008c': '#ff5cc0',
  // The chart's 80% white halo becomes the dark halo at 85% (an 8-digit hex
  // colour).
  'rgba(255,255,255,0.8)': `${p.halo}d9`,
};

function recolour(value: unknown): unknown {
  if (typeof value === 'string') {
    return SEAMAP_DARK[value] ?? value;
  }
  if (Array.isArray(value)) {
    return value.map((item: unknown) => recolour(item));
  }
  if (value !== null && typeof value === 'object') {
    return Object.fromEntries(
      Object.entries(value).map(([key, item]) => [key, recolour(item)]),
    );
  }
  return value;
}

// The chart layers with only their paint recoloured for the dark map.
export function darkSeamapLayers<T extends { id: string }>(
  chartLayers: readonly T[],
): T[] {
  return chartLayers.map((layer) => {
    const paint = (layer as { paint?: unknown }).paint;
    return paint === undefined
      ? layer
      : { ...layer, paint: recolour(paint) as never };
  });
}

// The GeoNames dots and names: the label colour on the halo in the dark map.
export const DARK_PLACES = { text: p.label, halo: p.halo } as const;
