import { expect, test } from '@playwright/test';
import {
  accountButton,
  expectNoBlockingAxeViolations,
  personName,
  siteTabs,
  stubSignIn,
  waitForAccount,
} from './support';

// The header in each sign-in state. /.auth/me and /api/me are stubbed, so this runs on any server.
// Hiding a tab is cosmetic; the route rules and NashaApi are the access control (A5).
test.describe('signed out', () => {
  test.beforeEach(async ({ page }) => {
    await stubSignIn(page, 'signedOut');
  });

  test('shows Sign in, coming back to the same page', async ({ page }) => {
    await page.goto('/journal/');
    await waitForAccount(page, 'signedOut');

    await expect(page.getByRole('link', { name: 'Sign in', exact: true })).toHaveAttribute(
      'href',
      '/.auth/login/entra?post_login_redirect_uri=/journal/',
    );
    await expect(accountButton(page)).toHaveCount(0);
  });

  test('shows only the six public tabs', async ({ page }) => {
    await page.goto('/');
    await waitForAccount(page, 'signedOut');

    await expect(siteTabs(page).getByRole('link')).toHaveText([
      'Home',
      'Journal',
      'Where we are',
      'Stats',
      'The boat',
      'Our story',
    ]);
  });
});

test.describe('signed in as crew', () => {
  test.beforeEach(async ({ page }) => {
    await stubSignIn(page, 'crew');
  });

  test('names them, and adds Logbook but not Admin', async ({ page }) => {
    await page.goto('/');
    await waitForAccount(page, 'crew');

    await expect(accountButton(page)).toHaveAccessibleName(
      `Account menu, signed in as ${personName('crew')}`,
    );
    await expect(page.getByRole('link', { name: 'Sign in', exact: true })).toHaveCount(0);
    await expect(siteTabs(page).getByRole('link', { name: /^Logbook/ })).toHaveAttribute(
      'href',
      '/logbook/',
    );
    await expect(siteTabs(page).getByRole('link', { name: /^Admin/ })).toHaveCount(0);
  });

  test('sees where the live position will load (S6)', async ({ page }) => {
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');

    await expect(page.getByText('The exact, live position')).toBeVisible();
  });

  test('the menu names the role and links Account and Sign out', async ({ page }) => {
    await page.goto('/');
    await waitForAccount(page, 'crew');

    await accountButton(page).click();

    await expect(page.getByText('Signed in · Crew')).toBeVisible();
    await expect(page.getByRole('link', { name: 'Account', exact: true })).toHaveAttribute(
      'href',
      '/account/',
    );
    await expect(page.getByRole('link', { name: 'Sign out', exact: true })).toHaveAttribute(
      'href',
      '/.auth/logout?post_logout_redirect_uri=/',
    );
  });
});

test.describe('signed in as owner', () => {
  test.beforeEach(async ({ page }) => {
    await stubSignIn(page, 'owner');
  });

  test('adds Logbook and Admin', async ({ page }) => {
    await page.goto('/');
    await waitForAccount(page, 'owner');

    await expect(siteTabs(page).getByRole('link')).toHaveText([
      'Home',
      'Journal',
      'Where we are',
      'Stats',
      'The boat',
      'Our story',
      /^Logbook/,
      /^Admin/,
    ]);
    await accountButton(page).click();
    await expect(page.getByText('Signed in · Owner')).toBeVisible();
  });

  test('marks Admin current on the admin page', async ({ page }) => {
    await page.goto('/admin/');
    await waitForAccount(page, 'owner');

    await expect(siteTabs(page).locator('a[aria-current="page"]')).toHaveText(/^Admin/);
  });
});

test.describe('the account menu', () => {
  test.beforeEach(async ({ page }) => {
    await stubSignIn(page, 'owner');
    await page.goto('/');
    await waitForAccount(page, 'owner');
  });

  test('opens with focus on Account, and Esc closes it with focus back on the button', async ({
    page,
  }) => {
    const button = accountButton(page);
    await expect(button).toHaveAttribute('aria-expanded', 'false');

    await button.focus();
    await page.keyboard.press('Enter');

    await expect(button).toHaveAttribute('aria-expanded', 'true');
    await expect(page.getByRole('link', { name: 'Account', exact: true })).toBeFocused();

    await page.keyboard.press('Escape');

    await expect(button).toHaveAttribute('aria-expanded', 'false');
    await expect(button).toBeFocused();
    await expect(page.getByRole('link', { name: 'Account', exact: true })).toBeHidden();
  });

  test('closes when focus moves past its last link', async ({ page }) => {
    await accountButton(page).click();
    await expect(page.getByRole('link', { name: 'Account', exact: true })).toBeFocused();

    await page.keyboard.press('Tab');
    await expect(page.getByRole('link', { name: 'Sign out', exact: true })).toBeFocused();
    await page.keyboard.press('Tab');

    await expect(accountButton(page)).toHaveAttribute('aria-expanded', 'false');
  });

  test('closes on a click outside it', async ({ page }) => {
    await accountButton(page).click();
    await expect(accountButton(page)).toHaveAttribute('aria-expanded', 'true');

    await page.locator('main h1').click();

    await expect(accountButton(page)).toHaveAttribute('aria-expanded', 'false');
  });

  test('controls the element it opens', async ({ page }) => {
    const controls = await accountButton(page).getAttribute('aria-controls');
    expect(controls).toBeTruthy();

    await accountButton(page).click();

    await expect(page.locator(`[id="${controls ?? ''}"]`)).toBeVisible();
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`axe finds no serious or critical violations with it open, ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await accountButton(page).click();

      await expectNoBlockingAxeViolations(page);
    });
  }
});

test.describe('on a phone', () => {
  test.use({ viewport: { width: 390, height: 844 } });

  test('shows the initial, keeping the name in the button and the menu', async ({ page }) => {
    await stubSignIn(page, 'crew');
    await page.goto('/');
    await waitForAccount(page, 'crew');

    const button = accountButton(page);
    await expect(button).toHaveAccessibleName(`Account menu, signed in as ${personName('crew')}`);
    await expect(button.getByText('A', { exact: true })).toBeVisible();
    // Visually hidden (sr-only), which Playwright still counts as visible, so measure it.
    const nameWidth = await button
      .getByText(personName('crew'), { exact: true })
      .evaluate((element) => element.getBoundingClientRect().width);
    expect(nameWidth).toBeLessThanOrEqual(1);

    await button.click();
    const menu = page.locator(`[id="${(await button.getAttribute('aria-controls')) ?? ''}"]`);
    await expect(menu.getByText(personName('crew'), { exact: true })).toBeVisible();
  });
});
