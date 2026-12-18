/*
 * Module Name
 *
 *      seamap-layers.test.ts
 *
 * Abstract
 *
 *      Tests: seamap wiring.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  AREAS_BEFORE,
  SEAMAP_CREDIT,
  SEAMAP_SOURCE,
  SERVED_FONTS,
  SYMBOLS_BEFORE,
  addSeamap,
  removeSeamap,
  seamapFont,
  seamapParts,
  type SeamapTarget,
} from '@site/components/map/seamap-layers';

const parts = seamapParts(
  '/basemap',
  'seamap.pmtiles',
  'http://localhost/local/splitter/seamap-sprites',
);

function fakeMap(existing: string[]): SeamapTarget & { calls: string[] } {
  const layersPresent = new Set(existing);
  let source = false;
  const calls: string[] = [];
  return {
    calls,
    getSource: () => source,
    getLayer: (id) => layersPresent.has(id),
    addSource: (id) => {
      source = true;
      calls.push(`source:${id}`);
    },
    addLayer: (layer, beforeId) => {
      layersPresent.add((layer as { id: string }).id);
      calls.push(`layer:${(layer as { id: string }).id}@${beforeId ?? ''}`);
    },
    addSprite: (id, url) => calls.push(`sprite:${id}=${url}`),
    removeSprite: (id) => calls.push(`-sprite:${id}`),
    removeLayer: (id) => layersPresent.delete(id),
    removeSource: () => {
      source = false;
      calls.push('-source');
    },
  };
}

describe('seamap wiring', () => {
  it('reads our own PMTiles source and credits Open Waters and OpenStreetMap', () => {
    expect(parts.source.url).toBe('pmtiles:///basemap/seamap.pmtiles');
    expect(parts.source.type).toBe('vector');
    expect(parts.source.attribution).toBe(SEAMAP_CREDIT);
    expect(SEAMAP_CREDIT).toBe(
      '© Open Waters: Seamap, © OpenStreetMap contributors',
    );
  });

  it('uses the sprite sheet we serve, and no layer points at the chart source under another id', () => {
    expect(parts.sprite.url).toBe(
      'http://localhost/local/splitter/seamap-sprites/freenauticalchart',
    );
    const all = [...parts.areas, ...parts.symbols] as {
      id: string;
      source?: string;
    }[];
    expect(all.length).toBeGreaterThan(20);
    for (const layer of all) {
      expect(layer.source ?? SEAMAP_SOURCE).toBe(SEAMAP_SOURCE);
    }
  });

  it('asks only for glyphs our basemap fonts folder serves', () => {
    expect(seamapFont('Noto Sans Medium Italic')).toBe('Noto Sans Italic');
    const fonts = new Set<string>();
    for (const layer of [...parts.areas, ...parts.symbols] as {
      layout?: Record<string, unknown>;
    }[]) {
      const font = layer.layout?.['text-font'];
      if (Array.isArray(font)) {
        JSON.stringify(font)
          .match(/"Noto Sans[^"]*"/g)
          ?.forEach((name) => fonts.add(name.slice(1, -1)));
      }
    }
    expect(fonts.size).toBeGreaterThan(0);
    for (const font of fonts) {
      expect(SERVED_FONTS).toContain(font);
    }
  });

  it('puts the areas under the land and the symbols under the analyzer layers, and removes it all', () => {
    const map = fakeMap([AREAS_BEFORE, SYMBOLS_BEFORE]);
    addSeamap(map, parts);
    const first = map.calls.indexOf(`source:${SEAMAP_SOURCE}`);
    expect(first).toBeGreaterThan(-1);
    expect(
      map.calls.filter((call) => call.endsWith(`@${AREAS_BEFORE}`)),
    ).toHaveLength(parts.areas.length);
    expect(
      map.calls.filter((call) => call.endsWith(`@${SYMBOLS_BEFORE}`)),
    ).toHaveLength(parts.symbols.length);

    const before = map.calls.length;
    addSeamap(map, parts);
    expect(map.calls).toHaveLength(before);

    removeSeamap(map, parts);
    expect(map.calls.slice(-2)).toEqual([
      '-source',
      `-sprite:${parts.sprite.id}`,
    ]);
    expect(map.getLayer(parts.symbols[0]?.id ?? '')).toBe(false);
  });
});
