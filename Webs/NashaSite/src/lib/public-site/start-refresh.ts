/*
 * Module Name
 *
 *      start-refresh.ts
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 5
 *
 * Abstract
 *
 *      The early refresh the layout starts on every page, whether or not the page shows a value, so the cache is warm
 *      for the next page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { apiInFlight } from '../../api/in-flight';
import { IDLE_WAIT_MAX_MS } from '../health-keepalive';
import { publicSiteStore } from './store';

// After the page's own calls settle, one more look for a call that started in the gap (observability section 5: at most 3 /api calls in flight).
export const SETTLE_MS = 250;

async function afterThePageCalls(): Promise<void> {
  if (document.readyState !== 'complete') {
    await new Promise<void>((resolve) => {
      window.addEventListener('load', () => {
        resolve();
      });
    });
  }
  await apiInFlight.whenIdle({ maxWaitMs: IDLE_WAIT_MAX_MS });
  await new Promise<void>((resolve) => setTimeout(resolve, SETTLE_MS));
  await apiInFlight.whenIdle({ maxWaitMs: IDLE_WAIT_MAX_MS });
}

// Starts once the page has loaded and its own calls have settled, so it never joins a burst of page-load calls.
export function startPublicSiteRefresh(): void {
  void afterThePageCalls().then(() => publicSiteStore().refresh());
}
