import { describe, expect, it } from 'vitest';
import { anchorShapes } from './mapdata';
import { buildTrace } from './trace';
import type { BackdateEvent, LabelEvent, Segment, StayAttemptEvent, TraceEvent } from './types';
import { storedRange, visibleAt } from './visible';

function label(gpsFixIdx: number, over: Partial<LabelEvent> = {}): LabelEvent {
  return {
    type: 'label',
    gpsFixIdx,
    time: '',
    speedMps: 0,
    speedSource: 'Sog',
    thresholdMps: 0.257,
    fast: false,
    isGap: false,
    gapSpeedMps: null,
    moving: false,
    candidateFirstIdx: -1,
    candidateSeconds: 0,
    movingSpanSeconds: 600,
    ...over,
  };
}

const attempt = (anchorIdx: number, lastIdx: number): StayAttemptEvent =>
  ({
    type: 'stayAttempt',
    anchorIdx,
    lastIdx,
    stayDiameterM: 400,
    verdict: 'Stay',
  }) as StayAttemptEvent;

const segment = (kind: 'Leg' | 'Stay', firstIdx: number, lastIdx: number): Segment => ({
  id: `${kind}${String(firstIdx)}`,
  kind,
  start: '',
  end: '',
  firstIdx,
  lastIdx,
  gpsFixes: lastIdx - firstIdx + 1,
  distanceM: 0,
  movingSeconds: 0,
  stoppedSeconds: 0,
  open: false,
  centre: null,
  radiusM: null,
});

const T0 = Date.parse('2030-01-01T12:00:00Z');
const at = (idx: number, base = T0) => new Date(base + idx * 300_000).toISOString();
const labels = (
  count: number,
  base = T0,
  over: (idx: number) => Partial<LabelEvent> = () => ({}),
) => Array.from({ length: count }, (_, idx) => label(idx, { time: at(idx, base), ...over(idx) }));
const segmentEvent = (kind: 'Leg' | 'Stay', firstIdx: number, lastIdx: number): TraceEvent => ({
  type: 'segment',
  kind,
  firstIdx,
  lastIdx,
  start: '',
  end: '',
  gpsFixes: lastIdx - firstIdx + 1,
  distanceM: 0,
  startTimeZone: null,
  endTimeZone: null,
  startCountry: null,
  endCountry: null,
});
const attemptEvent = (anchorIdx: number, lastIdx: number, over: Partial<StayAttemptEvent> = {}) =>
  ({
    type: 'stayAttempt',
    anchorIdx,
    lastIdx,
    brokenByIdx: null,
    stayDiameterM: 400,
    stayMinSeconds: 1800,
    zoneId: 'UTC',
    verdict: 'Stay',
    ...over,
  }) as StayAttemptEvent;

// Navin's case: a Stay of idx 0 to 5, then a fast GPS fix at idx 6 starts a candidate that is confirmed at idx 11 (a backdate to idx 6).
const confirmedAt11 = (): { trace: ReturnType<typeof buildTrace>; segments: Segment[] } => {
  const backdate: BackdateEvent = {
    type: 'backdate',
    firstIdx: 6,
    confirmedAtIdx: 11,
    moving: true,
  };
  const events: TraceEvent[] = [
    ...labels(12, T0, (idx) =>
      idx >= 6 && idx < 11
        ? { fast: true, candidateFirstIdx: 6 }
        : idx === 11
          ? { fast: true, moving: true }
          : {},
    ),
    backdate,
    attemptEvent(0, 5),
    { type: 'stopRun', firstIdx: 0, lastIdx: 5 },
    segmentEvent('Stay', 0, 5),
    segmentEvent('Leg', 6, 11),
  ];
  return {
    trace: buildTrace(events, 12),
    segments: [segment('Stay', 0, 5), segment('Leg', 6, 11)],
  };
};

describe('what is visible at a GPS fix', () => {
  it('has nothing derived at the first GPS fix', () => {
    const { trace, segments } = confirmedAt11();
    const view = visibleAt(trace, segments, 0);

    expect(view.events.map((item) => item.event.type)).toEqual(['label']);
    expect(view.segments).toEqual([]);
    expect(view.paint.highlight).toBeNull();
    expect(view.decided).toBeUndefined();
    expect(view.testing).toBeUndefined();
  });

  it('shows a Stay of idx 0 to 5 only when the movement that ends it is confirmed, at idx 11', () => {
    const { trace, segments } = confirmedAt11();

    for (const playhead of [5, 6, 8, 10]) {
      expect(visibleAt(trace, segments, playhead).segments).toEqual([]);
      expect(
        visibleAt(trace, segments, playhead).events.some((item) => item.event.type === 'segment'),
      ).toBe(false);
    }
    expect(visibleAt(trace, segments, 11).segments.map((item) => item.kind)).toEqual(['Stay']);
    expect(visibleAt(trace, segments, 11).segmentDecidedAt.get('Stay:0')).toBe(11);
    expect(trace.decided.get('Leg:6')).toBe(Infinity);
  });

  it('puts the stopped run, the Stay candidate verdict and the segment event at idx 11 in the timeline', () => {
    const { trace, segments } = confirmedAt11();
    const types = (playhead: number) =>
      visibleAt(trace, segments, playhead).events.map((item) => item.event.type);

    expect(types(10)).not.toContain('stopRun');
    expect(types(10)).not.toContain('stayAttempt');
    expect(types(11)).toEqual(
      expect.arrayContaining(['stopRun', 'stayAttempt', 'segment', 'backdate']),
    );
  });

  it('applies the backdate repaint and its highlight only from the backdate event', () => {
    const { trace, segments } = confirmedAt11();
    const before = visibleAt(trace, segments, 10);
    const at11 = visibleAt(trace, segments, 11);

    expect(before.paint.unknown).toEqual({ first: 6, last: 10 });
    expect(before.paint.highlight).toBeNull();
    expect(at11.paint.moving.slice(6)).toEqual([true, true, true, true, true, true]);
    expect(at11.paint.highlight).toEqual({ first: 6, last: 11, moving: true });
  });

  it('un-builds when the playhead goes back: the view at K is the same however it was reached', () => {
    const { trace, segments } = confirmedAt11();
    const fresh = visibleAt(trace, segments, 8);

    visibleAt(trace, segments, 11);
    const scrubbedBack = visibleAt(trace, segments, 8);

    expect(scrubbedBack).toEqual(fresh);
    expect(scrubbedBack.segments).toEqual([]);
    expect(scrubbedBack.paint.highlight).toBeNull();
  });

  it('decides a Stay ended by a gap that says underway at the first GPS fix after the gap', () => {
    // Stay idx 0 to 2; the gap seen at idx 4 says the boat was underway, so the GPS fix before it (idx 3) is moving and the Leg starts there.
    const events: TraceEvent[] = [
      ...labels(6, T0, (idx) => (idx === 4 ? { isGap: true, gapSpeedMps: 5, moving: true } : {})),
      segmentEvent('Stay', 0, 2),
      segmentEvent('Leg', 3, 5),
    ];
    const trace = buildTrace(events, 6);

    expect(trace.decided.get('Stay:0')).toBe(4);
  });

  it('decides a Stay ended by the diameter breaking at the GPS fix that broke it', () => {
    const events: TraceEvent[] = [
      ...labels(6),
      attemptEvent(0, 2, { brokenByIdx: 3 }),
      segmentEvent('Stay', 0, 2),
      segmentEvent('Leg', 3, 5),
    ];

    expect(buildTrace(events, 6).decided.get('Stay:0')).toBe(3);
  });

  it('decides a Leg when the Stay that follows it is known: stopped long enough and past a local midnight', () => {
    // Leg idx 0 to 3, then a Stay from idx 4 (23:40 UTC); the Stay minimum of 30 minutes is reached at idx 10 and midnight crossed at idx 8.
    const base = Date.parse('2030-01-01T23:20:00Z');
    const events: TraceEvent[] = [
      ...labels(14, base),
      attemptEvent(4, 13),
      segmentEvent('Leg', 0, 3),
      segmentEvent('Stay', 4, 13),
    ];
    const trace = buildTrace(events, 14);

    expect(trace.decided.get('Leg:0')).toBe(10);
    expect(trace.decided.get('Stay:4')).toBe(Infinity);
  });

  it('keeps a dropped Leg until the Stay after it is known, like a Leg', () => {
    const base = Date.parse('2030-01-01T23:20:00Z');
    const events: TraceEvent[] = [
      ...labels(14, base),
      attemptEvent(4, 13),
      { type: 'legDropped', firstIdx: 0, lastIdx: 3, count: 4, minLegGpsFixes: 5 },
      segmentEvent('Stay', 4, 13),
    ];
    const trace = buildTrace(events, 14);

    expect(visibleAt(trace, [], 9).droppedLegs).toBe(0);
    expect(visibleAt(trace, [], 10).droppedLegs).toBe(1);
  });
});

describe('the stored segments for comparison', () => {
  it('finds their GPS fixes by time, or nothing outside the window', () => {
    const times = [0, 1000, 2000, 3000];

    expect(
      storedRange({ start: new Date(500).toISOString(), end: new Date(2500).toISOString() }, times),
    ).toEqual({ firstIdx: 1, lastIdx: 2 });
    expect(
      storedRange(
        { start: new Date(9000).toISOString(), end: new Date(9500).toISOString() },
        times,
      ),
    ).toBeNull();
  });
});

describe('the Stay candidate on the map', () => {
  it('draws the anchor and circle while it is testing, with no verdict until it is complete', () => {
    const gpsFixes = [0, 1].map((idx) => ({
      idx,
      time: '',
      latitude: 1,
      longitude: idx / 1000,
      sogMps: null,
      id: String(idx),
    }));

    const growing = anchorShapes(gpsFixes, { event: attempt(0, 1), complete: false });
    const done = anchorShapes(gpsFixes, { event: attempt(0, 1), complete: true });

    expect(growing[1]?.properties.verdict).toBe('testing');
    expect(done[1]?.properties.verdict).toBe('Stay');
    expect(anchorShapes(gpsFixes, undefined)).toEqual([]);
  });
});
