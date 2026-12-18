// What is visible at GPS fix K: a pure function of the trace's events whose
// GPS fix index is at most K, so scrubbing back takes the built data away
// again. Nothing here looks at the stored (final) segments.
import { segmentKey } from './saved';
import { paintAt, type IndexedEvent, type Paint, type Trace } from './trace';
import type { Segment, SegmentKind, StayAttemptEvent } from './types';

export interface AttemptView {
  event: StayAttemptEvent;
  // False while the candidate is still growing (the playhead has not reached
  // its last GPS fix): no diameter, duration or verdict yet.
  complete: boolean;
}

export interface Visible {
  playhead: number;
  // Events up to the playhead, in the trace's order.
  events: IndexedEvent[];
  paint: Paint;
  // Segments the replay has closed by the playhead (their `segment` event has
  // fired).
  segments: Segment[];
  // When each closed segment was decided, by `kind:firstIdx`, for the rows that
  // say so.
  segmentDecidedAt: ReadonlyMap<string, number>;
  // The candidate being tested at the playhead.
  testing: AttemptView | undefined;
  // The latest candidate decided at or before the playhead.
  decided: StayAttemptEvent | undefined;
  droppedLegs: number;
  checkpoints: number;
}

export function visibleAt(trace: Trace, segments: readonly Segment[], playhead: number): Visible {
  const events = trace.events.filter((item) => item.idx <= playhead);
  let testing: AttemptView | undefined;
  let decided: StayAttemptEvent | undefined;
  for (const attempt of trace.attempts) {
    // A candidate is shown once it has more than its anchor, so the first
    // GPS fix shows nothing derived.
    const known = trace.attemptDecided.get(attempt) ?? attempt.lastIdx;
    // Growing until the end of the stopped run is known; the verdict (and the
    // Stay it makes) only then.
    if (attempt.anchorIdx < playhead && playhead < known && playhead <= attempt.lastIdx) {
      testing = { event: attempt, complete: false };
    }
    if (known <= playhead && (!decided || attempt.lastIdx >= decided.lastIdx)) {
      decided = attempt;
    }
  }
  return {
    playhead,
    events,
    paint: paintAt(trace, playhead),
    segments: segments.filter(
      (segment) => (trace.decided.get(segmentKey(segment)) ?? segment.lastIdx) <= playhead,
    ),
    segmentDecidedAt: trace.decided,
    testing,
    decided,
    droppedLegs: events.filter((item) => item.event.type === 'legDropped').length,
    checkpoints: events.filter((item) => item.event.type === 'checkpoint').length,
  };
}

// A stored segment's first and last GPS fix, found by time, for drawing it when
// asked for. A Stay's End can be the time of the GPS fix after it (not a
// member), so a Stay is also cut at its own GPS fix count.
export function storedRange(
  stored: { start: string; end: string; kind?: SegmentKind; gpsFixes?: number },
  times: readonly number[],
): { firstIdx: number; lastIdx: number } | null {
  const start = Date.parse(stored.start);
  const end = Date.parse(stored.end);
  const firstIdx = times.findIndex((time) => time >= start);
  let lastIdx = -1;
  for (let gpsFixIdx = times.length - 1; gpsFixIdx >= 0; gpsFixIdx--) {
    if ((times[gpsFixIdx] ?? Infinity) <= end) {
      lastIdx = gpsFixIdx;
      break;
    }
  }
  if (firstIdx < 0 || lastIdx < firstIdx) {
    return null;
  }
  const members =
    stored.kind === 'Stay' && stored.gpsFixes ? firstIdx + stored.gpsFixes - 1 : lastIdx;
  return { firstIdx, lastIdx: Math.min(lastIdx, members) };
}
