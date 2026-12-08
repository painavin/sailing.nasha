import { expect, test, type Page } from '@playwright/test';
import { expectNoBlockingAxeViolations } from './support';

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

test('"Sample data" is shown next to the stats on Home', async ({ page }) => {
  await page.goto('/');

  const stats = page.getByRole('region', { name: 'Nasha by the numbers' });
  await expect(stats.getByText('Sample data', { exact: true })).toBeVisible();
  await expect(stats.getByRole('term')).toHaveCount(6);
  await expect(
    stats.getByRole('link', { name: 'All stats and the season timelapse' }),
  ).toHaveAttribute('href', '/stats/');
});

test('"Sample data" is shown next to every boat figure on Stats', async ({ page }) => {
  await page.goto('/stats/');

  for (const name of ['Lifetime', 'Season timelapse', 'On board today']) {
    const region = page.getByRole('region', { name });
    await expect(region.getByText('Sample data', { exact: true })).toBeVisible();
  }
  await expect(page.getByRole('region', { name: 'Lifetime' }).getByRole('term')).toHaveCount(6);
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
