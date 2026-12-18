/*
 * Module Name
 *
 *      resilient-fetch.ts
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 5
 *      docs/architecture/site/site-design.md
 *
 * Abstract
 *
 *      A fetch for the generated client: reads get a per-attempt timeout and
 *      one retry; writes pass through untouched. The numbers are owned by
 *      site-design (API calls).
 *
 * Author
 *
 *      Navin Pai
 *
 */
export const READ_TIMEOUT_MS = 20_000;
export const SLOW_NOTICE_MS = 4_000;

import { countedFetch } from './in-flight';

const RETRYABLE_STATUS: ReadonlySet<number> = new Set([502, 503, 504]);

// What the page's "Still waiting" notice reads: how many reads have been slower
// than SLOW_NOTICE_MS so far.
export interface SlowTracker {
  begin: (slowAfterMs: number) => () => void;
  subscribe: (listener: () => void) => () => void;
  isSlow: () => boolean;
}

export function createSlowTracker(): SlowTracker {
  const listeners = new Set<() => void>();
  let slowCount = 0;
  const changed = () => {
    listeners.forEach((listener) => {
      listener();
    });
  };
  return {
    begin(slowAfterMs) {
      let slow = false;
      const timer = setTimeout(() => {
        slow = true;
        slowCount += 1;
        changed();
      }, slowAfterMs);
      return () => {
        clearTimeout(timer);
        if (slow) {
          slow = false;
          slowCount -= 1;
          changed();
        }
      };
    },
    subscribe(listener) {
      listeners.add(listener);
      return () => {
        listeners.delete(listener);
      };
    },
    isSlow: () => slowCount > 0,
  };
}

export const slowReads = createSlowTracker();

// One page's reads: abortAll() cancels what is in flight (the page left) and
// the scope is usable again.
export interface RequestScope {
  signal(): AbortSignal;
  abortAll(): void;
}

export function createRequestScope(): RequestScope {
  let controller = new AbortController();
  return {
    signal: () => controller.signal,
    abortAll() {
      controller.abort();
      controller = new AbortController();
    },
  };
}

export interface ResilientFetchOptions {
  timeoutMs?: number;
  slowAfterMs?: number;
  scope?: RequestScope;
  tracker?: SlowTracker;
  baseFetch?: (request: Request) => Promise<Response>;
}

export function isTimeoutError(error: unknown): boolean {
  return error instanceof Error && error.name === 'TimeoutError';
}

export function createResilientFetch(
  options: ResilientFetchOptions = {},
): (request: Request) => Promise<Response> {
  const {
    timeoutMs = READ_TIMEOUT_MS,
    slowAfterMs = SLOW_NOTICE_MS,
    scope,
    tracker = slowReads,
    baseFetch = countedFetch((request: Request) => fetch(request)),
  } = options;

  return async (request) => {
    // Never auto-retry or time out a write: it may have been applied (uploads
    // have their own resume).
    if (request.method !== 'GET' && request.method !== 'HEAD') {
      return baseFetch(request);
    }
    const finished = tracker.begin(slowAfterMs);
    try {
      for (let attemptNo = 1; ; attemptNo += 1) {
        const lifetime = scope?.signal();
        const signals = [AbortSignal.timeout(timeoutMs), request.signal];
        if (lifetime !== undefined) {
          signals.push(lifetime);
        }
        const attempt = new Request(request, {
          signal: AbortSignal.any(signals),
        });
        const lastAttempt = attemptNo >= 2;
        let response: Response;
        try {
          response = await baseFetch(attempt);
        } catch (error) {
          if (request.signal.aborted || lifetime?.aborted === true) {
            throw error;
          }
          // A timeout or a network failure (fetch's TypeError) gets one more
          // try.
          if (
            lastAttempt ||
            !(isTimeoutError(error) || error instanceof TypeError)
          ) {
            throw error;
          }
          continue;
        }
        if (!lastAttempt && RETRYABLE_STATUS.has(response.status)) {
          await response.body?.cancel();
          continue;
        }
        return response;
      }
    } finally {
      finished();
    }
  };
}
