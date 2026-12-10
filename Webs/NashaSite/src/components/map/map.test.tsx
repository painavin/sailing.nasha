import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { Schemas } from '../../api/client';
import {
  extentOf,
  extentOfFeature,
  formatDistance,
  formatLegTime,
  legSummary,
  toTrackCollection,
} from './geo';
import {
  ATTRIBUTION,
  buildStyle,
  resolveBasemapUrl,
  selectionFilter,
  toGeoJson,
  TRACK_LAYERS,
} from './style';
import { currentTheme } from './theme-watch';
import { providerFromConfig } from './TrackMap';
import { TrackLegList } from './TrackLegList';
import { rangeFromSearch } from './tracks-api';
import { failureMessage } from './TracksPanel';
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
    const light = buildStyle('light', base, toGeoJson(sampleTracks), null);
    const dark = buildStyle('dark', base, toGeoJson(sampleTracks), null);

    expect(light.sources.basemap).toMatchObject({
      type: 'vector',
      url: 'pmtiles://http://localhost:7180/basemap/tiles.pmtiles',
    });
    expect(light.glyphs).toBe('http://localhost:7180/basemap/fonts/{fontstack}/{range}.pbf');
    expect(light.sprite).toBe('http://localhost:7180/basemap/sprites/light');
    expect(dark.sprite).toBe('http://localhost:7180/basemap/sprites/dark');
  });

  it('names OpenStreetMap contributors and Protomaps on the basemap source', () => {
    const style = buildStyle('light', base, toGeoJson(sampleTracks), null);

    expect(ATTRIBUTION).toContain('OpenStreetMap contributors');
    expect(ATTRIBUTION).toContain('Protomaps');
    expect(style.sources.basemap).toMatchObject({ attribution: ATTRIBUTION });
  });

  it('puts the track layers above every basemap layer, with the selection filter on the last', () => {
    const style = buildStyle('dark', base, toGeoJson(sampleTracks), 'leg-1');
    const ids = style.layers.map((layer) => layer.id);

    expect(ids.slice(-3)).toEqual([TRACK_LAYERS.casing, TRACK_LAYERS.line, TRACK_LAYERS.selected]);
    const selected = style.layers.at(-1);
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
