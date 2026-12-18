/*
 * Module Name
 *
 *      stay-place.test.ts
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md#kinds
 *
 * Abstract
 *
 *      The place name on a Stay: read from the public answer and from the crew
 *      answer and used as the Stay's title wherever it has one.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Client } from 'openapi-fetch';
import { describe, expect, it } from 'vitest';
import type { paths } from '@site/api/schema';
import { toSegmentView } from '@site/components/map/segments-api';
import {
  placeOf,
  stayLabel,
  stayTitle,
  withKind,
} from '@site/components/map/stay-kind';
import { staySummaryLine } from '@site/components/where/PassageCard';
import { fetchPublicPassages } from '@site/components/where/public-api';
import { sampleStay } from './stay-fixtures';

function publicAnswer(stays: unknown[]): Client<paths> {
  return {
    GET: () =>
      Promise.resolve({
        data: {
          type: 'FeatureCollection',
          features: [],
          privacyRulesOff: false,
          stays,
        },
        response: new Response(null, { status: 200 }),
      }),
  } as unknown as Client<paths>;
}

const stay = (id: string, over: Record<string, unknown> = {}) => ({
  id,
  kind: 'Anchor',
  startedAt: '2026-01-01T00:00:00Z',
  endedAt: '2026-01-02T00:00:00Z',
  latitude: 1.2,
  longitude: -29.8,
  ...over,
});

describe('the place name of a Stay', () => {
  it('is a plain trimmed line of at most 120 characters, and nothing otherwise', () => {
    expect(placeOf('  Made-up Cove  ')).toBe('Made-up Cove');
    expect(placeOf('x'.repeat(300))).toHaveLength(120);
    expect(placeOf('')).toBeUndefined();
    expect(placeOf('   ')).toBeUndefined();
    expect(placeOf(null)).toBeUndefined();
    expect(placeOf(7)).toBeUndefined();
  });

  it('is read from the public answer only where the server sent one', async () => {
    const result = await fetchPublicPassages(
      publicAnswer([
        stay('stay-0', { place: 'Made-up Cove' }),
        stay('stay-1', { place: null }),
        stay('stay-2'),
      ]),
    );

    expect(result.ok).toBe(true);
    if (result.ok) {
      expect(result.data.stays.map((item) => item.place)).toEqual([
        'Made-up Cove',
        undefined,
        undefined,
      ]);
      expect(result.data.stays[1]).not.toHaveProperty('place');
    }
  });

  it('is read from the crew answer beside the kind', () => {
    const view = toSegmentView({
      segments: [
        {
          id: 'stay-a',
          kind: 'Stay',
          start: '2026-01-01T12:00:00Z',
          end: '2026-01-02T12:00:00Z',
          startPosition: { latitude: 1.2, longitude: -29.8 },
          endPosition: { latitude: 1.2, longitude: -29.8 },
          gpsFixCount: 10,
          distanceNm: 0,
          straightLineNm: 0,
          movingSeconds: 0,
          stoppedSeconds: 0,
          gapCount: 0,
          gapSeconds: 0,
          open: false,
          centre: { latitude: 1.2, longitude: -29.8 },
          radiusM: 50,
          stayKind: 'Anchor',
          stayKindSource: 'Default',
          place: 'Made-up Cove',
          placeSource: 'Detected',
        } as never,
      ],
    });

    expect(view.stays[0]?.place).toBe('Made-up Cove');
  });

  it('is the title of a Stay instead of the word Stay, and the word is kept only for a Stay with no name', () => {
    expect(stayTitle({ place: 'Made-up Cove' })).toBe('Made-up Cove');
    expect(stayTitle({ place: '  Padded  ' })).toBe('Padded');
    expect(stayTitle({})).toBe('Stay');
    expect(stayTitle({ place: '   ' })).toBe('Stay');
    // Plain text: markup in a name is just characters.
    expect(stayTitle({ place: '<b>x</b>' })).toBe('<b>x</b>');
  });

  it('names the label the markers, popups and picker read, keeping the kind and the approximate note', () => {
    expect(stayLabel('Anchor', false)).toBe('Stay at anchor');
    expect(stayLabel('Anchor', false, 'Made-up Cove')).toBe(
      'Made-up Cove, at anchor',
    );
    expect(stayLabel('Marina', true, 'Made-up Cove')).toBe(
      'Made-up Cove, in a marina · tracker off, position approximate',
    );
    expect(stayLabel('Marina', false, '   ')).toBe('Stay in a marina');
  });

  it('keeps the new kind and the name together when the server confirms a kind', () => {
    const stay = sampleStay('a', '2026-01-02T00:00:00Z', {
      place: 'Made-up Cove',
    });

    expect(withKind(stay, 'Mooring', 'Owner').label).toBe(
      'Made-up Cove, on a mooring',
    );
  });

  it('is not repeated in the summary line, which keeps the kind, the dates and the nights', () => {
    const named = staySummaryLine(
      sampleStay('a', '2026-01-02T00:00:00Z', { place: 'Made-up Cove' }),
      'UTC',
    );
    const unnamed = staySummaryLine(
      sampleStay('a', '2026-01-02T00:00:00Z'),
      'UTC',
    );

    expect(named).toBe(unnamed);
    expect(named).not.toContain('Made-up Cove');
  });
});
