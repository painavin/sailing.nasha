/*
 * Module Name
 *
 *      leg-title.test.ts
 *
 * Abstract
 *
 *      A Leg is titled from the places of the Stays around it (open item #122);
 *      made-up names only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Client } from 'openapi-fetch';
import { describe, expect, it } from 'vitest';
import type { components, paths } from '@site/api/schema';
import { fetchPublicPassages } from '@site/components/where/public-api';
import { legSummary, legTitle } from '@site/components/map/geo';
import { composeLegTitle, titleOf } from '@site/components/map/leg-title';
import { toSegmentView } from '@site/components/map/segments-api';

type Segment = components['schemas']['SegmentResponse'];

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

const track = {
  type: 'Feature' as const,
  geometry: {
    type: 'LineString' as const,
    coordinates: [
      [-30, 1],
      [-29.9, 1.1],
    ],
  },
  times: ['2026-01-01T00:00:00Z', '2026-01-01T01:00:00Z'],
};

const leg = (id: string, day: number): Segment =>
  segment({
    id,
    start: `2026-01-0${day.toString()}T00:00:00Z`,
    end: `2026-01-0${day.toString()}T06:00:00Z`,
    track,
  });

const stay = (id: string, day: number, place?: string | null): Segment =>
  segment({
    id,
    kind: 'Stay',
    start: `2026-01-0${day.toString()}T00:00:00Z`,
    end: `2026-01-0${day.toString()}T06:00:00Z`,
    centre: here,
    radiusM: 50,
    ...(place === undefined ? {} : { place }),
  });

function titles(segments: Segment[]): string[] {
  const view = toSegmentView({ segments });
  return view.tracks.features.map((feature) => legTitle(feature));
}

describe('composeLegTitle', () => {
  it('names both ends, one end, the same place at both ends, or nothing', () => {
    expect(composeLegTitle('Made-up Cove', 'Pretend Bay')).toBe(
      'Made-up Cove to Pretend Bay',
    );
    expect(composeLegTitle('Made-up Cove', undefined)).toBe(
      'From Made-up Cove',
    );
    expect(composeLegTitle(undefined, 'Pretend Bay')).toBe('To Pretend Bay');
    expect(composeLegTitle('Made-up Cove', 'made-up cove')).toBe(
      'Round trip from Made-up Cove',
    );
    expect(composeLegTitle(undefined, undefined)).toBeUndefined();
  });

  it('counts a whitespace-only name as none and trims the others', () => {
    expect(composeLegTitle('   ', 'Pretend Bay')).toBe('To Pretend Bay');
    expect(composeLegTitle('  Made-up Cove ', '  ')).toBe('From Made-up Cove');
    expect(composeLegTitle('  ', '')).toBeUndefined();
  });
});

describe('titleOf', () => {
  it('is plain trimmed text or nothing', () => {
    expect(titleOf('  A to B ')).toBe('A to B');
    expect(titleOf('   ')).toBeUndefined();
    expect(titleOf(null)).toBeUndefined();
    expect(titleOf(4)).toBeUndefined();
  });
});

describe('the crew titles of the Legs, from every Stay around them', () => {
  it('uses the Stay before and the Stay after', () => {
    expect(
      titles([
        stay('a', 1, 'Made-up Cove'),
        leg('l', 2),
        stay('b', 3, 'Pretend Bay'),
      ]),
    ).toEqual(['Made-up Cove to Pretend Bay']);
  });

  it('says From for an open Leg with no Stay after it, and never guesses a destination', () => {
    expect(titles([stay('a', 1, 'Made-up Cove'), leg('l', 2)])).toEqual([
      'From Made-up Cove',
    ]);
  });

  it('says To when the Stay before is unnamed, and From when the Stay after is', () => {
    expect(
      titles([stay('a', 1), leg('l', 2), stay('b', 3, 'Pretend Bay')]),
    ).toEqual(['To Pretend Bay']);
    expect(
      titles([stay('a', 1, 'Made-up Cove'), leg('l', 2), stay('b', 3, '  ')]),
    ).toEqual(['From Made-up Cove']);
  });

  it('says Round trip from the place when both ends are the same', () => {
    expect(
      titles([
        stay('a', 1, 'Made-up Cove'),
        leg('l', 2),
        stay('b', 3, 'Made-up Cove'),
      ]),
    ).toEqual(['Round trip from Made-up Cove']);
  });

  it('falls back to the number when neither end is usable', () => {
    expect(titles([stay('a', 1), leg('l', 2), stay('b', 3)])).toEqual([
      'Leg 1',
    ]);
    expect(titles([leg('l', 2)])).toEqual(['Leg 1']);
  });

  it('names a first Leg that has no Stay before it by where it ends', () => {
    expect(titles([leg('l', 1), stay('b', 2, 'Pretend Bay')])).toEqual([
      'To Pretend Bay',
    ]);
  });

  it('does not reach past another Leg to a Stay further away', () => {
    expect(
      titles([stay('a', 1, 'Made-up Cove'), leg('l1', 2), leg('l2', 3)]),
    ).toEqual(['From Made-up Cove', 'Leg 2']);
  });
});

type Fetched = Awaited<ReturnType<typeof fetchPublicPassages>>;

function firstTitle(fetched: Fetched): string | undefined {
  const feature = fetched.ok ? fetched.data.features[0] : undefined;
  return feature === undefined ? undefined : legTitle(feature);
}

function firstSummary(fetched: Fetched): string | undefined {
  const feature = fetched.ok ? fetched.data.features[0] : undefined;
  return feature === undefined ? undefined : legSummary(feature, 'UTC');
}

describe('the public title', () => {
  function answer(properties: Record<string, unknown>): Client<paths> {
    return {
      GET: () =>
        Promise.resolve({
          data: {
            type: 'FeatureCollection',
            privacyRulesOff: false,
            stays: [],
            features: [
              {
                type: 'Feature',
                id: 'passage-0',
                geometry: track.geometry,
                properties: {
                  startedAt: '2026-01-01T00:00:00Z',
                  endedAt: '2026-01-01T01:00:00Z',
                  times: track.times,
                  distanceNm: 4,
                  ...properties,
                },
              },
            ],
          },
          response: new Response(null, { status: 200 }),
        }),
    } as unknown as Client<paths>;
  }

  it('is the title the server sent, trimmed, and the number when it sent none', async () => {
    const named = await fetchPublicPassages(
      answer({ title: ' From Made-up Cove ' }),
    );
    const unnamed = await fetchPublicPassages(answer({ title: null }));
    const blank = await fetchPublicPassages(answer({ title: '  ' }));

    expect(firstTitle(named)).toBe('From Made-up Cove');
    expect(firstTitle(unnamed)).toBe('Leg 1');
    expect(firstTitle(blank)).toBe('Leg 1');
  });

  it('is read by the screen-reader summary', async () => {
    const named = await fetchPublicPassages(
      answer({ title: 'From Made-up Cove' }),
    );

    expect(named.ok && firstSummary(named)).toContain(
      'From Made-up Cove, from',
    );
  });
});
