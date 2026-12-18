/*
 * Module Name
 *
 *      where-hooks.ts
 *
 * Abstract
 *
 *      The coarse clock the Where we are view needs.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useState } from 'react';

// The age on the Live card is only ever a rough "minutes ago"; once a minute is
// enough.
const NOW_TICK_MS = 30_000;

// A timeout chain rather than a repeating timer, which would keep the page out
// of the back/forward cache.
export function useNow(): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    let timer = 0;
    const tick = () => {
      setNow(Date.now());
      timer = window.setTimeout(tick, NOW_TICK_MS);
    };
    timer = window.setTimeout(tick, NOW_TICK_MS);
    return () => {
      window.clearTimeout(timer);
    };
  }, []);
  return now;
}
