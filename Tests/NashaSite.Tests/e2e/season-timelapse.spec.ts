/*
 * Module Name
 *
 *      season-timelapse.spec.ts
 *
 * Abstract
 *
 *      Tests: the public sees the newest year first, and a year with passages
 *      only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page } from '@playwright/test';
import {
  expect,
  expectNoAudienceLabels,
  expectNoBlockingAxeViolations,
  scrollIslandIntoView,
  stubSignIn,
  test,
  waitForAccount,
} from './support';

// CI has no API behind the site, so both timelapse calls are answered here.
// Made-up open-ocean positions; never a real place.
const LEG_HOURS = 4;
const HOUR_MS = 3_600_000;

function legFor(idx: number, year: number) {
  const start = Date.UTC(year, 0, 1 + idx * 3);
  const times = [0, 2, 4].map((hours) =>
    new Date(start + hours * HOUR_MS).toISOString(),
  );
  return {
    id: `passage-${idx.toString()}`,
    startedAt: times[0],
    endedAt: times[2],
    distanceNm: 14.2,
    times,
    line: [0, 1, 2].map((stepIdx) => [
      -30 + stepIdx * 0.05,
      1 + stepIdx * 0.05,
    ]),
  };
}

function yearAnswer(
  year: number,
  source: 'public' | 'crew',
  timeZone: string,
  legCount = 2,
) {
  const legs = Array.from({ length: legCount }, (_unused, idx) =>
    legFor(idx, year),
  );
  return {
    year,
    source,
    timeZone,
    privacyRulesOff: false,
    sailingSeconds: legCount * LEG_HOURS * 3600,
    distanceNm: legCount * 14.2,
    geometry: {
      type: 'MultiLineString',
      coordinates: legs.map((leg) => leg.line),
    },
    legs: legs.map((leg) => ({
      id: leg.id,
      startedAt: leg.startedAt,
      endedAt: leg.endedAt,
      distanceNm: leg.distanceNm,
      times: leg.times,
    })),
  };
}

// The years call and one answer per year; the asked years are returned so a
// test can see what the page requested.
async function stubTimelapse(
  page: Page,
  years: number[],
  source: 'public' | 'crew',
  timeZone: string,
  behaviour: { slowYear?: number; failYear?: number } = {},
): Promise<string[]> {
  const asked: string[] = [];
  await page.route('**/api/timelapse/years', (route) =>
    route.fulfill({ json: { years } }),
  );
  await page.route('**/api/timelapse/years/*', async (route) => {
    const year = Number(
      new URL(route.request().url()).pathname.split('/').pop(),
    );
    asked.push(year.toString());
    if (year === behaviour.failYear) {
      return route.fulfill({ status: 500, json: { title: 'down' } });
    }
    if (year === behaviour.slowYear) {
      await new Promise((resolve) => setTimeout(resolve, 1500));
    }
    return route.fulfill({
      json: yearAnswer(year, source, timeZone, year === 2025 ? 1 : 2),
    });
  });
  return asked;
}

// The basemap token fails, so no map (and no WebGL) is needed; the Live panel
// and the Play bar work without it.
async function stubNoBasemap(page: Page): Promise<void> {
  await page.route('**/api/public-files/token**', (route) =>
    route.fulfill({ status: 500, json: { title: 'down' } }),
  );
}

function card(page: Page) {
  return page.getByRole('region', { name: 'Season timelapse' });
}

// The Year accordion row ("Year, 2026, 1 of 2") and a pick from its open list
// of years.
function yearRow(page: Page) {
  return card(page).getByRole('button', { name: /^Year, / });
}

async function pickYear(page: Page, year: number): Promise<void> {
  await yearRow(page).click();
  await card(page)
    .getByRole('region', { name: 'Years' })
    .getByRole('button', { name: year.toString(), exact: true })
    .click();
}

test.describe('Stats: the season timelapse', () => {
  // The public sees times in their own zone, so the specs set it rather than
  // lean on the machine's.
  test.use({ timezoneId: 'UTC' });
  test.beforeEach(async ({ page }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubNoBasemap(page);
  });

  test('the public sees the newest year first, and a year with passages only', async ({
    page,
  }) => {
    const asked = await stubTimelapse(page, [2026, 2025], 'public', 'UTC');
    await stubSignIn(page, 'signedOut');

    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');

    const year = yearRow(page);
    await expect(year).toContainText('2026');
    await expect(year).toContainText('1 of 2');
    await year.click();
    await expect(
      card(page).getByRole('region', { name: 'Years' }).getByRole('button'),
    ).toHaveText(['2026', '2025']);
    await year.click();
    await expectNoAudienceLabels(page);
    await expect(card(page).getByText('2 legs ·')).toBeVisible();
    await expect(
      card(page).getByRole('slider', { name: 'Voyage time' }),
    ).toBeVisible();
    await expect(
      card(page).getByRole('radiogroup', { name: 'Playback speed' }),
    ).toBeVisible();
    await expect(
      card(page).getByRole('region', { name: 'GPS fix at the played point' }),
    ).toBeVisible();
    expect(asked).toEqual(['2026']);

    await pickYear(page, 2025);
    await expect(year).toContainText('2025');

    await expect(card(page).getByText('1 leg ·')).toBeVisible();
    expect(asked).toEqual(['2026', '2025']);
  });

  test('on a phone a Play ribbon lies over the map and replaces the Play card', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await stubTimelapse(page, [2026], 'public', 'UTC');
    await stubSignIn(page, 'signedOut');
    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');
    // The timelapse wakes when it is scrolled into view; on a phone the
    // counters above it can push it below the first screen.
    await scrollIslandIntoView(page, 'SeasonTimelapse');

    const ribbon = card(page).getByRole('region', { name: 'Voyage controls' });
    await expect(ribbon).toBeVisible();
    await expect(
      card(page).getByRole('region', { name: 'Play the voyage' }),
    ).toBeHidden();
    // The Year row is as on a wide screen.
    await expect(yearRow(page)).toContainText('2026');
    const slider = ribbon.getByRole('slider', { name: 'Voyage time' });
    await expect(slider).toHaveAttribute(
      'max',
      String(2 * LEG_HOURS * HOUR_MS),
    );
    await slider.fill(String(LEG_HOURS * HOUR_MS));
    await expect(slider).toHaveValue(String(LEG_HOURS * HOUR_MS));
    await ribbon.getByRole('button', { name: 'Play', exact: true }).click();
    await expect(
      ribbon.getByRole('button', { name: 'Pause playback' }),
    ).toBeVisible();
  });

  test('on a desktop the Play card stays and there is no ribbon', async ({
    page,
  }) => {
    await stubTimelapse(page, [2026], 'public', 'UTC');
    await stubSignIn(page, 'signedOut');
    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');

    await expect(
      card(page).getByRole('region', { name: 'Play the voyage' }),
    ).toBeVisible();
    await expect(
      card(page).getByRole('region', { name: 'Voyage controls' }),
    ).toHaveCount(0);
  });

  test('the scrubber covers the sailing only, and the join jumps to the next leg', async ({
    page,
  }) => {
    await stubTimelapse(page, [2026], 'public', 'UTC');
    await stubSignIn(page, 'signedOut');
    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');
    const slider = card(page).getByRole('slider', { name: 'Voyage time' });
    const live = card(page).getByRole('region', {
      name: 'GPS fix at the played point',
    });

    // Two legs of four hours with three days between them: the scrubber is
    // eight hours, not three days.
    await expect(slider).toHaveAttribute(
      'max',
      String(2 * LEG_HOURS * HOUR_MS),
    );
    await expect(live).toContainText('1 Jan');
    await expect(card(page).getByText('Leg 1 of 2')).toBeVisible();

    await slider.fill(String(LEG_HOURS * HOUR_MS));

    await expect(card(page).getByText('Leg 2 of 2')).toBeVisible();
    await expect(live).toContainText('4 Jan');

    // Keyboard only: End and Home move the playhead to the end and back to the
    // start.
    await slider.focus();
    await page.keyboard.press('End');
    await expect(slider).toHaveValue(String(2 * LEG_HOURS * HOUR_MS));
    await page.keyboard.press('Home');
    await expect(live).toContainText('1 Jan');
  });

  test('nothing moves until Play is pressed, and Pause stops it', async ({
    page,
  }) => {
    await stubTimelapse(page, [2026], 'public', 'UTC');
    await stubSignIn(page, 'signedOut');
    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');
    const slider = card(page).getByRole('slider', { name: 'Voyage time' });

    await expect(slider).toHaveValue('0');
    await card(page).getByRole('button', { name: 'Play', exact: true }).click();
    await expect(
      card(page).getByRole('button', { name: 'Pause playback' }),
    ).toBeVisible();
    await card(page).getByRole('button', { name: 'Pause playback' }).click();
    await expect(
      card(page).getByRole('button', { name: 'Play', exact: true }),
    ).toBeVisible();
  });

  test('crew gets no audience label on the map either', async ({ page }) => {
    await stubTimelapse(page, [2026], 'crew', 'America/New_York');
    await stubSignIn(page, 'crew');

    await page.goto('/stats/');
    await waitForAccount(page, 'crew');

    await expect(card(page).getByText('2 legs ·')).toBeVisible();
    await expectNoAudienceLabels(page);
  });

  test('with no years it says so in the same frame, with no controls', async ({
    page,
  }) => {
    await stubTimelapse(page, [], 'public', 'UTC');
    await stubSignIn(page, 'signedOut');

    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');

    await expect(
      card(page).getByText('No passages to replay yet.'),
    ).toBeVisible();
    await expect(
      card(page).getByRole('heading', { name: 'Season timelapse' }),
    ).toBeVisible();
    await expect(yearRow(page)).toHaveCount(0);
    await expect(card(page).getByRole('slider')).toHaveCount(0);
    await expect(card(page).getByRole('button')).toHaveCount(0);
  });

  test('a failed years call is said in plain words, with no controls', async ({
    page,
  }) => {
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
      await expect(
        card(page).getByRole('slider', { name: 'Voyage time' }),
      ).toBeVisible();

      await expectNoBlockingAxeViolations(page);
      // The open Year list too.
      await yearRow(page).click();
      await expect(
        card(page).getByRole('region', { name: 'Years' }),
      ).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });
  }

  test('switching year keeps the frame, the voyage and the focus on the Year row', async ({
    page,
  }) => {
    await stubTimelapse(page, [2026, 2025], 'public', 'UTC', {
      slowYear: 2025,
    });
    await stubSignIn(page, 'signedOut');
    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');
    const year = yearRow(page);
    const slider = card(page).getByRole('slider', { name: 'Voyage time' });
    await expect(slider).toBeVisible();

    await pickYear(page, 2025);

    await expect(
      card(page).getByRole('status').filter({ hasText: 'Loading 2025' }),
    ).toBeVisible();
    await expect(slider).toBeVisible();
    await expect(year).toBeFocused();
    await expect(card(page).getByText('1 leg ·')).toBeVisible();
    await expect(year).toBeFocused();
  });

  test('a failed year says so in the same frame, and the Year row still works', async ({
    page,
  }) => {
    await stubTimelapse(page, [2026, 2025], 'public', 'UTC', {
      failYear: 2025,
    });
    await stubSignIn(page, 'signedOut');
    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');
    const year = yearRow(page);
    await expect(
      card(page).getByRole('slider', { name: 'Voyage time' }),
    ).toBeVisible();

    await pickYear(page, 2025);

    await expect(card(page).getByRole('alert')).toHaveText(
      'That year could not be loaded. Try again in a moment.',
    );
    await expect(card(page).getByRole('slider')).toHaveCount(0);
    await expect(year).toBeEnabled();

    await pickYear(page, 2026);

    await expect(
      card(page).getByRole('slider', { name: 'Voyage time' }),
    ).toBeVisible();
  });
});

// The same instants, 2026-01-01 00:00 UTC for the first leg, shown in the
// visitor's zone for the public and in the boat's for crew.
test.describe('Stats: the season timelapse zones', () => {
  test.beforeEach(async ({ page }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubNoBasemap(page);
  });

  test.describe('a visitor in Auckland', () => {
    test.use({ timezoneId: 'Pacific/Auckland' });

    test('the public sees their own zone, and the card says so', async ({
      page,
    }) => {
      await stubTimelapse(page, [2026], 'public', 'UTC');
      await stubSignIn(page, 'signedOut');
      await page.goto('/stats/');
      await waitForAccount(page, 'signedOut');

      const live = card(page).getByRole('region', {
        name: 'GPS fix at the played point',
      });
      await expect(live).toContainText('1 Jan 2026, 13:00');
      await expect(
        card(page).getByText('times in your time zone'),
      ).toBeVisible();
    });

    test('crew sees the boat zone whatever their own is', async ({ page }) => {
      await stubTimelapse(page, [2026], 'crew', 'America/New_York');
      await stubSignIn(page, 'crew');
      await page.goto('/stats/');
      await waitForAccount(page, 'crew');

      const live = card(page).getByRole('region', {
        name: 'GPS fix at the played point',
      });
      await expect(live).toContainText('31 Dec 2025, 19:00');
      await expect(card(page).getByText('times in your time zone')).toHaveCount(
        0,
      );
    });
  });

  test.describe('a visitor in Los Angeles', () => {
    test.use({ timezoneId: 'America/Los_Angeles' });

    test('the public sees their own zone', async ({ page }) => {
      await stubTimelapse(page, [2026], 'public', 'UTC');
      await stubSignIn(page, 'signedOut');
      await page.goto('/stats/');
      await waitForAccount(page, 'signedOut');

      const live = card(page).getByRole('region', {
        name: 'GPS fix at the played point',
      });
      await expect(live).toContainText('31 Dec 2025, 16:00');
    });
  });
});

// The camera: Play follows the playhead and Pause zooms out. The page's
// decision is on the map frame (data-camera and data-fit-requests), so it can
// be asserted without a map; the zoom level itself is the map component's
// follow zoom.
test.describe('Stats: the season timelapse camera', () => {
  test.use({ timezoneId: 'UTC' });
  test.beforeEach(async ({ page }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubNoBasemap(page);
  });

  async function open(page: Page, years: number[] = [2026]): Promise<void> {
    await stubTimelapse(page, years, 'public', 'UTC');
    await stubSignIn(page, 'signedOut');
    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');
    await expect(
      card(page).getByRole('slider', { name: 'Voyage time' }),
    ).toBeVisible();
  }

  function frame(page: Page) {
    return card(page).locator('[data-camera]');
  }

  function follow(page: Page) {
    return card(page).getByRole('button', { name: 'Follow', exact: true });
  }

  test('it starts as an overview of the year, not following', async ({
    page,
  }) => {
    await open(page);

    await expect(frame(page)).toHaveAttribute('data-camera', 'overview');
    await expect(follow(page)).toHaveAttribute('aria-pressed', 'false');
  });

  test('Play turns Follow on and Pause turns it off and zooms out to the year', async ({
    page,
  }) => {
    await open(page);

    await card(page).getByRole('button', { name: 'Play', exact: true }).click();

    await expect(frame(page)).toHaveAttribute('data-camera', 'following');
    await expect(follow(page)).toHaveAttribute('aria-pressed', 'true');
    await expect(frame(page)).toHaveAttribute('data-fit-requests', '0');

    await card(page).getByRole('button', { name: 'Pause playback' }).click();

    await expect(frame(page)).toHaveAttribute('data-camera', 'overview');
    await expect(follow(page)).toHaveAttribute('aria-pressed', 'false');
    await expect(frame(page)).toHaveAttribute('data-fit-requests', '1');
  });

  test('Follow is a toggle and does not zoom out when it is switched off', async ({
    page,
  }) => {
    await open(page);

    await follow(page).click();
    await expect(follow(page)).toHaveAttribute('aria-pressed', 'true');
    await expect(frame(page)).toHaveAttribute('data-camera', 'following');

    await follow(page).click();
    await expect(follow(page)).toHaveAttribute('aria-pressed', 'false');
    await expect(frame(page)).toHaveAttribute('data-fit-requests', '0');
  });

  test('dragging the thumb while paused does not follow', async ({ page }) => {
    await open(page);

    await card(page)
      .getByRole('slider', { name: 'Voyage time' })
      .fill(String(LEG_HOURS * HOUR_MS));

    await expect(frame(page)).toHaveAttribute('data-camera', 'overview');
    await expect(frame(page)).toHaveAttribute('data-fit-requests', '0');
  });

  test('a new year switches Follow off and fits the new year', async ({
    page,
  }) => {
    await open(page, [2026, 2025]);
    await follow(page).click();
    await expect(frame(page)).toHaveAttribute('data-camera', 'following');

    await pickYear(page, 2025);

    await expect(card(page).getByText('1 leg ·')).toBeVisible();
    await expect(frame(page)).toHaveAttribute('data-camera', 'overview');
    await expect(follow(page)).toHaveAttribute('aria-pressed', 'false');
    await expect(frame(page)).not.toHaveAttribute('data-fit-requests', '0');
  });

  test('Follow works from the keyboard', async ({ page }) => {
    await open(page);

    await follow(page).focus();
    await page.keyboard.press('Enter');

    await expect(follow(page)).toHaveAttribute('aria-pressed', 'true');
  });
});

// Needs a real map (WebGL); it skips where the browser cannot make one. The
// basemap token is answered, the tiles are not.
test.describe('Stats: the season timelapse, a map the visitor moves', () => {
  test.use({ timezoneId: 'UTC' });

  test('a pan by hand switches Follow off and does not zoom out', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await page.route('**/api/public-files/token**', (route) =>
      route.fulfill({
        json: {
          baseUrl: '/basemap',
          token: '',
          expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
          files: [],
          selected: { tiles: 'tiles.pmtiles' },
        },
      }),
    );
    await stubTimelapse(page, [2026], 'public', 'UTC');
    await stubSignIn(page, 'signedOut');
    await page.goto('/stats/');
    await waitForAccount(page, 'signedOut');
    const canvas = card(page).locator('canvas.maplibregl-canvas');
    const drawn = await canvas
      .waitFor({ state: 'visible', timeout: 8000 })
      .then(() => true)
      .catch(() => false);
    test.skip(!drawn, 'this browser cannot draw the map');
    const follow = card(page).getByRole('button', {
      name: 'Follow',
      exact: true,
    });
    await follow.click();
    await expect(follow).toHaveAttribute('aria-pressed', 'true');
    await canvas.scrollIntoViewIfNeeded();
    const box = await canvas.boundingBox();
    if (box === null) {
      test.skip(true, 'the map has no box');
      return;
    }

    // Off the centre: the followed marker sits there and would take the drag.
    await page.mouse.move(box.x + box.width * 0.7, box.y + box.height * 0.7);
    await page.mouse.down();
    await page.mouse.move(
      box.x + box.width * 0.7 - 120,
      box.y + box.height * 0.7 - 60,
      {
        steps: 8,
      },
    );
    await page.mouse.up();

    await expect(follow).toHaveAttribute('aria-pressed', 'false');
    await expect(card(page).locator('[data-camera]')).toHaveAttribute(
      'data-fit-requests',
      '0',
    );
  });
});
