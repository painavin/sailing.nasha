// Plain formatting for the panels.
const MPS_TO_KN = 3600 / 1852;

export const knots = (mps: number): number => mps * MPS_TO_KN;

export function formatKnots(mps: number | null): string {
  return mps === null ? 'none' : `${knots(mps).toFixed(2)} kn`;
}

export function formatSeconds(seconds: number): string {
  const total = Math.round(seconds);
  const sign = total < 0 ? '-' : '';
  const abs = Math.abs(total);
  const hours = Math.floor(abs / 3600);
  const minutes = Math.floor((abs % 3600) / 60);
  const rest = abs % 60;
  if (hours > 0) {
    return `${sign}${String(hours)} h ${String(minutes)} min`;
  }
  return minutes > 0
    ? `${sign}${String(minutes)} min ${String(rest)} s`
    : `${sign}${String(rest)} s`;
}

export function formatMetres(metres: number): string {
  return metres >= 1000 ? `${(metres / 1000).toFixed(2)} km` : `${metres.toFixed(0)} m`;
}

// ISO time, always UTC and to the second, so rows line up.
export function formatTime(iso: string | null): string {
  return iso === null
    ? 'none'
    : iso
        .replace('T', ' ')
        .replace(/\.\d+/, '')
        .replace(/(\+00:00|Z)$/, ' UTC');
}

// A time that already carries its own offset (the Stay candidate's local times)
// is shown as written.
export function formatLocal(iso: string | null): string {
  return iso === null ? 'not tested' : iso.replace('T', ' ').replace(/\.\d+/, '');
}

// GPS fix numbers on this page are the 0-based indexes of the accepted
// GPS fixes in the loaded window, as in the API: "idx 6".
export const gpsFixIdx = (idx: number): string => `GPS fix idx ${String(idx)}`;

export const gpsFixRange = (first: number, last: number): string =>
  `GPS fixes idx ${String(first)} to ${String(last)}`;

// "idx 0 to 540" for a window of 541: a count (541) is never shown where an
// index could be read.
export const idxSpan = (count: number): string => `idx 0 to ${String(Math.max(0, count - 1))}`;

export function parseTimes(isoTimes: readonly string[]): number[] {
  return isoTimes.map((iso) => Date.parse(iso));
}
