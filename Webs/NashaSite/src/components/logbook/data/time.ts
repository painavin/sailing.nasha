/*
 * Module Name
 *
 *      time.ts
 *
 * Reference
 *
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      Dates in the boat's time zone: the API stores UTC, the logbook reads as
 *      it does aboard.
 *
 * Author
 *
 *      Navin Pai
 *
 */

// The settings response has no time zone yet, so the boat's current one
// (Florida) stands in.
export const BOAT_TIME_ZONE_FALLBACK = 'America/New_York';

const MS_PER_DAY = 86_400_000;
// A date picked in a form is stored as noon boat time, so a later time-zone
// change can't move its day.
const DATE_ONLY_HOUR = 12;

const MONTHS = [
  'Jan',
  'Feb',
  'Mar',
  'Apr',
  'May',
  'Jun',
  'Jul',
  'Aug',
  'Sep',
  'Oct',
  'Nov',
  'Dec',
];

interface ZonedParts {
  year: number;
  month: number;
  day: number;
  hour: number;
  minute: number;
}

const formatters = new Map<string, Intl.DateTimeFormat>();

function formatterFor(timeZone: string): Intl.DateTimeFormat {
  let formatter = formatters.get(timeZone);
  if (formatter === undefined) {
    formatter = new Intl.DateTimeFormat('en-US', {
      timeZone,
      year: 'numeric',
      month: 'numeric',
      day: 'numeric',
      hour: 'numeric',
      minute: 'numeric',
      hourCycle: 'h23',
    });
    formatters.set(timeZone, formatter);
  }
  return formatter;
}

function zonedParts(instant: Date, timeZone: string): ZonedParts {
  const parts: Partial<Record<Intl.DateTimeFormatPartTypes, number>> = {};
  for (const part of formatterFor(timeZone).formatToParts(instant)) {
    if (part.type !== 'literal') {
      parts[part.type] = Number(part.value);
    }
  }
  return {
    year: parts.year ?? 0,
    month: parts.month ?? 0,
    day: parts.day ?? 0,
    hour: parts.hour ?? 0,
    minute: parts.minute ?? 0,
  };
}

function pad(value: number): string {
  return String(value).padStart(2, '0');
}

function parseInstant(iso: string): Date | null {
  const instant = new Date(iso);
  return Number.isNaN(instant.getTime()) ? null : instant;
}

// The boat's calendar day of an instant, as YYYY-MM-DD.
export function boatDay(iso: string, timeZone: string): string {
  const instant = parseInstant(iso);
  if (instant === null) {
    return '';
  }
  const { year, month, day } = zonedParts(instant, timeZone);
  return `${String(year)}-${pad(month)}-${pad(day)}`;
}

export function todayOnBoat(now: Date, timeZone: string): string {
  return boatDay(now.toISOString(), timeZone);
}

// Whole days from one YYYY-MM-DD to another; negative when `to` is earlier.
export function daysBetween(from: string, to: string): number {
  return Math.round(
    (Date.parse(`${to}T00:00:00Z`) - Date.parse(`${from}T00:00:00Z`)) /
      MS_PER_DAY,
  );
}

function dayLabel(dayKey: string, withYear: boolean): string {
  const [year, month, day] = dayKey.split('-').map(Number);
  if (year === undefined || month === undefined || day === undefined) {
    return '';
  }
  const label = `${String(day)} ${MONTHS[month - 1] ?? ''}`;
  return withYear ? `${label} ${String(year)}` : label;
}

// "8 Dec", or "8 Dec 2027" outside the boat's current year.
export function formatDay(
  iso: string | null,
  timeZone: string,
  now: Date,
): string {
  if (iso === null) {
    return '—';
  }
  const day = boatDay(iso, timeZone);
  return dayLabel(
    day,
    day.slice(0, 4) !== todayOnBoat(now, timeZone).slice(0, 4),
  );
}

export function formatFullDay(iso: string, timeZone: string): string {
  return dayLabel(boatDay(iso, timeZone), true);
}

// "8 Dec 2026, 14:20" in boat time.
export function formatStamp(iso: string, timeZone: string): string {
  const instant = parseInstant(iso);
  if (instant === null) {
    return '';
  }
  const { hour, minute } = zonedParts(instant, timeZone);
  return `${formatFullDay(iso, timeZone)}, ${pad(hour)}:${pad(minute)}`;
}

// "today 14:20", "yesterday", "3 days ago"; a time still to come (a skewed
// clock) says so.
export function agoText(iso: string, timeZone: string, now: Date): string {
  const days = daysBetween(boatDay(iso, timeZone), todayOnBoat(now, timeZone));
  if (days < 0) {
    return days === -1 ? 'tomorrow' : `in ${String(-days)} days`;
  }
  if (days === 0) {
    const instant = parseInstant(iso);
    if (instant === null) {
      return '';
    }
    const { hour, minute } = zonedParts(instant, timeZone);
    return `today ${pad(hour)}:${pad(minute)}`;
  }
  if (days === 1) {
    return 'yesterday';
  }
  return `${String(days)} days ago`;
}

// The value for an <input type="date">, in boat time.
export function toDateInput(iso: string | null, timeZone: string): string {
  return iso === null ? '' : boatDay(iso, timeZone);
}

// An <input type="date"> value as an instant: noon that day in boat time, in
// UTC.
export function fromDateInput(value: string, timeZone: string): string | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value.trim());
  if (match === null) {
    return null;
  }
  const [year, month, day] = [
    Number(match[1]),
    Number(match[2]),
    Number(match[3]),
  ];
  const wanted = Date.UTC(year, month - 1, day, DATE_ONLY_HOUR);
  // The zone's offset at that moment, found by comparing the wall clock there
  // with UTC.
  let guess = wanted;
  for (let pass = 0; pass < 2; pass++) {
    const shown = zonedParts(new Date(guess), timeZone);
    const shownAsUtc = Date.UTC(
      shown.year,
      shown.month - 1,
      shown.day,
      shown.hour,
      shown.minute,
    );
    guess += wanted - shownAsUtc;
  }
  return new Date(guess).toISOString();
}
