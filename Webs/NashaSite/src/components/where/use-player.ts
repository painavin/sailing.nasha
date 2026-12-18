/*
 * Module Name
 *
 *      use-player.ts
 *
 * Reference
 *
 *      docs/architecture/site/accessibility-and-performance.md section 1
 *
 * Abstract
 *
 *      Playback clock for one leg: a time that runs from the leg's start to its
 *      end at 1x, 10x, 100x or 1000x.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// With reduced motion the time steps once a second instead of every frame, so
// nothing glides (WCAG 2.3.3, accessibility-and-performance section 1).
import {
  useCallback,
  useEffect,
  useRef,
  useState,
  useSyncExternalStore,
} from 'react';
import type { PlaySpeed } from './playback';

const REDUCED_TICK_MS = 1000;
const DEFAULT_SPEED: PlaySpeed = 100;
const REDUCED_QUERY = '(prefers-reduced-motion: reduce)';

function subscribeReduced(onChange: () => void): () => void {
  const query = window.matchMedia(REDUCED_QUERY);
  query.addEventListener('change', onChange);
  return () => {
    query.removeEventListener('change', onChange);
  };
}

export function useReducedMotion(): boolean {
  return useSyncExternalStore(
    subscribeReduced,
    () => window.matchMedia(REDUCED_QUERY).matches,
    () => false,
  );
}

export function usePlayer(startMs: number, endMs: number) {
  const reduced = useReducedMotion();
  const [timeMs, setTime] = useState(startMs);
  const [playing, setPlaying] = useState(false);
  const [speed, setSpeed] = useState<PlaySpeed>(DEFAULT_SPEED);
  const timeRef = useRef(startMs);
  const [legKey, setLegKey] = useState(
    `${startMs.toString()}-${endMs.toString()}`,
  );

  const seek = setTime;
  // The frame loop reads the newest time here rather than closing over a stale
  // one.
  useEffect(() => {
    timeRef.current = timeMs;
  });

  // A different leg starts again from its beginning (state adjusted while
  // rendering, not in an effect).
  const key = `${startMs.toString()}-${endMs.toString()}`;
  if (key !== legKey) {
    setLegKey(key);
    setTime(startMs);
    setPlaying(false);
  }

  useEffect(() => {
    if (!playing) {
      return undefined;
    }
    let last = performance.now();
    let frame = 0;
    let timer = 0;
    const advance = () => {
      const now = performance.now();
      const next = Math.min(timeRef.current + (now - last) * speed, endMs);
      last = now;
      seek(next);
      if (next >= endMs) {
        setPlaying(false);
      } else if (reduced) {
        timer = window.setTimeout(advance, REDUCED_TICK_MS);
      } else {
        frame = requestAnimationFrame(advance);
      }
    };
    if (reduced) {
      timer = window.setTimeout(advance, REDUCED_TICK_MS);
    } else {
      frame = requestAnimationFrame(advance);
    }
    return () => {
      cancelAnimationFrame(frame);
      window.clearTimeout(timer);
    };
  }, [playing, speed, reduced, endMs, seek]);

  const clamped = Math.min(Math.max(timeMs, startMs), endMs);
  const toggle = useCallback(() => {
    if (!playing && clamped >= endMs) {
      seek(startMs);
    }
    setPlaying((value) => !value);
  }, [playing, clamped, endMs, startMs, seek]);

  return { timeMs: clamped, playing, speed, setSpeed, setTimeMs: seek, toggle };
}

export type Player = ReturnType<typeof usePlayer>;
