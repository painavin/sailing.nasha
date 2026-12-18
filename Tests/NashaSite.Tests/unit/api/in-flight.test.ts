/*
 * Module Name
 *
 *      in-flight.test.ts
 *
 * Abstract
 *
 *      Tests: in-flight tracker.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { countedFetch, createInFlightTracker } from '@site/api/in-flight';

describe('in-flight tracker', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it('counts calls while they run, once each', () => {
    const tracker = createInFlightTracker();
    const first = tracker.begin();
    const second = tracker.begin();
    expect(tracker.count()).toBe(2);
    first();
    first();
    expect(tracker.count()).toBe(1);
    second();
    expect(tracker.count()).toBe(0);
  });

  it('whenIdle resolves at once when idle and waits while busy', async () => {
    const tracker = createInFlightTracker();
    await tracker.whenIdle({ maxWaitMs: 1000 });
    const finished = tracker.begin();
    const settled = vi.fn();
    void tracker.whenIdle({ maxWaitMs: 1000 }).then(settled);
    await vi.advanceTimersByTimeAsync(500);
    expect(settled).not.toHaveBeenCalled();
    finished();
    await vi.advanceTimersByTimeAsync(0);
    expect(settled).toHaveBeenCalledOnce();
  });

  it('whenIdle gives up after maxWaitMs and on abort', async () => {
    const tracker = createInFlightTracker();
    tracker.begin();
    const timedOut = vi.fn();
    void tracker.whenIdle({ maxWaitMs: 1000 }).then(timedOut);
    await vi.advanceTimersByTimeAsync(999);
    expect(timedOut).not.toHaveBeenCalled();
    await vi.advanceTimersByTimeAsync(1);
    expect(timedOut).toHaveBeenCalledOnce();

    const controller = new AbortController();
    const aborted = vi.fn();
    void tracker
      .whenIdle({ signal: controller.signal, maxWaitMs: 60_000 })
      .then(aborted);
    controller.abort();
    await vi.advanceTimersByTimeAsync(0);
    expect(aborted).toHaveBeenCalledOnce();
  });

  it('countedFetch counts a call until it settles, including a failure', async () => {
    const tracker = createInFlightTracker();
    let release: (() => void) | undefined;
    const slow = countedFetch(
      () =>
        new Promise<Response>((resolve) => {
          release = () => {
            resolve(new Response(null));
          };
        }),
      tracker,
    );
    const pending = slow();
    expect(tracker.count()).toBe(1);
    release?.();
    await pending;
    expect(tracker.count()).toBe(0);
    await expect(
      countedFetch(() => Promise.reject(new Error('x')), tracker)(),
    ).rejects.toThrow();
    expect(tracker.count()).toBe(0);
  });
});
