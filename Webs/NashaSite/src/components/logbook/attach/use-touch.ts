/*
 * Module Name
 *
 *      use-touch.ts
 *
 * Abstract
 *
 *      Whether the main pointer is a finger: only then does a camera input open
 *      the camera (a desktop would open a file chooser).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useSyncExternalStore } from 'react';

const TOUCH_QUERY = '(pointer: coarse)';

export function isTouchDevice(
  source: Pick<Window, 'matchMedia'> = window,
): boolean {
  return source.matchMedia(TOUCH_QUERY).matches;
}

function subscribe(onChange: () => void): () => void {
  const list = window.matchMedia(TOUCH_QUERY);
  list.addEventListener('change', onChange);
  return () => {
    list.removeEventListener('change', onChange);
  };
}

// False on the server and during hydration, so the static HTML matches; the
// real answer follows.
export function useTouchDevice(): boolean {
  return useSyncExternalStore(
    subscribe,
    () => isTouchDevice(),
    () => false,
  );
}
