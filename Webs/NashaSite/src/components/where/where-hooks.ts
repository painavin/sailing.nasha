// Small hooks the Where we are view needs: the theme, the screen size class, and a coarse clock.
import { useEffect, useState, useSyncExternalStore } from 'react';
import { currentTheme, watchTheme } from '../map/theme-watch';
import type { MapTheme } from '../map/types';

const NARROW_QUERY = '(max-width: 1023px)';
// The age on the Live card is only ever a rough "minutes ago"; once a minute is enough.
const NOW_TICK_MS = 30_000;

function subscribeNarrow(onChange: () => void): () => void {
  const list = window.matchMedia(NARROW_QUERY);
  list.addEventListener('change', onChange);
  return () => {
    list.removeEventListener('change', onChange);
  };
}

export function useNarrow(): boolean {
  return useSyncExternalStore(
    subscribeNarrow,
    () => window.matchMedia(NARROW_QUERY).matches,
    () => false,
  );
}

// A timeout chain rather than a repeating timer, which would keep the page out of the back/forward cache.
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

export function useTheme(): MapTheme {
  return useSyncExternalStore(
    watchTheme,
    () =>
      currentTheme(
        document.documentElement,
        window.matchMedia('(prefers-color-scheme: dark)').matches,
      ),
    () => 'light',
  );
}
