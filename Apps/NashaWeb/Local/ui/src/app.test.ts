import { describe, expect, it } from 'vitest';
import {
  isOverview,
  isPrefixAnswer,
  isPrefixesAnswer,
  isWindowAnswer,
  toProblem,
  windowQuery,
} from './api';
import {
  formatKnots,
  formatMetres,
  formatSeconds,
  formatTime,
  gpsFixIdx,
  gpsFixRange,
  idxSpan,
} from './format';
import { anchorShapes, rangeLine, segmentShapes, trailLines } from './mapdata';
import type { GpsFix, OverrideFields, Segment, StayAttemptEvent } from './types';

const fields = (over: Partial<OverrideFields> = {}): OverrideFields => ({
  movingSpeedKn: '0.5',
  movingMinutes: '10',
  stayDiameterM: '400',
  stayMinMinutes: '30',
  gapHours: '1',
  minLegGpsFixes: '2',
  ...over,
});

const makeGpsFix = (idx: number): GpsFix => ({
  idx,
  time: '2030-01-01T12:00:00+00:00',
  latitude: 1 + idx / 1000,
  longitude: -30,
  sogMps: null,
  id: `f${String(idx)}`,
});

describe('the answers are checked before the page uses them', () => {
  it('accepts the shapes and refuses the rest', () => {
    expect(isOverview({ gpsFixCount: 1, thresholds: {}, segments: [] })).toBe(true);
    expect(isOverview({ gpsFixCount: '1', thresholds: {}, segments: [] })).toBe(false);
    expect(
      isWindowAnswer({
        window: {},
        counts: {},
        thresholds: {},
        diff: {},
        gpsFixes: [],
        events: [],
        segments: [],
        stored: [],
      }),
    ).toBe(true);
    expect(isWindowAnswer({ window: {}, counts: {} })).toBe(false);
    expect(isPrefixAnswer({ k: 3, segments: [], differsFromFinal: [] })).toBe(true);
    expect(isPrefixAnswer(null)).toBe(false);
    expect(isPrefixesAnswer({ accepted: 5, prefixes: [] })).toBe(true);
    expect(isPrefixesAnswer([])).toBe(false);
  });

  it('turns problem JSON into one problem with its field messages', () => {
    const problem = toProblem(400, {
      title: 'Bad Request',
      detail: 'no',
      errors: { k: ['k is from 1 to 5.'] },
    });

    expect(problem).toEqual({
      status: 400,
      title: 'Bad Request',
      detail: 'no',
      errors: { k: ['k is from 1 to 5.'] },
    });
    expect(toProblem(404, null).title).toBe('HTTP 404');
  });
});

describe('the window query', () => {
  const settings = fields();

  it('names a segment with its context, or a range', () => {
    expect(
      windowQuery({ kind: 'segment', segmentId: 'a b', context: 1 }, settings, settings).toString(),
    ).toBe('segment=a+b&context=1');
    expect(windowQuery({ kind: 'range', from: 'x', to: 'y' }, settings, settings).toString()).toBe(
      'from=x&to=y',
    );
  });

  it('sends only the fields that differ from the settings', () => {
    const query = windowQuery(
      { kind: 'range', from: 'x', to: 'y' },
      fields({ stayDiameterM: '300', gapHours: ' ', movingMinutes: '10 ' }),
      settings,
    );

    expect(query.get('stayDiameterM')).toBe('300');
    expect(query.has('gapHours')).toBe(false);
    expect(query.has('movingMinutes')).toBe(false);
  });
});

describe('formatting', () => {
  it('shows knots, seconds, metres and times plainly', () => {
    expect(formatKnots(1852 / 3600)).toBe('1.00 kn');
    expect(formatKnots(null)).toBe('none');
    expect(formatSeconds(3900)).toBe('1 h 5 min');
    expect(formatSeconds(-90)).toBe('-1 min 30 s');
    expect(formatMetres(420)).toBe('420 m');
    expect(formatMetres(2500)).toBe('2.50 km');
    expect(formatTime('2030-01-01T12:00:00.000+00:00')).toBe('2030-01-01 12:00:00 UTC');
  });
});

describe('map data', () => {
  const gpsFixes = [0, 1, 2, 3, 4].map(makeGpsFix);

  it('makes one line per run of one label, each reaching the next run', () => {
    const lines = trailLines(gpsFixes, {
      moving: [false, false, true, true, true],
      unknown: null,
      highlight: null,
    });

    expect(lines.map((line) => [line.properties.state, line.geometry.coordinates.length])).toEqual([
      ['stopped', 3],
      ['moving', 3],
    ]);
  });

  it('draws nothing for a single GPS fix and a range of one', () => {
    expect(trailLines(gpsFixes, { moving: [true], unknown: null, highlight: null })).toEqual([]);
    expect(rangeLine(gpsFixes, { first: 2, last: 2 })).toEqual([]);
    expect(rangeLine(gpsFixes, null)).toEqual([]);
    expect(rangeLine(gpsFixes, { first: 1, last: 3 })[0]?.geometry.coordinates).toHaveLength(3);
  });

  it('marks the ends of segments reached and clips the open one to the playhead', () => {
    const segment = (kind: 'Leg' | 'Stay', firstIdx: number, lastIdx: number): Segment => ({
      id: `${kind}${String(firstIdx)}`,
      kind,
      start: '',
      end: '',
      firstIdx,
      lastIdx,
      gpsFixes: 0,
      distanceM: 0,
      movingSeconds: 0,
      stoppedSeconds: 0,
      open: false,
      centre: null,
      radiusM: null,
    });
    const { lines, ends } = segmentShapes(
      gpsFixes,
      [segment('Stay', 0, 1), segment('Leg', 2, 4)],
      3,
    );

    expect(lines.map((line) => line.geometry.coordinates.length)).toEqual([2, 2]);
    expect(
      ends.map((end) => `${String(end.properties.kind)}-${String(end.properties.end)}`),
    ).toEqual(['Stay-start', 'Stay-end', 'Leg-start']);
  });

  it('draws the anchor and a diameter circle of the setting, or nothing without a candidate', () => {
    const attempt = {
      event: { anchorIdx: 1, stayDiameterM: 400, verdict: 'Stay' } as StayAttemptEvent,
      complete: true,
    };
    const shapes = anchorShapes(gpsFixes, attempt);

    expect(shapes.map((shape) => shape.properties.part)).toEqual(['anchor', 'diameter']);
    expect(shapes[1]?.geometry.type).toBe('Polygon');
    expect(anchorShapes(gpsFixes, undefined)).toEqual([]);
  });
});

describe('GPS fix numbers are 0-based indexes', () => {
  it('shows the index as it is, with no plus one', () => {
    expect(gpsFixIdx(0)).toBe('GPS fix idx 0');
    expect(gpsFixIdx(6)).toBe('GPS fix idx 6');
    expect(gpsFixRange(0, 6)).toBe('GPS fixes idx 0 to 6');
  });

  it('writes a window of 7 GPS fixes as idx 0 to 6, and never an index past the end', () => {
    expect(idxSpan(7)).toBe('idx 0 to 6');
    expect(idxSpan(541)).toBe('idx 0 to 540');
    expect(idxSpan(0)).toBe('idx 0 to 0');
  });
});
