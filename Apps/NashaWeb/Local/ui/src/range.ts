// The time range of the input: prefilled from the span of the stored GPS fixes,
// with quick choices. Times are UTC.
export type QuickRange = 'day' | 'threeDays' | 'all';

export interface Range {
  // "YYYY-MM-DDTHH:mm:ss" in UTC, as a date-time input holds it.
  from: string;
  to: string;
}

const DAY_MS = 24 * 60 * 60 * 1000;
const toInput = (ms: number): string => new Date(ms).toISOString().slice(0, 19);

// The span ends one second after the last GPS fix, because the API's `to` is
// exclusive.
export function quickRange(
  kind: QuickRange,
  firstGpsFix: string | null,
  lastGpsFix: string | null,
): Range | null {
  if (firstGpsFix === null || lastGpsFix === null) {
    return null;
  }
  const first = Date.parse(firstGpsFix);
  const end = Math.floor(Date.parse(lastGpsFix) / 1000) * 1000 + 1000;
  const days = kind === 'day' ? 1 : kind === 'threeDays' ? 3 : Infinity;
  return { from: toInput(Math.max(first, end - days * DAY_MS)), to: toInput(end) };
}

// What the API takes: a date-time input value is UTC, so it gets a Z.
export const toApiTime = (inputValue: string): string =>
  inputValue.length === 16 ? `${inputValue}:00Z` : `${inputValue}Z`;
