// Small browser hooks for the season timelapse island: the page's colour theme and whether the screen is narrow (the
// Live panel then sits as a strip). The same two the where-we-are islands carry inline.
import { useSyncExternalStore } from 'react';
import { currentTheme, watchTheme } from '../map/theme-watch';
import type { MapTheme } from '../map/types';

const NARROW_QUERY = '(max-width: 1023px)';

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
