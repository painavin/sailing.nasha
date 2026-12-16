/*
 * Module Name
 *
 *      health-keepalive-delay.test.ts
 *
 * Abstract
 *
 *      Tests: startHealthKeepAlive after the page load.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  FIRST_CHECK_DELAY_MS,
  KEEPALIVE_INTERVAL_MS,
  startHealthKeepAlive,
} from '@site/lib/health-keepalive';
import type { ApiStatus } from '@site/lib/health-status';

const quiet = {
  visibilityState: 'visible',
  addEventListener: () => undefined,
  removeEventListener: () => undefined,
};
const tickFor = (ms: number) => vi.advanceTimersByTimeAsync(ms);

describe('startHealthKeepAlive after the page load', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it('waits for the first-check delay and for the page calls to settle, then keeps the cadence', async () => {
    const check = vi.fn(() => Promise.resolve<ApiStatus>('ok'));
    let release: (() => void) | undefined;
    const waitForIdle = vi.fn(
      () =>
        new Promise<void>((resolve) => {
          release = resolve;
        }),
    );
    const stop = startHealthKeepAlive({
      check,
      onStatus: () => undefined,
      doc: quiet,
      win: quiet,
      firstCheckDelayMs: FIRST_CHECK_DELAY_MS,
      waitForIdle,
    });
    await tickFor(FIRST_CHECK_DELAY_MS - 1);
    expect(waitForIdle).not.toHaveBeenCalled();
    await tickFor(1);
    expect(waitForIdle).toHaveBeenCalledOnce();
    expect(check).not.toHaveBeenCalled();
    release?.();
    await tickFor(0);
    expect(check).toHaveBeenCalledTimes(1);
    await tickFor(KEEPALIVE_INTERVAL_MS);
    expect(waitForIdle).toHaveBeenCalledTimes(2);
    release?.();
    await tickFor(0);
    expect(check).toHaveBeenCalledTimes(2);
    stop();
  });

  it('never checks if stopped during the delay', async () => {
    const check = vi.fn(() => Promise.resolve<ApiStatus>('ok'));
    const stop = startHealthKeepAlive({
      check,
      onStatus: () => undefined,
      doc: quiet,
      win: quiet,
      firstCheckDelayMs: FIRST_CHECK_DELAY_MS,
    });
    stop();
    await tickFor(FIRST_CHECK_DELAY_MS * 2);
    expect(check).not.toHaveBeenCalled();
  });
});
