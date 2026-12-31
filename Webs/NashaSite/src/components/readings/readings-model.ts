/*
 * Module Name
 *
 *      readings-model.ts
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 7
 *
 * Abstract
 *
 *      What the Readings card and its dialogs show of the API's answer: the
 *      wording of a series' age, the "Last:" line, the number shown with its
 *      unit and the boat-time field of the Add reading dialog.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Schemas } from '../../api/client';
import { formatAge } from '../where/playback';

export type SeriesRow = Schemas['SeriesResponse'];

// A manual series that has not been read for this long shows its age in the
// warning style.
export const QUIET_DAYS = 30;

export const READINGS_LOADING = 'Loading the readings…';
export const READINGS_FAILED =
  'The readings could not be loaded. Try again in a moment.';
export const READINGS_EMPTY = 'No readings have been added yet.';
export const READINGS_EMPTY_OWNER =
  'No readings have been added yet. Add a meter to start.';

// The API sends double and int fields as numbers or text (OpenAPI 3.1 from
// .NET).
export function numberOf(
  value: number | string | null | undefined,
): number | null {
  if (value === null || value === undefined) {
    return null;
  }
  const parsed = typeof value === 'number' ? value : Number(value);
  return Number.isFinite(parsed) ? parsed : null;
}

// Up to two decimals, no trailing zeros: 1340, 1340.5, 1340.25.
export function formatValue(value: number): string {
  return new Intl.NumberFormat('en-US', {
    maximumFractionDigits: 2,
  }).format(value);
}

// "40 s", "2 min 5 s", "1 h 5 min": how long an event ran.
export function formatLength(seconds: number): string {
  const whole = Math.round(seconds);
  if (whole < 60) {
    return `${String(whole)} s`;
  }
  if (whole < 3600) {
    const rest = whole % 60;
    return `${String(Math.floor(whole / 60))} min${rest === 0 ? '' : ` ${String(rest)} s`}`;
  }
  const minutes = Math.floor((whole % 3600) / 60);
  return `${String(Math.floor(whole / 3600))} h${minutes === 0 ? '' : ` ${String(minutes)} min`}`;
}

export function valueWithUnit(row: SeriesRow): string {
  const value = numberOf(row.value);
  if (value === null) {
    return row.kind === 'Event' ? 'no run yet' : 'no reading yet';
  }
  return row.kind === 'Event'
    ? formatLength(value)
    : `${formatValue(value)} ${row.unit}`;
}

// An event's tile: how many runs started in the last 24 hours.
export function runsLine(row: SeriesRow): string | null {
  if (row.kind !== 'Event') {
    return null;
  }
  const runs = row.runsLast24Hours ?? 0;
  return `${String(runs)} ${runs === 1 ? 'run' : 'runs'} in the last 24 hours`;
}

export function sourceWord(row: SeriesRow): string {
  return row.source === 'Manual' ? 'manual' : 'boat';
}

export function ageMs(row: SeriesRow, now: number): number | null {
  if (row.at === null) {
    return null;
  }
  const at = Date.parse(row.at);
  return Number.isNaN(at) ? null : now - at;
}

// "boat, 2 minutes ago", "manual, 12 days ago", or "never read".
export function sourceAge(row: SeriesRow, now: number): string {
  const age = ageMs(row, now);
  if (age === null) {
    return row.kind === 'Event' ? 'never ran' : 'never read';
  }
  const when = `${sourceWord(row)}, ${formatAge(age)}`;
  return row.kind === 'Event' ? `last run, ${when}` : when;
}

export function isQuiet(row: SeriesRow, now: number): boolean {
  const age = ageMs(row, now);
  return (
    row.source === 'Manual' && age !== null && age > QUIET_DAYS * 86_400_000
  );
}

// The line under the reading box: "Last: 412 h, manual, 12 days ago".
export function lastLine(row: SeriesRow | undefined, now: number): string {
  if (row === undefined) {
    return '';
  }
  if (numberOf(row.value) === null) {
    return row.kind === 'Event' ? 'No run yet.' : 'No reading yet.';
  }
  return row.kind === 'Event'
    ? `Last run: ${valueWithUnit(row)}, ${sourceAge(row, now)}`
    : `Last: ${valueWithUnit(row)}, ${sourceAge(row, now)}`;
}

// What the Add reading dialog offers: every kind of series.
export function counters(rows: readonly SeriesRow[]): SeriesRow[] {
  return [...rows];
}

// A counter is the series maintenance follows (engine hours and the like).
export function isCounter(row: SeriesRow): boolean {
  return row.kind === 'Counter';
}

export const KINDS = ['Counter', 'Gauge', 'Event'] as const;

export type Kind = (typeof KINDS)[number];

export const KIND_HELP: Record<Kind, string> = {
  Counter: 'Counter: only goes up, such as hours',
  Gauge: 'Gauge: a value now, such as a temperature',
  Event: 'Event: a run with a start and a length',
};

// A new series id, in the shape the server accepts: m- and eight letters or
// digits.
export function newSeriesId(random: () => number = Math.random): string {
  const alphabet = 'abcdefghijklmnopqrstuvwxyz0123456789';
  let id = 'm-';
  for (let place = 0; place < 8; place++) {
    id += alphabet[Math.floor(random() * alphabet.length)] ?? 'a';
  }
  return id;
}

// ---- boat time for the "When" box

interface Parts {
  year: number;
  month: number;
  day: number;
  hour: number;
  minute: number;
}

function partsOf(instant: Date, timeZone: string): Parts {
  const found: Partial<Record<Intl.DateTimeFormatPartTypes, number>> = {};
  for (const part of new Intl.DateTimeFormat('en-US', {
    timeZone,
    year: 'numeric',
    month: 'numeric',
    day: 'numeric',
    hour: 'numeric',
    minute: 'numeric',
    hourCycle: 'h23',
  }).formatToParts(instant)) {
    if (part.type !== 'literal') {
      found[part.type] = Number(part.value);
    }
  }
  return {
    year: found.year ?? 0,
    month: found.month ?? 0,
    day: found.day ?? 0,
    hour: found.hour ?? 0,
    minute: found.minute ?? 0,
  };
}

function two(value: number): string {
  return String(value).padStart(2, '0');
}

// The value of a datetime-local box for an instant, in the boat's zone.
export function toBoatInput(instant: Date, timeZone: string): string {
  const { year, month, day, hour, minute } = partsOf(instant, timeZone);
  return `${String(year)}-${two(month)}-${two(day)}T${two(hour)}:${two(minute)}`;
}

// A datetime-local value (boat time) as an ISO instant; null if it is not a
// date and time.
export function fromBoatInput(value: string, timeZone: string): string | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})$/.exec(value.trim());
  if (match === null) {
    return null;
  }
  const [year, month, day, hour, minute] = match.slice(1).map(Number) as [
    number,
    number,
    number,
    number,
    number,
  ];
  const wanted = Date.UTC(year, month - 1, day, hour, minute);
  let guess = wanted;
  for (let pass = 0; pass < 2; pass++) {
    const shown = partsOf(new Date(guess), timeZone);
    guess +=
      wanted -
      Date.UTC(
        shown.year,
        shown.month - 1,
        shown.day,
        shown.hour,
        shown.minute,
      );
  }
  return new Date(guess).toISOString();
}

// What the keypad types: a number with a dot or a comma. null if it is not
// one.
export function parseReading(text: string): number | null {
  const trimmed = text.trim().replace(',', '.');
  if (!/^\d+(\.\d+)?$/.test(trimmed)) {
    return null;
  }
  const value = Number(trimmed);
  return Number.isFinite(value) ? value : null;
}

// ---- groups

export type Category = Schemas['SeriesCategory'];

// The fixed list, in the order the card shows its groups.
export const CATEGORIES: readonly Category[] = [
  'Engines',
  'Power',
  'Water',
  'Fuel',
  'Refrigeration',
  'Other',
];

export type Audience = NonNullable<Schemas['SeriesAudience']>;

// Public first: the levels the Owner chooses from, widest reader to narrowest.
export const AUDIENCES: readonly Audience[] = [
  'Public',
  'Crew',
  'Lookout',
  'Editor',
  'Owner',
];

export const AUDIENCE_HELP: Record<Audience, string> = {
  Public: 'Everyone, signed in or not',
  Crew: 'Crew, Lookouts, Editors and the Owner',
  Lookout: 'Lookouts, Editors and the Owner',
  Editor: 'Editors and the Owner',
  Owner: 'The Owner only',
};

export function audienceLabel(audience: Audience): string {
  return `Seen by: ${AUDIENCE_HELP[audience]}`;
}

export interface CategoryGroup {
  category: Category;
  rows: SeriesRow[];
}

// A heading per category that has a tile, in the fixed order; a value the
// list does not know reads as Other.
export function groupByCategory(rows: readonly SeriesRow[]): CategoryGroup[] {
  const known = (category: string): Category =>
    CATEGORIES.find((candidate) => candidate === category) ?? 'Other';
  return CATEGORIES.map((category) => ({
    category,
    rows: rows.filter((row) => known(row.category) === category),
  })).filter((group) => group.rows.length > 0);
}

export function addReadingLabel(name: string): string {
  return `Add a reading for ${name}`;
}

export function correctionLabel(name: string): string {
  return `Correct the latest ${name} reading`;
}
