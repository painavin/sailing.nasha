/*
 * Module Name
 *
 *      logbook-concurrency.spec.ts
 *
 * Abstract
 *
 *      A /logbook/ load keeps the Functions app's concurrent calls at three or fewer, whatever else is on the page
 *      (site-design, API calls): the header's /api/me, the logbook's calls and the footer's health check.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import {
  sampleDashboard,
  sampleList,
  sampleSettings,
} from '../unit/components/logbook/data/fixtures';
import { expect, stubSignIn, test, waitForAccount } from './support';

const API = '/api/vessels/nasha';
const HELD_MS = 400;

test('a logbook load never has more than three /api calls in flight', async ({ page }) => {
  await stubSignIn(page, 'owner');
  let active = 0;
  let peak = 0;
  const seen: string[] = [];
  await page.route('**/api/**', async (route) => {
    const path = new URL(route.request().url()).pathname;
    // The visit beacon every page sends is not a call these specs count.
    if (path === '/api/visits') {
      return route.fulfill({ status: 204 });
    }
    active += 1;
    peak = Math.max(peak, active);
    seen.push(path);
    await new Promise((resolve) => setTimeout(resolve, HELD_MS));
    active -= 1;
    if (path === '/api/me') {
      return route.fulfill({
        json: { signedIn: true, id: '00000000-0000-4000-8000-00000000d001', roles: ['owner'] },
      });
    }
    if (path === '/api/health') {
      return route.fulfill({
        json: { status: 'ok', service: 'NashaWeb', version: '0.0.0', environment: 'Local' },
      });
    }
    if (path === `${API}/logbook/settings`) {
      return route.fulfill({ json: sampleSettings('owner') });
    }
    if (path === `${API}/logbook/dashboard`) {
      return route.fulfill({ json: sampleDashboard('owner') });
    }
    return route.fulfill({ json: sampleList('owner') });
  });

  await page.goto('/logbook/');
  await waitForAccount(page, 'owner');
  // The health check starts after the page's own calls, so wait for it before judging the peak.
  await expect(page.getByRole('status').filter({ hasText: 'API:' })).toHaveText('API: ok', {
    timeout: 15_000,
  });
  expect(seen).toContain('/api/health');
  expect(peak).toBeGreaterThanOrEqual(2);
  expect(peak).toBeLessThanOrEqual(3);
});
