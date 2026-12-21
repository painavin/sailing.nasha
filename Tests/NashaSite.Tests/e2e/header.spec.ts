/*
 * Module Name
 *
 *      header.spec.ts
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 5
 *      docs/architecture/site/site-design.md section 7.3
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      Tests: shows Sign in, coming back to the same page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page } from '@playwright/test';
import {
  accountButton,
  expect,
  expectNoAudienceLabels,
  expectNoBlockingAxeViolations,
  ignoreApi,
  personId,
  personName,
  siteTabs,
  stubSignIn,
  test,
  waitForAccount,
} from './support';

// The header in each sign-in state. /.auth/me and /api/me are stubbed, so this
// runs on any server. Hiding a tab is cosmetic; the route rules and NashaApi
// are the access control.
test.describe('signed out', () => {
  test.beforeEach(async ({ page }) => {
    await stubSignIn(page, 'signedOut');
  });

  test('shows Sign in, coming back to the same page', async ({ page }) => {
    await page.goto('/journal/');
    await waitForAccount(page, 'signedOut');

    await expect(
      page.getByRole('link', { name: 'Sign in', exact: true }),
    ).toHaveAttribute(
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

// Signed in with no role is a Guest, with the public's rights.
test.describe('signed in as a guest', () => {
  test.beforeEach(async ({ page }) => {
    await stubSignIn(page, 'guest');
  });

  test('sees neither Logbook nor Admin', async ({ page }) => {
    await page.goto('/');
    await waitForAccount(page, 'guest');

    await expect(
      siteTabs(page).getByRole('link', { name: /^Logbook/ }),
    ).toHaveCount(0);
    await expect(
      siteTabs(page).getByRole('link', { name: /^Admin/ }),
    ).toHaveCount(0);
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`the account page thanks them and offers Sign out, ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.goto('/account/');

      await expect(page.locator('#account-status')).toHaveText(
        "Thanks for signing up. You don't have access yet; Navin will give you a role. You can sign out below.",
      );
      await expect(page.locator('#account-sign-out')).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });
  }
});

// A Lookout includes Crew: it sees the Logbook tab, and never Admin.
test.describe('signed in as a lookout', () => {
  test.beforeEach(async ({ page }) => {
    await stubSignIn(page, 'lookout');
  });

  test('adds Logbook but not Admin', async ({ page }) => {
    await page.goto('/');
    await waitForAccount(page, 'lookout');

    await expect(
      siteTabs(page).getByRole('link', { name: /^Logbook/ }),
    ).toHaveAttribute('href', '/logbook/');
    await expect(
      siteTabs(page).getByRole('link', { name: /^Admin/ }),
    ).toHaveCount(0);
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
    await expect(
      page.getByRole('link', { name: 'Sign in', exact: true }),
    ).toHaveCount(0);
    await expect(
      siteTabs(page).getByRole('link', { name: /^Logbook/ }),
    ).toHaveAttribute('href', '/logbook/');
    await expect(
      siteTabs(page).getByRole('link', { name: /^Admin/ }),
    ).toHaveCount(0);
  });

  test('sees the crew Map, Passage and Play cards on Where we are', async ({
    page,
  }) => {
    // The cards are what is checked; the map and the legs behind them are not.
    await ignoreApi(
      page,
      '**/api/{basemap,tracking,vessels,public,public-files}/**',
    );
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');

    await expectNoAudienceLabels(page);
    await expect(
      page.getByRole('region', { name: 'Passages', exact: true }),
    ).toBeVisible();
    await expect(
      page.getByRole('region', { name: 'Play the voyage' }),
    ).toBeVisible();
    // The public cards are hidden for crew: only one Play card and no "Past
    // passages" card.
    await expect(
      page.getByRole('region', { name: 'Past passages', exact: true }),
    ).toHaveCount(0);
    await expect(
      page.getByRole('region', { name: 'Play the voyage' }),
    ).toHaveCount(1);
  });

  test('the menu names the role and links Account and Sign out', async ({
    page,
  }) => {
    await page.goto('/');
    await waitForAccount(page, 'crew');

    await accountButton(page).click();

    await expect(page.getByText('Signed in · Crew')).toBeVisible();
    await expect(
      page.getByRole('link', { name: 'Account', exact: true }),
    ).toHaveAttribute('href', '/account/');
    await expect(
      page.getByRole('link', { name: 'Sign out', exact: true }),
    ).toHaveAttribute('href', '/.auth/logout?post_logout_redirect_uri=/');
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
    await ignoreApi(page, '**/api/settings**'); // the settings behind the page are not what is checked
    await page.goto('/admin/');
    await waitForAccount(page, 'owner');

    await expect(siteTabs(page).locator('a[aria-current="page"]')).toHaveText(
      /^Admin/,
    );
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
    await expect(
      page.getByRole('link', { name: 'Account', exact: true }),
    ).toBeFocused();

    await page.keyboard.press('Escape');

    await expect(button).toHaveAttribute('aria-expanded', 'false');
    await expect(button).toBeFocused();
    await expect(
      page.getByRole('link', { name: 'Account', exact: true }),
    ).toBeHidden();
  });

  test('closes when focus moves past its last link', async ({ page }) => {
    await accountButton(page).click();
    await expect(
      page.getByRole('link', { name: 'Account', exact: true }),
    ).toBeFocused();

    await page.keyboard.press('Tab');
    await expect(
      page.getByRole('link', { name: 'Sign out', exact: true }),
    ).toBeFocused();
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

  test('shows the initial, keeping the name in the button and the menu', async ({
    page,
  }) => {
    await stubSignIn(page, 'crew');
    await page.goto('/');
    await waitForAccount(page, 'crew');

    const button = accountButton(page);
    await expect(button).toHaveAccessibleName(
      `Account menu, signed in as ${personName('crew')}`,
    );
    await expect(button.getByText('A', { exact: true })).toBeVisible();
    // Visually hidden (sr-only), which Playwright still counts as visible, so
    // measure it.
    const nameWidth = await button
      .getByText(personName('crew'), { exact: true })
      .evaluate((element) => element.getBoundingClientRect().width);
    expect(nameWidth).toBeLessThanOrEqual(1);

    await button.click();
    const menu = page.locator(
      `[id="${(await button.getAttribute('aria-controls')) ?? ''}"]`,
    );
    await expect(
      menu.getByText(personName('crew'), { exact: true }),
    ).toBeVisible();
  });
});

// The last check is remembered for the session, so a page draws the right tabs
// at first paint instead of popping them in. It is cosmetic; the server still
// checks every request.
const TAB_KEY = 'nasha.roles';

// Records which private tabs were visible when the document finished parsing,
// before any island ran its checks (those are held back by the stubs' delays in
// these tests).
async function recordTabsAtParse(page: Page): Promise<void> {
  await page.addInitScript(() => {
    document.addEventListener('DOMContentLoaded', () => {
      const shown = (href: string) =>
        document.querySelector<HTMLLIElement>(
          `nav[aria-label="Site"] li:has(a[href="${href}"])`,
        )?.hidden === false;
      (window as unknown as { tabsAtParse: unknown }).tabsAtParse = {
        logbook: shown('/logbook/'),
        admin: shown('/admin/'),
      };
    });
  });
}

async function tabsAtParse(
  page: Page,
): Promise<{ logbook: boolean; admin: boolean }> {
  return page.evaluate(
    () =>
      (
        window as unknown as {
          tabsAtParse: { logbook: boolean; admin: boolean };
        }
      ).tabsAtParse,
  );
}

test.describe('remembered tabs', () => {
  test('owner: Logbook and Admin are drawn at parse on every page, with both calls slow', async ({
    page,
  }) => {
    await stubSignIn(page, 'owner', { authMeMs: 1500, apiMeMs: 2000 });
    await recordTabsAtParse(page);

    // The first visit has nothing remembered, so it waits for the check, as
    // before.
    await page.goto('/');
    await waitForAccount(page, 'owner');
    await expect(
      siteTabs(page).getByRole('link', { name: /^Admin/ }),
    ).toBeVisible();

    for (const target of ['Journal', 'Home', 'Stats']) {
      await siteTabs(page)
        .getByRole('link', { name: target, exact: true })
        .click();
      await page.waitForLoadState('domcontentloaded');

      expect(await tabsAtParse(page), `after opening ${target}`).toEqual({
        logbook: true,
        admin: true,
      });
      // The slow answers arrive later and change nothing the visitor can see.
      await waitForAccount(page, 'owner');
      await expect(
        siteTabs(page).getByRole('link', { name: /^Logbook/ }),
      ).toBeVisible();
      await expect(
        siteTabs(page).getByRole('link', { name: /^Admin/ }),
      ).toBeVisible();
    }
  });

  test('crew: Logbook is drawn at parse and Admin never is', async ({
    page,
  }) => {
    await stubSignIn(page, 'crew', { authMeMs: 1500, apiMeMs: 2000 });
    await recordTabsAtParse(page);
    await page.goto('/');
    await waitForAccount(page, 'crew');

    await siteTabs(page)
      .getByRole('link', { name: 'Journal', exact: true })
      .click();
    await page.waitForLoadState('domcontentloaded');

    expect(await tabsAtParse(page)).toEqual({ logbook: true, admin: false });
    await waitForAccount(page, 'crew');
    await expect(
      siteTabs(page).getByRole('link', { name: /^Admin/ }),
    ).toHaveCount(0);
  });

  test('a remembered owner who is now crew is corrected when the check answers', async ({
    page,
  }) => {
    await stubSignIn(page, 'crew');
    await page.addInitScript(
      ([key, at]) => {
        sessionStorage.setItem(key, JSON.stringify({ roles: ['owner'], at }));
      },
      [TAB_KEY, Date.now()] as const,
    );
    await page.goto('/');
    await waitForAccount(page, 'crew');

    await expect(
      siteTabs(page).getByRole('link', { name: /^Logbook/ }),
    ).toBeVisible();
    await expect(
      siteTabs(page).getByRole('link', { name: /^Admin/ }),
    ).toHaveCount(0);
    const stored = await page.evaluate(
      (key) => sessionStorage.getItem(key),
      TAB_KEY,
    );
    expect(JSON.parse(stored ?? '{}')).toMatchObject({ roles: ['crew'] });
  });

  test('stores role names, a time and the display name, never an email or id', async ({
    page,
  }) => {
    await stubSignIn(page, 'owner');
    await page.goto('/');
    await waitForAccount(page, 'owner');

    const stored = await page.evaluate(
      (key) => sessionStorage.getItem(key),
      TAB_KEY,
    );
    expect(Object.keys(JSON.parse(stored ?? '{}') as object).sort()).toEqual([
      'at',
      'roles',
      'who',
    ]);
    expect(JSON.parse(stored ?? '{}')).toMatchObject({
      who: { name: personName('owner'), initial: 'D' },
    });
    expect(stored).not.toContain(personId('owner'));
  });

  test('signing out clears it before leaving, and the tabs go', async ({
    page,
  }) => {
    await stubSignIn(page, 'owner');
    // Static Web Apps isn't here, so answer the sign-out request with a page of
    // its own.
    await page.route('**/.auth/logout**', (route) =>
      route.fulfill({
        contentType: 'text/html',
        body: '<title>Signed out</title>',
      }),
    );
    await page.goto('/');
    await waitForAccount(page, 'owner');
    expect(
      await page.evaluate((key) => sessionStorage.getItem(key), TAB_KEY),
    ).not.toBeNull();

    await accountButton(page).click();
    await page.getByRole('link', { name: 'Sign out', exact: true }).click();

    await expect(page).toHaveTitle('Signed out');
    expect(
      await page.evaluate((key) => sessionStorage.getItem(key), TAB_KEY),
    ).toBeNull();
  });

  test('a signed-out answer clears a remembered entry and hides the tabs', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    await page.addInitScript(
      ([key, at]) => {
        sessionStorage.setItem(key, JSON.stringify({ roles: ['owner'], at }));
      },
      [TAB_KEY, Date.now()] as const,
    );
    await page.goto('/');
    await waitForAccount(page, 'signedOut');

    await expect(
      siteTabs(page).getByRole('link', { name: /^Logbook/ }),
    ).toHaveCount(0);
    await expect(
      siteTabs(page).getByRole('link', { name: /^Admin/ }),
    ).toHaveCount(0);
    expect(
      await page.evaluate((key) => sessionStorage.getItem(key), TAB_KEY),
    ).toBeNull();
  });

  const IGNORED = {
    expired: JSON.stringify({
      roles: ['owner'],
      at: Date.now() - 2 * 60 * 60 * 1000,
    }),
    'from the future': JSON.stringify({
      roles: ['owner'],
      at: Date.now() + 60 * 60 * 1000,
    }),
    'with an unknown role': JSON.stringify({
      roles: ['owner', 'root'],
      at: Date.now(),
    }),
    'not an array': JSON.stringify({ roles: 'owner', at: Date.now() }),
    'not JSON': '{owner',
  };
  for (const [label, value] of Object.entries(IGNORED)) {
    test(`an entry that is ${label} draws nothing`, async ({ page }) => {
      await stubSignIn(page, 'signedOut', { authMeMs: 1500 });
      await recordTabsAtParse(page);
      await page.addInitScript(
        ([key, entry]) => {
          sessionStorage.setItem(key, entry);
        },
        [TAB_KEY, value] as const,
      );
      await page.goto('/');
      await page.waitForLoadState('domcontentloaded');

      expect(await tabsAtParse(page)).toEqual({ logbook: false, admin: false });
    });
  }

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`axe finds no serious or critical violations with Logbook and Admin drawn, ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await stubSignIn(page, 'owner');
      await page.goto('/');
      await waitForAccount(page, 'owner');
      await expect(
        siteTabs(page).getByRole('link', { name: /^Admin/ }),
      ).toBeVisible();

      await expectNoBlockingAxeViolations(page);
    });
  }
});

// A slow /api/me (a cold start, a hang) must not leave a signed-in person
// looking signed out.
test.describe('a slow /api/me', () => {
  test('shows the account button from /.auth/me before /api/me answers, then keeps it', async ({
    page,
  }) => {
    await stubSignIn(page, 'crew', { apiMeMs: 3000 });
    await page.goto('/');

    // Well inside the 3 s hold, so /api/me has not answered yet.
    await expect(accountButton(page)).toBeVisible({ timeout: 2000 });
    await expect(
      page.getByRole('link', { name: 'Sign in', exact: true }),
    ).toHaveCount(0);
    await expect(accountButton(page)).toContainText(personName('crew'));
  });

  test('a returning signed-in visitor never sees Sign in while checking', async ({
    page,
  }) => {
    await page.addInitScript((key) => {
      sessionStorage.setItem(
        key,
        JSON.stringify({ roles: ['crew'], at: Date.now() }),
      );
    }, TAB_KEY);
    await stubSignIn(page, 'crew', { authMeMs: 1500, apiMeMs: 1500 });
    await page.goto('/');

    await expect(page.locator('[data-account-checking]')).toBeHidden();
    await expect(accountButton(page)).toBeVisible();
  });

  test('a remembered sign-in that turns out to be signed out shows Sign in', async ({
    page,
  }) => {
    await page.addInitScript((key) => {
      sessionStorage.setItem(
        key,
        JSON.stringify({ roles: ['crew'], at: Date.now() }),
      );
    }, TAB_KEY);
    await stubSignIn(page, 'signedOut');
    await page.goto('/');

    await expect(
      page.getByRole('link', { name: 'Sign in', exact: true }),
    ).toBeVisible();
  });
});
