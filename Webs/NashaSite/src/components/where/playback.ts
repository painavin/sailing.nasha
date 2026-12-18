/*
 * Module Name
 *
 *      playback.ts
 *
 * Reference
 *
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      Pure helpers for the crew cards: what a leg's points say about time,
 *      speed and course, and how the numbers are written. Speed per point is
 *      derived here from distance and time; nothing is stored.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// No I/O, no clock.
import { bearingDeg, formatLegTime, haversineM, isTimeZone } from '../map/geo';
import type { TrackFeature } from '../map/types';

const NAUTICAL_MILE_M = 1852;
const HOUR_MS = 3_600_000;

export interface PlayPoint {
  tMs: number;
  lon: number;
  lat: number;
}

export interface Motion {
  lon: number;
  lat: number;
  // Speed over the ground in knots and the bearing of the step the point is on
  // (degrees true).
  speedKn: number;
  courseDeg: number;
}

export function pointsOf(feature: TrackFeature): PlayPoint[] {
  const points: PlayPoint[] = [];
  feature.geometry.coordinates.forEach(([lon, lat], pointIdx) => {
    const tMs = Date.parse(feature.properties.times[pointIdx] ?? '');
    if (Number.isFinite(tMs)) {
      points.push({ tMs, lon, lat });
    }
  });
  return points;
}

function stepMotion(
  from: PlayPoint,
  to: PlayPoint,
  lon: number,
  lat: number,
): Motion {
  const hours = (to.tMs - from.tMs) / HOUR_MS;
  const knots =
    hours > 0
      ? haversineM([from.lon, from.lat], [to.lon, to.lat]) /
        NAUTICAL_MILE_M /
        hours
      : 0;
  return {
    lon,
    lat,
    speedKn: knots,
    courseDeg: bearingDeg([from.lon, from.lat], [to.lon, to.lat]),
  };
}

// The boat's place and motion at a time, by straight-line interpolation between
// the two points around it; before the first or after the last point it stays
// on that point. Null with fewer than two points.
export function motionAt(
  points: readonly PlayPoint[],
  tMs: number,
): Motion | null {
  const first = points[0];
  const last = points[points.length - 1];
  if (first === undefined || last === undefined || points.length < 2) {
    return null;
  }
  if (tMs <= first.tMs) {
    return stepMotion(first, points[1] ?? first, first.lon, first.lat);
  }
  if (tMs >= last.tMs) {
    return stepMotion(
      points[points.length - 2] ?? last,
      last,
      last.lon,
      last.lat,
    );
  }
  let low = 0;
  let high = points.length - 1;
  while (high - low > 1) {
    const middle = (low + high) >> 1;
    if ((points[middle]?.tMs ?? 0) <= tMs) {
      low = middle;
    } else {
      high = middle;
    }
  }
  const before = points[low];
  const after = points[high];
  if (before === undefined || after === undefined) {
    return null;
  }
  const share = (tMs - before.tMs) / (after.tMs - before.tMs);
  return stepMotion(
    before,
    after,
    before.lon + (after.lon - before.lon) * share,
    before.lat + (after.lat - before.lat) * share,
  );
}

// Speed and course of the last step of a track, or null when it has fewer than
// two points.
export function lastStep(points: readonly PlayPoint[]): Motion | null {
  const last = points[points.length - 1];
  return last === undefined ? null : motionAt(points, last.tMs);
}

export interface LegStats {
  distanceNm: number | null;
  hours: number;
  averageKn: number | null;
}

export function legStats(feature: TrackFeature): LegStats {
  const hours = Math.max(
    0,
    (Date.parse(feature.properties.endedAt) -
      Date.parse(feature.properties.startedAt)) /
      HOUR_MS,
  );
  const metres = feature.properties.distanceM;
  const distanceNm = metres === undefined ? null : metres / NAUTICAL_MILE_M;
  return {
    distanceNm,
    hours,
    averageKn: distanceNm !== null && hours > 0 ? distanceNm / hours : null,
  };
}

export function formatDuration(hours: number): string {
  return hours >= 48
    ? `${(hours / 24).toFixed(1)} days`
    : `${hours.toFixed(1)} h`;
}

export function formatNm(nm: number | null): string {
  return nm === null ? '–' : `${nm.toFixed(0)} nm`;
}

export function formatKnots(knots: number | null): string {
  return knots === null ? '–' : `${knots.toFixed(1)} kn`;
}

export function formatDegrees(degrees: number | null): string {
  return degrees === null ? '–' : `${(Math.round(degrees) % 360).toString()}°`;
}

// "26°05.123′N 80°06.456′W": degrees and decimal minutes, as a chart plotter
// shows them.
export function formatPosition(lat: number, lon: number): string {
  const part = (value: number, positive: string, negative: string): string => {
    const abs = Math.abs(value);
    const degrees = Math.floor(abs);
    return `${degrees.toString()}°${((abs - degrees) * 60).toFixed(3).padStart(6, '0')}′${value >= 0 ? positive : negative}`;
  };
  return `${part(lat, 'N', 'S')} ${part(lon, 'E', 'W')}`;
}

// "5 minutes ago", never finer than a minute: a last known GPS fix is not a
// live one.
export function formatAge(ageMs: number): string {
  const minutes = Math.max(0, Math.floor(ageMs / 60_000));
  if (minutes < 1) {
    return 'under a minute ago';
  }
  if (minutes < 60) {
    return `${minutes.toString()} minute${minutes === 1 ? '' : 's'} ago`;
  }
  const hours = Math.floor(minutes / 60);
  if (hours < 48) {
    return `${hours.toString()} hour${hours === 1 ? '' : 's'} ago`;
  }
  return `${Math.floor(hours / 24).toString()} days ago`;
}

// The boat's own clock, always naming the zone: "8 Dec 2026, 14:20 EST".
export function boatTime(tMs: number, timeZone: string): string {
  return formatLegTime(new Date(tMs).toISOString(), timeZone);
}

// "8 Dec": the day in the boat's zone, for a passage row.
export function boatDay(iso: string, timeZone: string): string {
  const instant = new Date(iso);
  if (Number.isNaN(instant.getTime())) {
    return '';
  }
  return new Intl.DateTimeFormat('en-GB', {
    timeZone: isTimeZone(timeZone) ? timeZone : 'UTC',
    day: 'numeric',
    month: 'short',
  }).format(instant);
}

export const PLAY_SPEEDS = [1, 10, 100, 1000] as const;
export type PlaySpeed = (typeof PLAY_SPEEDS)[number];
