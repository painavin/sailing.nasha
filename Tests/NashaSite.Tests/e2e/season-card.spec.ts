/*
 * Module Name
 *
 *      season-card.spec.ts
 *
 * Reference
 *
 *      docs/architecture/boat/boat-data.md section 1
 *
 * Abstract
 *
 *      Tests: a first visit shows nothing, then the text once the answer
 *      arrives.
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
  stubSignIn,
  test,
} from './support';

// The general plans text comes from GET /api/public/site and is kept in
// localStorage. CI has no API, so each test stubs it.
const KEY = 'nasha.publicSite';
const OLD = 'Cached: waiting on weather.';
const NEW = 'Heading south when the weather allows.';

function cached(text: string, fetchedAt: number): string {
  return JSON.stringify({
    schema: 2,
    version: 'cached01',
    fetchedAt,
    values: { generalPlans: text, cruisingRegion: '', region: '' },
  });
}

async function seedCache(
  page: Page,
  text: string,
  fetchedAt: number,
): Promise<void> {
  await page.addInitScript(
    ([key, value]) => {
      if (window.localStorage.getItem(key) === null)
        window.localStorage.setItem(key, value);
    },
    [KEY, cached(text, fetchedAt)] as const,
  );
}

async function stubSite(
  page: Page,
  answer:
    | {
        generalPlans: string;
        version: string;
        cruisingRegion?: string;
        region?: string;
      }
    | 'fail',
  hold?: Promise<void>,
): Promise<{ calls: () => number }> {
  let calls = 0;
  await page.route('**/api/public/site', async (route) => {
    calls += 1;
    await hold;
    if (answer === 'fail') {
      await route.fulfill({
        status: 500,
        json: { title: 'Unavailable', status: 500 },
      });
    } else {
      await route.fulfill({ json: answer });
    }
  });
  return { calls: () => calls };
}

const planText = (page: Page) => page.getByTestId('general-plans');

test.describe('Where we are: the season card general plans', () => {
  test.beforeEach(async ({ page }) => {
    await stubSignIn(page, 'signedOut');
    // The page also asks for the public passages; this spec is not about them.
    await page.route('**/api/public/passages', (route) =>
      route.fulfill({
        json: {
          type: 'FeatureCollection',
          features: [],
          privacyRulesOff: false,
        },
      }),
    );
  });

  test('a first visit shows nothing, then the text once the answer arrives', async ({
    page,
  }) => {
    let release: () => void = () => undefined;
    const hold = new Promise<void>((resolve) => (release = resolve));
    await stubSite(page, { generalPlans: NEW, version: 'v1' }, hold);
    await page.goto('/where-we-are/');
    await expect(
      page.getByRole('heading', { name: 'This season' }),
    ).toBeVisible();
    await expect(
      page.getByText('General plans', { exact: true }),
    ).toBeVisible();
    await expect(planText(page)).toHaveCount(0);
    release();
    await expect(planText(page)).toHaveText(NEW);
    await expect(
      page.getByText('General plans', { exact: true }),
    ).toBeVisible();
  });

  test('the cached value shows at once, then is replaced by the answer', async ({
    page,
  }) => {
    let release: () => void = () => undefined;
    const hold = new Promise<void>((resolve) => (release = resolve));
    await seedCache(page, OLD, Date.now() - 10 * 60_000);
    await stubSite(page, { generalPlans: NEW, version: 'v2' }, hold);
    await page.goto('/where-we-are/');
    await expect(planText(page)).toHaveText(OLD);
    release();
    await expect(planText(page)).toHaveText(NEW);
  });

  test('a cached answer under a minute old is not asked for again', async ({
    page,
  }) => {
    await seedCache(page, OLD, Date.now() - 5_000);
    const site = await stubSite(page, { generalPlans: NEW, version: 'v3' });
    await page.goto('/where-we-are/');
    await page.waitForLoadState('networkidle');
    await expect(planText(page)).toHaveText(OLD);
    expect(site.calls()).toBe(0);
  });

  test('an empty text from the server shows nothing and is remembered as empty', async ({
    page,
  }) => {
    await seedCache(page, OLD, Date.now() - 10 * 60_000);
    await stubSite(page, { generalPlans: '', version: 'v4' });
    await page.goto('/where-we-are/');
    await expect(planText(page)).toHaveCount(0);
    await expect(
      page.getByText('General plans', { exact: true }),
    ).toBeVisible();
    // The text disappears before the store is written, so wait for the stored
    // answer, not the text.
    await expect
      .poll(async () => {
        const stored = await page.evaluate(
          (key) => window.localStorage.getItem(key),
          KEY,
        );
        return (JSON.parse(stored ?? '{}') as { values?: unknown }).values;
      })
      .toEqual({
        generalPlans: '',
        cruisingRegion: '',
        region: '',
        geoNamesPublic: false,
        geoNamesPrivate: false,
        seamapPublic: false,
        seamapPrivate: false,
      });
  });

  test('the cruising region shows the Owner text verbatim, with the new caption', async ({
    page,
  }) => {
    await stubSite(page, {
      generalPlans: '',
      cruisingRegion: 'Florida and Bahamas',
      region: 'Region A',
      version: 'v9',
    });
    await page.goto('/where-we-are/');
    const card = page.locator('section[aria-labelledby=season-heading]');
    await expect(card).toContainText('Florida and Bahamas');
    await expect(card).toContainText(
      'Our cruising region. We share the area we’re in, and sometimes the actual spot.',
    );
    // The heading is the computed region, never the setting.
    await expect(page.getByRole('heading', { level: 1 })).toHaveText(
      'Somewhere in Region A',
    );
  });

  test('an empty cruising region or a failed call shows Being planned and a plain heading', async ({
    page,
  }) => {
    await stubSite(page, {
      generalPlans: '',
      cruisingRegion: '',
      region: '',
      version: 'v10',
    });
    await page.goto('/where-we-are/');
    const card = page.locator('section[aria-labelledby=season-heading]');
    await expect(card).toContainText('Being planned.');
    await expect(page.getByRole('heading', { level: 1 })).toHaveText(
      'Where we are',
    );
  });

  test('a first visit whose call fails shows Being planned, never a built-in region', async ({
    page,
  }) => {
    await stubSite(page, 'fail');
    await page.goto('/where-we-are/');
    const card = page.locator('section[aria-labelledby=season-heading]');
    await expect(card).toContainText('Being planned.');
    await expect(card).not.toContainText('Florida');
    await expect(page.getByRole('heading', { level: 1 })).toHaveText(
      'Where we are',
    );
  });

  test('a 280-character string with no break never overflows the card at 375 px', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 375, height: 800 });
    await stubSite(page, { generalPlans: 'W'.repeat(280), version: 'v8' });
    await page.goto('/where-we-are/');
    await expect(planText(page)).toHaveText('W'.repeat(280));
    const overflow = await page.evaluate(() => {
      const card = document.querySelector(
        'section[aria-labelledby=season-heading]',
      );
      const text = document.querySelector('[data-testid=general-plans]');
      if (!card || !text) return null;
      return {
        card: card.scrollWidth > card.clientWidth,
        text: text.scrollWidth > text.clientWidth,
        page:
          document.documentElement.scrollWidth >
          document.documentElement.clientWidth,
      };
    });
    expect(overflow).toEqual({ card: false, text: false, page: false });
  });

  test('a failed call keeps the cached text and shows no error', async ({
    page,
  }) => {
    await seedCache(page, OLD, Date.now() - 10 * 60_000);
    const site = await stubSite(page, 'fail');
    await page.goto('/where-we-are/');
    await expect.poll(() => site.calls()).toBeGreaterThan(0);
    await expect(planText(page)).toHaveText(OLD);
    await expect(
      page
        .locator('section[aria-labelledby=season-heading]')
        .getByRole('alert'),
    ).toHaveCount(0);
  });

  test('the text is plain text: markup in it is never built into elements', async ({
    page,
  }) => {
    await stubSite(page, {
      generalPlans: '<b>bold</b> <a href="https://example.com">link</a>',
      version: 'v5',
    });
    await page.goto('/where-we-are/');
    await expect(planText(page)).toContainText('<b>bold</b>');
    await expect(planText(page).locator('b, a')).toHaveCount(0);
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`axe finds no serious or critical violations with the text shown, ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme });
      await stubSite(page, { generalPlans: NEW, version: 'v6' });
      await page.goto('/where-we-are/');
      await expect(planText(page)).toHaveText(NEW);
      await expectNoBlockingAxeViolations(page);
    });
  }

  test('another page warms the cache, so this one shows the text at first paint', async ({
    page,
  }) => {
    await stubSite(page, { generalPlans: NEW, version: 'v7' });
    await page.goto('/our-story/');
    await expect
      .poll(() =>
        page.evaluate((key) => window.localStorage.getItem(key) !== null, KEY),
      )
      .toBe(true);
    await page.goto('/where-we-are/');
    await expect(planText(page)).toHaveText(NEW);
  });
});
