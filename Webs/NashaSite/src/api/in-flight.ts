/*
 * Module Name
 *
 *      in-flight.ts
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md
 *
 * Abstract
 *
 *      Counts the page's /api calls that are in flight, so background work (the
 *      footer health check) never joins a burst of page-load calls. The limit
 *      and its reason are owned by site-design (API calls).
 *
 * Author
 *
 *      Navin Pai
 *
 */
export interface InFlightTracker {
  begin: () => () => void;
  count: () => number;
  // Resolves once nothing is in flight, or after maxWaitMs, or when the signal
  // aborts, whichever is first.
  whenIdle: (options: {
    signal?: AbortSignal;
    maxWaitMs: number;
  }) => Promise<void>;
}

export function createInFlightTracker(): InFlightTracker {
  let active = 0;
  const waiters = new Set<() => void>();
  return {
    begin() {
      active += 1;
      let ended = false;
      return () => {
        if (ended) {
          return;
        }
        ended = true;
        active -= 1;
        if (active === 0) {
          [...waiters].forEach((wake) => {
            wake();
          });
        }
      };
    },
    count: () => active,
    whenIdle({ signal, maxWaitMs }) {
      if (active === 0 || signal?.aborted === true) {
        return Promise.resolve();
      }
      return new Promise<void>((resolve) => {
        const done = () => {
          clearTimeout(timer);
          waiters.delete(done);
          signal?.removeEventListener('abort', done);
          resolve();
        };
        const timer = setTimeout(done, maxWaitMs);
        waiters.add(done);
        signal?.addEventListener('abort', done, { once: true });
      });
    },
  };
}

export const apiInFlight = createInFlightTracker();

// Wraps a fetch so its calls are counted while they run.
export function countedFetch<Args extends unknown[]>(
  baseFetch: (...args: Args) => Promise<Response>,
  tracker: InFlightTracker = apiInFlight,
): (...args: Args) => Promise<Response> {
  return async (...args) => {
    const finished = tracker.begin();
    try {
      return await baseFetch(...args);
    } finally {
      finished();
    }
  };
}
