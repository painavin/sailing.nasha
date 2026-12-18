import { describe, expect, it } from 'vitest';
import { advance, type Speed } from './playback';
import {
  attemptAt,
  breakIndexes,
  buildTrace,
  filterEvents,
  firstBreakBetween,
  indexEvents,
  nextEventIdx,
  newestFirst,
  paintAt,
  unknownAt,
  stateAt,
  type BreakpointId,
} from './trace';
import type { BackdateEvent, CleanEvent, LabelEvent, StayAttemptEvent, TraceEvent } from './types';

const T0 = Date.parse('2030-01-01T12:00:00Z');

function label(gpsFixIdx: number, over: Partial<LabelEvent> = {}): LabelEvent {
  return {
    type: 'label',
    gpsFixIdx,
    time: new Date(T0 + gpsFixIdx * 300_000).toISOString(),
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

function clean(
  orderedIdx: number,
  acceptedIdx: number | null,
  verdict: CleanEvent['verdict'] = 'Kept',
): CleanEvent {
  return {
    type: 'clean',
    orderedIdx,
    gpsFixId: `id${String(orderedIdx)}`,
    time: '',
    verdict,
    reason: null,
    acceptedIdx,
    impliedSpeedMps: null,
    gateMps: 10,
  };
}

function attempt(
  anchorIdx: number,
  lastIdx: number,
  verdict: StayAttemptEvent['verdict'],
): StayAttemptEvent {
  return {
    type: 'stayAttempt',
    anchorIdx,
    lastIdx,
    brokenByIdx: null,
    brokenByDistanceM: null,
    count: lastIdx - anchorIdx + 1,
    durationSeconds: 0,
    stayMinSeconds: 1800,
    diameterM: 10,
    stayDiameterM: 400,
    midnightTested: false,
    zoneId: null,
    localFirst: null,
    localLast: null,
    spansMidnight: false,
    verdict,
    nextAnchorIdx: anchorIdx + 1,
  };
}

// Stopped for GPS fixes 0 to 2, then Unknown from 3 (movement seen, not yet
// lasting), confirmed at 5 (a backdate to 3), moving after.
function departure(): TraceEvent[] {
  const backdate: BackdateEvent = {
    type: 'backdate',
    firstIdx: 3,
    confirmedAtIdx: 5,
    moving: true,
  };
  return [
    clean(0, 0),
    clean(1, null, 'Outlier'),
    clean(2, 1),
    clean(3, 2),
    clean(4, 3),
    clean(5, 4),
    clean(6, 5),
    clean(7, 6),
    label(0),
    label(1),
    label(2),
    label(3, { fast: true, candidateFirstIdx: 3 }),
    label(4, { fast: true, candidateFirstIdx: 3, candidateSeconds: 300 }),
    backdate,
    label(5, { fast: true, moving: true }),
    label(6, { fast: true, moving: true }),
    attempt(0, 2, 'NoMidnight'),
    attempt(1, 2, 'TooShort'),
    { type: 'legDropped', firstIdx: 3, lastIdx: 6, count: 4, minLegGpsFixes: 5 },
    { type: 'checkpoint', settledIdx: 4, gpsFixes: 5 },
  ];
}

describe('placing events on GPS fixes', () => {
  it('puts a rejected GPS fix on the last kept one before it', () => {
    const placed = indexEvents(departure());

    expect(placed[1]?.idx).toBe(0);
    expect(placed[2]?.idx).toBe(1);
  });

  it('places a backdate at the GPS fix that confirmed it and a Stay candidate at its last', () => {
    const placed = indexEvents(departure());

    expect(placed.find((item) => item.event.type === 'backdate')?.idx).toBe(5);
    expect(placed.find((item) => item.event.type === 'stayAttempt')?.idx).toBe(2);
  });
});

describe('a stopped run', () => {
  it('is placed at its last GPS fix, when it is known to have ended', () => {
    const placed = indexEvents([{ type: 'stopRun', firstIdx: 0, lastIdx: 252 }]);

    expect(placed[0]?.idx).toBe(252);
  });
});

describe('painting the labels up to the playhead', () => {
  const trace = buildTrace(departure(), 7);

  it('shows the Unknown range in its own state before the backdate', () => {
    const paint = paintAt(trace, 4);

    expect(paint.moving).toEqual([false, false, false, false, false]);
    expect(paint.unknown).toEqual({ first: 3, last: 4 });
    expect(paint.highlight).toBeNull();
  });

  it('repaints the whole Unknown range as moving when the backdate arrives, and highlights it', () => {
    const paint = paintAt(trace, 5);

    expect(paint.moving).toEqual([false, false, false, true, true, true]);
    expect(paint.unknown).toBeNull();
    expect(paint.highlight).toEqual({ first: 3, last: 5, moving: true });
  });

  it('stops highlighting a backdate some GPS fixes later', () => {
    const long = buildTrace(
      [
        ...departure(),
        ...Array.from({ length: 30 }, (_, step) => label(7 + step, { moving: true })),
      ],
      37,
    );

    expect(paintAt(long, 6).highlight).not.toBeNull();
    expect(paintAt(long, 36).highlight).toBeNull();
  });

  it('gives the GPS fix before a gap the gap verdict and leaves the one after with its own label', () => {
    const gap = buildTrace(
      [label(0), label(1, { isGap: true, gapSpeedMps: 5, thresholdMps: 0.257, moving: false })],
      2,
    );

    expect(paintAt(gap, 1).moving).toEqual([true, false]);
  });
});

describe('the state at a GPS fix', () => {
  const trace = buildTrace(departure(), 7);

  it('carries the label, the flip and the latest backdate so far', () => {
    expect(stateAt(trace, 3).label?.candidateFirstIdx).toBe(3);
    expect(stateAt(trace, 3).lastBackdate).toBeUndefined();
    expect(stateAt(trace, 5).lastBackdate?.firstIdx).toBe(3);
    expect(stateAt(trace, 5).flipped).toBe(true);
    expect(stateAt(trace, 6).flipped).toBe(false);
  });

  it('carries the cleaner verdicts of that GPS fix, including a rejected one', () => {
    expect(stateAt(trace, 0).clean.map((item) => item.verdict)).toEqual(['Kept', 'Outlier']);
  });

  it('picks the Stay candidate covering the GPS fix, the latest anchor first, else the last one before', () => {
    expect(attemptAt(trace, 2)?.anchorIdx).toBe(1);
    expect(attemptAt(trace, 6)?.anchorIdx).toBe(1);
    expect(attemptAt(buildTrace([label(0)], 1), 0)).toBeUndefined();
  });
});

describe('breakpoints', () => {
  const trace = buildTrace(departure(), 7);
  const only = (...ids: BreakpointId[]) => breakIndexes(trace, new Set(ids));

  it('finds a label flip, a backdate, a rejected and a dropped Leg, the checkpoint', () => {
    expect(only('flip')).toEqual([5]);
    expect(only('backdate')).toEqual([5]);
    // A stopped run is known to have ended when the movement after it is
    // confirmed (idx 5); a Leg dropped at the end of the window is never
    // decided.
    expect(only('stayRejected')).toEqual([5]);
    expect(only('legDropped')).toEqual([]);
    expect(only('checkpoint')).toEqual([4]);
  });

  it('finds nothing for a Stay confirmed or a gap when there are none, and nothing when none is chosen', () => {
    expect(only('stayConfirmed', 'gap')).toEqual([]);
    expect(only()).toEqual([]);
  });

  it('stops at the first breakpoint in the interval just passed, never at the one it started on', () => {
    expect(firstBreakBetween([2, 5], 0, 4)).toBe(2);
    expect(firstBreakBetween([2, 5], 2, 4)).toBeNull();
    expect(firstBreakBetween([2, 5], 2, 5)).toBe(5);
  });
});

describe('the timeline and jumps', () => {
  const trace = buildTrace(departure(), 7);

  it('filters by kind and leaves out kept GPS fixes unless asked', () => {
    const kinds = new Set(['clean', 'backdate'] as const);

    expect(filterEvents(trace.events, kinds, false).map((item) => item.event.type)).toEqual([
      'clean',
      'backdate',
    ]);
    expect(filterEvents(trace.events, kinds, true)).toHaveLength(9);
  });

  it('jumps to the next event of a kind, or the next notable one', () => {
    expect(nextEventIdx(trace, 0, 'stayAttempt')).toBe(5);
    expect(nextEventIdx(trace, 5, 'stayAttempt')).toBeNull();
    expect(nextEventIdx(trace, 0, null)).toBe(4);
    expect(nextEventIdx(trace, 6, null)).toBeNull();
  });
});

describe('the playback clock', () => {
  const times = Array.from({ length: 100 }, (_, gpsFixIdx) => T0 + gpsFixIdx * 300_000);
  const rate = (perSecond: number): Speed => ({ mode: 'rate', perSecond });

  it('moves a rate of GPS fixes per second and keeps the remainder', () => {
    let clock = advance({ index: 0, carry: 0 }, 100, rate(5), times);
    expect(clock.index).toBe(0);
    clock = advance(clock, 100, rate(5), times);
    expect(clock.index).toBe(1);
    expect(advance({ index: 0, carry: 0 }, 1000, rate(200), times).index).toBe(99);
  });

  it('moves real time times N over the GPS fixes own timestamps', () => {
    // GPS fixes are 5 minutes apart: 1 s of wall time at 600x is 10 minutes,
    // two GPS fixes.
    expect(
      advance({ index: 0, carry: 0 }, 1000, { mode: 'realtime', factor: 600 }, times).index,
    ).toBe(2);
    expect(
      advance({ index: 0, carry: 0 }, 1000, { mode: 'realtime', factor: 1 }, times).index,
    ).toBe(0);
  });

  it('never passes the last GPS fix and does nothing with no time or no GPS fixes', () => {
    expect(advance({ index: 98, carry: 0 }, 60_000, rate(200), times).index).toBe(99);
    expect(advance({ index: 3, carry: 0 }, 0, rate(200), times).index).toBe(3);
    expect(advance({ index: 0, carry: 0 }, 1000, rate(200), []).index).toBe(0);
  });
});

describe('Unknown at a GPS fix', () => {
  const trace = buildTrace(departure(), 7);

  it('says how long the movement has lasted against what it needs', () => {
    expect(unknownAt(trace, 4)).toEqual({ seconds: 300, spanSeconds: 600 });
  });

  it('is nothing once decided or before any movement', () => {
    expect(unknownAt(trace, 5)).toBeNull();
    expect(unknownAt(trace, 0)).toBeNull();
  });

  it('is not Unknown for a stop in the middle of a Leg', () => {
    const stopping = buildTrace(
      [
        label(0, { moving: true }),
        label(1, { moving: true, candidateFirstIdx: 1, candidateSeconds: 300 }),
      ],
      2,
    );

    expect(unknownAt(stopping, 1)).toBeNull();
    expect(paintAt(stopping, 1).unknown).toBeNull();
  });
});

describe('the timeline order', () => {
  it('is numeric by GPS fix index, newest first, and by emission order within one index', () => {
    const events = [6, 100, 9, 57, 9].map((idx, order) => ({
      event: { type: 'checkpoint' as const, settledIdx: idx, gpsFixes: 1 },
      idx,
      order,
    }));

    expect(newestFirst(events).map((item) => [item.idx, item.order])).toEqual([
      [100, 1],
      [57, 3],
      [9, 4],
      [9, 2],
      [6, 0],
    ]);
  });
});
