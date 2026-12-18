/*
 * Module Name
 *
 *      logbook-timeouts.spec.ts
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 5
 *
 * Abstract
 *
 *      A slow logbook read shows a calm note, a failed one offers Try again,
 *      and a read that gets no answer is cut off and asked once more. Against a
 *      stub of the API; the 20 s wait is real (AbortSignal.timeout).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page, Route } from '@playwright/test';
import {
  sampleDetails,
  sampleSettings,
} from '../unit/components/logbook/data/fixtures';
import {
  expect,
  expectNoBlockingAxeViolations,
  stubSignIn,
  test,
} from './support';

const API = '/api/vessels/nasha';
const PROJECT = '**/api/vessels/nasha/projects/watermaker';

function json(route: Route, status: number, body: unknown) {
  return route.fulfill({
    status,
    contentType:
      status >= 400 ? 'application/problem+json' : 'application/json',
    body: JSON.stringify(body),
  });
}

async function stubSettings(page: Page) {
  await stubSignIn(page, 'owner');
  await page.route(`**${API}/logbook/settings`, (route) =>
    json(route, 200, sampleSettings('owner')),
  );
}

const heading = (page: Page) =>
  page.getByRole('heading', { level: 1, name: 'Watermaker install' });

test.describe('slow and failing logbook reads', () => {
  test('a slow answer shows "Still waiting for the server…" once, then the page', async ({
    page,
  }) => {
    await stubSettings(page);
    await page.route(PROJECT, async (route) => {
      await new Promise((resolve) => setTimeout(resolve, 6000));
      await json(route, 200, sampleDetails('owner')[0]);
    });
    await page.goto('/logbook/project/?id=watermaker');

    const notice = page
      .getByRole('status')
      .filter({ hasText: 'Still waiting for the server…' });
    await expect(notice).toBeVisible({ timeout: 8000 });
    await expectNoBlockingAxeViolations(page);
    await expect(heading(page)).toBeVisible({ timeout: 10000 });
    await expect(notice).toHaveCount(0);
  });

  test('two 503s end in a clear error, and Try again loads the page', async ({
    page,
  }) => {
    await stubSettings(page);
    let healthy = false;
    let calls = 0;
    await page.route(PROJECT, (route) => {
      calls += 1;
      return healthy
        ? json(route, 200, sampleDetails('owner')[0])
        : json(route, 503, { status: 503, title: 'Service Unavailable' });
    });
    await page.goto('/logbook/project/?id=watermaker');

    await expect(page.getByRole('alert')).toContainText(
      'The logbook answered with an error',
    );
    // One automatic retry, no more.
    expect(calls).toBe(2);
    healthy = true;
    await page.getByRole('button', { name: 'Try again' }).click();
    await expect(heading(page)).toBeVisible();
  });

  test('a read that never answers is cut off at 20 s and retried once', async ({
    page,
  }) => {
    test.setTimeout(60_000);
    await stubSettings(page);
    let calls = 0;
    await page.route(PROJECT, (route) => {
      calls += 1;
      return calls === 1
        ? new Promise<void>(() => undefined)
        : json(route, 200, sampleDetails('owner')[0]);
    });
    await page.goto('/logbook/project/?id=watermaker');

    await expect(heading(page)).toBeVisible({ timeout: 30_000 });
    expect(calls).toBe(2);
  });
});
