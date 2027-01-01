/*
 * Module Name
 *
 *      leg-end.spec.ts
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *
 * Abstract
 *
 *      Tests: the Owner's end-of-Leg button on the newest Leg's card: both
 *      states, one press with no dialog, the keyboard, hidden from every other
 *      role, gone once a later Leg exists, and no blocking accessibility
 *      violations in both themes. The PUT is stubbed: CI has no API.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page } from '@playwright/test';
import { sampleSettings } from '../unit/components/logbook/data/fixtures';
import {
  expect,
  expectNoBlockingAxeViolations,
  stubSignIn,
  test,
  waitForAccount,
} from './support';

const END = 'End this Leg here';
const REOPEN = 'Reopen this Leg';
const OWNER_END_URL = '**/api/tracking/passages/*/owner-end';

// Made-up open-ocean positions; never a real place.
interface LegState {
  open?: boolean;
  endedByOwner?: boolean;
}

function legSegment(idx: number, state: LegState, owner: boolean) {
  const start = Date.UTC(2026, 0, 1 + idx * 3);
  const times = [0, 2, 4].map((hours) =>
    new Date(start + hours * 3_600_000).toISOString(),
  );
  return {
    id: `passage-${idx.toString()}`,
    kind: 'Leg',
    start: times[0],
    end: times[2],
    startPosition: { latitude: 1, longitude: -30 },
    endPosition: { latitude: 1.1, longitude: -29.9 },
    gpsFixCount: 3,
    distanceNm: 14.2,
    straightLineNm: 14,
    movingSeconds: 14400,
    stoppedSeconds: 0,
    avgSogKn: 3.5,
    maxSogKn: 4,
    avgCourseDegTrue: 45,
    gapCount: 0,
    gapSeconds: 0,
    open: state.open ?? false,
    centre: null,
    radiusM: null,
    track: {
      type: 'Feature',
      geometry: {
        type: 'LineString',
        coordinates: [0, 1, 2].map((step) => [
          -30 + step * 0.05,
          1 + step * 0.05,
        ]),
      },
      times,
    },
    // The server sends these to the Owner only.
    ...(owner
      ? { publicVisible: true, endedByOwner: state.endedByOwner ?? false }
      : {}),
  };
}

function staySegment(idx: number, owner: boolean) {
  return {
    ...legSegment(idx, {}, owner),
    id: `stay-${idx.toString()}`,
    kind: 'Stay',
    centre: { latitude: 1.2, longitude: -29.8 },
    radiusM: 150,
    track: null,
    distanceNm: 0,
    stayKind: 'LaidUp',
    stayKindSource: 'Owner',
    ...(owner ? { endedByOwner: undefined } : {}),
  };
}

// The crew view waits for the newest GPS fix (404 is "none yet"), the basemap
// token and the segments; every segments read is counted.
async function stubCrew(
  page: Page,
  segments: () => unknown[],
): Promise<{ reads: () => number }> {
  let reads = 0;
  await page.route('**/api/public/passages', (route) =>
    route.fulfill({
      json: {
        type: 'FeatureCollection',
        features: [],
        privacyRulesOff: false,
        stays: [],
      },
    }),
  );
  await page.route('**/api/vessels/nasha/logbook/settings', (route) =>
    route.fulfill({ json: sampleSettings('crew') }),
  );
  await page.route('**/api/tracking/latest', (route) =>
    route.fulfill({ status: 404, json: { title: 'Not Found', status: 404 } }),
  );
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
  await page.route('**/api/tracking/segments**', (route) => {
    reads++;
    return route.fulfill({ json: { segments: segments() } });
  });
  return { reads: () => reads };
}

function passages(page: Page) {
  return page.getByRole('region', { name: 'Passages', exact: true });
}

test.describe('Where we are: the Owner ends the newest Leg', () => {
  test('the newest open Leg offers "End this Leg here" and an older Leg offers nothing', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'owner');
    await stubCrew(page, () => [
      legSegment(0, {}, true),
      legSegment(1, { open: true }, true),
    ]);

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'owner');

    await expect(passages(page).getByRole('button', { name: END })).toHaveCount(
      1,
    );
    await expect(
      passages(page).getByRole('button', { name: REOPEN }),
    ).toHaveCount(0);
    // It is the newest card's button: the newest row is the first in the list.
    await expect(
      passages(page).locator('li').first().getByRole('button', { name: END }),
    ).toBeVisible();
  });

  test('one press sends the call with no dialog, the name flips to "Reopen this Leg", and the page reads again', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'owner');
    let ended = false;
    const backend = await stubCrew(page, () => [
      legSegment(0, { open: !ended, endedByOwner: ended }, true),
    ]);
    const sent: { method: string; url: string; body: unknown }[] = [];
    await page.route(OWNER_END_URL, (route) => {
      ended = true;
      sent.push({
        method: route.request().method(),
        url: new URL(route.request().url()).pathname,
        body: route.request().postDataJSON(),
      });
      return route.fulfill({ json: { ended: true } });
    });
    let dialogs = 0;
    page.on('dialog', (dialog) => {
      dialogs++;
      void dialog.dismiss();
    });

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'owner');
    const before = backend.reads();
    await passages(page).getByRole('button', { name: END }).click();

    await expect(
      passages(page).getByRole('button', { name: REOPEN }),
    ).toBeVisible();
    expect(sent).toEqual([
      {
        method: 'PUT',
        url: '/api/tracking/passages/passage-0/owner-end',
        body: { ended: true },
      },
    ]);
    expect(dialogs).toBe(0);
    await expect(page.getByRole('dialog')).toHaveCount(0);
    await expect.poll(() => backend.reads()).toBeGreaterThan(before);
  });

  test('a Leg closed by the mark offers "Reopen this Leg", which sends the undo and flips back', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'owner');
    await stubCrew(page, () => [
      legSegment(0, { endedByOwner: true }, true),
      staySegment(0, true),
    ]);
    const sent: unknown[] = [];
    await page.route(OWNER_END_URL, (route) => {
      sent.push(route.request().postDataJSON());
      return route.fulfill({ json: { ended: false } });
    });

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'owner');
    await passages(page).getByRole('button', { name: REOPEN }).click();

    await expect(
      passages(page).getByRole('button', { name: END }),
    ).toBeVisible();
    expect(sent).toEqual([{ ended: false }]);
  });

  test('the button works from the keyboard and a failure says so in plain words and keeps the state', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'owner');
    await stubCrew(page, () => [legSegment(0, { open: true }, true)]);
    await page.route(OWNER_END_URL, (route) =>
      route.fulfill({ status: 500, json: { title: 'down' } }),
    );

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'owner');
    const button = passages(page).getByRole('button', { name: END });
    await button.focus();
    await page.keyboard.press('Enter');

    await expect(passages(page).getByRole('alert')).toHaveText(
      'The change was not saved. Reload the page to check, then try again.',
    );
    await expect(button).toBeEnabled();
    await expect(
      passages(page).getByRole('button', { name: REOPEN }),
    ).toHaveCount(0);
  });

  test('a Leg after the Stay takes the button away from the marked Leg', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'owner');
    await stubCrew(page, () => [
      legSegment(0, { endedByOwner: true }, true),
      staySegment(0, true),
      legSegment(2, {}, true),
    ]);

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'owner');

    await expect(passages(page).locator('li[data-passage=leg]')).toHaveCount(2);
    await expect(
      passages(page).getByRole('button', { name: /^(End|Reopen) this Leg/ }),
    ).toHaveCount(0);
  });

  for (const role of ['crew', 'lookout', 'editor'] as const) {
    test(`a ${role} sees no end-of-Leg button, even on an open Leg`, async ({
      page,
    }) => {
      await page.setViewportSize({ width: 1360, height: 900 });
      await stubSignIn(page, role);
      await stubCrew(page, () => [legSegment(0, { open: true }, false)]);

      await page.goto('/where-we-are/');
      await waitForAccount(page, role);

      await expect(passages(page).locator('li[data-passage=leg]')).toHaveCount(
        1,
      );
      await expect(
        passages(page).getByRole('button', { name: /this Leg/ }),
      ).toHaveCount(0);
    });
  }

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`the Owner's cards have no blocking accessibility violations in both states in the ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.setViewportSize({ width: 1360, height: 900 });
      await stubSignIn(page, 'owner');
      let ended = false;
      await stubCrew(page, () => [
        legSegment(0, { open: !ended, endedByOwner: ended }, true),
      ]);
      await page.route(OWNER_END_URL, (route) => {
        ended = true;
        return route.fulfill({ json: { ended: true } });
      });

      await page.goto('/where-we-are/');
      await waitForAccount(page, 'owner');
      await expect(
        passages(page).getByRole('button', { name: END }),
      ).toBeVisible();
      await expectNoBlockingAxeViolations(page);

      await passages(page).getByRole('button', { name: END }).click();
      await expect(
        passages(page).getByRole('button', { name: REOPEN }),
      ).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });
  }
});
