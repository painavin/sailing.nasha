// Segments overlap by one GPS fix at a Leg and Stay boundary, and a Stay can
// end later than its last GPS fix. Pure.
import { formatSeconds, gpsFixIdx } from './format';
import type { GpsFix, Segment, StayAttemptEvent } from './types';

type Range = Pick<Segment, 'kind' | 'firstIdx' | 'lastIdx'>;

export interface Coverage {
  segments: number;
  // The GPS fixes of each segment added up: a shared GPS fix is in two rows and
  // counted in both.
  rowTotal: number;
  // Every GPS fix once, wherever it is saved or shared.
  distinct: number;
  legs: number;
  stays: number;
  // GPS fixes that are in a Leg and in a Stay.
  shared: number;
}

// Counts by index range, so a boundary GPS fix in two segments is counted once
// in the total.
export function coverage(segments: readonly Range[]): Coverage {
  const legs = new Set<number>();
  const stays = new Set<number>();
  let rowTotal = 0;
  let count = 0;
  for (const segment of segments) {
    if (segment.firstIdx < 0 || segment.lastIdx < segment.firstIdx) {
      continue;
    }
    count++;
    rowTotal += segment.lastIdx - segment.firstIdx + 1;
    const into = segment.kind === 'Leg' ? legs : stays;
    for (let gpsFixIdx = segment.firstIdx; gpsFixIdx <= segment.lastIdx; gpsFixIdx++) {
      into.add(gpsFixIdx);
    }
  }
  let shared = 0;
  for (const gpsFixIdx of legs) {
    if (stays.has(gpsFixIdx)) {
      shared++;
    }
  }
  return {
    segments: count,
    rowTotal,
    distinct: legs.size + stays.size - shared,
    legs: legs.size,
    stays: stays.size,
    shared,
  };
}

// The GPS fix indexes where one segment ends and another starts: a real shared
// GPS fix, in both. An extended Stay end has a different index.
export function sharedIdxs(segments: readonly Range[]): Set<number> {
  const starts = new Set<number>();
  const shared = new Set<number>();
  for (const segment of segments) {
    starts.add(segment.firstIdx);
  }
  for (const segment of segments) {
    if (segment.lastIdx > segment.firstIdx && starts.has(segment.lastIdx)) {
      shared.add(segment.lastIdx);
    }
  }
  return shared;
}

export interface Extension {
  // How much later the end is than the time of the last member GPS fix.
  seconds: number;
  // The GPS fix the end time belongs to (it starts the next Leg and is not a
  // member), when it can be found.
  departureIdx: number | null;
}

// An extended end is the sat-still gap's: the Stay's End is the time of the
// GPS fix after the gap, not of its own last GPS fix.
export function endExtension(
  segment: Pick<Segment, 'kind' | 'end' | 'lastIdx'>,
  gpsFixes: readonly GpsFix[],
): Extension | null {
  const last = gpsFixes[segment.lastIdx];
  if (segment.kind !== 'Stay' || !last) {
    return null;
  }
  const end = Date.parse(segment.end);
  const seconds = (end - Date.parse(last.time)) / 1000;
  if (!(seconds > 0)) {
    return null;
  }
  const next = gpsFixes[segment.lastIdx + 1];
  return {
    seconds,
    departureIdx: next && Date.parse(next.time) === end ? segment.lastIdx + 1 : null,
  };
}

// The same for a Stay candidate: its duration is longer than from its anchor to
// its last GPS fix.
export function attemptExtension(
  attempt: Pick<StayAttemptEvent, 'anchorIdx' | 'lastIdx' | 'durationSeconds'>,
  gpsFixes: readonly GpsFix[],
): Extension | null {
  const anchor = gpsFixes[attempt.anchorIdx];
  const last = gpsFixes[attempt.lastIdx];
  if (!anchor || !last) {
    return null;
  }
  const seconds =
    attempt.durationSeconds - (Date.parse(last.time) - Date.parse(anchor.time)) / 1000;
  return seconds > 1
    ? { seconds, departureIdx: gpsFixes[attempt.lastIdx + 1] ? attempt.lastIdx + 1 : null }
    : null;
}

export function extensionText(extension: Extension): string {
  const where =
    extension.departureIdx === null
      ? 'a later time than its last GPS fix'
      : `departure ${gpsFixIdx(extension.departureIdx)}, which starts the next Leg and is not a member`;
  return `ends at ${where} (${formatSeconds(extension.seconds)} after its last GPS fix)`;
}
