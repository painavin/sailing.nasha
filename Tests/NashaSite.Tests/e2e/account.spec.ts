/*
 * Module Name
 *
 *      account.spec.ts
 *
 * Abstract
 *
 *      Tests: shows the email directly under the name for ${state}.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page } from '@playwright/test';
import {
  expect,
  expectNoBlockingAxeViolations,
  ignoreApi,
  personName,
  stubSignIn,
  test,
} from './support';

// The account page's email line comes from /.auth/me only (the person's own
// address, never the API).
const GUID_NAME = '00000000-0000-4000-8000-00000000d001';
const LONG_ADDRESS =
  'a.very.long.address.that.keeps.going.for.a.while@a-rather-long-domain-name.example.com';

async function withClaims(
  page: Page,
  state: 'owner' | 'guest',
  userDetails: string,
  claims: { typ: string; val: string }[],
): Promise<void> {
  await stubSignIn(page, state);
  // The Pushover section asks for the person's status; these specs are not
  // about it (account-pushover.spec.ts is).
  await ignoreApi(page, '**/api/alerts/**');
  // Registered after the stub, so it answers first.
  await page.route('**/.auth/me', async (route) => {
    await route.fulfill({
      json: {
        clientPrincipal: {
          identityProvider: 'entra',
          userId: 'e2e',
          userDetails,
          userRoles: ['anonymous', 'authenticated', state],
          claims: [{ typ: 'name', val: personName(state) }, ...claims],
        },
      },
    });
  });
}

for (const state of ['owner', 'guest'] as const) {
  test(`shows the email directly under the name for ${state}`, async ({
    page,
  }) => {
    await withClaims(page, state, GUID_NAME, [
      { typ: 'email', val: `${state}@example.com` },
    ]);
    await page.goto('/account/');

    const name = page.locator('#account-name');
    const email = page.locator('#account-email');
    await expect(name).toHaveText(personName(state));
    await expect(email).toHaveText(`${state}@example.com`);
    await expect(page.locator('#account-email-label')).toHaveText('Email');
    const nameBox = await name.boundingBox();
    const emailBox = await email.boundingBox();
    expect(emailBox?.y ?? 0).toBeGreaterThan(nameBox?.y ?? 0);
    await expect(page.locator('#account-email a')).toHaveCount(0);
  });
}

test('shows userDetails when it is an address', async ({ page }) => {
  await withClaims(page, 'owner', 'me@example.com', []);
  await page.goto('/account/');

  await expect(page.locator('#account-email')).toHaveText('me@example.com');
});

test('shows no line when only a tenant GUID sign-in name exists', async ({
  page,
}) => {
  await withClaims(page, 'owner', `${GUID_NAME}@nasha.onmicrosoft.com`, []);
  await page.goto('/account/');

  await expect(page.locator('#account-name')).toHaveText(personName('owner'));
  await expect(page.locator('#account-email')).toBeHidden();
  await expect(page.locator('#account-email-label')).toBeHidden();
  await expect(page.getByText(`${GUID_NAME}@nasha`)).toHaveCount(0);
});

test('shows no line when no address exists', async ({ page }) => {
  await stubSignIn(page, 'owner');
  await ignoreApi(page, '**/api/alerts/**');
  await page.goto('/account/');

  await expect(page.locator('#account-name')).toHaveText(personName('owner'));
  await expect(page.locator('#account-email')).toBeHidden();
});

test('a long address wraps with no sideways scroll at 375 px', async ({
  page,
}) => {
  await page.setViewportSize({ width: 375, height: 800 });
  await withClaims(page, 'owner', GUID_NAME, [
    { typ: 'email', val: LONG_ADDRESS },
  ]);
  await page.goto('/account/');

  await expect(page.locator('#account-email')).toHaveText(LONG_ADDRESS);
  const overflow = await page.evaluate(
    () =>
      document.documentElement.scrollWidth -
      document.documentElement.clientWidth,
  );
  expect(overflow).toBeLessThanOrEqual(0);
});

for (const colorScheme of ['light', 'dark'] as const) {
  test(`has no blocking axe violations with the email shown, ${colorScheme} theme`, async ({
    page,
  }) => {
    await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
    await withClaims(page, 'owner', GUID_NAME, [
      { typ: 'email', val: LONG_ADDRESS },
    ]);
    await page.goto('/account/');

    await expect(page.locator('#account-email')).toBeVisible();
    await expectNoBlockingAxeViolations(page);
  });
}
