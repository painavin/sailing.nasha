/*
 * Module Name
 *
 *      health-keepalive.ts
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 4
 *
 * Abstract
 *
 *      Keeps the Functions HTTP instance loaded while someone browses
 *      (observability section 4); see site-design footer.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { ApiStatus } from './health-status';

// Keeps the Functions HTTP instance loaded while someone browses; see
// site-design footer.
export const KEEPALIVE_INTERVAL_MS = 45_000;
export const KEEPALIVE_IDLE_STOP_MS = 15 * 60_000;
// The load check starts this long after the page, then waits for the page's own
// calls (site-design, API calls).
export const FIRST_CHECK_DELAY_MS = 3_000;
export const IDLE_WAIT_MAX_MS = 20_000;

export const INTERACTION_EVENTS = [
  'pointerdown',
  'pointermove',
  'keydown',
  'scroll',
  'touchstart',
];

export interface EventSource {
  addEventListener(
    type: string,
    listener: () => void,
    options?: { passive: boolean },
  ): void;
  removeEventListener(type: string, listener: () => void): void;
}

export interface KeepAliveOptions {
  check: (signal: AbortSignal) => Promise<ApiStatus>;
  onStatus: (status: ApiStatus) => void;
  doc: EventSource & { readonly visibilityState: string };
  win: EventSource;
  // Data-saver or reduced-data visitors get the load check only.
  saveData?: () => boolean;
  // Held back until the page's own /api calls have settled (never longer than
  // IDLE_WAIT_MAX_MS).
  waitForIdle?: (signal: AbortSignal) => Promise<void>;
  firstCheckDelayMs?: number;
  now?: () => number;
  intervalMs?: number;
  idleStopMs?: number;
}

// One check on load, then one per interval while the tab is visible and the
// visitor is active. Checks never overlap: the next is scheduled only after the
// last settles. Returns the cleanup.
export function startHealthKeepAlive(options: KeepAliveOptions): () => void {
  const {
    check,
    onStatus,
    doc,
    win,
    saveData = () => false,
    waitForIdle,
    firstCheckDelayMs = 0,
    now = Date.now,
    intervalMs = KEEPALIVE_INTERVAL_MS,
    idleStopMs = KEEPALIVE_IDLE_STOP_MS,
  } = options;
  const stopped = new AbortController();
  let timer: ReturnType<typeof setTimeout> | undefined;
  let inFlight = false;
  let started = false;
  let startTimer: ReturnType<typeof setTimeout> | undefined;
  let lastCheckAt = now();
  let lastInteractionAt = now();
  let last: ApiStatus | undefined;

  const isStopped = (): boolean => stopped.signal.aborted;

  const periodic = (): boolean =>
    !isStopped() &&
    !saveData() &&
    doc.visibilityState === 'visible' &&
    now() - lastInteractionAt < idleStopMs;

  const schedule = (): void => {
    clearTimeout(timer);
    timer = undefined;
    if (!started || !periodic() || inFlight) {
      return;
    }
    timer = setTimeout(tick, Math.max(0, intervalMs - (now() - lastCheckAt)));
  };

  const run = async (): Promise<void> => {
    if (inFlight || stopped.signal.aborted) {
      return;
    }
    started = true;
    inFlight = true;
    try {
      await waitForIdle?.(stopped.signal);
      if (isStopped()) {
        return;
      }
      lastCheckAt = now();
      const next = await check(stopped.signal);
      // Only a change reaches the badge, so the live region stays quiet between
      // ticks.
      if (!isStopped() && next !== last) {
        last = next;
        onStatus(next);
      }
    } finally {
      inFlight = false;
    }
    schedule();
  };

  function tick(): void {
    timer = undefined;
    if (periodic()) {
      void run();
    }
  }

  const onVisibility = (): void => {
    if (doc.visibilityState === 'visible') {
      schedule();
    } else {
      clearTimeout(timer);
      timer = undefined;
    }
  };

  const onInteraction = (): void => {
    const wasIdle = now() - lastInteractionAt >= idleStopMs;
    lastInteractionAt = now();
    if (wasIdle) {
      schedule();
    }
  };

  doc.addEventListener('visibilitychange', onVisibility);
  for (const eventName of INTERACTION_EVENTS) {
    win.addEventListener(eventName, onInteraction, { passive: true });
  }
  if (firstCheckDelayMs > 0) {
    startTimer = setTimeout(() => {
      startTimer = undefined;
      void run();
    }, firstCheckDelayMs);
  } else {
    void run();
  }

  return () => {
    stopped.abort();
    clearTimeout(timer);
    clearTimeout(startTimer);
    doc.removeEventListener('visibilitychange', onVisibility);
    for (const eventName of INTERACTION_EVENTS) {
      win.removeEventListener(eventName, onInteraction);
    }
  };
}
