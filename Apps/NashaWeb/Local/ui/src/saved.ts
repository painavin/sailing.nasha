// Which GPS fixes the splitter actually saves for a segment. It does not keep
// the GPS fixes themselves (they stay in the position log): a segment stores
// its first and last position, its sums, and a Stay also its centre and radius.
// An open Leg also keeps a checkpoint at a settled GPS fix. Everything else is
// only counted. Pure.
import type { GpsFix, Segment } from './types';

export type SavedRole = 'first' | 'last' | 'checkpoint';

export interface Saved {
  idx: number;
  role: SavedRole;
}

// The words used everywhere for a saved position: by the segment kind and the
// role.
export type SavedLabel =
  'Leg Start' | 'Leg End' | 'Stay Start' | 'Stay End' | 'Stay Centre' | 'Checkpoint';

export const labelFor = (kind: 'Leg' | 'Stay', role: SavedRole | 'centre'): SavedLabel =>
  role === 'checkpoint'
    ? 'Checkpoint'
    : role === 'centre'
      ? 'Stay Centre'
      : `${kind} ${role === 'first' ? 'Start' : 'End'}`;

export const LABEL_TEXT: Record<SavedLabel, string> = {
  'Leg Start': 'the Leg’s first GPS fix: its start position is saved',
  'Leg End': 'the Leg’s last GPS fix: its end position is saved',
  'Stay Start': 'the Stay’s first GPS fix: its start position is saved',
  'Stay End': 'the Stay’s last GPS fix: its end position is saved',
  'Stay Centre':
    'the mean of all the Stay’s GPS fixes (not a GPS fix), saved with the radius to the farthest one',
  Checkpoint: 'the settled GPS fix an open Leg keeps, so a run can carry on from it',
};

// One identity for a segment however it is shown: its kind and first GPS fix.
// The open segment of the live run and the same segment once the final run
// closes it have the same key, so a row keeps its place and its expanded state
// across steps.
export const segmentKey = (segment: Pick<Segment, 'kind' | 'firstIdx'>): string =>
  `${segment.kind}:${String(segment.firstIdx)}`;

// The saved GPS fixes of one segment. A checkpoint is an open Leg's: it belongs
// to a Leg whose GPS fixes it falls among, never to the Stay that shares a
// boundary.
export function savedFor(segment: Segment, checkpointIdxs: readonly number[]): Saved[] {
  const saved: Saved[] = [];
  if (segment.firstIdx >= 0) {
    saved.push({ idx: segment.firstIdx, role: 'first' });
  }
  if (segment.lastIdx >= 0 && segment.lastIdx !== segment.firstIdx) {
    saved.push({ idx: segment.lastIdx, role: 'last' });
  }
  for (const idx of segment.kind === 'Leg' ? checkpointIdxs : []) {
    if (idx >= segment.firstIdx && (segment.lastIdx < 0 || idx <= segment.lastIdx)) {
      saved.push({ idx, role: 'checkpoint' });
    }
  }
  return saved.sort((left, right) => left.idx - right.idx);
}

// The labels for the raw table: every saved position of a GPS fix, so a GPS fix
// can be a Stay End and a Leg Start at once.
export function savedMarks(
  segments: readonly Segment[],
  checkpointIdxs: readonly number[],
): Map<number, SavedLabel[]> {
  const marks = new Map<number, SavedLabel[]>();
  const add = (idx: number, label: SavedLabel) => {
    marks.set(idx, [...(marks.get(idx) ?? []), label]);
  };
  for (const segment of segments) {
    for (const item of savedFor(segment, [])) {
      add(item.idx, labelFor(segment.kind, item.role));
    }
  }
  for (const idx of checkpointIdxs) {
    add(idx, 'Checkpoint');
  }
  return marks;
}

// "Show on map" never zooms out: it goes to 15 if the map is further out, and
// stays where it is when closer.
export const SHOW_ZOOM = 15;
export const showZoom = (current: number): number => Math.max(current, SHOW_ZOOM);

export interface MapFocus {
  longitude: number;
  latitude: number;
  // A new object each click, so showing the same place twice moves the map
  // again.
  at: number;
}

// The local time of a saved GPS fix, in the zone the splitter looked up for
// that end of the segment.
export function localTime(gpsFix: GpsFix | undefined, zone: string | null): string | null {
  if (!gpsFix || zone === null) {
    return null;
  }
  try {
    return new Intl.DateTimeFormat('en-GB', {
      timeZone: zone,
      dateStyle: 'short',
      timeStyle: 'medium',
    }).format(new Date(gpsFix.time));
  } catch {
    return null;
  }
}
