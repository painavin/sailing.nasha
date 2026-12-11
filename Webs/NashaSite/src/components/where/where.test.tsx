import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import type { TrackFeature } from '../map/types';
import { windowFor } from './latest-api';
import { LiveCard } from './LiveCard';
import { PassageCard } from './PassageCard';
import {
  formatAge,
  formatDegrees,
  formatDuration,
  formatPosition,
  lastStep,
  legStats,
  motionAt,
  pointsOf,
} from './playback';

// Made-up positions in open ocean, labelled as sample data; never a real place.
function sampleLeg(id: string, legIdx: number): TrackFeature {
  return {
    type: 'Feature',
    id,
    geometry: {
      type: 'LineString',
      coordinates: [
        [0, 0],
        [0, 1],
        [1, 1],
      ],
    },
    properties: {
      startedAt: '2026-01-01T00:00:00Z',
      endedAt: '2026-01-01T20:00:00Z',
      times: ['2026-01-01T00:00:00Z', '2026-01-01T10:00:00Z', '2026-01-01T20:00:00Z'],
      legIdx,
      distanceM: 111_120,
    },
  };
}

const legs = [sampleLeg('leg-0', 0), sampleLeg('leg-1', 1)];
const points = pointsOf(sampleLeg('leg-0', 0));

describe('motionAt', () => {
  it('interpolates halfway along the first step, heading north at 6 knots', () => {
    const motion = motionAt(points, Date.parse('2026-01-01T05:00:00Z'));

    expect(motion?.lat).toBeCloseTo(0.5, 5);
    expect(motion?.courseDeg).toBeCloseTo(0, 3);
    expect(motion?.speedKn).toBeCloseTo(6, 1);
  });

  it('stays on the end points outside the leg, and has nothing for fewer than two points', () => {
    expect(motionAt(points, 0)?.lat).toBe(0);
    expect(motionAt(points, Date.parse('2030-01-01T00:00:00Z'))?.lon).toBe(1);
    expect(motionAt(points.slice(0, 1), 0)).toBeNull();
    expect(motionAt([], 0)).toBeNull();
  });

  it('takes the last step for the last known fix: east at 6 knots', () => {
    const step = lastStep(points);

    expect(step?.courseDeg).toBeCloseTo(90, 0);
    expect(step?.speedKn).toBeGreaterThan(5);
  });

  it('gives zero speed for two points at the same time rather than dividing by nothing', () => {
    const same = [
      { tMs: 1000, lon: 0, lat: 0 },
      { tMs: 1000, lon: 0, lat: 1 },
    ];

    expect(motionAt(same, 1000)?.speedKn).toBe(0);
  });
});

describe('formatting', () => {
  it('writes legs stats, with a dash for what is unknown', () => {
    const stats = legStats(sampleLeg('leg-0', 0));

    expect(stats.distanceNm).toBeCloseTo(60, 0);
    expect(stats.hours).toBe(20);
    expect(stats.averageKn).toBeCloseTo(3, 0);
    expect(formatDegrees(null)).toBe('–');
    expect(formatDegrees(359.6)).toBe('0°');
    expect(formatDuration(50)).toBe('2.1 days');
    expect(formatDuration(5)).toBe('5.0 h');
  });

  it('writes degrees and decimal minutes with hemisphere letters', () => {
    expect(formatPosition(10.5, -20.25)).toBe('10°30.000′N 20°15.000′W');
  });

  it('rounds an age down to minutes, hours or days, never to seconds', () => {
    expect(formatAge(5_000)).toBe('under a minute ago');
    expect(formatAge(60_000)).toBe('1 minute ago');
    expect(formatAge(3 * 3_600_000)).toBe('3 hours ago');
    expect(formatAge(72 * 3_600_000)).toBe('3 days ago');
  });
});

describe('windowFor', () => {
  const latest = { time: '2026-02-01T00:00:00Z', lon: 0, lat: 0 };

  it('opens on the latest fix back 30 days when the address names no range', () => {
    const range = windowFor({}, latest);

    expect(range.from).toBe('2026-01-02T00:00:00.000Z');
    expect(Date.parse(range.until ?? '')).toBeGreaterThan(Date.parse(latest.time));
  });

  it('keeps an explicit range, and the server default when there is no fix', () => {
    expect(windowFor({ from: '2026-01-01T00:00:00Z' }, latest)).toEqual({
      from: '2026-01-01T00:00:00Z',
    });
    expect(windowFor({}, null)).toEqual({});
  });
});

describe('PassageCard', () => {
  it('lists newest first, marks only the picked row with aria-current, and invents no stays', () => {
    const html = renderToStaticMarkup(
      <PassageCard legs={legs} selectedId="leg-1" onSelect={() => undefined} timeZone="UTC" />,
    );

    expect(html.indexOf('Leg 2')).toBeLessThan(html.indexOf('Leg 1'));
    expect(html.match(/aria-current="true"/g)).toHaveLength(1);
    expect(html).toContain('data-card="passages"');
    expect(html).not.toContain('id="passages-heading"');
    expect(html).not.toMatch(/Nights at anchor|Stays/);
  });

  it('says why the list is empty, as a status', () => {
    const html = renderToStaticMarkup(
      <PassageCard
        legs={[]}
        selectedId={null}
        onSelect={() => undefined}
        timeZone="UTC"
        message="There is no track for this period yet."
      />,
    );

    expect(html).toContain('role="status"');
    expect(html).toContain('There is no track for this period yet.');
  });
});

describe('LiveCard', () => {
  const fix = { time: '2026-01-01T00:00:00Z', lon: 0, lat: 0 };
  const props = {
    fix,
    motion: null,
    nowMs: Date.parse('2026-01-01T00:10:00Z'),
    onOpenChange: () => undefined,
    onFollow: () => undefined,
    narrow: false,
    timeZone: 'UTC',
    emptyText: 'No position has been received yet.',
  };

  it('is a last known fix with its age: no live dot and no silent state', () => {
    const html = renderToStaticMarkup(<LiveCard {...props} open />);

    expect(html).toContain('last fix');
    expect(html).toContain('10 minutes ago');
    expect(html).toContain('aria-expanded="true"');
    expect(html).toContain('Follow');
    expect(html).not.toMatch(/Live ·|silent|animate-pulse/i);
  });

  it('collapses to one line and says plainly when there is no fix', () => {
    const strip = renderToStaticMarkup(<LiveCard {...props} open={false} />);
    const none = renderToStaticMarkup(<LiveCard {...props} fix={null} open />);

    expect(strip).toContain('aria-expanded="false"');
    expect(strip).not.toContain('Follow');
    expect(none).toContain('No position has been received yet.');
    expect(none).not.toContain('Follow');
  });
});
