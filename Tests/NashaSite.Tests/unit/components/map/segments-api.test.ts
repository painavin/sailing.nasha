/*
 * Module Name
 *
 *      segments-api.test.ts
 *
 * Abstract
 *
 *      Tests: toSegmentView; fetchSegmentPage.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import type { Client } from 'openapi-fetch';
import type { components, paths } from '@site/api/schema';
import {
  circleRing,
  formatStayDuration,
  staySummary,
} from '@site/components/map/geo';
import {
  fetchSegmentPage,
  toSegmentView,
  viewOfPages,
  type SegmentPage,
} from '@site/components/map/segments-api';
import { stayLabel } from '@site/components/map/stay-kind';
import {
  buildStyle,
  MIN_STAY_RADIUS_M,
  STAY_LAYERS,
  toStaysGeoJson,
} from '@site/components/map/style';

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

const stay = (
  id: string,
  start: string,
  overrides: Partial<Segment> = {},
): Segment =>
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
    const times = [
      '2026-01-01T00:00:00Z',
      '2026-01-01T01:00:00Z',
      '2026-01-01T02:00:00Z',
    ];
    const view = toSegmentView({
      segments: [
        {
          ...leg('hidden', '2026-01-01T00:00:00Z', times),
          publicVisible: false,
        },
        { ...leg('shown', '2026-01-02T00:00:00Z', times), publicVisible: true },
        leg('crew', '2026-01-03T00:00:00Z', times),
        {
          ...leg('nulled', '2026-01-04T00:00:00Z', times),
          publicVisible: null,
        },
      ],
    });

    expect(
      view.tracks.features.map((feature) => feature.properties.publicVisible),
    ).toEqual([false, true, undefined, undefined]);
  });

  it('carries open and the Owner-only endedByOwner onto the Leg', () => {
    const times = ['2026-01-01T00:00:00Z', '2026-01-01T01:00:00Z'];
    const view = toSegmentView({
      segments: [
        {
          ...leg('ended', '2026-01-01T00:00:00Z', times),
          endedByOwner: true,
        },
        { ...leg('growing', '2026-01-02T00:00:00Z', times), open: true },
        { ...leg('crew', '2026-01-03T00:00:00Z', times), endedByOwner: null },
      ],
    });

    expect(
      view.tracks.features.map((feature) => [
        feature.properties.open,
        feature.properties.endedByOwner,
      ]),
    ).toEqual([
      [false, true],
      [true, undefined],
      [false, undefined],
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

    expect(
      view.tracks.features.map((feature) => [
        feature.id,
        feature.properties.legIdx,
      ]),
    ).toEqual([
      ['leg-a', 0],
      ['leg-b', 1],
    ]);
    expect(view.tracks.features[0]?.properties.distanceM).toBeCloseTo(
      18.52 * 1852,
      3,
    );
    expect(view.tracks.features[0]?.properties.times).toHaveLength(3);
  });

  it('keeps a Leg whose times are short, filling the missing ones with its start', () => {
    const view = toSegmentView({
      segments: [
        leg('leg-a', '2026-01-01T00:00:00Z', ['2026-01-01T00:00:00Z']),
      ],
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
        stay('stay-b', '2026-01-04T12:00:00Z', {
          gapCount: 2,
          gapSeconds: 30000,
        }),
      ],
    });

    expect(view.stays).toEqual([
      expect.objectContaining({
        id: 'stay-a',
        lon: -29.8,
        lat: 1.2,
        radiusM: 120,
        approximate: false,
        label: 'Stay in a marina',
        kind: 'Marina',
      }),
      expect.objectContaining({
        id: 'stay-b',
        approximate: true,
        label: 'Stay in a marina · tracker off, position approximate',
      }),
    ]);
  });

  it('reads a Stay kind and where it came from, and the Owner flag; an unknown kind is the default', () => {
    const view = toSegmentView({
      segments: [
        stay('stay-a', '2026-01-01T12:00:00Z', {
          stayKind: 'Anchor',
          stayKindSource: 'Owner',
          publicVisible: false,
        }),
        stay('stay-b', '2026-01-04T12:00:00Z', {
          stayKind: 'Boat',
          stayKindSource: null,
        }),
      ],
    });

    expect(view.stays[0]).toMatchObject({
      kind: 'Anchor',
      kindSource: 'Owner',
      label: 'Stay at anchor',
      publicVisible: false,
    });
    expect(view.stays[1]).toMatchObject({ kind: 'Marina' });
    expect(view.stays[1]).not.toHaveProperty('kindSource');
    expect(view.stays[1]).not.toHaveProperty('publicVisible');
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

describe('fetchSegmentPage', () => {
  const answering = (status: number, body: unknown) => {
    const calls: unknown[][] = [];
    const client = {
      GET: (...args: unknown[]) => {
        calls.push(args);
        return Promise.resolve(
          status === 200
            ? { data: body, response: new Response(null, { status }) }
            : { error: body, response: new Response(null, { status }) },
        );
      },
    } as unknown as Client<paths>;
    return { client, calls };
  };

  it('asks the segments route with no range, and a cursor only for an older page', async () => {
    const first = answering(200, { segments: [], capped: false, legsOlder: 0 });
    const older = answering(200, { segments: [], capped: false, legsOlder: 0 });

    await fetchSegmentPage(first.client);
    await fetchSegmentPage(older.client, 'abc');

    expect(first.calls[0]).toEqual(['/api/tracking/segments', {}]);
    expect(older.calls[0]).toEqual([
      '/api/tracking/segments',
      { params: { query: { cursor: 'abc' } } },
    ]);
  });

  it('carries the next cursor and the cap, and passes a failure on', async () => {
    const page = await fetchSegmentPage(
      answering(200, {
        segments: [],
        nextCursor: 'next',
        capped: false,
        legsOlder: 0,
      }).client,
    );
    const capped = await fetchSegmentPage(
      answering(200, { segments: [], capped: true, legsOlder: 0 }).client,
    );
    const refused = await fetchSegmentPage(
      answering(403, { title: 'Forbidden' }).client,
    );

    expect(page.ok && [page.data.nextCursor, page.data.capped]).toEqual([
      'next',
      false,
    ]);
    expect(capped.ok && [capped.data.nextCursor, capped.data.capped]).toEqual([
      null,
      true,
    ]);
    expect(refused.ok).toBe(false);
  });
});

describe('viewOfPages', () => {
  const times = ['2026-01-05T00:00:00Z', '2026-01-05T01:00:00Z'];
  const page = (
    segments: Segment[],
    extra: { olderStay?: Segment; legsOlder?: number } = {},
  ): SegmentPage => ({
    response: {
      segments,
      capped: false,
      legsOlder: extra.legsOlder ?? 0,
      ...(extra.olderStay === undefined ? {} : { olderStay: extra.olderStay }),
    },
    nextCursor: null,
    capped: false,
  });

  it('titles the oldest Leg from the Stay just older than the loaded pages, which is never drawn', () => {
    const before = stay('before', '2026-01-04T00:00:00Z', {
      place: 'Key West',
    });
    const newest = page(
      [
        stay('after', '2026-01-06T00:00:00Z', { place: 'Marathon' }),
        leg('leg', '2026-01-05T00:00:00Z', times),
      ],
      { olderStay: before, legsOlder: 3 },
    );

    const view = viewOfPages([newest]);

    expect(view.tracks.features[0]?.properties.title).toBe(
      'Key West to Marathon',
    );
    expect(view.stays.map((item) => item.id)).toEqual(['after']);
  });

  it('merges pages, and a Leg keeps its number and its title when an older page arrives', () => {
    const newest = page(
      [
        stay('s2', '2026-01-06T00:00:00Z', { place: 'Marathon' }),
        leg('l2', '2026-01-05T00:00:00Z', times),
      ],
      {
        olderStay: stay('s1', '2026-01-04T00:00:00Z', { place: 'Key West' }),
        legsOlder: 1,
      },
    );
    const older = page(
      [
        stay('s1', '2026-01-04T00:00:00Z', { place: 'Key West' }),
        leg('l1', '2026-01-03T00:00:00Z', times),
      ],
      { legsOlder: 0 },
    );

    const before = viewOfPages([newest]).tracks.features[0]?.properties;
    const merged = viewOfPages([newest, older]);

    expect(merged.tracks.features.map((feature) => feature.id)).toEqual([
      'l1',
      'l2',
    ]);
    expect(
      merged.tracks.features.map((feature) => feature.properties.legIdx),
    ).toEqual([0, 1]);
    expect(merged.tracks.features[1]?.properties.title).toBe(before?.title);
    expect(before?.legIdx).toBe(1);
    expect(merged.stays.map((item) => item.id).sort()).toEqual(['s1', 's2']);
  });

  it('is empty with no pages', () => {
    expect(viewOfPages([])).toEqual({
      tracks: { type: 'FeatureCollection', features: [] },
      stays: [],
    });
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
      { stayId: 'stay-a', approximate: false, selected: false },
      { stayId: 'stay-b', approximate: true, selected: false },
    ]);
    const ring = geojson.features[0]?.geometry.coordinates[0] ?? [];
    expect(ring[0]).toEqual(ring.at(-1));
    const north = Math.max(...ring.map((point) => point[1] ?? 0));
    expect((north - 1.2) * 111_195).toBeCloseTo(120, 0);
    const small = circleRing(0, 0, MIN_STAY_RADIUS_M);
    expect(Math.max(...small.map((point) => point[1])) * 111_195).toBeCloseTo(
      MIN_STAY_RADIUS_M,
      0,
    );
  });

  it('puts solid and dashed ring layers under the tracks, filtered on approximate', () => {
    const style = buildStyle(
      'light',
      'http://localhost/basemap',
      'tiles.pmtiles',
      {
        tracks: { type: 'FeatureCollection', features: [] },
        speed: { type: 'FeatureCollection', features: [] },
        selectedId: null,
        colorBy: 'none',
        stays: toStaysGeoJson(stays),
      },
    );
    const ids = style.layers.map((layer) => layer.id);

    expect(ids.indexOf(STAY_LAYERS.dashed)).toBeLessThan(
      ids.indexOf('tracks-casing'),
    );
    const dashed = style.layers.find(
      (layer) => layer.id === STAY_LAYERS.dashed,
    );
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

  it('marks the picked Stay in the ring data so it is drawn heavier', () => {
    const picked = toStaysGeoJson(stays, 'stay-b');

    expect(
      picked.features.map((feature) => feature.properties.selected),
    ).toEqual([false, true]);
    expect(
      toStaysGeoJson(stays).features.every(
        (feature) => !feature.properties.selected,
      ),
    ).toBe(true);
  });

  it('says a Stay in one line a screen reader can take in', () => {
    expect(
      formatStayDuration('2026-01-01T00:00:00Z', '2026-01-01T18:00:00Z'),
    ).toBe('18 h');
    expect(
      formatStayDuration('2026-01-01T00:00:00Z', '2026-01-05T00:00:00Z'),
    ).toBe('4.0 days');
    expect(
      staySummary(
        {
          label: stayLabel('Anchor', false),
          startedAt: '2026-01-01T00:00:00Z',
          endedAt: '2026-01-01T18:00:00Z',
        },
        'UTC',
      ),
    ).toContain('Stay at anchor, 1 Jan 2026');
    expect(
      staySummary(
        {
          label: stayLabel('Anchor', false),
          startedAt: '2026-01-01T00:00:00Z',
          endedAt: '2026-01-01T18:00:00Z',
        },
        'UTC',
      ),
    ).toContain('18 h');
  });
});
