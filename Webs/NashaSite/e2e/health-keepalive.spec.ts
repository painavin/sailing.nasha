import { expect, test } from '@playwright/test';

const INTERVAL_MS = 45_000;

// Counts /api/health calls; the badge keeps the Functions instance loaded (decision #69).
async function stubHealth(page: import('@playwright/test').Page) {
  const counter = { calls: 0 };
  await page.route('**/api/health', async (route) => {
    counter.calls++;
    await route.fulfill({
      json: { status: 'ok', service: 'NashaWeb', version: '0.0.0', environment: 'Local' },
    });
  });
  return counter;
}

test('the footer badge checks again every interval and stays calm', async ({ page }) => {
  const counter = await stubHealth(page);
  await page.clock.install();
  await page.goto('/');

  const badge = page.getByRole('status').filter({ hasText: 'API:' });
  await expect(badge).toHaveText('API: ok');
  const afterLoad = counter.calls;
  expect(afterLoad).toBeGreaterThanOrEqual(1);

  await page.clock.runFor(INTERVAL_MS + 1000);
  await expect.poll(() => counter.calls).toBeGreaterThan(afterLoad);
  await expect(badge).toHaveText('API: ok');
});
