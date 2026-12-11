import type { Page } from '@playwright/test';
import { expect, expectNoBlockingAxeViolations, test } from './support';

const MAX_TABS = 60;

// Stream A owns the switch; this finds it by accessible name, which is what a keyboard user hears.
// The switch is a radio group (Match device / Light / Dark); Tab lands on its checked radio.
function themeSwitch(page: Page) {
  return page.getByRole('group', { name: 'Colour theme' }).getByRole('radio', { checked: true });
}

test('home page loads', async ({ page }) => {
  const response = await page.goto('/');

  expect(response?.ok()).toBe(true);
  await expect(page).toHaveTitle(/Nasha/);
});

test('home page has exactly one h1', async ({ page }) => {
  await page.goto('/');

  await expect(page.locator('h1')).toHaveCount(1);
});

for (const colorScheme of ['light', 'dark'] as const) {
  test(`axe finds no serious or critical violations in the ${colorScheme} theme`, async ({
    page,
  }) => {
    // Reduced motion, so the track animation can't catch axe mid-draw.
    await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
    await page.goto('/');

    await expectNoBlockingAxeViolations(page);
  });
}

test('the stats on Home are real: no "Sample data" label, the numbers load from the API', async ({
  page,
}) => {
  // CI has no API behind the site, so the call is answered here with made-up figures.
  await page.route('**/api/stats/lifetime', (route) =>
    route.fulfill({
      json: {
        milesSailed: 123.4,
        passages: 7,
        nightsAtAnchor: 0,
        nightsOnMooring: 0,
        nightsInMarina: 0,
        countriesVisited: 0,
        since: '2025-01-01T00:00:00Z',
        sources: {
          milesSailed: 'stored-legs-2',
          passages: 'stored-legs-2',
          nightsAtAnchor: 'pending',
          nightsOnMooring: 'pending',
          nightsInMarina: 'pending',
          countriesVisited: 'pending',
        },
      },
    }),
  );
  await page.goto('/');

  const stats = page.getByRole('region', { name: 'Nasha by the numbers' });
  await expect(stats.getByText('Sample data', { exact: true })).toHaveCount(0);
  await expect(stats.getByRole('term')).toHaveCount(6);
  await expect(stats.locator('[data-stats-list]')).toHaveAttribute('aria-busy', 'false');
  await expect(stats.locator('[data-stat-value]').first()).not.toHaveText('—');
  await expect(stats.locator('[data-stat-value]').nth(1)).toHaveText('7');
  await expect(
    stats.getByRole('link', { name: 'All stats and the season timelapse' }),
  ).toHaveAttribute('href', '/stats/');
});

test('Stats labels the placeholders as sample data and the lifetime counters as real', async ({
  page,
}) => {
  await page.goto('/stats/');

  for (const name of ['Season timelapse', 'On board today']) {
    const region = page.getByRole('region', { name });
    await expect(region.getByText('Sample data', { exact: true })).toBeVisible();
  }
  const lifetime = page.getByRole('region', { name: 'Lifetime' });
  await expect(lifetime.getByText('Sample data', { exact: true })).toHaveCount(0);
  await expect(lifetime.getByRole('term')).toHaveCount(6);
  await expect(lifetime.locator('[data-stats-list]')).toHaveAttribute('aria-busy', 'false');
});

test('a failed stats call keeps the dashes and says so in plain words', async ({ page }) => {
  await page.route('**/api/stats/lifetime', (route) => route.fulfill({ status: 500, body: '{}' }));
  await page.goto('/');

  const stats = page.getByRole('region', { name: 'Nasha by the numbers' });
  await expect(stats.getByRole('status')).toHaveText('The numbers could not be loaded.');
  await expect(stats.locator('[data-stat-value]').first()).toHaveText('—');
});

test('Home links into each of the other public tabs', async ({ page }) => {
  await page.goto('/');

  const explore = page.getByRole('region', { name: 'Aboard Nasha' });
  for (const href of ['/journal/', '/where-we-are/', '/the-boat/', '/our-story/']) {
    await expect(explore.locator(`a[href="${href}"]`)).toBeVisible();
  }
});

test('the timelapse track is static when motion is reduced', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await page.goto('/stats/');

  const track = page.getByRole('region', { name: 'Season timelapse' }).locator('svg path');
  await expect(track).toHaveCSS('animation-name', 'none');
});

test('keyboard Tab reaches the theme switch', async ({ page }) => {
  await page.goto('/');
  const target = themeSwitch(page);
  await expect(target).toBeVisible();

  let reached = false;
  for (let tabIdx = 0; tabIdx < MAX_TABS && !reached; tabIdx++) {
    await page.keyboard.press('Tab');
    reached = await target.evaluate((element) => element === document.activeElement);
  }

  expect(reached, `theme switch not focused within ${String(MAX_TABS)} Tab presses`).toBe(true);
  await expect(target).toBeFocused();
});
