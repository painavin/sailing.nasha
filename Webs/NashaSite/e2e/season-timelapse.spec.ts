import type { Page } from '@playwright/test';
import { expect, expectNoBlockingAxeViolations, stubSignIn, test, waitForAccount } from './support';

// CI has no API behind the site, so both timelapse calls are answered here. Made-up open-ocean positions; never a real place.
const LEG_HOURS = 4;
const HOUR_MS = 3_600_000;

function legFor(idx: number, year: number) {
  const start = Date.UTC(year, 0, 1 + idx * 3);
  const times = [0, 2, 4].map((hours) => new Date(start + hours * HOUR_MS).toISOString());
  return {
    id: `passage-${idx.toString()}`,
    startedAt: times[0],
    endedAt: times[2],
    distanceNm: 14.2,
    times,
    line: [0, 1, 2].map((stepIdx) => [-30 + stepIdx * 0.05, 1 + stepIdx * 0.05]),
  };
}

function yearAnswer(year: number, source: 'public' | 'crew', timeZone: string, legCount = 2) {
  const legs = Array.from({ length: legCount }, (_unused, idx) => legFor(idx, year));
  return {
    year,
    source,
    timeZone,
    privacyRulesOff: false,
    sailingSeconds: legCount * LEG_HOURS * 3600,
    distanceNm: legCount * 14.2,
    geometry: { type: 'MultiLineString', coordinates: legs.map((leg) => leg.line) },
    legs: legs.map((leg) => ({
      id: leg.id,
      startedAt: leg.startedAt,
      endedAt: leg.endedAt,
      distanceNm: leg.distanceNm,
      times: leg.times,
    })),
  };
}

// The years call and one answer per year; the asked years are returned so a test can see what the page requested.
async function stubTimelapse(
  page: Page,
  years: number[],
  source: 'public' | 'crew',
  timeZone: string,
  behaviour: { slowYear?: number; failYear?: number } = {},
): Promise<string[]> {
  const asked: string[] = [];
  await page.route('**/api/timelapse/years', (route) => route.fulfill({ json: { years } }));
  await page.route('**/api/timelapse/years/*', async (route) => {
    const year = Number(new URL(route.request().url()).pathname.split('/').pop());
    asked.push(year.toString());
    if (year === behaviour.failYear) {
      return route.fulfill({ status: 500, json: { title: 'down' } });
    }
    if (year === behaviour.slowYear) {
      await new Promise((resolve) => setTimeout(resolve, 1500));
    }
    return route.fulfill({ json: yearAnswer(year, source, timeZone, year === 2025 ? 1 : 2) });
  });
  return asked;
}

// The basemap token fails, so no map (and no WebGL) is needed; the Live panel and the Play bar work without it.
async function stubNoBasemap(page: Page): Promise<void> {
  await page.route('**/api/basemap/token', (route) =>
    route.fulfill({ status: 500, json: { title: 'down' } }),
  );
}

function card(page: Page) {
  return page.getByRole('region', { name: 'Season timelapse' });
}

test.describe('Stats: the season timelapse', () => {
  // The public sees times in their own zone, so the specs set it rather than lean on the machine's.
  test.use({ timezoneId: 'UTC' });
  test.beforeEach(async ({ page }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubNoBasemap(page);
  });

  test('the public sees the newest year first, and a year with passages only', async ({ page }) => {
    const asked = await stubTimelapse(page, [2026, 2025], 'public', 'UTC');
    await stubSignIn(page, 'signedOut');

    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');

    const year = card(page).getByLabel('Year');
    await expect(year).toHaveValue('2026');
    await expect(year.locator('option')).toHaveText(['2026', '2025']);
    await expect(card(page).getByText('Public: past passages, delayed')).toBeVisible();
    await expect(card(page).getByText('2 legs ·')).toBeVisible();
    await expect(card(page).getByRole('slider', { name: 'Voyage time' })).toBeVisible();
    await expect(card(page).getByRole('radiogroup', { name: 'Playback speed' })).toBeVisible();
    await expect(
      card(page).getByRole('region', { name: 'GPS fix at the played point' }),
    ).toBeVisible();
    expect(asked).toEqual(['2026']);

    await year.selectOption('2025');

    await expect(card(page).getByText('1 leg ·')).toBeVisible();
    expect(asked).toEqual(['2026', '2025']);
  });

  test('the scrubber covers the sailing only, and the join jumps to the next leg', async ({
    page,
  }) => {
    await stubTimelapse(page, [2026], 'public', 'UTC');
    await stubSignIn(page, 'signedOut');
    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');
    const slider = card(page).getByRole('slider', { name: 'Voyage time' });
    const live = card(page).getByRole('region', { name: 'GPS fix at the played point' });

    // Two legs of four hours with three days between them: the scrubber is eight hours, not three days.
    await expect(slider).toHaveAttribute('max', String(2 * LEG_HOURS * HOUR_MS));
    await expect(live).toContainText('1 Jan');
    await expect(card(page).getByText('Leg 1 of 2')).toBeVisible();

    await slider.fill(String(LEG_HOURS * HOUR_MS));

    await expect(card(page).getByText('Leg 2 of 2')).toBeVisible();
    await expect(live).toContainText('4 Jan');

    // Keyboard only: End and Home move the playhead to the end and back to the start.
    await slider.focus();
    await page.keyboard.press('End');
    await expect(slider).toHaveValue(String(2 * LEG_HOURS * HOUR_MS));
    await page.keyboard.press('Home');
    await expect(live).toContainText('1 Jan');
  });

  test('nothing moves until Play is pressed, and Pause stops it', async ({ page }) => {
    await stubTimelapse(page, [2026], 'public', 'UTC');
    await stubSignIn(page, 'signedOut');
    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');
    const slider = card(page).getByRole('slider', { name: 'Voyage time' });

    await expect(slider).toHaveValue('0');
    await card(page).getByRole('button', { name: 'Play', exact: true }).click();
    await expect(card(page).getByRole('button', { name: 'Pause playback' })).toBeVisible();
    await card(page).getByRole('button', { name: 'Pause playback' }).click();
    await expect(card(page).getByRole('button', { name: 'Play', exact: true })).toBeVisible();
  });

  test('crew is told the source is exact positions', async ({ page }) => {
    await stubTimelapse(page, [2026], 'crew', 'America/New_York');
    await stubSignIn(page, 'crew');

    await page.goto('/stats/');
    await waitForAccount(page, 'crew');

    await expect(card(page).getByText('Crew: exact positions')).toBeVisible();
    await expect(card(page).getByText('Public: past passages, delayed')).toHaveCount(0);
  });

  test('with no years it says so in the same frame, with no controls', async ({ page }) => {
    await stubTimelapse(page, [], 'public', 'UTC');
    await stubSignIn(page, 'signedOut');

    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');

    await expect(card(page).getByText('No passages to replay yet.')).toBeVisible();
    await expect(card(page).getByRole('heading', { name: 'Season timelapse' })).toBeVisible();
    await expect(card(page).getByLabel('Year')).toHaveCount(0);
    await expect(card(page).getByRole('slider')).toHaveCount(0);
    await expect(card(page).getByRole('button')).toHaveCount(0);
  });

  test('a failed years call is said in plain words, with no controls', async ({ page }) => {
    await page.route('**/api/timelapse/years', (route) =>
      route.fulfill({ status: 500, json: { title: 'down' } }),
    );
    await stubSignIn(page, 'signedOut');

    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');

    await expect(card(page).getByRole('alert')).toHaveText(
      'The season could not be loaded. Try again in a moment.',
    );
    await expect(card(page).getByRole('slider')).toHaveCount(0);
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`axe finds no serious or critical violations with a season loaded, ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await stubTimelapse(page, [2026, 2025], 'public', 'UTC');
      await stubSignIn(page, 'signedOut');
      await page.goto('/stats/');
      await waitForAccount(page, 'signedOut');
      await expect(card(page).getByRole('slider', { name: 'Voyage time' })).toBeVisible();

      await expectNoBlockingAxeViolations(page);
    });
  }

  test('switching year keeps the frame, the voyage and the focus on the dropdown', async ({
    page,
  }) => {
    await stubTimelapse(page, [2026, 2025], 'public', 'UTC', { slowYear: 2025 });
    await stubSignIn(page, 'signedOut');
    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');
    const year = card(page).getByLabel('Year');
    const slider = card(page).getByRole('slider', { name: 'Voyage time' });
    await expect(slider).toBeVisible();

    await year.focus();
    await year.selectOption('2025');

    await expect(card(page).getByRole('status').filter({ hasText: 'Loading 2025' })).toBeVisible();
    await expect(slider).toBeVisible();
    await expect(year).toBeFocused();
    await expect(card(page).getByText('1 leg ·')).toBeVisible();
    await expect(year).toBeFocused();
  });

  test('a failed year says so in the same frame, and the dropdown still works', async ({
    page,
  }) => {
    await stubTimelapse(page, [2026, 2025], 'public', 'UTC', { failYear: 2025 });
    await stubSignIn(page, 'signedOut');
    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');
    const year = card(page).getByLabel('Year');
    await expect(card(page).getByRole('slider', { name: 'Voyage time' })).toBeVisible();

    await year.selectOption('2025');

    await expect(card(page).getByRole('alert')).toHaveText(
      'That year could not be loaded. Try again in a moment.',
    );
    await expect(card(page).getByRole('slider')).toHaveCount(0);
    await expect(year).toBeEnabled();

    await year.selectOption('2026');

    await expect(card(page).getByRole('slider', { name: 'Voyage time' })).toBeVisible();
  });
});

// The same instants, 2026-01-01 00:00 UTC for the first leg, shown in the visitor's zone for the public and in the boat's for crew.
test.describe('Stats: the season timelapse zones', () => {
  test.beforeEach(async ({ page }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubNoBasemap(page);
  });

  test.describe('a visitor in Auckland', () => {
    test.use({ timezoneId: 'Pacific/Auckland' });

    test('the public sees their own zone, and the card says so', async ({ page }) => {
      await stubTimelapse(page, [2026], 'public', 'UTC');
      await stubSignIn(page, 'signedOut');
      await page.goto('/stats/');
      await waitForAccount(page, 'signedOut');

      const live = card(page).getByRole('region', { name: 'GPS fix at the played point' });
      await expect(live).toContainText('1 Jan 2026, 13:00');
      await expect(card(page).getByText('times in your time zone')).toBeVisible();
    });

    test('crew sees the boat zone whatever their own is', async ({ page }) => {
      await stubTimelapse(page, [2026], 'crew', 'America/New_York');
      await stubSignIn(page, 'crew');
      await page.goto('/stats/');
      await waitForAccount(page, 'crew');

      const live = card(page).getByRole('region', { name: 'GPS fix at the played point' });
      await expect(live).toContainText('31 Dec 2025, 19:00');
      await expect(card(page).getByText('times in your time zone')).toHaveCount(0);
    });
  });

  test.describe('a visitor in Los Angeles', () => {
    test.use({ timezoneId: 'America/Los_Angeles' });

    test('the public sees their own zone', async ({ page }) => {
      await stubTimelapse(page, [2026], 'public', 'UTC');
      await stubSignIn(page, 'signedOut');
      await page.goto('/stats/');
      await waitForAccount(page, 'signedOut');

      const live = card(page).getByRole('region', { name: 'GPS fix at the played point' });
      await expect(live).toContainText('31 Dec 2025, 16:00');
    });
  });
});
