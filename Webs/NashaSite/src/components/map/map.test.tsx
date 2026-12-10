import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { Schemas } from '../../api/client';
import {
  bearingDeg,
  extentOf,
  extentOfFeature,
  formatDistance,
  formatLegTime,
  haversineM,
  legSummary,
  segmentSpeedsKn,
  toTrackCollection,
} from './geo';
import {
  ATTRIBUTION,
  buildStyle,
  resolveBasemapUrl,
  selectionFilter,
  toGeoJson,
  toSpeedGeoJson,
  TRACK_LAYERS,
} from './style';
import { fitFeature, styleHasLayer, type FitTarget } from './fit';
import { currentTheme } from './theme-watch';
import { providerFromConfig } from './TrackMap';
import { TrackLegList } from './TrackLegList';
import { failureMessage, rangeFromSearch } from './tracks-api';
import type { TrackCollection, TrackFeature } from './types';

// Made-up positions in open ocean, labelled as sample data; never a real place.
const SAMPLE_START = '2026-01-01T12:00:00Z';
const SAMPLE_END = '2026-01-01T18:30:00Z';

function sampleLeg(id: string, legIdx: number, distanceM?: number): TrackFeature {
  return {
    type: 'Feature',
    id,
    geometry: {
      type: 'LineString',
      coordinates: [
        [-30, 1],
        [-29.9, 1.1],
        [-29.8, 1.3],
      ],
    },
    properties: {
      startedAt: SAMPLE_START,
      endedAt: SAMPLE_END,
      times: [SAMPLE_START, '2026-01-01T15:00:00Z', SAMPLE_END],
      legIdx,
      ...(distanceM === undefined ? {} : { distanceM }),
    },
  };
}

const sampleTracks: TrackCollection = {
  type: 'FeatureCollection',
  features: [sampleLeg('leg-0', 0, 74_080), sampleLeg('leg-1', 1)],
};

function styleFor(
  theme: 'light' | 'dark',
  selectedId: string | null,
  colorBy: 'none' | 'speed' = 'none',
  tilesFile = 'tiles.pmtiles',
) {
  return buildStyle(theme, 'http://localhost:7180/basemap', tilesFile, {
    tracks: toGeoJson(sampleTracks),
    speed: toSpeedGeoJson(sampleTracks.features, selectedId),
    selectedId,
    colorBy,
  });
}

describe('geo helpers', () => {
  it('finds the extent of every coordinate, and none for an empty collection', () => {
    expect(extentOf(sampleTracks)).toEqual([-30, 1, -29.8, 1.3]);
    expect(extentOf({ type: 'FeatureCollection', features: [] })).toBeNull();
    expect(extentOfFeature(sampleLeg('x', 0))).toEqual([-30, 1, -29.8, 1.3]);
  });

  it('writes distance in nautical miles, or nothing when unknown', () => {
    expect(formatDistance(74_080)).toBe('40 nm');
    expect(formatDistance(1852 * 2.5)).toBe('2.5 nm');
    expect(formatDistance(undefined)).toBeNull();
    expect(formatDistance(-1)).toBeNull();
    expect(formatDistance(Number.NaN)).toBeNull();
  });

  it('shows a time in the named zone and says which zone it is', () => {
    expect(formatLegTime('2026-01-01T12:00:00Z', 'UTC')).toContain('12:00');
    expect(formatLegTime('2026-01-01T12:00:00Z', 'America/New_York')).toContain('07:00');
    // A bad zone falls back to UTC rather than throwing; a bad time is empty.
    expect(formatLegTime('2026-01-01T12:00:00Z', 'Not/AZone')).toContain('12:00');
    expect(formatLegTime('nonsense', 'UTC')).toBe('');
  });

  it('summarises a leg in one sentence a screen reader can take in', () => {
    const text = legSummary(sampleLeg('leg-0', 0, 74_080), 'UTC');
    expect(text).toContain('Leg 1');
    expect(text).toContain('from 1 Jan 2026');
    expect(text).toContain('40 nm');
  });

  it('maps the API response, dropping bad numbers and one-point legs, and keeps ISO times', () => {
    const response = {
      type: 'FeatureCollection',
      bbox: null,
      features: [
        {
          type: 'Feature',
          id: 'leg-0',
          geometry: {
            type: 'LineString',
            coordinates: [
              [-30, 1],
              ['-29.9', '1.1'],
              ['nope', 2],
            ],
          },
          properties: {
            legIdx: 0,
            startedAt: SAMPLE_START,
            endedAt: SAMPLE_END,
            times: [SAMPLE_START, '2026-01-01T15:00:00Z', SAMPLE_END],
            distanceM: 5000,
            fixCount: 3,
          },
        },
        {
          type: 'Feature',
          id: 'leg-1',
          geometry: { type: 'LineString', coordinates: [[-30, 1]] },
          properties: {
            legIdx: 1,
            startedAt: SAMPLE_START,
            endedAt: SAMPLE_END,
            times: [SAMPLE_START],
            distanceM: 0,
            fixCount: 1,
          },
        },
      ],
    } as Schemas['TrackCollectionResponse'];

    const collection = toTrackCollection(response);

    expect(collection.features).toHaveLength(1);
    const [leg] = collection.features;
    expect(leg?.geometry.coordinates).toEqual([
      [-30, 1],
      [-29.9, 1.1],
    ]);
    expect(leg?.properties.times).toEqual([SAMPLE_START, '2026-01-01T15:00:00Z']);
    expect(leg?.properties.distanceM).toBe(5000);
  });
});

describe('basemap style', () => {
  const base = resolveBasemapUrl('/basemap', 'http://localhost:7180/where-we-are/');

  it('resolves a relative base against the page and drops a query, hash and trailing slash', () => {
    expect(base).toBe('http://localhost:7180/basemap');
    expect(resolveBasemapUrl('https://maps.example/base/?x=1#y', 'http://localhost/')).toBe(
      'https://maps.example/base',
    );
  });

  it('points tiles, glyphs and sprites at the one contract, with the theme in the sprite name', () => {
    const light = styleFor('light', null);
    const dark = styleFor('dark', null);

    expect(light.sources.basemap).toMatchObject({
      type: 'vector',
      url: 'pmtiles://http://localhost:7180/basemap/tiles.pmtiles',
    });
    expect(light.glyphs).toBe('http://localhost:7180/basemap/fonts/{fontstack}/{range}.pbf');
    expect(light.sprite).toBe('http://localhost:7180/basemap/sprites/light');
    expect(dark.sprite).toBe('http://localhost:7180/basemap/sprites/dark');
  });

  it('reads the dated archive the token response names', () => {
    const dated = styleFor('light', null, 'none', 'tiles-20261209.pmtiles');

    expect(dated.sources.basemap).toMatchObject({
      url: 'pmtiles://http://localhost:7180/basemap/tiles-20261209.pmtiles',
    });
  });

  it('names OpenStreetMap contributors and Protomaps on the basemap source', () => {
    const style = styleFor('light', null);

    expect(ATTRIBUTION).toContain('OpenStreetMap contributors');
    expect(ATTRIBUTION).toContain('Protomaps');
    expect(style.sources.basemap).toMatchObject({ attribution: ATTRIBUTION });
  });

  it('puts the track layers above every basemap layer, with the selection filter on the last', () => {
    const style = styleFor('dark', 'leg-1');
    const ids = style.layers.map((layer) => layer.id);

    expect(ids.slice(-4)).toEqual([
      TRACK_LAYERS.casing,
      TRACK_LAYERS.line,
      TRACK_LAYERS.selected,
      TRACK_LAYERS.speed,
    ]);
    const selected = style.layers.at(-2);
    expect(selected && 'filter' in selected ? selected.filter : null).toEqual(
      selectionFilter('leg-1'),
    );
    expect(ids.length).toBeGreaterThan(20);
  });

  it('selects nothing when nothing is chosen, and carries only the leg id into the source', () => {
    expect(selectionFilter(null)).toEqual(['==', ['get', 'featureId'], '']);
    const geojson = toGeoJson(sampleTracks);
    expect(geojson.features[0]?.properties).toEqual({ featureId: 'leg-0' });
    expect(JSON.stringify(geojson)).not.toContain('startedAt');
  });
});

describe('theme', () => {
  it('prefers the class the toggle sets, then the device setting', () => {
    const root = (classes: string[]) =>
      ({ classList: { contains: (name: string) => classes.includes(name) } }) as HTMLElement;
    expect(currentTheme(root(['dark']), false)).toBe('dark');
    expect(currentTheme(root(['light']), true)).toBe('light');
    expect(currentTheme(root([]), true)).toBe('dark');
    expect(currentTheme(root([]), false)).toBe('light');
  });
});

describe('provider', () => {
  it('uses maplibre unless a known provider is configured', () => {
    expect(providerFromConfig(undefined)).toBe('maplibre');
    expect(providerFromConfig('maplibre')).toBe('maplibre');
    expect(providerFromConfig('google')).toBe('maplibre');
  });
});

describe('the date range from the address', () => {
  it('passes from, until and maxGapHours through and ignores everything else', () => {
    expect(
      rangeFromSearch('?from=2026-01-01T00:00:00Z&until=2026-02-01T00:00:00Z&maxGapHours=3&x=1'),
    ).toEqual({ from: '2026-01-01T00:00:00Z', until: '2026-02-01T00:00:00Z', maxGapHours: '3' });
    expect(rangeFromSearch('')).toEqual({});
    expect(rangeFromSearch('?from=')).toEqual({});
  });
});

describe('failure messages', () => {
  const failure = (kind: Parameters<typeof failureMessage>[0]['kind']) => ({
    ok: false as const,
    kind,
    status: 0,
    problem: null,
  });

  it('say plainly what went wrong', () => {
    expect(failureMessage(failure('unauthorized'))).toContain('Sign in');
    expect(failureMessage(failure('forbidden'))).toContain('crew');
    expect(failureMessage(failure('validation'))).toContain('date range');
    expect(failureMessage(failure('failed'))).toContain('could not be loaded');
    expect(failureMessage({ ...failure('failed'), timedOut: true })).toContain('too long');
  });
});

describe('TrackLegList', () => {
  it('lists every leg as a button with its times and distance, and marks the selected one', () => {
    const html = renderToStaticMarkup(
      <TrackLegList
        tracks={sampleTracks}
        selectedId="leg-1"
        onSelect={() => undefined}
        timeZone="UTC"
      />,
    );

    expect(html.match(/<button/g)).toHaveLength(2);
    expect(html).toContain('Leg 1');
    expect(html).toContain('Leg 2');
    expect(html).toContain('40 nm');
    expect(html).toContain('From 1 Jan 2026');
    expect(html).toContain('aria-pressed="true"');
    expect(html.match(/aria-pressed="false"/g)).toHaveLength(1);
  });
});

describe('speed and bearing helpers', () => {
  it('measures a degree of latitude as about 60 nautical miles', () => {
    expect(haversineM([0, 0], [0, 1]) / 1852).toBeCloseTo(60, 0);
  });

  it('gives compass bearings for the four directions', () => {
    expect(bearingDeg([0, 0], [0, 1])).toBeCloseTo(0, 5);
    expect(bearingDeg([0, 0], [1, 0])).toBeCloseTo(90, 5);
    expect(bearingDeg([0, 1], [0, 0])).toBeCloseTo(180, 5);
    expect(bearingDeg([1, 0], [0, 0])).toBeCloseTo(270, 5);
  });

  it('derives knots per step from distance and time, and zero for a step with no time', () => {
    const leg: TrackFeature = {
      ...sampleLeg('leg-x', 0),
      geometry: {
        type: 'LineString',
        coordinates: [
          [0, 0],
          [0, 1],
          [0, 1],
        ],
      },
      properties: {
        ...sampleLeg('leg-x', 0).properties,
        times: ['2026-01-01T00:00:00Z', '2026-01-01T12:00:00Z', '2026-01-01T12:00:00Z'],
      },
    };

    const speeds = segmentSpeedsKn(leg);

    expect(speeds[0]).toBeCloseTo(5, 0);
    expect(speeds[1]).toBe(0);
  });

  it('builds speed segments for the picked leg only, or every leg when none is picked', () => {
    expect(toSpeedGeoJson(sampleTracks.features, 'leg-1').features).toHaveLength(2);
    expect(toSpeedGeoJson(sampleTracks.features, null).features).toHaveLength(4);
    expect(toSpeedGeoJson(sampleTracks.features, 'nope').features).toHaveLength(0);
  });

  it('shows the speed layer, and hides the plain highlight, only when colouring by speed', () => {
    const plain = styleFor('light', 'leg-0');
    const speeding = styleFor('light', 'leg-0', 'speed');
    const visibility = (style: ReturnType<typeof styleFor>, id: string) =>
      style.layers.find((layer) => layer.id === id)?.layout?.visibility;

    expect(visibility(plain, TRACK_LAYERS.speed)).toBe('none');
    expect(visibility(plain, TRACK_LAYERS.selected)).toBe('visible');
    expect(visibility(speeding, TRACK_LAYERS.speed)).toBe('visible');
    expect(visibility(speeding, TRACK_LAYERS.selected)).toBe('none');
  });
});

describe('fitting to a picked leg', () => {
  function fakeMap() {
    const calls: Parameters<FitTarget['fitBounds']>[] = [];
    return { calls, fitBounds: (...args: Parameters<FitTarget['fitBounds']>) => calls.push(args) };
  }
  const overlay = { top: 190, right: 50, bottom: 50, left: 50 };

  it('fits the leg bounds with the overlay padding', () => {
    const map = fakeMap();

    expect(fitFeature(map, sampleLeg('leg-0', 0), overlay, true)).toBe(true);

    expect(map.calls).toEqual([
      [
        [
          [-30, 1],
          [-29.8, 1.3],
        ],
        { padding: overlay, maxZoom: 12, animate: true },
      ],
    ]);
  });

  it('fits again for the same leg, and for another', () => {
    const map = fakeMap();

    fitFeature(map, sampleLeg('leg-0', 0), undefined, true);
    fitFeature(map, sampleLeg('leg-0', 0), undefined, true);
    fitFeature(map, sampleLeg('leg-1', 1), undefined, true);

    expect(map.calls).toHaveLength(3);
    expect(map.calls[0]?.[1].padding).toEqual({ top: 48, right: 48, bottom: 48, left: 48 });
  });

  it('still moves the map, without animation, for reduced motion', () => {
    const map = fakeMap();

    fitFeature(map, sampleLeg('leg-0', 0), overlay, false);

    expect(map.calls[0]?.[1].animate).toBe(false);
  });

  it('gives a one-place leg a zero-size box rather than skipping it', () => {
    const map = fakeMap();
    const still: TrackFeature = {
      ...sampleLeg('leg-0', 0),
      geometry: {
        type: 'LineString',
        coordinates: [
          [-30, 1],
          [-30, 1],
        ],
      },
    };

    expect(fitFeature(map, still, overlay, true)).toBe(true);

    expect(map.calls[0]?.[0]).toEqual([
      [-30, 1],
      [-30, 1],
    ]);
  });

  it('does nothing for a leg with no points', () => {
    const map = fakeMap();
    const empty: TrackFeature = {
      ...sampleLeg('leg-0', 0),
      geometry: { type: 'LineString', coordinates: [] },
    };

    expect(fitFeature(map, empty, overlay, true)).toBe(false);
    expect(map.calls).toHaveLength(0);
  });

  it('counts the style as ready when our layer is there, even if tiles are still loading', () => {
    const loading = {
      isStyleLoaded: () => false,
      getLayer: (id: string) => (id === TRACK_LAYERS.line ? {} : undefined),
    };
    const restyling = { getLayer: () => undefined };

    expect(styleHasLayer(loading, TRACK_LAYERS.line)).toBe(true);
    expect(styleHasLayer(restyling, TRACK_LAYERS.line)).toBe(false);
  });
});
