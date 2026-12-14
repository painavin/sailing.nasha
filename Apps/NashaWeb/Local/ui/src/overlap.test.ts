import { describe, expect, it } from 'vitest';
import { liveKindOf } from './live';
import { segmentShapes } from './mapdata';
import { attemptExtension, coverage, endExtension, extensionText, sharedIdxs } from './overlap';
import { savedFor, savedMarks } from './saved';
import { buildTrace } from './trace';
import type {
  BackdateEvent,
  GpsFix,
  LabelEvent,
  Segment,
  SegmentKind,
  StayAttemptEvent,
  TraceEvent,
} from './types';
import { storedRange, visibleAt } from './visible';

const T0 = Date.parse('2030-01-01T12:00:00Z');
const at = (idx: number): string => new Date(T0 + idx * 300_000).toISOString();

const segment = (kind: SegmentKind, firstIdx: number, lastIdx: number, end = ''): Segment => ({
  id: `${kind}${String(firstIdx)}`,
  kind,
  start: '',
  end,
  firstIdx,
  lastIdx,
  gpsFixes: lastIdx - firstIdx + 1,
  distanceM: 0,
  movingSeconds: 0,
  stoppedSeconds: 0,
  open: false,
  centre: kind === 'Stay' ? { latitude: 1, longitude: 2 } : null,
  radiusM: kind === 'Stay' ? 10 : null,
});

const gpsFixes = (count: number, timeOf = at): GpsFix[] =>
  Array.from({ length: count }, (_, idx) => ({
    idx,
    time: timeOf(idx),
    latitude: 1,
    longitude: idx / 1000,
    sogMps: null,
    id: String(idx),
  }));

// GPS track 0 to 5 are five minutes apart; the one after them comes 100 intervals later (a long silence).
const afterGap = (idx: number): string => (idx < 6 ? at(idx) : at(idx + 100));

describe('counting GPS track when segments overlap', () => {
  it('counts a shared GPS fix once in the total and in both kinds it is in', () => {
    // Stay 0 to 5, Leg 5 to 9, Stay 9 to 12: idx 5 and 9 are each in two segments.
    const counted = coverage([segment('Stay', 0, 5), segment('Leg', 5, 9), segment('Stay', 9, 12)]);

    expect(counted).toEqual({
      segments: 3,
      rowTotal: 6 + 5 + 4,
      distinct: 13,
      legs: 5,
      stays: 10,
      shared: 2,
    });
  });

  it('shares nothing when a Stay end is extended: the next Leg starts at a different index', () => {
    const counted = coverage([segment('Stay', 0, 5), segment('Leg', 6, 9)]);

    expect(counted.shared).toBe(0);
    expect(counted.distinct).toBe(counted.rowTotal);
  });

  it('ignores an open segment that has no range yet', () => {
    expect(coverage([segment('Leg', -1, -1)]).segments).toBe(0);
  });
});

describe('a shared GPS fix against an extended Stay end', () => {
  it('is found only where one segment ends at the index the next starts', () => {
    expect([...sharedIdxs([segment('Stay', 0, 5), segment('Leg', 5, 9)])]).toEqual([5]);
    expect(sharedIdxs([segment('Stay', 0, 5), segment('Leg', 6, 9)]).size).toBe(0);
  });

  it('is in both rows of the raw table, and a checkpoint is only the Leg’s', () => {
    const stay = segment('Stay', 0, 5);
    const leg = segment('Leg', 5, 9);

    expect(savedMarks([stay, leg], [5]).get(5)).toEqual(['Stay End', 'Leg Start', 'Checkpoint']);
    expect(savedFor(stay, [5]).map((item) => item.role)).toEqual(['first', 'last']);
    expect(savedFor(leg, [5]).map((item) => item.role)).toEqual(['first', 'checkpoint', 'last']);
  });

  it('shows a Stay End later than its last GPS fix, with the departure GPS fix when the time matches', () => {
    const extension = endExtension(segment('Stay', 0, 5, at(106)), gpsFixes(8, afterGap));

    expect(extension?.departureIdx).toBe(6);
    expect(extension?.seconds).toBe(101 * 300);
    expect(extensionText(extension ?? { seconds: 0, departureIdx: null })).toContain(
      'departure GPS fix idx 6',
    );
  });

  it('says nothing for a Stay that ends at its last GPS fix, or for a Leg', () => {
    const track = gpsFixes(8);

    expect(endExtension(segment('Stay', 0, 5, at(5)), track)).toBeNull();
    expect(endExtension(segment('Leg', 0, 5, at(7)), track)).toBeNull();
  });

  it('says a later time without an index when no GPS fix has that time', () => {
    const extension = endExtension(segment('Stay', 0, 5, at(50)), gpsFixes(8));

    expect(extension?.departureIdx).toBeNull();
    expect(extensionText(extension ?? { seconds: 0, departureIdx: null })).toContain(
      'a later time than its last GPS fix',
    );
  });

  it('reads the Stay candidate’s extended duration from the trace', () => {
    const track = gpsFixes(8, afterGap);
    const stayed = (durationSeconds: number) => ({ anchorIdx: 0, lastIdx: 5, durationSeconds });

    expect(attemptExtension(stayed(5 * 300), track)).toBeNull();
    expect(attemptExtension(stayed(106 * 300), track)).toEqual({
      seconds: 101 * 300,
      departureIdx: 6,
    });
  });
});

describe('the stored segments of a window', () => {
  it('stop a Stay at its own GPS track, though its End is the time of the next GPS fix', () => {
    const times = gpsFixes(8).map((gpsFix) => Date.parse(gpsFix.time));
    const extended = { kind: 'Stay' as const, start: at(0), end: at(6), gpsFixes: 6 };

    expect(storedRange(extended, times)).toEqual({ firstIdx: 0, lastIdx: 5 });
    expect(storedRange({ ...extended, kind: 'Leg', gpsFixes: 7 }, times)).toEqual({
      firstIdx: 0,
      lastIdx: 6,
    });
  });

  it('keeps a Stay cut by the window edge at the window edge', () => {
    const times = gpsFixes(4).map((gpsFix) => Date.parse(gpsFix.time));

    expect(storedRange({ kind: 'Stay', start: at(-5), end: at(20), gpsFixes: 40 }, times)).toEqual({
      firstIdx: 0,
      lastIdx: 3,
    });
  });
});

describe('the live run when a Leg starts at the closed Stay’s last GPS fix', () => {
  const open = (kind: SegmentKind, firstIdx: number, lastIdx: number, movingSeconds = 0) => ({
    ...segment(kind, firstIdx, lastIdx),
    open: true,
    movingSeconds,
  });

  it('is a Leg, not the closed Stay, once it has the moving time', () => {
    expect(liveKindOf(open('Leg', 5, 20, 600), [segment('Stay', 0, 5)], 600)).toBe('Leg');
    expect(liveKindOf(open('Leg', 5, 7, 0), [segment('Stay', 0, 5)], 600)).toBe('Unknown');
  });

  it('is still Unknown for the closed segment itself, and for a Stay that starts inside it', () => {
    expect(liveKindOf(open('Stay', 0, 5), [segment('Stay', 0, 5)], 600)).toBe('Unknown');
    expect(liveKindOf(open('Stay', 3, 5), [segment('Stay', 0, 5)], 600)).toBe('Unknown');
  });
});

describe('the map at a shared GPS fix', () => {
  it('marks both ends there as shared, and nothing shared when the Stay end is extended', () => {
    const track = gpsFixes(12);
    const sharedEnds = segmentShapes(track, [segment('Stay', 0, 5), segment('Leg', 5, 9)], 11).ends;
    const apart = segmentShapes(track, [segment('Stay', 0, 5), segment('Leg', 6, 9)], 11).ends;

    expect(
      sharedEnds
        .filter((end) => end.properties.shared === true)
        .map((end) => `${String(end.properties.kind)} ${String(end.properties.end)}`),
    ).toEqual(['Stay end', 'Leg start']);
    expect(apart.some((end) => end.properties.shared === true)).toBe(false);
  });
});

describe('when overlapping segments are decided', () => {
  const label = (gpsFixIdx: number, over: Partial<LabelEvent> = {}): LabelEvent => ({
    type: 'label',
    gpsFixIdx,
    time: at(gpsFixIdx),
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
  });
  const built = (kind: SegmentKind, firstIdx: number, lastIdx: number): TraceEvent => ({
    type: 'segment',
    kind,
    firstIdx,
    lastIdx,
    start: at(firstIdx),
    end: at(lastIdx),
    gpsFixes: lastIdx - firstIdx + 1,
    distanceM: 0,
    startTimeZone: null,
    endTimeZone: null,
    startCountry: null,
    endCountry: null,
  });
  const attempt = {
    type: 'stayAttempt',
    anchorIdx: 11,
    lastIdx: 14,
    brokenByIdx: null,
    stayDiameterM: 400,
    stayMinSeconds: 1800,
    zoneId: 'UTC',
    verdict: 'Stay',
  } as StayAttemptEvent;
  const backdate: BackdateEvent = {
    type: 'backdate',
    firstIdx: 6,
    confirmedAtIdx: 11,
    moving: true,
  };
  // Stay 0 to 5, Leg 5 to 11, Stay 11 to 14 (the last one stays open, so it is never decided).
  const events: TraceEvent[] = [
    ...Array.from({ length: 15 }, (_, idx) =>
      label(idx, idx >= 6 && idx < 11 ? { fast: true, candidateFirstIdx: 6 } : {}),
    ),
    backdate,
    attempt,
    built('Stay', 0, 5),
    built('Leg', 5, 11),
    built('Stay', 11, 14),
  ];
  const rows = [segment('Stay', 0, 5), segment('Leg', 5, 11), segment('Stay', 11, 14)];
  const trace = buildTrace(events, 15);

  it('shows each segment at its own decided-at index, the Stay and the Leg that share idx 5', () => {
    expect(trace.decided.get('Stay:0')).toBe(11);
    expect(visibleAt(trace, rows, 10).segments).toEqual([]);
    expect(visibleAt(trace, rows, 11).segments.map((row) => row.kind)).toEqual(['Stay']);
  });

  it('lists the shared GPS fix in both rows once both are decided', () => {
    const shown = visibleAt(trace, rows, 14).segments;

    expect(shown.map((row) => row.kind)).toEqual(['Stay', 'Leg']);
    expect(savedMarks(shown, []).get(5)).toEqual(['Stay End', 'Leg Start']);
    expect(savedMarks(shown, []).get(11)).toEqual(['Leg End']);
    expect(coverage(shown).distinct).toBe(12);
  });

  it('decides a Leg and the one-GPS-fix Stay that shares its first GPS fix whatever the event order', () => {
    const tied = buildTrace([built('Leg', 5, 9), built('Stay', 5, 5), built('Stay', 20, 22)], 30);

    expect([...tied.decided.keys()].sort()).toEqual(['Leg:5', 'Stay:20', 'Stay:5']);
  });
});
