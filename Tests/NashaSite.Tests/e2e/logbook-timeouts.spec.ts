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
 *      stub of the API; the page clock is faked, so no test waits for real.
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

// AbortSignal.timeout runs on the browser's own timer, which page.clock does
// not move; this stand-in has the same behaviour on a page timer that it does.
async function timeoutOnPageClock(page: Page) {
  await page.addInitScript(() => {
    AbortSignal.timeout = (ms: number) => {
      const controller = new AbortController();
      setTimeout(() => {
        controller.abort(new DOMException('signal timed out', 'TimeoutError'));
      }, ms);
      return controller.signal;
    };
  });
}

const heading = (page: Page) =>
  page.getByRole('heading', { level: 1, name: 'Watermaker install' });

test.describe('slow and failing logbook reads', () => {
  test('a slow answer shows "Still waiting for the server…" once, then the page', async ({
    page,
  }) => {
    await page.clock.install();
    await stubSettings(page);
    let answer: () => void = () => undefined;
    const answered = new Promise<void>((resolve) => {
      answer = resolve;
    });
    await page.route(PROJECT, async (route) => {
      await answered;
      await json(route, 200, sampleDetails('owner')[0]);
    });
    await page.goto('/logbook/project/?id=watermaker');

    const notice = page
      .getByRole('status')
      .filter({ hasText: 'Still waiting for the server…' });
    await expect(notice).toHaveCount(0);
    await page.clock.runFor(4_500);
    await expect(notice).toBeVisible();
    await expectNoBlockingAxeViolations(page);
    answer();
    await expect(heading(page)).toBeVisible();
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
    await page.clock.install();
    await timeoutOnPageClock(page);
    await stubSettings(page);
    let calls = 0;
    await page.route(PROJECT, (route) => {
      calls += 1;
      return calls === 1
        ? new Promise<void>(() => undefined)
        : json(route, 200, sampleDetails('owner')[0]);
    });
    await page.goto('/logbook/project/?id=watermaker');

    await expect.poll(() => calls).toBe(1);
    // Still waiting half-way; cut off by the full 20 s (the page clock also
    // ticks on its own while the page loads, so the exact edge is not tested).
    await page.clock.runFor(10_000);
    await expect(heading(page)).toHaveCount(0);
    expect(calls).toBe(1);
    await page.clock.runFor(10_000);
    await expect(heading(page)).toBeVisible();
    expect(calls).toBe(2);
  });
});
