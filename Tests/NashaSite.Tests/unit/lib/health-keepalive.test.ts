/*
 * Module Name
 *
 *      health-keepalive.test.ts
 *
 * Abstract
 *
 *      Tests: startHealthKeepAlive.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  INTERACTION_EVENTS,
  KEEPALIVE_IDLE_STOP_MS,
  KEEPALIVE_INTERVAL_MS,
  startHealthKeepAlive,
} from '@site/lib/health-keepalive';
import type { ApiStatus } from '@site/lib/health-status';

class FakeSource {
  visibilityState = 'visible';
  private listeners = new Map<string, Set<() => void>>();
  addEventListener(type: string, listener: () => void) {
    this.listeners.set(
      type,
      (this.listeners.get(type) ?? new Set()).add(listener),
    );
  }
  removeEventListener(type: string, listener: () => void) {
    this.listeners.get(type)?.delete(listener);
  }
  fire(type: string) {
    for (const listener of this.listeners.get(type) ?? []) {
      listener();
    }
  }
  count() {
    return [...this.listeners.values()].reduce((sum, set) => sum + set.size, 0);
  }
}

function setup(results: ApiStatus[] = [], saveData = false) {
  const doc = new FakeSource();
  const win = new FakeSource();
  const statuses: ApiStatus[] = [];
  const signals: AbortSignal[] = [];
  const check = vi.fn((signal: AbortSignal) => {
    signals.push(signal);
    return Promise.resolve(results.shift() ?? 'ok');
  });
  const stop = startHealthKeepAlive({
    check,
    onStatus: (status) => {
      statuses.push(status);
    },
    doc,
    win,
    saveData: () => saveData,
  });
  return { doc, win, statuses, check, signals, stop };
}

const tickFor = (ms: number) => vi.advanceTimersByTimeAsync(ms);

describe('startHealthKeepAlive', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it('checks on load, then once per interval', async () => {
    const { check } = setup();
    await tickFor(0);
    expect(check).toHaveBeenCalledTimes(1);
    await tickFor(KEEPALIVE_INTERVAL_MS);
    expect(check).toHaveBeenCalledTimes(2);
    await tickFor(KEEPALIVE_INTERVAL_MS);
    expect(check).toHaveBeenCalledTimes(3);
  });

  it('announces only changes, and recovers to ok after an offline tick', async () => {
    const { statuses } = setup(['ok', 'ok', 'offline', 'offline', 'ok']);
    await tickFor(KEEPALIVE_INTERVAL_MS * 4);
    expect(statuses).toEqual(['ok', 'offline', 'ok']);
  });

  it('pauses while hidden and checks at once on return when the last check is stale', async () => {
    const { doc, check } = setup();
    await tickFor(0);
    doc.visibilityState = 'hidden';
    doc.fire('visibilitychange');
    await tickFor(KEEPALIVE_INTERVAL_MS * 3);
    expect(check).toHaveBeenCalledTimes(1);
    doc.visibilityState = 'visible';
    doc.fire('visibilitychange');
    await tickFor(0);
    expect(check).toHaveBeenCalledTimes(2);
  });

  it('waits out the rest of the interval when it becomes visible again early', async () => {
    const { doc, check } = setup();
    await tickFor(10_000);
    doc.visibilityState = 'hidden';
    doc.fire('visibilitychange');
    doc.visibilityState = 'visible';
    doc.fire('visibilitychange');
    await tickFor(KEEPALIVE_INTERVAL_MS - 10_001);
    expect(check).toHaveBeenCalledTimes(1);
    await tickFor(2);
    expect(check).toHaveBeenCalledTimes(2);
  });

  it('stops after the idle limit and resumes on the next interaction', async () => {
    const { win, check } = setup();
    await tickFor(KEEPALIVE_IDLE_STOP_MS + KEEPALIVE_INTERVAL_MS * 2);
    const callsWhenIdle = check.mock.calls.length;
    await tickFor(KEEPALIVE_INTERVAL_MS * 10);
    expect(check).toHaveBeenCalledTimes(callsWhenIdle);
    win.fire('keydown');
    await tickFor(0);
    expect(check).toHaveBeenCalledTimes(callsWhenIdle + 1);
    await tickFor(KEEPALIVE_INTERVAL_MS);
    expect(check).toHaveBeenCalledTimes(callsWhenIdle + 2);
  });

  it('interaction keeps an active visitor going past the idle limit', async () => {
    const { win, check } = setup();
    for (let stepIdx = 0; stepIdx < 40; stepIdx++) {
      win.fire('scroll');
      await tickFor(KEEPALIVE_INTERVAL_MS);
    }
    expect(check.mock.calls.length).toBeGreaterThanOrEqual(40);
  });

  it('never overlaps a slow check', async () => {
    const doc = new FakeSource();
    const win = new FakeSource();
    let active = 0;
    let peak = 0;
    const check = vi.fn(async () => {
      active++;
      peak = Math.max(peak, active);
      await new Promise((resolve) =>
        setTimeout(resolve, KEEPALIVE_INTERVAL_MS * 2),
      );
      active--;
      return 'ok' as const;
    });
    startHealthKeepAlive({ check, onStatus: vi.fn(), doc, win });
    await tickFor(KEEPALIVE_INTERVAL_MS * 3);
    doc.fire('visibilitychange');
    win.fire('keydown');
    await tickFor(KEEPALIVE_INTERVAL_MS * 3);
    expect(peak).toBe(1);
  });

  it('does the load check only when the visitor asks to save data', async () => {
    const { check } = setup([], true);
    await tickFor(KEEPALIVE_INTERVAL_MS * 5);
    expect(check).toHaveBeenCalledTimes(1);
  });

  it('cleans up timers, listeners and the in-flight request', async () => {
    const { doc, win, check, signals, stop } = setup();
    await tickFor(0);
    const signal = signals[0];
    expect(doc.count() + win.count()).toBe(1 + INTERACTION_EVENTS.length);
    stop();
    expect(signal?.aborted).toBe(true);
    expect(doc.count() + win.count()).toBe(0);
    expect(vi.getTimerCount()).toBe(0);
    await tickFor(KEEPALIVE_INTERVAL_MS * 3);
    expect(check).toHaveBeenCalledTimes(1);
  });
});
