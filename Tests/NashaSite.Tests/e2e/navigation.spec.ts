/*
 * Module Name
 *
 *      navigation.spec.ts
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md section 8
 *      docs/architecture/site/public-site-values.md section 1
 *
 * Abstract
 *
 *      Tests: each public tab opens its own page and is marked current.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import {
  sampleChanges,
  sampleResponse,
} from '../unit/components/admin/settings/fixtures';
import {
  expect,
  expectNoAudienceLabels,
  expectNoBlockingAxeViolations,
  ignoreApi,
  PUBLIC_PAGES,
  siteTabs,
  stubSignIn,
  test,
  waitForAccount,
} from './support';

// One real page per tab, so links, Back and bookmarks work without a router.
test.describe('tab navigation', () => {
  test.beforeEach(async ({ page }) => {
    await stubSignIn(page, 'signedOut');
    await ignoreApi(page, '**/api/public/passages'); // Where we are asks; these tests are about the tabs
  });

  test('each public tab opens its own page and is marked current', async ({
    page,
  }) => {
    await page.goto('/');

    for (const target of PUBLIC_PAGES) {
      await siteTabs(page)
        .getByRole('link', { name: target.tab, exact: true })
        .click();

      await expect(page).toHaveURL(target.path);
      await expect(page).toHaveTitle(target.title);
      await expect(page.locator('h1')).toHaveCount(1);
      const current = siteTabs(page).locator('a[aria-current="page"]');
      await expect(current).toHaveCount(1);
      await expect(current).toHaveText(target.tab);
    }
  });

  test('Back returns to the previous tab', async ({ page }) => {
    await page.goto('/');
    await siteTabs(page)
      .getByRole('link', { name: 'Stats', exact: true })
      .click();
    await expect(page).toHaveURL('/stats/');

    await page.goBack();

    await expect(page).toHaveURL('/');
    await expect(siteTabs(page).locator('a[aria-current="page"]')).toHaveText(
      'Home',
    );
  });

  test('pages outside the tabs mark no tab current', async ({ page }) => {
    await page.goto('/privacy/');

    await expect(siteTabs(page).locator('a[aria-current="page"]')).toHaveCount(
      0,
    );
  });

  test('the tabs are reachable and followed with the keyboard', async ({
    page,
  }) => {
    await page.goto('/');
    const journal = siteTabs(page).getByRole('link', {
      name: 'Journal',
      exact: true,
    });

    let reached = false;
    for (let tabIdx = 0; tabIdx < 30 && !reached; tabIdx++) {
      await page.keyboard.press('Tab');
      reached = await journal.evaluate(
        (element) => element === document.activeElement,
      );
    }
    expect(reached, 'Journal tab not focused within 30 Tab presses').toBe(true);

    await page.keyboard.press('Enter');
    await expect(page).toHaveURL('/journal/');
  });

  test('Where we are names a region and shows no exact position', async ({
    page,
  }) => {
    // CI has no API behind the site: the public passages are answered here,
    // empty.
    await page.route('**/api/public/passages', (route) =>
      route.fulfill({ json: { type: 'FeatureCollection', features: [] } }),
    );
    // The heading is the computed region of the last public GPS fix, from the
    // public site answer.
    await page.route('**/api/public/site', (route) =>
      route.fulfill({
        json: {
          generalPlans: '',
          cruisingRegion: 'Florida and Bahamas',
          region: 'Florida',
          geoNamesPublic: false,
          geoNamesPrivate: false,
          seamapPublic: false,
          seamapPrivate: false,
          version: 'nav00001',
        },
      }),
    );
    await page.goto('/where-we-are/');

    await expect(page.getByRole('heading', { level: 1 })).toHaveText(
      'Somewhere in Florida',
    );
    await expect(
      page.getByText('Past passages are drawn as lines on the map'),
    ).toBeVisible();
    await expect(
      page.getByText('only after we’ve left it and moved on'),
    ).toBeVisible();
    await expect(page.getByText('never a point', { exact: false })).toHaveCount(
      0,
    );
    await expectNoAudienceLabels(page);
    await expect(
      page.getByText('No passages yet.').filter({ visible: true }).first(),
    ).toBeVisible();
    await expect(
      page.getByRole('region', { name: 'Last known GPS fix' }),
    ).toHaveCount(0);
  });
});

test.describe('the phone tab bar', () => {
  test.use({ viewport: { width: 390, height: 844 } });

  test.beforeEach(async ({ page }) => {
    await stubSignIn(page, 'signedOut');
    await ignoreApi(page, '**/api/public/passages');
  });

  test('scrolls sideways, with an arrow on the side that has more', async ({
    page,
  }) => {
    await page.goto('/');
    await waitForAccount(page, 'signedOut');
    const nav = siteTabs(page);
    const row = nav.locator('ul');

    const overflows = await row.evaluate(
      (element) => element.scrollWidth > element.clientWidth,
    );
    test.skip(!overflows, 'the six public tabs fit at this width');

    await expect(nav).toHaveClass(/\bmore-r\b/);
    await expect(nav).not.toHaveClass(/\bmore-l\b/);
    await expect(nav.locator('.edge-r')).toHaveCSS('opacity', '1');
    await expect(nav.locator('.edge-l')).toHaveCSS('opacity', '0');

    await row.evaluate((element) => {
      element.scrollLeft = element.scrollWidth;
    });

    await expect(nav).toHaveClass(/\bmore-l\b/);
    await expect(nav).not.toHaveClass(/\bmore-r\b/);
    await expect(nav.locator('.edge-r')).toHaveCSS('opacity', '0');
    await expect(nav.locator('.edge-l')).toHaveCSS('opacity', '1');
  });

  test('shows a tab cut off at the edge, and the arrow scrolls', async ({
    page,
  }) => {
    await page.goto('/');
    await waitForAccount(page, 'signedOut');
    const nav = siteTabs(page);
    const row = nav.locator('ul');
    test.skip(
      !(await row.evaluate((el) => el.scrollWidth > el.clientWidth)),
      'the six public tabs fit at this width',
    );

    const cutOff = await row.evaluate((element) => {
      const edge = element.getBoundingClientRect().right;
      return [...element.children].some((tab) => {
        const box = tab.getBoundingClientRect();
        return box.left < edge && box.right > edge;
      });
    });
    expect(cutOff).toBe(true);

    await nav.locator('.edge-r').click();
    await expect(nav).toHaveClass(/\bmore-l\b/);
  });

  test('with reduced motion the arrow still scrolls, instantly, with no fade', async ({
    page,
  }) => {
    await page.emulateMedia({ reducedMotion: 'reduce' });
    await page.goto('/');
    await waitForAccount(page, 'signedOut');
    const nav = siteTabs(page);
    const row = nav.locator('ul');
    test.skip(
      !(await row.evaluate((el) => el.scrollWidth > el.clientWidth)),
      'the six public tabs fit at this width',
    );

    await expect(nav.locator('.edge-r')).toHaveCSS('transition-duration', '0s');
    await nav.locator('.edge-r').click();
    // An instant scroll has landed by the next frame; a smooth one has not.
    const moved = await row.evaluate(
      (element) =>
        new Promise<number>((resolve) =>
          requestAnimationFrame(() => {
            resolve(element.scrollLeft);
          }),
        ),
    );
    expect(moved).toBeGreaterThan(0);
    await expect(nav).toHaveClass(/\bmore-l\b/);
  });

  test('keeps a fade on the arrows when motion is allowed', async ({
    page,
  }) => {
    await page.emulateMedia({ reducedMotion: 'no-preference' });
    await page.goto('/');
    await expect(siteTabs(page).locator('.edge-r')).toHaveCSS(
      'transition-duration',
      '0.15s',
    );
  });

  test('keeps the arrows out of the keyboard order and the tabs reachable', async ({
    page,
  }) => {
    await page.goto('/');
    await waitForAccount(page, 'signedOut');
    const nav = siteTabs(page);

    for (const edge of ['.edge-l', '.edge-r']) {
      await expect(nav.locator(edge)).toHaveAttribute('aria-hidden', 'true');
      await expect(nav.locator(edge)).toHaveAttribute('tabindex', '-1');
    }
    const links = nav.getByRole('link');
    await links.last().focus();
    await expect(links.last()).toBeFocused();
    await expect(links.last()).toBeInViewport();
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`the tab bar scrolled to the right passes axe, ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.goto('/');
      await waitForAccount(page, 'signedOut');
      const row = siteTabs(page).locator('ul');
      await row.evaluate((element) => {
        element.scrollLeft = element.scrollWidth;
      });
      await expect(siteTabs(page).locator('.edge-l')).toHaveCSS('opacity', '1');

      await expectNoBlockingAxeViolations(page);
    });
  }

  test('never scrolls the page itself sideways', async ({ page }) => {
    for (const target of PUBLIC_PAGES) {
      await page.goto(target.path);

      const scrolls = await page.evaluate(
        () =>
          document.documentElement.scrollWidth >
          document.documentElement.clientWidth,
      );
      expect(scrolls, target.path).toBe(false);
    }
  });

  test('scrolls the current tab into view', async ({ page }) => {
    await page.goto('/our-story/');

    await expect(
      siteTabs(page).locator('a[aria-current="page"]'),
    ).toBeInViewport();
  });

  test('keeps every tab at least 48 px tall', async ({ page }) => {
    await page.goto('/');

    for (const box of await siteTabs(page)
      .getByRole('link')
      .evaluateAll((links) =>
        links.map((link) => link.getBoundingClientRect().height),
      )) {
      expect(box).toBeGreaterThanOrEqual(48);
    }
  });
});

for (const colorScheme of ['light', 'dark'] as const) {
  test.describe(`axe, ${colorScheme} theme`, () => {
    for (const target of [
      ...PUBLIC_PAGES,
      { path: '/admin/' },
      { path: '/privacy/' },
    ]) {
      test(`finds no serious or critical violations on ${target.path}`, async ({
        page,
      }) => {
        await stubSignIn(
          page,
          target.path === '/admin/' ? 'owner' : 'signedOut',
        );
        // The pages that load data are checked with it on screen, not with
        // their failure message.
        await page.route('**/api/public/passages', (route) =>
          route.fulfill({ json: { type: 'FeatureCollection', features: [] } }),
        );
        await page.route('**/api/settings**', (route) =>
          route.fulfill({
            json: route.request().url().endsWith('/changes')
              ? { changes: sampleChanges }
              : sampleResponse(),
          }),
        );
        await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
        await page.goto(target.path);
        await waitForAccount(
          page,
          target.path === '/admin/' ? 'owner' : 'signedOut',
        );

        await expectNoBlockingAxeViolations(page);
      });
    }
  });
}
