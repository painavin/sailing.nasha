import { describe, expect, it } from 'vitest';
import { segmentShapes } from './mapdata';
import {
  SHOW_ZOOM,
  labelFor,
  localTime,
  savedFor,
  savedMarks,
  segmentKey,
  showZoom,
} from './saved';
import type { GpsFix, Segment } from './types';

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
  centre: kind === 'Stay' ? { latitude: 1, longitude: 2 } : null,
  radiusM: kind === 'Stay' ? 10 : null,
});

const gpsFixes: GpsFix[] = [0, 1, 2, 3, 4, 5].map((idx) => ({
  idx,
  time: '2030-01-01T12:00:00+00:00',
  latitude: 1,
  longitude: idx / 1000,
  sogMps: null,
  id: String(idx),
}));

describe('the GPS fixes the splitter saves for a segment', () => {
  it('are its first and last, and nothing between', () => {
    expect(savedFor(segment('Leg', 1, 5), [])).toEqual([
      { idx: 1, role: 'first' },
      { idx: 5, role: 'last' },
    ]);
  });

  it('are one GPS fix for a segment of one GPS fix', () => {
    expect(savedFor(segment('Leg', 2, 2), [])).toEqual([{ idx: 2, role: 'first' }]);
  });

  it('include a checkpoint that falls among the GPS fixes of the segment, and only that one', () => {
    const saved = savedFor(segment('Leg', 1, 5), [3, 9]);

    expect(saved.map((item) => `${item.role}${String(item.idx)}`)).toEqual([
      'first1',
      'checkpoint3',
      'last5',
    ]);
  });

  it('are labelled by kind and role in the raw table, with every label a GPS fix has, and the rest are not', () => {
    const marks = savedMarks([segment('Stay', 0, 2), segment('Leg', 3, 4)], [4]);

    expect([...marks.entries()]).toEqual([
      [0, ['Stay Start']],
      [2, ['Stay End']],
      [3, ['Leg Start']],
      [4, ['Leg End', 'Checkpoint']],
    ]);
    expect(marks.has(1)).toBe(false);
  });

  it('are drawn on the map as first, last, centre of a Stay and checkpoint, only for the segments given', () => {
    const { ends } = segmentShapes(gpsFixes, [segment('Stay', 0, 2)], 5, [3]);

    expect(ends.map((end) => end.properties.end)).toEqual(['start', 'centre', 'end', 'checkpoint']);
    expect(segmentShapes(gpsFixes, [], 5, []).ends).toEqual([]);
  });
});

describe('the local time of a saved GPS fix', () => {
  it('is in the zone the splitter found, or nothing without one', () => {
    expect(localTime(gpsFixes[0], 'Etc/GMT+2')).toContain('10:00:00');
    expect(localTime(gpsFixes[0], null)).toBeNull();
    expect(localTime(gpsFixes[0], 'Not/AZone')).toBeNull();
    expect(localTime(undefined, 'UTC')).toBeNull();
  });
});

describe('Show on map', () => {
  it('zooms in to 15 from further out and never zooms out from closer', () => {
    expect(showZoom(9)).toBe(SHOW_ZOOM);
    expect(showZoom(15)).toBe(15);
    expect(showZoom(17.5)).toBe(17.5);
  });
});

describe('the identity of a segment row', () => {
  it('is its kind and first GPS fix, the same for the open segment and the closed one', () => {
    const open = { ...segment('Stay', 0, 1), open: true };
    const closed = segment('Stay', 0, 252);

    expect(segmentKey(open)).toBe(segmentKey(closed));
    expect(segmentKey(segment('Leg', 253, 260))).toBe('Leg:253');
    expect(segmentKey(segment('Leg', 0, 5))).not.toBe(segmentKey(segment('Stay', 0, 5)));
  });
});

describe('the words for a saved position', () => {
  it('are the segment kind and Start or End, Stay Centre and Checkpoint', () => {
    expect(labelFor('Leg', 'first')).toBe('Leg Start');
    expect(labelFor('Leg', 'last')).toBe('Leg End');
    expect(labelFor('Stay', 'first')).toBe('Stay Start');
    expect(labelFor('Stay', 'last')).toBe('Stay End');
    expect(labelFor('Stay', 'centre')).toBe('Stay Centre');
    expect(labelFor('Leg', 'checkpoint')).toBe('Checkpoint');
  });

  it('give a GPS fix that ends one segment and starts the next both labels', () => {
    const marks = savedMarks([segment('Stay', 0, 3), segment('Leg', 3, 6)], []);

    expect(marks.get(3)).toEqual(['Stay End', 'Leg Start']);
  });
});
