/*
 * Module Name
 *
 *      readings-model.test.ts
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 7
 *
 * Abstract
 *
 *      Tests: the wording of the On board today tiles (value with unit, the
 *      age and its warning, the Last line, event lengths and run counts), the
 *      grouping by category, the boat-time box of the Add reading dialog and
 *      the numbers the keypad types.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  CATEGORIES,
  QUIET_DAYS,
  addReadingLabel,
  audienceLabel,
  correctionLabel,
  formatLength,
  formatValue,
  fromBoatInput,
  groupByCategory,
  isQuiet,
  lastLine,
  newSeriesId,
  parseReading,
  runsLine,
  sourceAge,
  toBoatInput,
  valueWithUnit,
  type SeriesRow,
} from '@site/components/readings/readings-model';

const NOW = Date.parse('2026-12-21T12:00:00Z');

function row(overrides: Partial<SeriesRow> = {}): SeriesRow {
  return {
    id: 'm-aaaaaaaa',
    name: 'Port engine hours',
    kind: 'Counter',
    unit: 'h',
    category: 'Engines',
    value: 1340.5,
    at: '2026-12-21T11:58:00Z',
    source: 'Push',
    ...overrides,
  };
}

describe('values', () => {
  it('shows up to two decimals with the unit', () => {
    expect(formatValue(1340)).toBe('1,340');
    expect(formatValue(1340.456)).toBe('1,340.46');
    expect(valueWithUnit(row())).toBe('1,340.5 h');
    expect(valueWithUnit(row({ value: '12.25' }))).toBe('12.25 h');
  });

  it('says there is nothing yet, by kind', () => {
    expect(valueWithUnit(row({ value: null }))).toBe('no reading yet');
    expect(valueWithUnit(row({ kind: 'Event', value: null }))).toBe(
      'no run yet',
    );
  });

  it.each([
    [0, '0 s'],
    [59, '59 s'],
    [60, '1 min'],
    [125, '2 min 5 s'],
    [3599, '59 min 59 s'],
    [3600, '1 h'],
    [3900, '1 h 5 min'],
    [86_400, '24 h'],
  ])('writes a run of %s seconds as %s', (seconds, text) => {
    expect(formatLength(seconds)).toBe(text);
  });

  it('shows an event as its last length, and counts its runs', () => {
    const event = row({
      kind: 'Event',
      unit: 's',
      value: 40,
      runsLast24Hours: 3,
    });

    expect(valueWithUnit(event)).toBe('40 s');
    expect(runsLine(event)).toBe('3 runs in the last 24 hours');
    expect(runsLine({ ...event, runsLast24Hours: 1 })).toBe(
      '1 run in the last 24 hours',
    );
    expect(runsLine({ ...event, runsLast24Hours: 0 })).toBe(
      '0 runs in the last 24 hours',
    );
    expect(runsLine(row())).toBeNull();
  });
});

describe('age and source', () => {
  it('names the source and the age', () => {
    expect(sourceAge(row(), NOW)).toBe('boat, 2 minutes ago');
    expect(sourceAge(row({ source: 'Manual' }), NOW)).toBe(
      'manual, 2 minutes ago',
    );
    expect(sourceAge(row({ at: null, source: null }), NOW)).toBe('never read');
    expect(sourceAge(row({ kind: 'Event', at: null, source: null }), NOW)).toBe(
      'never ran',
    );
    expect(sourceAge(row({ kind: 'Event' }), NOW)).toBe(
      'last run, boat, 2 minutes ago',
    );
  });

  it('flags a manual series after exactly the quiet days and never a boat one', () => {
    const edge = NOW - QUIET_DAYS * 86_400_000;
    const manual = (at: number): SeriesRow =>
      row({ source: 'Manual', at: new Date(at).toISOString() });

    expect(isQuiet(manual(edge), NOW)).toBe(false);
    expect(isQuiet(manual(edge - 1000), NOW)).toBe(true);
    expect(
      isQuiet(
        row({ source: 'Push', at: new Date(edge - 1000).toISOString() }),
        NOW,
      ),
    ).toBe(false);
    expect(isQuiet(row({ source: 'Manual', at: null }), NOW)).toBe(false);
  });

  it('writes the Last line the dialog shows', () => {
    expect(lastLine(undefined, NOW)).toBe('');
    expect(lastLine(row({ source: 'Manual' }), NOW)).toBe(
      'Last: 1,340.5 h, manual, 2 minutes ago',
    );
    expect(lastLine(row({ value: null }), NOW)).toBe('No reading yet.');
    expect(lastLine(row({ kind: 'Event', unit: 's', value: 40 }), NOW)).toBe(
      'Last run: 40 s, last run, boat, 2 minutes ago',
    );
    expect(lastLine(row({ kind: 'Event', value: null }), NOW)).toBe(
      'No run yet.',
    );
  });
});

describe('groups', () => {
  it('lists a heading for each category that has a tile, in the fixed order', () => {
    const groups = groupByCategory([
      row({ id: 'm-00000001', category: 'Water' }),
      row({ id: 'm-00000002', category: 'Engines' }),
      row({ id: 'm-00000003', category: 'Water' }),
      row({ id: 'm-00000004', category: 'Other' }),
    ]);

    expect(groups.map((group) => group.category)).toEqual([
      'Engines',
      'Water',
      'Other',
    ]);
    expect(groups[1]?.rows.map((tile) => tile.id)).toEqual([
      'm-00000001',
      'm-00000003',
    ]);
    expect(CATEGORIES).toEqual([
      'Engines',
      'Power',
      'Water',
      'Fuel',
      'Refrigeration',
      'Other',
    ]);
  });

  it('reads a category the list does not know as Other', () => {
    const unknown = { ...row(), category: 'Galley' } as unknown as SeriesRow;

    expect(groupByCategory([unknown]).map((group) => group.category)).toEqual([
      'Other',
    ]);
    expect(groupByCategory([])).toEqual([]);
  });
});

describe('names', () => {
  it('names the two icons and the audience for a screen reader', () => {
    expect(addReadingLabel('Port engine hours')).toBe(
      'Add a reading for Port engine hours',
    );
    expect(correctionLabel('Port engine hours')).toBe(
      'Correct the latest Port engine hours reading',
    );
    expect(audienceLabel('Owner')).toBe('Seen by: The Owner only');
    expect(audienceLabel('Lookout')).toContain('Lookouts');
  });

  it('makes a series id the server accepts', () => {
    expect(newSeriesId()).toMatch(/^m-[a-z0-9]{8}$/);
    expect(newSeriesId(() => 0)).toBe('m-aaaaaaaa');
    expect(newSeriesId(() => 0.999)).toBe('m-99999999');
  });
});

describe('the keypad and the boat clock', () => {
  it.each([
    ['1340', 1340],
    ['1340.5', 1340.5],
    ['1340,5', 1340.5],
    [' 7 ', 7],
    ['0', 0],
  ])('reads %s as %s', (text, value) => {
    expect(parseReading(text)).toBe(value);
  });

  it.each(['', 'abc', '-1', '1.', '.5', '1e3', '1 2'])('refuses %j', (text) => {
    expect(parseReading(text)).toBeNull();
  });

  it('turns boat time into an instant and back, winter and summer', () => {
    expect(fromBoatInput('2026-12-21T12:00', 'America/New_York')).toBe(
      '2026-12-21T17:00:00.000Z',
    );
    expect(fromBoatInput('2026-07-01T12:00', 'America/New_York')).toBe(
      '2026-07-01T16:00:00.000Z',
    );
    expect(
      toBoatInput(new Date('2026-12-21T17:00:00Z'), 'America/New_York'),
    ).toBe('2026-12-21T12:00');
    expect(fromBoatInput('2026-12-21', 'America/New_York')).toBeNull();
    expect(fromBoatInput('nonsense', 'America/New_York')).toBeNull();
  });
});
