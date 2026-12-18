/*
 * Module Name
 *
 *      guest-landing.spec.ts
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      Tests: arriving on the account page from the sign-up link ends on the
 *      home page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import {
  accountButton,
  expect,
  expectNoBlockingAxeViolations,
  stubSignIn,
  test,
  waitForAccount,
} from './support';

// A Guest lands on the home page right after signing in. /.auth/me and /api/me
// are stubbed, so this runs on any server; the SWA 403 redirect for a Guest at
// /logbook is in swa-config.test.ts.
const NOTE = 'Guest: private areas need a role from Navin.';

async function expectHome(
  page: import('@playwright/test').Page,
): Promise<void> {
  await expect(page).toHaveURL(/\/$/);
  await expect(page.locator('h1')).toHaveCount(1);
}

test.describe('a Guest returning from sign-in', () => {
  test.beforeEach(async ({ page }) => {
    await stubSignIn(page, 'guest');
  });

  test('arriving on the account page from the sign-up link ends on the home page', async ({
    page,
  }) => {
    await page.goto('/account/?from=signin');

    await page.waitForURL((url) => url.pathname === '/');
    await expectHome(page);
    await waitForAccount(page, 'guest');
  });

  test('Back does not loop, because the arrival was replaced', async ({
    page,
  }) => {
    await page.goto('/stats/');
    await page.goto('/account/?from=signin');
    await page.waitForURL((url) => url.pathname === '/');

    await page.goBack();

    await expect(page).toHaveURL(/\/stats\/$/);
    await waitForAccount(page, 'guest');
  });

  test('the header Sign in link leaves a marker, and the next load ends on the home page', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');
    // Stands in for the sign-in round trip: the click sets the marker, then we
    // return signed in.
    await page.route('**/.auth/login/entra**', (route) =>
      route.fulfill({
        contentType: 'text/html',
        body: '<p>Sign-in stand-in</p>',
      }),
    );
    await page.getByRole('link', { name: 'Sign in', exact: true }).click();
    await expect
      .poll(() => page.evaluate(() => sessionStorage.getItem('nasha.signin')))
      .not.toBeNull();

    await stubSignIn(page, 'guest');
    await page.goto('/stats/');

    await page.waitForURL((url) => url.pathname === '/');
    await expectHome(page);
    expect(
      await page.evaluate(() => sessionStorage.getItem('nasha.signin')),
    ).toBeNull();
  });

  test('a stale marker is used once: the next page load stays where it is', async ({
    page,
  }) => {
    await page.addInitScript(() => {
      if (!sessionStorage.getItem('seeded')) {
        sessionStorage.setItem('seeded', '1');
        sessionStorage.setItem('nasha.signin', String(Date.now()));
      }
    });
    await page.goto('/stats/');
    await page.waitForURL((url) => url.pathname === '/');

    await page.goto('/stats/');

    await waitForAccount(page, 'guest');
    await expect(page).toHaveURL(/\/stats\/$/);
  });

  test('opening the account page from the menu keeps it, with Sign out and the status line', async ({
    page,
  }) => {
    await page.goto('/');
    await waitForAccount(page, 'guest');
    await accountButton(page).click();
    await expect(page.getByText(NOTE)).toBeVisible();
    await page.getByRole('link', { name: 'Account', exact: true }).click();

    await expect(page).toHaveURL(/\/account\/$/);
    await expect(page.locator('#account-sign-out')).toBeVisible();
    await expect(page.locator('#account-name')).toHaveText('Sam Guest');
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`the menu's Guest line passes axe, ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.goto('/');
      await waitForAccount(page, 'guest');
      await accountButton(page).click();

      await expect(page.getByText(NOTE)).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });
  }
});

test.describe('everyone else', () => {
  test('an Owner arriving from sign-in stays on the account page', async ({
    page,
  }) => {
    await stubSignIn(page, 'owner');
    await page.goto('/account/?from=signin');

    await waitForAccount(page, 'owner');
    await expect(page).toHaveURL(/\/account\/\?from=signin$/);
    await expect(page.locator('#account-sign-out')).toBeVisible();
  });

  test('an Owner never sees the Guest line', async ({ page }) => {
    await stubSignIn(page, 'owner');
    await page.goto('/');
    await waitForAccount(page, 'owner');
    await accountButton(page).click();

    await expect(page.getByText(NOTE)).toHaveCount(0);
  });

  test('a signed-out visitor with the marker URL is not moved', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    await page.goto('/account/?from=signin');

    await expect(page.locator('#account-status')).toHaveText(
      'You are not signed in.',
    );
    await expect(page).toHaveURL(/\/account\/\?from=signin$/);
  });

  test('a Guest on the home page with the marker URL does not loop', async ({
    page,
  }) => {
    await stubSignIn(page, 'guest');
    await page.goto('/?from=signin');

    await waitForAccount(page, 'guest');
    await expect(page).toHaveURL(/\/\?from=signin$/);
  });
});
