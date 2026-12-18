/*
 * Module Name
 *
 *      timelapse.test.tsx
 *
 * Abstract
 *
 *      Tests: buildTimeline; locate.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import type { Client } from 'openapi-fetch';
import type { paths } from '@site/api/schema';
import type { TrackFeature } from '@site/components/map/types';
import { LiveCard } from '@site/components/where/LiveCard';
import { PlayCard } from '@site/components/where/PlayCard';
import { boatTime } from '@site/components/where/playback';
import SeasonTimelapse from '@site/components/timelapse/SeasonTimelapse';
import {
  buildTimeline,
  joinsOf,
  locate,
  visitorTimeZone,
} from '@site/components/timelapse/timeline';
import {
  fetchTimelapseYear,
  fetchTimelapseYears,
} from '@site/components/timelapse/timelapse-api';

// Made-up open-ocean positions; never a real place. Two four-hour legs three
// days apart, heading north at about 6 knots.
const HOUR_MS = 3_600_000;
function leg(id: string, startIso: string, latStart: number): TrackFeature {
  const start = Date.parse(startIso);
  const times = [0, 2, 4].map((hours) =>
    new Date(start + hours * HOUR_MS).toISOString(),
  );
  return {
    type: 'Feature',
    id,
    geometry: {
      type: 'LineString',
      coordinates: [0, 1, 2].map((stepIdx) => [10, latStart + stepIdx * 0.2]),
    },
    properties: {
      startedAt: times[0] ?? '',
      endedAt: times[2] ?? '',
      times,
      legIdx: 0,
    },
  };
}

const first = leg('a', '2026-01-01T00:00:00Z', 20);
const second = leg('b', '2026-01-04T12:00:00Z', 30);

describe('buildTimeline', () => {
  it('puts the legs back to back, so the stay between them takes no time', () => {
    const timeline = buildTimeline([second, first]);

    expect(timeline.legs.map((item) => item.id)).toEqual(['a', 'b']);
    expect(timeline.totalMs).toBe(8 * HOUR_MS);
    expect(timeline.legs[1]?.offsetMs).toBe(4 * HOUR_MS);
    expect(joinsOf(timeline)).toEqual([4 * HOUR_MS]);
  });

  it('leaves out a leg that cannot be played', () => {
    const single: TrackFeature = {
      ...first,
      id: 'single',
      geometry: { type: 'LineString', coordinates: [[10, 20]] },
    };
    const frozen: TrackFeature = {
      ...first,
      id: 'frozen',
      properties: {
        ...first.properties,
        times: [
          first.properties.startedAt,
          first.properties.startedAt,
          first.properties.startedAt,
        ],
      },
    };

    const timeline = buildTimeline([single, frozen, first]);

    expect(timeline.legs.map((item) => item.id)).toEqual(['a']);
  });

  it('has nothing to play and nothing to locate with no legs', () => {
    const timeline = buildTimeline([]);

    expect(timeline.totalMs).toBe(0);
    expect(locate(timeline, 0)).toBeNull();
  });
});

describe('locate', () => {
  const timeline = buildTimeline([first, second]);

  it('maps the scrubber to the real time of the leg it is in', () => {
    const inFirst = locate(timeline, 1 * HOUR_MS);
    const inSecond = locate(timeline, 5 * HOUR_MS);

    expect(inFirst?.legIdx).toBe(0);
    expect(inFirst?.realMs).toBe(Date.parse('2026-01-01T01:00:00Z'));
    expect(inSecond?.legIdx).toBe(1);
    expect(inSecond?.realMs).toBe(Date.parse('2026-01-04T13:00:00Z'));
    expect(inSecond?.motion?.lat).toBeCloseTo(30.1, 5);
  });

  it('jumps to the next leg exactly at the join, and holds the ends outside the range', () => {
    const atJoin = locate(timeline, 4 * HOUR_MS);
    const before = locate(timeline, -5);
    const after = locate(timeline, 100 * HOUR_MS);

    expect(atJoin?.legIdx).toBe(1);
    expect(atJoin?.realMs).toBe(Date.parse('2026-01-04T12:00:00Z'));
    expect(before?.realMs).toBe(Date.parse('2026-01-01T00:00:00Z'));
    expect(after?.legIdx).toBe(1);
    expect(after?.realMs).toBe(Date.parse('2026-01-04T16:00:00Z'));
  });

  it('moves forwards and backwards freely: the same time always gives the same place', () => {
    const forward = locate(timeline, 6 * HOUR_MS);
    locate(timeline, 1 * HOUR_MS);
    const again = locate(timeline, 6 * HOUR_MS);

    expect(again).toEqual(forward);
  });
});

describe('the timelapse calls', () => {
  function clientAnswering(handler: (path: string) => unknown): Client<paths> {
    return {
      GET: (path: string) =>
        Promise.resolve({
          data: handler(path),
          response: new Response('{}', { status: 200 }),
        }),
    } as unknown as Client<paths>;
  }

  it('lists the years newest first and drops anything that is not a whole year', async () => {
    const result = await fetchTimelapseYears(
      clientAnswering(() => ({ years: [2025, '2026', 'x', 2024.5] })),
    );

    expect(result.ok && result.data).toEqual([2026, 2025]);
  });

  it('maps a year to one track line per leg with its times, and keeps the server numbers', async () => {
    const result = await fetchTimelapseYear(
      clientAnswering(() => ({
        year: 2026,
        source: 'public',
        timeZone: 'UTC',
        privacyRulesOff: false,
        sailingSeconds: 28800,
        distanceNm: '28.4',
        geometry: {
          type: 'MultiLineString',
          coordinates: [
            [
              [10, 20],
              [10, 20.2],
              [10, 20.4],
            ],
            [
              [10, 30],
              [10, 30.2],
              [10, 30.4],
            ],
          ],
        },
        legs: [first, second].map((item, idx) => ({
          id: item.id,
          startedAt: item.properties.startedAt,
          endedAt: item.properties.endedAt,
          distanceNm: 14.2,
          times:
            idx === 0
              ? item.properties.times
              : item.properties.times.slice(0, 2),
        })),
      })),
      2026,
    );

    expect(result.ok).toBe(true);
    if (!result.ok) {
      return;
    }
    expect(result.data.source).toBe('public');
    expect(result.data.distanceNm).toBe(28.4);
    expect(result.data.tracks.features.map((feature) => feature.id)).toEqual([
      'a',
      'b',
    ]);
    // The second leg had a time missing for its last point: that point is
    // dropped, never guessed.
    expect(result.data.tracks.features[1]?.geometry.coordinates).toHaveLength(
      2,
    );
    expect(result.data.tracks.features[0]?.properties.distanceM).toBeCloseTo(
      14.2 * 1852,
      3,
    );
  });

  it('passes a failure on as a failure', async () => {
    const failing = {
      GET: () =>
        Promise.resolve({
          error: { title: 'down' },
          response: new Response('{}', { status: 500 }),
        }),
    } as unknown as Client<paths>;

    expect((await fetchTimelapseYears(failing)).ok).toBe(false);
  });
});

describe('PlayCard in the season timelapse', () => {
  const player = {
    timeMs: 0,
    playing: false,
    speed: 100 as const,
    setSpeed: () => undefined,
    setTimeMs: () => undefined,
    toggle: () => undefined,
  };
  const props = {
    title: 'Leg 1 of 2',
    startMs: 0,
    endMs: 8 * HOUR_MS,
    player,
    motion: null,
    colourBySpeed: false,
    onColourBySpeed: () => undefined,
    timeZone: 'UTC',
  };

  it("writes the scrubber in the caller's own time and ticks the joins", () => {
    const html = renderToStaticMarkup(
      <PlayCard
        {...props}
        formatTime={(ms) => `T${ms.toString()}`}
        marks={[4 * HOUR_MS]}
      />,
    );

    expect(html).toContain('T0');
    expect(html).toContain(`T${(8 * HOUR_MS).toString()}`);
    expect(html).toContain('aria-valuetext="T0"');
    expect(html.match(/data-mark/g)).toHaveLength(1);
    expect(html).toContain('left:50.000%');
    expect(html).toContain('aria-label="Voyage time"');
  });

  it('draws no ticks without joins, and still reads the real time by default', () => {
    const html = renderToStaticMarkup(<PlayCard {...props} />);

    expect(html).not.toContain('data-mark');
    expect(html).toContain('1970');
  });
});

describe('LiveCard in replay', () => {
  const props = {
    gpsFix: { time: '2026-01-04T12:30:00Z', lon: 10, lat: 30 },
    motion: { lon: 10, lat: 30, speedKn: 6, courseDeg: 0 },
    nowMs: Date.parse('2026-03-01T00:00:00Z'),
    onOpenChange: () => undefined,
    onFollow: () => undefined,
    narrow: false,
    timeZone: 'UTC',
    emptyText: 'No GPS fix at this point.',
    replay: true,
  };

  it('shows the real time of the GPS fix, never an age, and says it is a replay', () => {
    const html = renderToStaticMarkup(<LiveCard {...props} open />);

    expect(html).toContain('4 Jan 2026, 12:30 UTC');
    expect(html).toContain('Voyage replay');
    expect(html).toContain('aria-label="GPS fix at the played point"');
    expect(html).not.toMatch(/ago|Last known|Crew ·/);
    expect(html).toContain('Follow');
  });

  it('keeps the time and motion in the collapsed strip', () => {
    const html = renderToStaticMarkup(<LiveCard {...props} open={false} />);

    expect(html).toContain('4 Jan 2026, 12:30 UTC');
    expect(html).toContain('6.0 kn');
    expect(html).not.toMatch(/ago/);
  });
});

describe('times in the visitors own zone', () => {
  it('asks the browser for the zone, with no explicit zone', () => {
    const spy = vi
      .spyOn(Intl.DateTimeFormat.prototype, 'resolvedOptions')
      .mockReturnValue({
        timeZone: 'Asia/Tokyo',
      } as Intl.ResolvedDateTimeFormatOptions);

    expect(visitorTimeZone()).toBe('Asia/Tokyo');
    spy.mockRestore();
  });

  it('writes one instant in whichever zone it is given, naming the day there', () => {
    const instant = Date.parse('2026-12-31T23:30:00Z');

    expect(boatTime(instant, 'Pacific/Auckland')).toContain('1 Jan 2027');
    expect(boatTime(instant, 'America/Los_Angeles')).toContain('31 Dec 2026');
  });
});

describe('the card before anything has loaded', () => {
  it('says it is loading, with no year picker and no controls', () => {
    const html = renderToStaticMarkup(<SeasonTimelapse />);

    expect(html).toContain('Season timelapse');
    expect(html).toContain('Loading the season…');
    expect(html).toContain('role="status"');
    expect(html).not.toContain('<select');
    expect(html).not.toContain('Voyage time');
  });
});
