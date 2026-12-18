// The playback clock: how far the playhead moves in an interval, in GPS fixes
// per second or in the GPS fixes' own time.
export const RATES = [1, 2, 5, 10, 50, 200] as const;
export const REAL_TIME_FACTORS = [1, 10, 60, 600] as const;

export type Speed = { mode: 'rate'; perSecond: number } | { mode: 'realtime'; factor: number };

export interface Clock {
  index: number;
  // Rate: the fraction of a GPS fix owed. Real time: milliseconds of recorded
  // time since times[index].
  carry: number;
}

// Moves the clock on by dtMs of wall time. times are the GPS fixes' times in
// ms. It never passes the last GPS fix.
export function advance(clock: Clock, dtMs: number, speed: Speed, times: readonly number[]): Clock {
  const last = times.length - 1;
  if (last < 0 || dtMs <= 0) {
    return clock;
  }
  let { index, carry } = clock;
  if (speed.mode === 'rate') {
    carry += (dtMs * speed.perSecond) / 1000;
    const whole = Math.floor(carry);
    index = Math.min(last, index + whole);
    carry -= whole;
  } else {
    carry += dtMs * speed.factor;
    while (index < last) {
      const gap = (times[index + 1] ?? 0) - (times[index] ?? 0);
      if (gap > carry) {
        break;
      }
      carry -= gap;
      index++;
    }
  }
  return { index, carry: index >= last ? 0 : carry };
}

// Reduced motion: the page never starts playing by itself and the map jumps
// rather than glides.
export function prefersReducedMotion(): boolean {
  return window.matchMedia('(prefers-reduced-motion: reduce)').matches;
}
