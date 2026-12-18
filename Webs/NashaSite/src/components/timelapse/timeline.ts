/*
 * Module Name
 *
 *      timeline.ts
 *
 * Abstract
 *
 *      The season's one clock: the Legs of a year played back to back with
 *      every Stay cut out.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The scrubber runs over the time spent sailing only ("sailing time", from 0);
// each Leg keeps its real GPS fix times, which the Live panel shows. Pure
// helpers, no I/O and no clock.
import {
  motionAt,
  pointsOf,
  type Motion,
  type PlayPoint,
} from '../where/playback';
import type { TrackFeature } from '../map/types';

export interface TimelineLeg {
  id: string;
  // Real start and end of the Leg, from its first and last GPS fix (UTC ms).
  startMs: number;
  endMs: number;
  // Where this Leg begins on the scrubber (sailing ms) and how long it lasts.
  offsetMs: number;
  durationMs: number;
  points: readonly PlayPoint[];
}

export interface Timeline {
  legs: readonly TimelineLeg[];
  totalMs: number;
}

export interface Located {
  legIdx: number;
  // The real time at this point of the scrubber (UTC ms).
  realMs: number;
  motion: Motion | null;
}

// A Leg with fewer than two timed points, or with no time passing, cannot be
// played and is left out.
export function buildTimeline(features: readonly TrackFeature[]): Timeline {
  const legs: TimelineLeg[] = [];
  let offsetMs = 0;
  [...features]
    .sort(
      (a, b) =>
        Date.parse(a.properties.startedAt) - Date.parse(b.properties.startedAt),
    )
    .forEach((feature) => {
      const points = pointsOf(feature);
      const first = points[0];
      const last = points[points.length - 1];
      if (
        first === undefined ||
        last === undefined ||
        points.length < 2 ||
        last.tMs <= first.tMs
      ) {
        return;
      }
      const durationMs = last.tMs - first.tMs;
      legs.push({
        id: feature.id,
        startMs: first.tMs,
        endMs: last.tMs,
        offsetMs,
        durationMs,
        points,
      });
      offsetMs += durationMs;
    });
  return { legs, totalMs: offsetMs };
}

// Where the scrubber's sailing time falls: the Leg, its real time and the
// boat's motion there. At a join the later Leg wins, so the playhead is already
// at the next Leg's start; before 0 and after the end it holds the first and
// last point.
export function locate(timeline: Timeline, sailingMs: number): Located | null {
  const first = timeline.legs[0];
  if (first === undefined) {
    return null;
  }
  const clamped = Math.min(Math.max(sailingMs, 0), timeline.totalMs);
  let low = 0;
  let high = timeline.legs.length - 1;
  while (low < high) {
    const middle = (low + high + 1) >> 1;
    if ((timeline.legs[middle]?.offsetMs ?? 0) <= clamped) {
      low = middle;
    } else {
      high = middle - 1;
    }
  }
  const leg = timeline.legs[low] ?? first;
  const realMs = Math.min(leg.startMs + (clamped - leg.offsetMs), leg.endMs);
  return { legIdx: low, realMs, motion: motionAt(leg.points, realMs) };
}

// The scrubber positions of the joins between Legs (not the start or the end),
// for the tick marks.
export function joinsOf(timeline: Timeline): number[] {
  return timeline.legs.slice(1).map((leg) => leg.offsetMs);
}

// The visitor's own zone from the browser (no explicit zone), for the public,
// who are never shown the boat's.
export function visitorTimeZone(): string {
  return new Intl.DateTimeFormat().resolvedOptions().timeZone;
}
