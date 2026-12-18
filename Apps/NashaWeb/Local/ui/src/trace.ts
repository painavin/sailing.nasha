// What the trace says about each GPS fix: events placed on the accepted
// GPS fixes, the labels painted up to the playhead (with the Unknown range and
// the backdate that relabels it), and the breakpoints. Pure; no browser.
import { computeDecisions } from './decide';
import type {
  BackdateEvent,
  CleanEvent,
  EventKind,
  LabelEvent,
  StayAttemptEvent,
  TraceEvent,
} from './types';

// A backdate is shown highlighted for this many GPS fixes after it arrives.
export const HIGHLIGHT_GPS_FIXES = 20;

export interface IndexedEvent {
  event: TraceEvent;
  // The accepted GPS fix the event belongs to.
  idx: number;
  // Position in the trace, so a list keeps its order.
  order: number;
}

export interface Trace {
  events: IndexedEvent[];
  gpsFixCount: number;
  labelAt: (LabelEvent | undefined)[];
  cleanAt: Map<number, CleanEvent[]>;
  backdates: BackdateEvent[];
  attempts: StayAttemptEvent[];
  // GPS fix indexes where the label differs from the one before.
  flips: Set<number>;
  // When each closed segment was decided (`kind:firstIdx` to a GPS fix index;
  // Infinity for the one still open) and each Stay candidate's verdict known.
  decided: Map<string, number>;
  attemptDecided: Map<StayAttemptEvent, number>;
}

// A rejected GPS fix has no accepted index: it sits on the last kept GPS fix
// before it.
export function indexEvents(events: readonly TraceEvent[]): IndexedEvent[] {
  let lastKept = 0;
  return events.map((event, order) => {
    let idx = 0;
    switch (event.type) {
      case 'clean':
        if (event.acceptedIdx !== null) {
          lastKept = event.acceptedIdx;
        }
        idx = event.acceptedIdx ?? lastKept;
        break;
      case 'label':
        idx = event.gpsFixIdx;
        break;
      case 'backdate':
        idx = event.confirmedAtIdx;
        break;
      case 'stopRun':
      case 'stayAttempt':
      case 'segment':
      case 'legDropped':
        idx = event.lastIdx;
        break;
      case 'checkpoint':
        idx = event.settledIdx;
        break;
    }
    return { event, idx, order };
  });
}

export function buildTrace(events: readonly TraceEvent[], gpsFixCount: number): Trace {
  const trace: Trace = {
    events: indexEvents(events),
    gpsFixCount,
    labelAt: Array.from<LabelEvent | undefined>({ length: gpsFixCount }),
    cleanAt: new Map(),
    backdates: [],
    attempts: [],
    flips: new Set(),
    decided: new Map(),
    attemptDecided: new Map(),
  };
  let previous: LabelEvent | undefined;
  for (const { event, idx } of trace.events) {
    switch (event.type) {
      case 'clean': {
        const list = trace.cleanAt.get(idx) ?? [];
        list.push(event);
        trace.cleanAt.set(idx, list);
        break;
      }
      case 'label':
        trace.labelAt[event.gpsFixIdx] = event;
        if (previous && previous.moving !== event.moving) {
          trace.flips.add(event.gpsFixIdx);
        }
        previous = event;
        break;
      case 'backdate':
        trace.backdates.push(event);
        break;
      case 'stayAttempt':
        trace.attempts.push(event);
        break;
      default:
        break;
    }
  }
  // What the splitter built appears when it could decide it, not at the last
  // GPS fix of the segment (decide.ts).
  const decisions = computeDecisions({
    events,
    labelAt: trace.labelAt,
    backdates: trace.backdates,
    attempts: trace.attempts,
  });
  trace.events = trace.events.map((item) => ({
    ...item,
    idx: decisions.eventIdx.get(item.order) ?? item.idx,
  }));
  trace.decided = decisions.segments;
  trace.attemptDecided = decisions.attempts;
  return trace;
}

export interface Paint {
  // moving[i] for every GPS fix from 0 to the playhead, after the backdates
  // that have arrived.
  moving: boolean[];
  // The GPS fixes still Unknown: stopped, with movement seen but not yet
  // lasting MovingMinutes. A stop in the middle of a Leg is not Unknown.
  unknown: { first: number; last: number } | null;
  // The range the latest backdate relabelled, while it is recent.
  highlight: { first: number; last: number; moving: boolean } | null;
}

export function paintAt(trace: Trace, playhead: number): Paint {
  const last = Math.min(playhead, trace.gpsFixCount - 1);
  const moving: boolean[] = [];
  for (let gpsFixIdx = 0; gpsFixIdx <= last; gpsFixIdx++) {
    const step = trace.labelAt[gpsFixIdx];
    moving.push(step?.moving ?? false);
    // The gap's verdict (its average speed against the threshold) is for the
    // GPS fix before it; this one has its own label.
    if (step?.isGap && gpsFixIdx > 0) {
      moving[gpsFixIdx - 1] = (step.gapSpeedMps ?? 0) > step.thresholdMps;
    }
  }
  let latest: BackdateEvent | null = null;
  for (const backdate of trace.backdates) {
    if (backdate.confirmedAtIdx > last) {
      break;
    }
    for (let gpsFixIdx = backdate.firstIdx; gpsFixIdx <= backdate.confirmedAtIdx; gpsFixIdx++) {
      moving[gpsFixIdx] = backdate.moving;
    }
    latest = backdate;
  }
  const now = trace.labelAt[last];
  return {
    moving,
    unknown:
      now && now.candidateFirstIdx >= 0 && !now.moving
        ? { first: now.candidateFirstIdx, last }
        : null,
    highlight:
      latest && last - latest.confirmedAtIdx < HIGHLIGHT_GPS_FIXES
        ? { first: latest.firstIdx, last: latest.confirmedAtIdx, moving: latest.moving }
        : null,
  };
}

export interface FixState {
  clean: CleanEvent[];
  label: LabelEvent | undefined;
  flipped: boolean;
  lastBackdate: BackdateEvent | undefined;
}

export function stateAt(trace: Trace, playhead: number): FixState {
  let lastBackdate: BackdateEvent | undefined;
  for (const backdate of trace.backdates) {
    if (backdate.confirmedAtIdx > playhead) {
      break;
    }
    lastBackdate = backdate;
  }
  return {
    clean: trace.cleanAt.get(playhead) ?? [],
    label: trace.labelAt[playhead],
    flipped: trace.flips.has(playhead),
    lastBackdate,
  };
}

// The candidate that covers the GPS fix (the latest anchor if several), else
// the last one that ended before it.
export function attemptAt(trace: Trace, playhead: number): StayAttemptEvent | undefined {
  let covering: StayAttemptEvent | undefined;
  let before: StayAttemptEvent | undefined;
  for (const attempt of trace.attempts) {
    if (attempt.anchorIdx <= playhead && playhead <= attempt.lastIdx) {
      covering = attempt;
    } else if (attempt.lastIdx < playhead && (!before || attempt.lastIdx >= before.lastIdx)) {
      before = attempt;
    }
  }
  return covering ?? before;
}

export const BREAKPOINTS = [
  { id: 'flip', label: 'a label flip' },
  { id: 'gap', label: 'a gap' },
  { id: 'backdate', label: 'a backdate' },
  { id: 'stayConfirmed', label: 'a Stay confirmed' },
  { id: 'stayRejected', label: 'a Stay candidate rejected' },
  { id: 'legDropped', label: 'a Leg dropped' },
  { id: 'checkpoint', label: 'the checkpoint' },
] as const;

export type BreakpointId = (typeof BREAKPOINTS)[number]['id'];

function matches(id: BreakpointId, item: IndexedEvent, trace: Trace): boolean {
  const { event } = item;
  switch (id) {
    case 'flip':
      return event.type === 'label' && trace.flips.has(event.gpsFixIdx);
    case 'gap':
      return event.type === 'label' && event.isGap;
    case 'backdate':
      return event.type === 'backdate';
    case 'stayConfirmed':
      return event.type === 'stayAttempt' && event.verdict === 'Stay';
    case 'stayRejected':
      return event.type === 'stayAttempt' && event.verdict !== 'Stay';
    case 'legDropped':
      return event.type === 'legDropped';
    case 'checkpoint':
      return event.type === 'checkpoint';
  }
}

// Sorted GPS fix indexes where an enabled breakpoint fires.
export function breakIndexes(trace: Trace, enabled: ReadonlySet<BreakpointId>): number[] {
  if (enabled.size === 0) {
    return [];
  }
  const hits = new Set<number>();
  for (const item of trace.events) {
    if (!Number.isFinite(item.idx)) {
      continue;
    }
    for (const id of enabled) {
      if (matches(id, item, trace)) {
        hits.add(item.idx);
      }
    }
  }
  return [...hits].sort((left, right) => left - right);
}

// The first breakpoint after `from` up to and including `to`, or null.
export function firstBreakBetween(
  sorted: readonly number[],
  from: number,
  to: number,
): number | null {
  for (const idx of sorted) {
    if (idx > from && idx <= to) {
      return idx;
    }
  }
  return null;
}

// The next event of a kind (any kind when null) after the playhead, or null.
export function nextEventIdx(
  trace: Trace,
  playhead: number,
  kind: EventKind | null,
): number | null {
  let best: number | null = null;
  for (const { event, idx } of trace.events) {
    if (
      idx > playhead &&
      Number.isFinite(idx) &&
      (kind === null ? isNotable(event) : event.type === kind)
    ) {
      best = best === null ? idx : Math.min(best, idx);
    }
  }
  return best;
}

// "Any event" skips the two that happen at every GPS fix: a label step and a
// kept GPS fix.
export function isNotable(event: TraceEvent): boolean {
  return event.type === 'label' ? false : event.type !== 'clean' || event.verdict !== 'Kept';
}

// The timeline's kinds, with the busy ones off to begin with.
export const TIMELINE_KINDS: { kind: EventKind; label: string; initial: boolean }[] = [
  { kind: 'clean', label: 'cleaner (rejected)', initial: true },
  { kind: 'label', label: 'label step', initial: false },
  { kind: 'backdate', label: 'backdate', initial: true },
  { kind: 'stopRun', label: 'stopped run', initial: true },
  { kind: 'stayAttempt', label: 'Stay candidate', initial: true },
  { kind: 'segment', label: 'segment', initial: true },
  { kind: 'legDropped', label: 'Leg dropped', initial: true },
  { kind: 'checkpoint', label: 'checkpoint', initial: true },
];

export function filterEvents(
  events: readonly IndexedEvent[],
  kinds: ReadonlySet<EventKind>,
  keptToo: boolean,
): IndexedEvent[] {
  return events.filter(
    ({ event }) =>
      kinds.has(event.type) && (event.type !== 'clean' || keptToo || event.verdict !== 'Kept'),
  );
}

// Unknown at this GPS fix: movement has been seen but has not yet lasted
// MovingMinutes, so the live run has not decided Leg.
export function unknownAt(
  trace: Trace,
  playhead: number,
): { seconds: number; spanSeconds: number } | null {
  const step = trace.labelAt[playhead];
  return step && step.candidateFirstIdx >= 0 && !step.moving
    ? { seconds: step.candidateSeconds, spanSeconds: step.movingSpanSeconds }
    : null;
}

// Newest first: by GPS fix index, as a number (57 comes before 6 only if it is
// greater), then by the order the splitter emitted them.
export function newestFirst(events: readonly IndexedEvent[]): IndexedEvent[] {
  return [...events].sort((left, right) => right.idx - left.idx || right.order - left.order);
}
