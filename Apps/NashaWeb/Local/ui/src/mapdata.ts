// GeoJSON for the map layers, from the window's GPS fixes, the paint at the
// playhead and the segments. Pure.
import { circleRing } from '@site/components/map/geo';
import { sharedIdxs } from './overlap';
import type { Paint } from './trace';
import type { AttemptView } from './visible';
import type { GpsFix, Segment } from './types';

export interface Line {
  type: 'Feature';
  geometry: { type: 'LineString'; coordinates: [number, number][] };
  properties: Record<string, string | number | boolean>;
}

export interface Shape {
  type: 'Feature';
  geometry:
    | { type: 'Point'; coordinates: [number, number] }
    | { type: 'Polygon'; coordinates: [number, number][][] };
  properties: Record<string, string | number | boolean>;
}

export interface Collection<T> {
  type: 'FeatureCollection';
  features: T[];
}

export const collection = <T>(features: T[]): Collection<T> => ({
  type: 'FeatureCollection',
  features,
});

const point = (gpsFix: GpsFix): [number, number] => [gpsFix.longitude, gpsFix.latitude];

function lineOf(
  gpsFixes: readonly GpsFix[],
  first: number,
  last: number,
  properties: Line['properties'],
): Line {
  return {
    type: 'Feature',
    geometry: { type: 'LineString', coordinates: gpsFixes.slice(first, last + 1).map(point) },
    properties,
  };
}

export const STATE = { moving: 'moving', stopped: 'stopped' } as const;

// The trail up to the playhead as runs of one label, each run reaching the
// first GPS fix of the next so the line has no gaps.
export function trailLines(gpsFixes: readonly GpsFix[], paint: Paint): Line[] {
  const lines: Line[] = [];
  let runStart = 0;
  for (let gpsFixIdx = 1; gpsFixIdx <= paint.moving.length; gpsFixIdx++) {
    if (gpsFixIdx === paint.moving.length || paint.moving[gpsFixIdx] !== paint.moving[runStart]) {
      const end = Math.min(gpsFixIdx, paint.moving.length - 1);
      if (end > runStart) {
        lines.push(
          lineOf(gpsFixes, runStart, end, {
            state: paint.moving[runStart] ? STATE.moving : STATE.stopped,
          }),
        );
      }
      runStart = gpsFixIdx;
    }
  }
  return lines;
}

export function rangeLine(
  gpsFixes: readonly GpsFix[],
  range: { first: number; last: number } | null,
): Line[] {
  return range && range.last > range.first ? [lineOf(gpsFixes, range.first, range.last, {})] : [];
}

// Closed segments (and the part of the open one reached so far) as lines, with
// a marker at each end.
export function segmentShapes(
  gpsFixes: readonly GpsFix[],
  segments: readonly (Pick<Segment, 'kind' | 'firstIdx' | 'lastIdx'> &
    Partial<Pick<Segment, 'centre'>>)[],
  playhead: number,
  checkpointIdxs: readonly number[] = [],
): { lines: Line[]; ends: Shape[] } {
  const lines: Line[] = [];
  const ends: Shape[] = [];
  // A GPS fix that ends one segment and starts the next gets two markers on the
  // same spot: the start one is drawn larger and first, so both show.
  const shared = sharedIdxs(segments);
  for (const segment of segments) {
    if (segment.firstIdx < 0 || segment.firstIdx > playhead) {
      continue;
    }
    const last = segment.lastIdx < 0 ? playhead : Math.min(segment.lastIdx, playhead);
    const first = gpsFixes[segment.firstIdx];
    const end = gpsFixes[last];
    if (!first || !end) {
      continue;
    }
    lines.push(lineOf(gpsFixes, segment.firstIdx, last, { kind: segment.kind }));
    ends.push({
      type: 'Feature',
      geometry: { type: 'Point', coordinates: point(first) },
      properties: { kind: segment.kind, end: 'start', shared: shared.has(segment.firstIdx) },
    });
    if (segment.kind === 'Stay' && segment.centre) {
      ends.push({
        type: 'Feature',
        geometry: {
          type: 'Point',
          coordinates: [segment.centre.longitude, segment.centre.latitude],
        },
        properties: { kind: segment.kind, end: 'centre' },
      });
    }
    if (last === segment.lastIdx) {
      ends.push({
        type: 'Feature',
        geometry: { type: 'Point', coordinates: point(end) },
        properties: { kind: segment.kind, end: 'end', shared: shared.has(segment.lastIdx) },
      });
    }
  }
  // The checkpoint of an open Leg is a saved GPS fix too, shown as soon as the
  // splitter takes it.
  for (const idx of checkpointIdxs) {
    const gpsFix = gpsFixes[idx];
    if (gpsFix) {
      ends.push({
        type: 'Feature',
        geometry: { type: 'Point', coordinates: point(gpsFix) },
        properties: { kind: 'Leg', end: 'checkpoint' },
      });
    }
  }
  return { lines, ends };
}

// The Stay candidate's anchor and its diameter circle (every GPS fix of a
// candidate is within the Stay diameter of the anchor).
export function anchorShapes(
  gpsFixes: readonly GpsFix[],
  attempt: AttemptView | undefined,
): Shape[] {
  const anchor = attempt ? gpsFixes[attempt.event.anchorIdx] : undefined;
  if (!attempt || !anchor) {
    return [];
  }
  return [
    {
      type: 'Feature',
      geometry: { type: 'Point', coordinates: point(anchor) },
      properties: { part: 'anchor' },
    },
    {
      type: 'Feature',
      geometry: {
        type: 'Polygon',
        coordinates: [circleRing(anchor.longitude, anchor.latitude, attempt.event.stayDiameterM)],
      },
      properties: {
        part: 'diameter',
        verdict: attempt.complete ? attempt.event.verdict : 'testing',
      },
    },
  ];
}

export function currentPoint(gpsFixes: readonly GpsFix[], playhead: number): Shape[] {
  const gpsFix = gpsFixes[playhead];
  return gpsFix
    ? [{ type: 'Feature', geometry: { type: 'Point', coordinates: point(gpsFix) }, properties: {} }]
    : [];
}

// The raw GPS fixes of the window, shown from the start as plain neutral dots
// and a thin line.
export function rawShapes(gpsFixes: readonly GpsFix[]): { line: Line[]; dots: Shape[] } {
  return {
    line: gpsFixes.length > 1 ? [lineOf(gpsFixes, 0, gpsFixes.length - 1, {})] : [],
    dots: gpsFixes.map((gpsFix) => ({
      type: 'Feature',
      geometry: { type: 'Point', coordinates: point(gpsFix) },
      properties: {},
    })),
  };
}
