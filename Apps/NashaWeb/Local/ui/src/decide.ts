// When the splitter could actually decide what it built. The final run closes a
// segment at its last GPS fix, but it only knew the segment had ended later: a
// Stay ends at its last stopped GPS fix, and the movement that proves it is
// confirmed some minutes after. Everything about a closed segment appears at
// its "decided at" GPS fix index, worked out from the trace's own events. Pure.
import type {
  BackdateEvent,
  LabelEvent,
  LegDroppedEvent,
  SegmentEvent,
  StayAttemptEvent,
  TraceEvent,
} from './types';

export const NEVER = Number.POSITIVE_INFINITY;

export type PieceKind = 'Leg' | 'Stay' | 'Dropped';

export interface Piece {
  kind: PieceKind;
  firstIdx: number;
  lastIdx: number;
}

export interface Decisions {
  // The decided-at index of each closed segment, by `kind:firstIdx`; NEVER for
  // the last one, which stays open.
  segments: Map<string, number>;
  // For each event that is about a segment or a stopped run (by its position in
  // the trace): the index at which it is known.
  eventIdx: Map<number, number>;
  attempts: Map<StayAttemptEvent, number>;
}

interface Input {
  events: readonly TraceEvent[];
  labelAt: readonly (LabelEvent | undefined)[];
  backdates: readonly BackdateEvent[];
  attempts: readonly StayAttemptEvent[];
}

const localDate = (ms: number, zone: string): string => {
  try {
    return new Intl.DateTimeFormat('en-CA', { timeZone: zone }).format(new Date(ms));
  } catch {
    return new Date(ms).toISOString().slice(0, 10);
  }
};

function atLocalMidnight(ms: number, zone: string): boolean {
  try {
    const parts = new Intl.DateTimeFormat('en-GB', {
      timeZone: zone,
      hourCycle: 'h23',
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
    }).format(new Date(ms));
    return parts === '00:00:00';
  } catch {
    return false;
  }
}

export function computeDecisions({ events, labelAt, backdates, attempts }: Input): Decisions {
  const segmentEvents = events.filter((event): event is SegmentEvent => event.type === 'segment');
  const droppedEvents = events.filter(
    (event): event is LegDroppedEvent => event.type === 'legDropped',
  );
  const pieces: Piece[] = [
    ...segmentEvents.map((event) => ({
      kind: event.kind,
      firstIdx: event.firstIdx,
      lastIdx: event.lastIdx,
    })),
    ...droppedEvents.map((event) => ({
      kind: 'Dropped' as const,
      firstIdx: event.firstIdx,
      lastIdx: event.lastIdx,
    })),
  ].sort((left, right) => left.firstIdx - right.firstIdx || left.lastIdx - right.lastIdx);

  const timeOf = (idx: number): number => Date.parse(labelAt[idx]?.time ?? '');
  const movingConfirm = (idx: number): number | undefined =>
    backdates.find((item) => item.moving && item.firstIdx <= idx && idx <= item.confirmedAtIdx)
      ?.confirmedAtIdx;
  const stoppingConfirm = (idx: number): number | undefined =>
    backdates.find((item) => !item.moving && item.firstIdx <= idx && idx <= item.confirmedAtIdx)
      ?.confirmedAtIdx;
  // A gap whose average speed says "underway": the GPS fix before it is moving,
  // so the stopped run ended just before that, known when the gap is seen.
  const movingGapSeenAt = (idx: number): number | undefined =>
    labelAt.find(
      (step) =>
        step?.isGap &&
        step.gapSpeedMps !== null &&
        step.gapSpeedMps > step.thresholdMps &&
        step.gpsFixIdx - 1 === idx,
    )?.gpsFixIdx;
  const diameterBreak = (lastIdx: number): number | undefined =>
    attempts.find(
      (attempt) =>
        attempt.verdict === 'Stay' && attempt.lastIdx === lastIdx && attempt.brokenByIdx !== null,
    )?.brokenByIdx ?? undefined;

  // When the stopped run that ends at lastIdx is known to have ended: the
  // movement after it is confirmed, the gap is seen, or the diameter breaks.
  const runEndKnown = (lastIdx: number): number =>
    movingConfirm(lastIdx + 1) ??
    movingGapSeenAt(lastIdx + 1) ??
    diameterBreak(lastIdx) ??
    lastIdx + 1;

  // When a stopped run starting at firstIdx is known to be a Stay: the stop is
  // confirmed, it has lasted the Stay minimum and it has spanned a local
  // midnight.
  const stayKnown = (stay: Piece): number => {
    const attempt = attempts.find(
      (item) => item.verdict === 'Stay' && item.anchorIdx === stay.firstIdx,
    );
    let known = Math.max(stoppingConfirm(stay.firstIdx) ?? 0, stay.firstIdx);
    if (attempt?.zoneId) {
      const anchorTime = timeOf(attempt.anchorIdx);
      const anchorDay = localDate(anchorTime, attempt.zoneId);
      const spansAtAnchor = atLocalMidnight(anchorTime, attempt.zoneId);
      for (let idx = attempt.anchorIdx; idx <= attempt.lastIdx; idx++) {
        const time = timeOf(idx);
        const longEnough = (time - anchorTime) / 1000 >= attempt.stayMinSeconds;
        const crossed = spansAtAnchor || localDate(time, attempt.zoneId) !== anchorDay;
        if (longEnough && crossed) {
          known = Math.max(known, idx);
          return known;
        }
      }
      return Math.max(known, attempt.lastIdx);
    }
    return Math.max(known, stay.lastIdx);
  };

  const segments = new Map<string, number>();
  const pieceDecided = new Map<Piece, number>();
  pieces.forEach((piece, pieceIdx) => {
    const next = pieces[pieceIdx + 1];
    let decided = NEVER;
    if (next) {
      decided =
        piece.kind === 'Stay'
          ? runEndKnown(piece.lastIdx)
          : next.kind === 'Stay'
            ? stayKnown(next)
            : piece.lastIdx + 1;
      decided = Math.max(decided, piece.lastIdx);
    }
    pieceDecided.set(piece, decided);
    if (piece.kind !== 'Dropped') {
      segments.set(`${piece.kind}:${String(piece.firstIdx)}`, decided);
    }
  });
  const decidedFor = (kind: PieceKind, firstIdx: number, lastIdx: number): number =>
    pieceDecided.get(
      pieces.find(
        (piece) => piece.kind === kind && piece.firstIdx === firstIdx && piece.lastIdx === lastIdx,
      ) ?? { kind, firstIdx, lastIdx },
    ) ?? lastIdx;

  const eventIdx = new Map<number, number>();
  const attemptsDecided = new Map<StayAttemptEvent, number>();
  events.forEach((event, order) => {
    if (event.type === 'segment') {
      eventIdx.set(order, decidedFor(event.kind, event.firstIdx, event.lastIdx));
    } else if (event.type === 'legDropped') {
      eventIdx.set(order, decidedFor('Dropped', event.firstIdx, event.lastIdx));
    } else if (event.type === 'stopRun') {
      eventIdx.set(order, runEndKnown(event.lastIdx));
    } else if (event.type === 'stayAttempt') {
      const known = event.brokenByIdx ?? runEndKnown(event.lastIdx);
      eventIdx.set(order, Math.max(known, event.lastIdx));
      attemptsDecided.set(event, Math.max(known, event.lastIdx));
    }
  });
  return { segments, eventIdx, attempts: attemptsDecided };
}
