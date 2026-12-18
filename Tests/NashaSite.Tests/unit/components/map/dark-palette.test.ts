/*
 * Module Name
 *
 *      dark-palette.test.ts
 *
 * Reference
 *
 *      docs/architecture/site/where-we-are.md#dark-map-colours
 *
 * Abstract
 *
 *      Tests: the dark map colours (contrast, the coast layer, the Seamap and
 *      GeoNames recolouring) and that the light style is untouched.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { layers, namedFlavor } from '@protomaps/basemaps';
import { describe, expect, it } from 'vitest';
import {
  DARK_HSL,
  DARK_PALETTE,
  basemapLayers,
  darkSeamapLayers,
  hslToHex,
} from '@site/components/map/dark-palette';
import {
  BASEMAP_SOURCE,
  TRACK_COLOURS,
  buildStyle,
} from '@site/components/map/style';
import { buildZoneStyle } from '@site/components/map/zone-style';
import { zoneGeoJson } from '@site/components/map/zone-geo';
import { seamapParts } from '@site/components/map/seamap-layers';

function luminance(hex: string): number {
  const [red = 0, green = 0, blue = 0] = [1, 3, 5].map((start) => {
    const value = parseInt(hex.slice(start, start + 2), 16) / 255;
    return value <= 0.03928 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * red + 0.7152 * green + 0.0722 * blue;
}

function contrast(first: string, second: string): number {
  const high = Math.max(luminance(first), luminance(second));
  const low = Math.min(luminance(first), luminance(second));
  return (high + 0.05) / (low + 0.05);
}

const options = {
  tracks: { type: 'FeatureCollection' as const, features: [] },
  speed: { type: 'FeatureCollection' as const, features: [] },
  selectedId: null,
  colorBy: 'none' as const,
};

describe('hslToHex', () => {
  it('converts the primaries, greys and the chosen colours', () => {
    expect(hslToHex({ h: 0, s: 100, l: 50 })).toBe('#ff0000');
    expect(hslToHex({ h: 240, s: 100, l: 50 })).toBe('#0000ff');
    expect(hslToHex({ h: 200, s: 0, l: 100 })).toBe('#ffffff');
    expect(hslToHex({ h: 200, s: 50, l: 0 })).toBe('#000000');
    expect(hslToHex(DARK_HSL.land)).toBe(DARK_PALETTE.land);
  });
});

describe('the dark palette', () => {
  const p = DARK_PALETTE;

  it('keeps land and water apart (1.5:1)', () => {
    expect(contrast(p.land, p.water)).toBeGreaterThanOrEqual(1.5);
  });

  it('reads the labels against the halo and the land, and the ocean labels against the water (4.5:1)', () => {
    for (const text of [p.label, p.labelMinor]) {
      expect(contrast(text, p.halo)).toBeGreaterThanOrEqual(4.5);
      expect(contrast(text, p.land)).toBeGreaterThanOrEqual(4.5);
    }
    expect(contrast(p.ocean, p.water)).toBeGreaterThanOrEqual(4.5);
    expect(contrast(p.seaLine, p.halo)).toBeGreaterThanOrEqual(4.5);
  });

  it('shows the coast on the water and the track on water and land (3:1)', () => {
    expect(contrast(p.coast, p.water)).toBeGreaterThanOrEqual(3);
    const track = TRACK_COLOURS.dark;
    for (const colour of [track.line, track.selected]) {
      expect(contrast(colour, p.water)).toBeGreaterThanOrEqual(3);
      expect(contrast(colour, p.land)).toBeGreaterThanOrEqual(3);
    }
  });
});

describe('the dark base map layers', () => {
  it('is the stock layers with the palette applied and a coast line just above the water', () => {
    const ids = basemapLayers(BASEMAP_SOURCE, 'dark').map((layer) => layer.id);
    expect(ids[0]).toBe('background');
    expect(ids.indexOf('dark-coast')).toBe(ids.indexOf('water') + 1);
    const earth = basemapLayers(BASEMAP_SOURCE, 'dark').find(
      (layer) => layer.id === 'earth',
    );
    expect(earth).toMatchObject({ paint: { 'fill-color': DARK_PALETTE.land } });
  });

  it('has unique layer ids and known sources in every style, light and dark', () => {
    for (const theme of ['light', 'dark'] as const) {
      const zone = buildZoneStyle(
        theme,
        '/basemap',
        'tiles.pmtiles',
        zoneGeoJson({ lon: 1, lat: 2 }, 25),
      );
      for (const style of [
        buildStyle(theme, '/basemap', 'tiles.pmtiles', options),
        zone,
      ]) {
        const ids = style.layers.map((layer) => layer.id);
        expect(new Set(ids).size).toBe(ids.length);
        for (const layer of style.layers) {
          if ('source' in layer) {
            expect(Object.keys(style.sources)).toContain(layer.source);
          }
        }
        expect(ids[0]).toBe('background');
        expect(style.glyphs).toContain('{fontstack}');
      }
    }
  });

  it('leaves the light style exactly the stock light layers', () => {
    const stock = layers(BASEMAP_SOURCE, namedFlavor('light'), { lang: 'en' });
    expect(basemapLayers(BASEMAP_SOURCE, 'light')).toEqual(stock);
    const style = buildStyle('light', '/basemap', 'tiles.pmtiles', options);
    expect(style.layers.slice(0, stock.length)).toEqual(stock);
    expect(style.layers.some((layer) => layer.id === 'dark-coast')).toBe(false);
  });
});

describe('the dark Seamap and GeoNames colours', () => {
  it('recolours only the chart text, lines and halos for the dark map', () => {
    const [layer] = darkSeamapLayers([
      {
        id: 'x',
        paint: {
          'text-color': ['case', ['<=', 1, 2], '#000', '#333'],
          'text-halo-color': 'rgba(255,255,255,0.8)',
          'text-halo-width': 2,
        },
      },
    ]);
    expect(layer?.paint).toEqual({
      'text-color': [
        'case',
        ['<=', 1, 2],
        DARK_PALETTE.seaDanger,
        DARK_PALETTE.seaLine,
      ],
      'text-halo-color': `${DARK_PALETTE.halo}d9`,
      'text-halo-width': 2,
    });
  });

  it('draws the chart as before in the light theme and recoloured in the dark theme', () => {
    const light = seamapParts('/basemap', 'seamap.pmtiles', '/basemap/sprites');
    expect(
      seamapParts('/basemap', 'seamap.pmtiles', '/basemap/sprites', 'light'),
    ).toEqual(light);
    const dark = seamapParts(
      '/basemap',
      'seamap.pmtiles',
      '/basemap/sprites',
      'dark',
    );
    expect(dark.areas.map((layer) => layer.id)).toEqual(
      light.areas.map((layer) => layer.id),
    );
    expect(JSON.stringify(dark.symbols)).not.toContain('"#333"');
    expect(JSON.stringify(light.symbols)).toContain('"#333"');
  });
});
