/*
 * Module Name
 *
 *      visits.spec.ts
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 3
 *      docs/architecture/common/visit-telemetry.md section 5
 *      docs/architecture/common/visit-telemetry.md section 9
 *
 * Abstract
 *
 *      Tests: every page sends the open beacon, the Stats visits card draws for
 *      the Owner only and asks for no
 *      visit data before sign-in, and the privacy page tells what is recorded.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page, Request } from '@playwright/test';
import {
  expect,
  expectNoBlockingAxeViolations,
  ignoreApi,
  stubSignIn,
  test,
  type SignInState,
} from './support';

const STATS = {
  available: true,
  periods: [
    {
      period: 'today',
      visits: 3,
      botVisits: 1,
      averageSeconds: 61,
      totalSeconds: 183,
      topPages: [{ name: '/our-story/', visits: 2 }],
      topPlaces: [
        { city: 'Miami', region: 'Florida', country: 'US', visits: 2 },
      ],
    },
    {
      period: '7d',
      visits: 20,
      botVisits: 4,
      averageSeconds: 45,
      totalSeconds: 900,
      topPages: [{ name: '/', visits: 12 }],
      topPlaces: [
        { city: 'Seattle', region: 'Washington', country: 'US', visits: 9 },
      ],
    },
    {
      period: '30d',
      visits: 80,
      botVisits: 9,
      averageSeconds: 50,
      totalSeconds: 4000,
      topPages: [],
      topPlaces: [],
    },
  ],
  latest: [
    {
      at: '2026-12-17T15:00:00Z',
      city: 'Miami',
      region: 'Florida',
      country: 'US',
      path: '/stats/',
      visibleSeconds: 12,
      isBot: false,
    },
  ],
  latestNext: null,
  lifetime: {
    visits: 500,
    totalSeconds: 9000,
    lastRolledAt: '2026-12-17T00:10:00Z',
    regions: [
      {
        country: 'US',
        region: 'Florida',
        visits: 400,
        totalSeconds: 7000,
        pages: [{ path: '/our-story/', visits: 300, totalSeconds: 4000 }],
      },
    ],
  },
};

// The beacon bodies a page posts, in order.
async function recordBeacons(
  page: Page,
): Promise<() => Record<string, unknown>[]> {
  const bodies: Record<string, unknown>[] = [];
  await page.route('**/api/visits', async (route) => {
    const request: Request = route.request();
    bodies.push(request.postDataJSON() as Record<string, unknown>);
    await route.fulfill({ status: 204 });
  });
  return () => bodies;
}

async function stubStats(
  page: Page,
  answer: object | 404 | 500,
): Promise<{ calls: () => number }> {
  let calls = 0;
  await page.route('**/api/stats/visits', async (route) => {
    calls += 1;
    if (typeof answer === 'number') {
      await route.fulfill({
        status: answer,
        json: { title: 'No', status: answer },
      });
    } else {
      await route.fulfill({ json: answer });
    }
  });
  await ignoreApi(page, '**/api/vessels/*/logbook/settings');
  return { calls: () => calls };
}

test('a page sends open with its path, then leave with the visible time', async ({
  page,
}) => {
  const bodies = await recordBeacons(page);
  await stubSignIn(page, 'signedOut');
  await page.goto('/our-story/?utm=x#top');
  await expect.poll(() => bodies().length).toBe(1);
  expect(bodies()[0]).toMatchObject({ kind: 'open', path: '/our-story/' });

  await page.evaluate(() => {
    window.dispatchEvent(new Event('pagehide'));
    window.dispatchEvent(new Event('pagehide'));
  });
  await expect.poll(() => bodies().length).toBe(2);
  expect(bodies()[1]).toMatchObject({ kind: 'leave' });
  expect(bodies()[1]?.visitId).toBe(bodies()[0]?.visitId);
  expect(typeof bodies()[1]?.visibleMs).toBe('number');
});

test('the beacon sets no cookie and writes no storage of its own', async ({
  page,
}) => {
  await recordBeacons(page);
  await stubSignIn(page, 'signedOut');
  await page.goto('/privacy/');
  await page.waitForLoadState('networkidle');
  expect(await page.context().cookies()).toEqual([]);
  const keys = await page.evaluate(() => [
    ...Object.keys(window.localStorage),
    ...Object.keys(window.sessionStorage),
  ]);
  expect(keys.filter((key) => /visit|beacon/i.test(key))).toEqual([]);
});

// n visits a minute apart, newest first, the first one at startMinute.
function lines(count: number, startMinute: number) {
  return Array.from({ length: count }, (_unused, visitIdx) => ({
    at: new Date(
      Date.UTC(2026, 11, 17, 15, 0) - (startMinute + visitIdx) * 60_000,
    ).toISOString(),
    city: 'Miami',
    region: 'Florida',
    country: 'US',
    path: `/page-${(startMinute + visitIdx).toString()}/`,
    visibleSeconds: 5,
    isBot: false,
  }));
}

test('older visits load 20 at a time, by button, and then the list ends', async ({
  page,
}) => {
  const asked: string[] = [];
  await stubStats(page, {
    ...STATS,
    latest: lines(20, 0),
    latestNext: lines(1, 19)[0]?.at,
  });
  await page.route('**/api/stats/visits/latest*', async (route) => {
    const before = new URL(route.request().url()).searchParams.get('before');
    asked.push(before ?? '');
    const second = asked.length === 2;
    await route.fulfill({
      json: second
        ? { lines: lines(5, 40), next: null }
        : { lines: lines(20, 20), next: lines(1, 39)[0]?.at },
    });
  });
  await stubSignIn(page, 'owner');
  await page.goto('/stats/');
  const card = page.locator('[data-visits-card]');
  const rows = card
    .getByRole('table', { name: /Latest visits/ })
    .locator('tbody tr');
  await expect(rows).toHaveCount(20);
  await expect(
    card.getByRole('table', { name: /Latest visits/ }),
  ).not.toHaveText(/Latest \d+ visits/);

  await card.getByRole('button', { name: 'Load older visits' }).click();
  await expect(rows).toHaveCount(40);
  expect(asked[0]).toBe(lines(1, 19)[0]?.at);

  await card.getByRole('button', { name: 'Load older visits' }).click();
  await expect(rows).toHaveCount(45);
  await expect(card).toContainText('That is every visit in the last 90 days');
  await expect(
    card.getByRole('button', { name: 'Load older visits' }),
  ).toHaveCount(0);
});

test('the latest visits and the lifetime regions scroll inside the card, and scrolling loads older visits', async ({
  page,
}) => {
  const regions = Array.from({ length: 30 }, (_, regionIdx) => ({
    country: 'US',
    region: `Region ${regionIdx.toString()}`,
    visits: 10,
    totalSeconds: 100,
    pages: [{ path: '/', visits: 10, totalSeconds: 100 }],
  }));
  await stubStats(page, {
    ...STATS,
    latest: lines(20, 0),
    latestNext: lines(1, 19)[0]?.at,
    lifetime: { ...STATS.lifetime, regions },
  });
  await page.route('**/api/stats/visits/latest*', (route) =>
    route.fulfill({ json: { lines: lines(20, 20), next: null } }),
  );
  await stubSignIn(page, 'owner');
  await page.goto('/stats/');
  const card = page.locator('[data-visits-card]');
  const latest = card.getByRole('region', { name: 'Latest visits, scrolls' });
  const lifetime = card.getByRole('region', {
    name: 'Lifetime, by region, scrolls',
  });
  const rows = latest.locator('tbody tr');
  await expect(rows).toHaveCount(20);

  for (const box of [latest, lifetime]) {
    const sizes = await box.evaluate((element) => ({
      shown: element.clientHeight,
      whole: element.scrollHeight,
    }));
    expect(sizes.shown).toBeLessThanOrEqual(400);
    expect(sizes.whole).toBeGreaterThan(sizes.shown);
  }

  // Scrolling the box to its end loads older visits; the box stays as tall.
  const before = await latest.evaluate((element) => element.clientHeight);
  await latest.evaluate((element) => {
    element.scrollTop = element.scrollHeight;
  });
  await expect(rows).toHaveCount(40);
  expect(await latest.evaluate((element) => element.clientHeight)).toBe(before);
  await expect(card).toContainText('That is every visit in the last 90 days');
});

test('a failed load of older visits says so and Try again loads them', async ({
  page,
}) => {
  await stubStats(page, {
    ...STATS,
    latest: lines(20, 0),
    latestNext: lines(1, 19)[0]?.at,
  });
  let calls = 0;
  await page.route('**/api/stats/visits/latest*', async (route) => {
    calls += 1;
    await (calls === 1
      ? route.fulfill({ status: 500, json: { title: 'No', status: 500 } })
      : route.fulfill({ json: { lines: lines(3, 20), next: null } }));
  });
  await stubSignIn(page, 'owner');
  await page.goto('/stats/');
  const card = page.locator('[data-visits-card]');
  await card.getByRole('button', { name: 'Load older visits' }).click();
  await expect(card.getByRole('alert')).toContainText('could not be loaded');
  await card.getByRole('button', { name: 'Try again' }).click();
  await expect(
    card.getByRole('table', { name: /Latest visits/ }).locator('tbody tr'),
  ).toHaveCount(23);
});

const NOT_OWNER: SignInState[] = ['signedOut', 'guest', 'crew', 'editor'];

for (const state of NOT_OWNER) {
  test(`the visits card is not drawn for ${state}`, async ({ page }) => {
    const stats = await stubStats(page, 404);
    await stubSignIn(page, state);
    await page.goto('/stats/');
    await page.waitForLoadState('networkidle');
    await expect(
      page.getByRole('heading', { name: 'Visits to this site' }),
    ).toHaveCount(0);
    // Asked only after the role is known to be Owner.
    expect(stats.calls()).toBe(0);
  });
}

test('a 404 from the stats route draws nothing for an Owner either', async ({
  page,
}) => {
  await stubStats(page, 404);
  await stubSignIn(page, 'owner');
  await page.goto('/stats/');
  await page.waitForLoadState('networkidle');
  await expect(
    page.getByRole('heading', { name: 'Visits to this site' }),
  ).toHaveCount(0);
});

test('the Owner sees periods, latest visits and lifetime regions', async ({
  page,
}) => {
  await stubStats(page, STATS);
  await stubSignIn(page, 'owner');
  await page.goto('/stats/');
  const card = page.locator('[data-visits-card]');
  await expect(
    card.getByRole('heading', { name: 'Visits to this site' }),
  ).toBeVisible();
  await expect(
    card.getByText('Last 7 days: average 45 s a page'),
  ).toBeVisible();
  await expect(
    card.getByRole('table', { name: /Latest visits/ }),
  ).toContainText('/stats/');
  await card.getByLabel('Today').check();
  await expect(
    card.getByRole('table', { name: /Top pages, today/ }),
  ).toContainText('/our-story/');
  const region = card.locator('details', { hasText: 'Florida, US' });
  await region.locator('summary').click();
  await expect(region.getByRole('table')).toContainText('/our-story/');
});

test('the card says when the answer cannot be loaded', async ({ page }) => {
  await stubStats(page, 500);
  await stubSignIn(page, 'owner');
  await page.goto('/stats/');
  await expect(
    page.locator('[data-visits-card]').getByRole('alert'),
  ).toContainText('could not be loaded');
});

test('the card says there is no visit data in Local', async ({ page }) => {
  await stubStats(page, {
    ...STATS,
    available: false,
    periods: [],
    latest: [],
  });
  await stubSignIn(page, 'owner');
  await page.goto('/stats/');
  await expect(page.locator('[data-visits-card]')).toContainText(
    'No visit data in Local',
  );
});

for (const colorScheme of ['light', 'dark'] as const) {
  test(`the card has no blocking accessibility violations, ${colorScheme} theme`, async ({
    page,
  }) => {
    await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
    await stubStats(page, STATS);
    await stubSignIn(page, 'owner');
    await page.goto('/stats/');
    await expect(page.locator('[data-visits-card]')).toBeVisible();
    await page.locator('[data-visits-card] summary').first().click();
    await expectNoBlockingAxeViolations(page);
  });
}

test('the privacy page says what is recorded and what is not stored', async ({
  page,
}) => {
  await stubSignIn(page, 'signedOut');
  await page.goto('/privacy/');
  const main = page.locator('main');
  await expect(main).toContainText('city, region and country');
  await expect(main).toContainText('no cookie and no browser storage');
  await expect(main).not.toContainText('no visitor analytics');
});
