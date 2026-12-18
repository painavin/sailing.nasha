// The live state "Unknown": a view of the live run only, never a stored kind
// (stored kinds are Leg and Stay). Pure.
import type { Segment } from './types';

export type LiveKind = 'Unknown' | 'Leg' | 'Stay';

// What the live run's open segment really is, as a person should read it. It is
// Unknown at the start of the window and after the final run has closed a
// segment, until the live run has confirmed what comes next: an open Leg needs
// MovingMinutes of movement, and an open segment that is still the one the
// final run has already closed has not yet seen the close. undefined: still
// loading.
export function liveKindOf(
  open: Segment | null | undefined,
  closed: readonly Segment[],
  movingSpanSeconds: number,
): LiveKind | undefined {
  if (open === undefined) {
    return undefined;
  }
  if (open === null) {
    return 'Unknown';
  }
  const lastClosed = closed.at(-1);
  // A Leg that starts at the closed Stay's last GPS fix shares it, so on that
  // GPS fix only the same kind is the closed one.
  if (
    lastClosed &&
    (open.firstIdx < lastClosed.lastIdx ||
      (open.firstIdx === lastClosed.lastIdx && open.kind === lastClosed.kind))
  ) {
    return 'Unknown';
  }
  return open.kind === 'Leg' && open.movingSeconds < movingSpanSeconds ? 'Unknown' : open.kind;
}
