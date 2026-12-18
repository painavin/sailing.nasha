/*
 * Module Name
 *
 *      use-environment.ts
 *
 * Abstract
 *
 *      Shared browser hooks for the map islands: the page's colour theme, and
 *      whether the screen is narrow.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useSyncExternalStore } from 'react';
import { currentTheme, watchTheme } from './theme-watch';
import type { MapTheme } from './types';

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
