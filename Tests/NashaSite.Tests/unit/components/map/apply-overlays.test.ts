/*
 * Module Name
 *
 *      apply-overlays.test.ts
 *
 * Abstract
 *
 *      Tests: which extra layers a map draws; applying the overlays to a map.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  applyOverlays,
  type OverlayRequest,
  type OverlayTarget,
} from '@site/components/map/apply-overlays';
import {
  chosenOverlays,
  NO_OVERLAYS,
  sameOverlays,
} from '@site/components/map/map-overlays';
import {
  PLACES_CREDIT,
  PLACES_DOTS,
  PLACES_LABELS,
  PLACES_SOURCE,
} from '@site/components/map/place-layers';
import {
  SEAMAP_CREDIT,
  SEAMAP_SOURCE,
} from '@site/components/map/seamap-layers';
import { FALLBACK, type PublicSiteValues } from '@site/lib/public-site/store';

const files = {
  geoNamesFile: 'geonames-20261214.pmtiles',
  seamapFile: 'seamap-20261214.pmtiles',
};
const on: PublicSiteValues = {
  ...FALLBACK,
  geoNamesPublic: true,
  geoNamesPrivate: true,
  seamapPublic: true,
  seamapPrivate: true,
};

describe('which extra layers a map draws', () => {
  it('draws nothing by default, for either audience', () => {
    expect(chosenOverlays(files, FALLBACK, 'public')).toEqual(NO_OVERLAYS);
    expect(chosenOverlays(files, FALLBACK, 'private')).toEqual(NO_OVERLAYS);
  });

  it('draws a layer only when its switch for this audience is on and its file is chosen', () => {
    expect(
      chosenOverlays(files, { ...FALLBACK, geoNamesPublic: true }, 'public'),
    ).toEqual({
      geoNames: files.geoNamesFile,
      seamap: null,
    });
    // The public switch does nothing on the private map, and the other way
    // round.
    expect(
      chosenOverlays(files, { ...FALLBACK, geoNamesPublic: true }, 'private'),
    ).toEqual(NO_OVERLAYS);
    expect(
      chosenOverlays(files, { ...FALLBACK, seamapPrivate: true }, 'private'),
    ).toEqual({
      geoNames: null,
      seamap: files.seamapFile,
    });
    expect(chosenOverlays(files, on, 'public')).toEqual({
      geoNames: files.geoNamesFile,
      seamap: files.seamapFile,
    });
  });

  it('draws nothing for a switch that is on while no file is chosen, and fails closed without a token answer', () => {
    expect(chosenOverlays({ geoNamesFile: null }, on, 'public')).toEqual(
      NO_OVERLAYS,
    );
    expect(
      chosenOverlays({ geoNamesFile: '', seamapFile: '' }, on, 'private'),
    ).toEqual(NO_OVERLAYS);
    expect(chosenOverlays(null, on, 'public')).toEqual(NO_OVERLAYS);
  });

  it('compares overlays by file', () => {
    expect(
      sameOverlays(
        { geoNames: 'a', seamap: null },
        { geoNames: 'a', seamap: null },
      ),
    ).toBe(true);
    expect(
      sameOverlays(
        { geoNames: 'a', seamap: null },
        { geoNames: null, seamap: null },
      ),
    ).toBe(false);
  });
});

// A recording fake of the few map calls the layers use.
function fakeMap(existing: string[] = ['stays-fill']) {
  const layers = new Set(existing);
  const sources = new Map<string, Record<string, unknown>>();
  const calls: string[] = [];
  const target: OverlayTarget = {
    getSource: (id) => (sources.has(id) ? {} : undefined),
    getLayer: (id) => (layers.has(id) ? {} : undefined),
    addSource: (id, source) => {
      sources.set(id, source);
      calls.push(`+source ${id}`);
    },
    addLayer: (layer, before) => {
      const { id } = layer as unknown as { id: string };
      layers.add(id);
      calls.push(
        `+layer ${id}${before === undefined ? '' : ` before ${before}`}`,
      );
    },
    removeLayer: (id) => {
      layers.delete(id);
      calls.push(`-layer ${id}`);
    },
    removeSource: (id) => {
      sources.delete(id);
      calls.push(`-source ${id}`);
    },
    setFilter: () => undefined,
    addSprite: (id, url) => calls.push(`+sprite ${id} ${url}`),
    removeSprite: (id) => calls.push(`-sprite ${id}`),
  };
  // The attributions MapLibre's control would show: those of the sources
  // present.
  const credits = () =>
    [...sources.values()].map((source) =>
      typeof source.attribution === 'string' ? source.attribution : '',
    );
  return { target, sources, layers, calls, credits };
}

const request = (overlays: OverlayRequest['overlays']): OverlayRequest => ({
  overlays,
  base: 'https://store.example/basemap',
  token: 'sig=1',
  theme: 'light',
  before: 'stays-fill',
});

describe('applying the overlays to a map', () => {
  it('adds the places and the seamarks from our own files, under the stays, and registers both archives', () => {
    const map = fakeMap();
    const registered: string[] = [];

    applyOverlays(
      map.target,
      request({ geoNames: files.geoNamesFile, seamap: files.seamapFile }),
      (base, file, token) => registered.push(`${base}/${file}?${token}`),
    );

    expect(registered).toEqual([
      'https://store.example/basemap/geonames-20261214.pmtiles?sig=1',
      'https://store.example/basemap/seamap-20261214.pmtiles?sig=1',
    ]);
    expect(map.sources.get(PLACES_SOURCE)?.url).toBe(
      'pmtiles://https://store.example/basemap/geonames-20261214.pmtiles',
    );
    expect(map.sources.get(SEAMAP_SOURCE)?.url).toBe(
      'pmtiles://https://store.example/basemap/seamap-20261214.pmtiles',
    );
    expect(map.calls).toContain(`+layer ${PLACES_DOTS} before stays-fill`);
    expect(map.calls).toContain(`+layer ${PLACES_LABELS} before stays-fill`);
    // The sprite sheet comes from the same base as the glyphs and tiles, never
    // another site.
    expect(map.calls).toContain(
      '+sprite freenauticalchart https://store.example/basemap/sprites/freenauticalchart',
    );
    expect(map.calls.filter((call) => call.includes('openwaters'))).toEqual([]);
  });

  it('shows the credits only while a layer is on', () => {
    const map = fakeMap();
    expect(map.credits()).toEqual([]);

    applyOverlays(
      map.target,
      request({ geoNames: files.geoNamesFile, seamap: null }),
      () => undefined,
    );
    expect(map.credits()).toEqual([PLACES_CREDIT]);

    applyOverlays(
      map.target,
      request({ geoNames: files.geoNamesFile, seamap: files.seamapFile }),
      () => undefined,
    );
    expect(map.credits()).toEqual([PLACES_CREDIT, SEAMAP_CREDIT]);

    applyOverlays(map.target, request(NO_OVERLAYS), () => undefined);
    expect(map.credits()).toEqual([]);
  });

  it('removes a layer when its switch goes off and leaves the other one alone', () => {
    const map = fakeMap();
    applyOverlays(
      map.target,
      request({ geoNames: files.geoNamesFile, seamap: files.seamapFile }),
      () => undefined,
    );

    applyOverlays(
      map.target,
      request({ geoNames: null, seamap: files.seamapFile }),
      () => undefined,
    );

    expect(map.sources.has(PLACES_SOURCE)).toBe(false);
    expect(map.layers.has(PLACES_DOTS)).toBe(false);
    expect(map.sources.has(SEAMAP_SOURCE)).toBe(true);
    expect(map.calls.filter((call) => call.startsWith('-sprite'))).toEqual([]);
  });

  it('adds nothing twice when asked again with the same overlays, and a new style starts clean', () => {
    const map = fakeMap();
    applyOverlays(
      map.target,
      request({ geoNames: files.geoNamesFile, seamap: null }),
      () => undefined,
    );
    const after = map.calls.length;

    applyOverlays(
      map.target,
      request({ geoNames: files.geoNamesFile, seamap: null }),
      () => undefined,
    );

    expect(map.calls).toHaveLength(after);
  });

  it('draws nothing and touches nothing when there are no overlays', () => {
    const map = fakeMap();

    applyOverlays(map.target, request(undefined), () => {
      throw new Error('nothing to register');
    });

    expect(map.calls).toEqual([]);
  });
});
