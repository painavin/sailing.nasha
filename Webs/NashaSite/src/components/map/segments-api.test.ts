import { describe, expect, it } from 'vitest';
import type { Client } from 'openapi-fetch';
import type { components, paths } from '../../api/schema';
import { circleRing, formatStayDuration, staySummary } from './geo';
import { APPROXIMATE_STAY_LABEL, fetchSegments, STAY_LABEL, toSegmentView } from './segments-api';
import { buildStyle, MIN_STAY_RADIUS_M, STAY_LAYERS, toStaysGeoJson } from './style';

type Segment = components['schemas']['SegmentResponse'];

// Made-up open-ocean positions; never a real place.
const here = { latitude: 1, longitude: -30 };

function segment(overrides: Partial<Segment>): Segment {
  return {
    id: 'seg-0',
    kind: 'Leg',
    start: '2026-01-01T00:00:00Z',
    end: '2026-01-01T06:00:00Z',
    startPosition: here,
    endPosition: here,
    gpsFixCount: 3,
    distanceNm: 18.52,
    straightLineNm: 18,
    movingSeconds: 21600,
    stoppedSeconds: 0,
    avgSogKn: 3,
    maxSogKn: 4,
    avgCourseDegTrue: 90,
    gapCount: 0,
    gapSeconds: 0,
    open: false,
    splitterVersion: 'sample',
    centre: null,
    radiusM: null,
    track: null,
    ...overrides,
  };
}

const leg = (id: string, start: string, times: string[]): Segment =>
  segment({
    id,
    start,
    end: start,
    track: {
      type: 'Feature',
      geometry: {
        type: 'LineString',
        coordinates: [
          [-30, 1],
          [-29.95, 1.05],
          [-29.9, 1.1],
        ],
      },
      times,
    },
  });

const stay = (id: string, start: string, overrides: Partial<Segment> = {}): Segment =>
  segment({
    id,
    kind: 'Stay',
    start,
    end: '2026-01-02T18:00:00Z',
    centre: { latitude: 1.2, longitude: -29.8 },
    radiusM: 120,
    ...overrides,
  });

describe('toSegmentView', () => {
  it('carries the Owner-only publicVisible flag onto the Leg, and leaves it off when the server sent none', () => {
    const times = ['2026-01-01T00:00:00Z', '2026-01-01T01:00:00Z', '2026-01-01T02:00:00Z'];
    const view = toSegmentView({
      segments: [
        { ...leg('hidden', '2026-01-01T00:00:00Z', times), publicVisible: false },
        { ...leg('shown', '2026-01-02T00:00:00Z', times), publicVisible: true },
        leg('crew', '2026-01-03T00:00:00Z', times),
        { ...leg('nulled', '2026-01-04T00:00:00Z', times), publicVisible: null },
      ],
    });

    expect(view.tracks.features.map((feature) => feature.properties.publicVisible)).toEqual([
      false,
      true,
      undefined,
      undefined,
    ]);
  });

  it('turns Legs into numbered track lines with metres and per-point times, oldest first', () => {
    const view = toSegmentView({
      segments: [
        leg('leg-b', '2026-01-03T00:00:00Z', [
          '2026-01-03T00:00:00Z',
          '2026-01-03T01:00:00Z',
          '2026-01-03T02:00:00Z',
        ]),
        leg('leg-a', '2026-01-01T00:00:00Z', [
          '2026-01-01T00:00:00Z',
          '2026-01-01T01:00:00Z',
          '2026-01-01T02:00:00Z',
        ]),
      ],
    });

    expect(view.tracks.features.map((feature) => [feature.id, feature.properties.legIdx])).toEqual([
      ['leg-a', 0],
      ['leg-b', 1],
    ]);
    expect(view.tracks.features[0]?.properties.distanceM).toBeCloseTo(18.52 * 1852, 3);
    expect(view.tracks.features[0]?.properties.times).toHaveLength(3);
  });

  it('keeps a Leg whose times are short, filling the missing ones with its start', () => {
    const view = toSegmentView({
      segments: [leg('leg-a', '2026-01-01T00:00:00Z', ['2026-01-01T00:00:00Z'])],
    });

    expect(view.tracks.features[0]?.properties.times).toEqual([
      '2026-01-01T00:00:00Z',
      '2026-01-01T00:00:00Z',
      '2026-01-01T00:00:00Z',
    ]);
  });

  it('drops a Leg with no usable track and a Leg with one point', () => {
    const one = segment({
      id: 'one',
      track: {
        type: 'Feature',
        geometry: { type: 'LineString', coordinates: [[-30, 1]] },
        times: [],
      },
    });

    const view = toSegmentView({ segments: [segment({ id: 'none' }), one] });

    expect(view.tracks.features).toEqual([]);
  });

  it('draws every Stay at its centre and radius, and marks one found across a gap as approximate', () => {
    const view = toSegmentView({
      segments: [
        stay('stay-a', '2026-01-01T12:00:00Z'),
        stay('stay-b', '2026-01-04T12:00:00Z', { gapCount: 2, gapSeconds: 30000 }),
      ],
    });

    expect(view.stays).toEqual([
      expect.objectContaining({
        id: 'stay-a',
        lon: -29.8,
        lat: 1.2,
        radiusM: 120,
        approximate: false,
        label: STAY_LABEL,
      }),
      expect.objectContaining({ id: 'stay-b', approximate: true, label: APPROXIMATE_STAY_LABEL }),
    ]);
    expect(APPROXIMATE_STAY_LABEL).toBe('Stay · tracker off, position approximate');
  });

  it('skips a Stay that has no position, keeps one with no radius, and ignores unknown kinds', () => {
    const view = toSegmentView({
      segments: [
        stay('no-centre', '2026-01-01T12:00:00Z', { centre: null }),
        stay('no-radius', '2026-01-02T12:00:00Z', { radiusM: null }),
        segment({ id: 'odd', kind: 'Pause' }),
      ],
    });

    expect(view.stays.map((item) => item.id)).toEqual(['no-radius']);
    expect(view.stays[0]?.radiusM).toBeUndefined();
    expect(view.tracks.features).toEqual([]);
  });

  it('is empty for an empty answer', () => {
    expect(toSegmentView({ segments: [] })).toEqual({
      tracks: { type: 'FeatureCollection', features: [] },
      stays: [],
    });
  });
});

describe('fetchSegments', () => {
  it('asks the segments route only, with the range, and passes a failure on', async () => {
    const calls: [string, unknown][] = [];
    const answer = (status: number, body: unknown) =>
      ({
        GET: (path: string, options: unknown) => {
          calls.push([path, options]);
          return Promise.resolve(
            status === 200
              ? { data: body, response: new Response(null, { status }) }
              : { error: body, response: new Response(null, { status }) },
          );
        },
      }) as unknown as Client<paths>;

    const ok = await fetchSegments(answer(200, { segments: [] }), { from: '2026-01-01T00:00:00Z' });
    const refused = await fetchSegments(answer(403, { title: 'Forbidden' }), {});

    expect(ok.ok).toBe(true);
    expect(refused.ok).toBe(false);
    expect(calls[0]).toEqual([
      '/api/tracking/segments',
      { params: { query: { from: '2026-01-01T00:00:00Z' } } },
    ]);
  });
});

describe('stays on the map', () => {
  const stays = toSegmentView({
    segments: [
      stay('stay-a', '2026-01-01T12:00:00Z'),
      stay('stay-b', '2026-01-04T12:00:00Z', { gapCount: 1, radiusM: null }),
    ],
  }).stays;

  it('draws a ring of the stay radius, at least the minimum, flagged approximate or not', () => {
    const geojson = toStaysGeoJson(stays);

    expect(geojson.features.map((feature) => feature.properties)).toEqual([
      { stayId: 'stay-a', approximate: false },
      { stayId: 'stay-b', approximate: true },
    ]);
    const ring = geojson.features[0]?.geometry.coordinates[0] ?? [];
    expect(ring[0]).toEqual(ring.at(-1));
    const north = Math.max(...ring.map((point) => point[1] ?? 0));
    expect((north - 1.2) * 111_195).toBeCloseTo(120, 0);
    const small = circleRing(0, 0, MIN_STAY_RADIUS_M);
    expect(Math.max(...small.map((point) => point[1])) * 111_195).toBeCloseTo(MIN_STAY_RADIUS_M, 0);
  });

  it('puts solid and dashed ring layers under the tracks, filtered on approximate', () => {
    const style = buildStyle('light', 'http://localhost/basemap', 'tiles.pmtiles', {
      tracks: { type: 'FeatureCollection', features: [] },
      speed: { type: 'FeatureCollection', features: [] },
      selectedId: null,
      colorBy: 'none',
      stays: toStaysGeoJson(stays),
    });
    const ids = style.layers.map((layer) => layer.id);

    expect(ids.indexOf(STAY_LAYERS.dashed)).toBeLessThan(ids.indexOf('tracks-casing'));
    const dashed = style.layers.find((layer) => layer.id === STAY_LAYERS.dashed);
    const solid = style.layers.find((layer) => layer.id === STAY_LAYERS.solid);
    expect(dashed && 'filter' in dashed ? dashed.filter : null).toEqual([
      '==',
      ['get', 'approximate'],
      true,
    ]);
    expect(solid && 'filter' in solid ? solid.filter : null).toEqual([
      '==',
      ['get', 'approximate'],
      false,
    ]);
  });

  it('says a Stay in one line a screen reader can take in', () => {
    expect(formatStayDuration('2026-01-01T00:00:00Z', '2026-01-01T18:00:00Z')).toBe('18 h');
    expect(formatStayDuration('2026-01-01T00:00:00Z', '2026-01-05T00:00:00Z')).toBe('4.0 days');
    expect(
      staySummary(
        { label: STAY_LABEL, startedAt: '2026-01-01T00:00:00Z', endedAt: '2026-01-01T18:00:00Z' },
        'UTC',
      ),
    ).toContain('Stay, 1 Jan 2026');
    expect(
      staySummary(
        { label: STAY_LABEL, startedAt: '2026-01-01T00:00:00Z', endedAt: '2026-01-01T18:00:00Z' },
        'UTC',
      ),
    ).toContain('18 h');
  });
});
