/*
 * Module Name
 *
 *      zone-dialog.spec.ts
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md
 *
 * Abstract
 *
 *      The privacy-zone dialog on the Owner's settings page (privacy zones): a
 *      map to click the centre on, with the same position as number fields. CI
 *      has no API: every call is stubbed here.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The basemap files are answered 404, so the map starts (WebGL is there) but
// draws no tiles; what the specs prove is the dialog, the fields, the focus and
// the saving, plus a real click on the map canvas. The drawn circle itself is
// covered by the unit tests of zone-geo.ts. Made-up positions in open ocean
// only.
import type { Page } from '@playwright/test';
import { sampleResponse } from '../unit/components/admin/settings/fixtures';
import {
  expect,
  expectNoBlockingAxeViolations,
  stubSignIn,
  test,
  waitForAccount,
} from './support';

interface Put {
  key: string;
  body: { value: unknown; confirm: boolean };
}

const EXISTING = { name: 'Test zone', lat: 10, lon: 20, radiusNm: 25 };

interface Options {
  zones?: unknown[];
  // The basemap token call fails, as when the map is down.
  tokenFails?: boolean;
}

async function openZones(page: Page, options: Options = {}): Promise<Put[]> {
  const { zones = [EXISTING], tokenFails = false } = options;
  const puts: Put[] = [];
  await stubSignIn(page, 'owner');
  const response = sampleResponse();
  const setting = response.settings.find(
    (entry) => entry.key === 'Nasha:Public:PrivacyZones',
  );
  if (!setting) {
    throw new Error('The sample has no zones setting.');
  }
  setting.value = zones;
  setting.isDefault = zones.length === 0;
  setting.eTag = '"zones1"';
  await page.route('**/api/settings**', async (route) => {
    const url = new URL(route.request().url());
    if (url.pathname === '/api/settings') {
      return route.fulfill({ json: response });
    }
    if (url.pathname === '/api/settings/changes') {
      return route.fulfill({ json: { changes: [] } });
    }
    const body = route.request().postDataJSON() as Put['body'];
    puts.push({
      key: decodeURIComponent(url.pathname.replace('/api/settings/', '')),
      body,
    });
    return route.fulfill({
      json: { ...setting, value: body.value, eTag: '"zones2"' },
    });
  });
  await page.route('**/api/public-files/token**', (route) =>
    tokenFails
      ? route.fulfill({ status: 500, json: { title: 'down' } })
      : route.fulfill({
          json: {
            baseUrl: '/basemap',
            token: '',
            expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
            files: [],
            selected: { tiles: 'tiles.pmtiles' },
          },
        }),
  );
  // Only the files under /basemap/, never the token call at
  // /api/public-files/token.
  await page.route(
    (url) => url.pathname.startsWith('/basemap/'),
    (route) => route.fulfill({ status: 404, body: '' }),
  );
  await page.goto('/admin/');
  await waitForAccount(page, 'owner');
  const nav = page.getByRole('navigation', { name: 'Settings categories' });
  await nav
    .getByRole('button', { name: 'Public and privacy', exact: true })
    .click();
  await expect(page.getByRole('button', { name: 'Add zone' })).toBeVisible();
  return puts;
}

const dialog = (page: Page, name: string) => page.getByRole('dialog', { name });

test.describe('the privacy zone dialog', () => {
  test.beforeEach(async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 900 });
  });

  test('Add zone opens an empty dialog with the default radius, and Escape closes it and returns focus', async ({
    page,
  }) => {
    const puts = await openZones(page);
    const add = page.getByRole('button', { name: 'Add zone' });
    await add.click();
    const box = dialog(page, 'Add privacy zone');
    await expect(box).toBeVisible();
    await expect(box.getByLabel('Name')).toBeFocused();
    await expect(box.getByLabel('Latitude (-90 to 90)')).toHaveValue('');
    await expect(box.getByLabel('Longitude (-180 to 180)')).toHaveValue('');
    await expect(box.getByLabel('Radius (nautical miles)')).toHaveValue('25');

    await page.keyboard.press('Escape');
    await expect(box).toBeHidden();
    await expect(add).toBeFocused();
    expect(puts).toEqual([]);
  });

  test('Edit opens the dialog with the zone filled in, and the list still shows its coordinates', async ({
    page,
  }) => {
    await openZones(page);
    await expect(page.getByText('10, 20 · 25 nm')).toBeVisible();
    const edit = page.getByRole('button', { name: /^Edit/ });
    await edit.click();
    const box = dialog(page, 'Edit privacy zone');
    await expect(box).toBeVisible();
    await expect(box.getByLabel('Name')).toHaveValue('Test zone');
    await expect(box.getByLabel('Latitude (-90 to 90)')).toHaveValue('10');
    await expect(box.getByLabel('Longitude (-180 to 180)')).toHaveValue('20');
    await expect(box.getByLabel('Radius (nautical miles)')).toHaveValue('25');
    await page.keyboard.press('Escape');
    await expect(box).toBeHidden();
    await expect(edit).toBeFocused();
  });

  test('Tab stays inside the open dialog', async ({ page }) => {
    await openZones(page);
    await page.getByRole('button', { name: 'Add zone' }).click();
    const box = dialog(page, 'Add privacy zone');
    await expect(box).toBeVisible();
    for (let pressIdx = 0; pressIdx < 40; pressIdx++) {
      await page.keyboard.press(pressIdx % 2 === 0 ? 'Tab' : 'Shift+Tab');
      await page.keyboard.press('Tab');
      // Past the last control the browser's own toolbar takes focus (the page
      // then has none); never a control behind the dialog.
      const state = await box.evaluate((node) =>
        node.contains(document.activeElement) ||
        document.activeElement === document.body
          ? 'ok'
          : (document.activeElement?.outerHTML.slice(0, 160) ?? 'none'),
      );
      expect(
        state,
        `focus escaped the dialog at press ${String(pressIdx)}`,
      ).toBe('ok');
    }
  });

  test('the slider and the radius field move together', async ({ page }) => {
    await openZones(page);
    await page.getByRole('button', { name: 'Add zone' }).click();
    const box = dialog(page, 'Add privacy zone');
    const radius = box.getByLabel('Radius (nautical miles)');
    const slider = box.getByRole('slider', { name: 'Radius slider' });
    await slider.focus();
    await page.keyboard.press('End');
    await expect(radius).toHaveValue('500');
    await page.keyboard.press('Home');
    await expect(radius).toHaveValue('0.1');
    await page.keyboard.press('ArrowRight');
    await expect(radius).not.toHaveValue('0.1');
    await radius.fill('500');
    await expect(slider).toHaveValue('100');
    await radius.fill('0.1');
    await expect(slider).toHaveValue('0');
  });

  test('typed coordinates are checked, and a good zone is saved and listed with its coordinates', async ({
    page,
  }) => {
    const puts = await openZones(page);
    await page.getByRole('button', { name: 'Add zone' }).click();
    const box = dialog(page, 'Add privacy zone');
    await box.getByRole('button', { name: 'Save zone' }).click();
    await expect(box.getByRole('alert')).toHaveText(
      'Give the zone a name of 1 to 60 characters.',
    );
    await box.getByLabel('Name').fill('Second zone');
    await box.getByLabel('Latitude (-90 to 90)').fill('95');
    await box.getByLabel('Longitude (-180 to 180)').fill('20.25');
    await box.getByRole('button', { name: 'Save zone' }).click();
    await expect(box.getByRole('alert')).toHaveText(
      'Latitude must be a number from -90 to 90.',
    );
    await box.getByLabel('Latitude (-90 to 90)').fill('10.5');
    await box.getByLabel('Radius (nautical miles)').fill('600');
    await box.getByRole('button', { name: 'Save zone' }).click();
    await expect(box.getByRole('alert')).toHaveText(
      'The radius must be from 0.1 to 500 nautical miles.',
    );
    await box.getByLabel('Radius (nautical miles)').fill('12');
    await box.getByRole('button', { name: 'Save zone' }).click();

    await expect(box).toBeHidden();
    await expect(page.getByText('Saved', { exact: true })).toBeVisible();
    await expect(page.getByText('10.5, 20.25 · 12 nm')).toBeVisible();
    expect(puts).toEqual([
      {
        key: 'Nasha:Public:PrivacyZones',
        body: {
          value: [
            EXISTING,
            { name: 'Second zone', lat: 10.5, lon: 20.25, radiusNm: 12 },
          ],
          confirm: false,
        },
      },
    ]);
  });

  test('a name that another zone has is refused', async ({ page }) => {
    await openZones(page);
    await page.getByRole('button', { name: 'Add zone' }).click();
    const box = dialog(page, 'Add privacy zone');
    await box.getByLabel('Name').fill('test ZONE');
    await box.getByLabel('Latitude (-90 to 90)').fill('1');
    await box.getByLabel('Longitude (-180 to 180)').fill('2');
    await box.getByRole('button', { name: 'Save zone' }).click();
    await expect(box.getByRole('alert')).toHaveText(
      'Another zone already has that name.',
    );
  });

  test('Cancel leaves the list and the server as they were', async ({
    page,
  }) => {
    const puts = await openZones(page);
    await page.getByRole('button', { name: /^Edit/ }).click();
    const box = dialog(page, 'Edit privacy zone');
    await box.getByLabel('Name').fill('Changed');
    await box.getByLabel('Latitude (-90 to 90)').fill('11');
    await box.getByRole('button', { name: 'Cancel' }).click();
    await expect(box).toBeHidden();
    await expect(page.getByText('10, 20 · 25 nm')).toBeVisible();
    await expect(page.getByText('Changed')).toHaveCount(0);
    expect(puts).toEqual([]);
  });

  test('clicking the map fills the position, and clicking again moves it', async ({
    page,
  }) => {
    await openZones(page, { zones: [] });
    await page.getByRole('button', { name: 'Add zone' }).click();
    const box = dialog(page, 'Add privacy zone');
    const canvas = box.locator('canvas.maplibregl-canvas');
    await expect(canvas).toBeVisible({ timeout: 20_000 });
    const lat = box.getByLabel('Latitude (-90 to 90)');
    const lon = box.getByLabel('Longitude (-180 to 180)');
    await canvas.click({ position: { x: 150, y: 120 } });
    await expect(lat).toHaveValue(/^-?\d+(\.\d+)?$/);
    await expect(lon).toHaveValue(/^-?\d+(\.\d+)?$/);
    const first = [await lat.inputValue(), await lon.inputValue()];
    await canvas.click({ position: { x: 300, y: 200 } });
    await expect
      .poll(async () => [await lat.inputValue(), await lon.inputValue()])
      .not.toEqual(first);
    expect(Math.abs(Number(await lat.inputValue()))).toBeLessThanOrEqual(90);
    expect(Math.abs(Number(await lon.inputValue()))).toBeLessThanOrEqual(180);
  });

  test('when the map cannot load, it says so and the number fields still save a zone', async ({
    page,
  }) => {
    const puts = await openZones(page, { tokenFails: true });
    await page.getByRole('button', { name: 'Add zone' }).click();
    const box = dialog(page, 'Add privacy zone');
    await expect(
      box.getByText('The map could not load; enter the position as numbers.'),
    ).toBeVisible();
    await box.getByLabel('Name').fill('Typed zone');
    await box.getByLabel('Latitude (-90 to 90)').fill('-12.5');
    await box.getByLabel('Longitude (-180 to 180)').fill('-30');
    await box.getByRole('button', { name: 'Save zone' }).click();
    await expect(box).toBeHidden();
    await expect(page.getByText('-12.5, -30 · 25 nm')).toBeVisible();
    expect(puts).toHaveLength(1);
  });

  test('the dialog asks for no basemap until it is opened', async ({
    page,
  }) => {
    const asked: string[] = [];
    page.on('request', (request) => {
      if (request.url().includes('/api/public-files/token')) {
        asked.push(request.url());
      }
    });
    await openZones(page);
    await page.waitForLoadState('networkidle');
    expect(asked).toEqual([]);
    await page.getByRole('button', { name: 'Add zone' }).click();
    await expect.poll(() => asked.length).toBeGreaterThan(0);
  });
});

// The browser's position sets only where a NEW zone's map starts
// (browser-position.ts). The map's wrapper says which view it started with
// ("browser" or "world"), never a coordinate; the basemap files are 404 here,
// so these specs prove that the view was chosen and that nothing else was
// filled, not what the tiles show. Position values are made up.
test.describe('the starting view of a new zone', () => {
  test.beforeEach(async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 900 });
    // Counts the asks without keeping what was answered.
    await page.addInitScript(() => {
      const counter = { calls: 0 };
      (window as unknown as { __geoAsks: typeof counter }).__geoAsks = counter;
      const real = navigator.geolocation.getCurrentPosition.bind(
        navigator.geolocation,
      );
      navigator.geolocation.getCurrentPosition = (ok, bad, options) => {
        counter.calls += 1;
        real(ok, bad, options);
      };
    });
  });

  const asks = (page: Page) =>
    page.evaluate(
      () =>
        (window as unknown as { __geoAsks: { calls: number } }).__geoAsks.calls,
    );

  test('with the browser position granted, the map starts there and nothing is filled in', async ({
    page,
    context,
  }) => {
    await context.grantPermissions(['geolocation']);
    await context.setGeolocation({ latitude: 10.0, longitude: 20.0 });
    await openZones(page, { zones: [] });
    await page.getByRole('button', { name: 'Add zone' }).click();
    const box = dialog(page, 'Add privacy zone');
    const secure = await page.evaluate(() => window.isSecureContext);
    test.skip(
      !secure,
      'Geolocation needs a secure context; the serverless host is plain http.',
    );
    await expect(box.locator('[data-start-view]')).toHaveAttribute(
      'data-start-view',
      'browser',
      {
        timeout: 20_000,
      },
    );
    await expect(box.getByLabel('Latitude (-90 to 90)')).toHaveValue('');
    await expect(box.getByLabel('Longitude (-180 to 180)')).toHaveValue('');
    expect(await asks(page)).toBe(1);
  });

  test('with it refused, the world view stays and the dialog works', async ({
    page,
    context,
  }) => {
    await context.clearPermissions();
    await openZones(page, { zones: [] });
    await page.getByRole('button', { name: 'Add zone' }).click();
    const box = dialog(page, 'Add privacy zone');
    await expect(box.locator('[data-start-view]')).toBeVisible({
      timeout: 20_000,
    });
    await expect.poll(() => asks(page)).toBe(1);
    await expect(box.locator('[data-start-view]')).toHaveAttribute(
      'data-start-view',
      'world',
    );
    await box.getByLabel('Name').fill('Typed zone');
    await box.getByLabel('Latitude (-90 to 90)').fill('3');
    await box.getByLabel('Longitude (-180 to 180)').fill('4');
    await box.getByRole('button', { name: 'Save zone' }).click();
    await expect(box).toBeHidden();
  });

  test('Edit never asks the browser for its position', async ({
    page,
    context,
  }) => {
    await context.grantPermissions(['geolocation']);
    await context.setGeolocation({ latitude: 10.0, longitude: 20.0 });
    await openZones(page);
    await page.getByRole('button', { name: /^Edit/ }).click();
    const box = dialog(page, 'Edit privacy zone');
    await expect(box.locator('[data-start-view]')).toBeVisible({
      timeout: 20_000,
    });
    await expect(box.locator('[data-start-view]')).toHaveAttribute(
      'data-start-view',
      'world',
    );
    expect(await asks(page)).toBe(0);
  });
});

// The open dialog, in both themes at a wide, a middle and a phone width.
for (const scheme of ['light', 'dark'] as const) {
  for (const width of [1280, 1024, 390]) {
    test(`the zone dialog has no blocking accessibility violations, ${scheme}, ${String(width)} px`, async ({
      page,
    }) => {
      await page.setViewportSize({ width, height: 900 });
      await page.emulateMedia({ colorScheme: scheme });
      await openZones(page);
      await page.getByRole('button', { name: /^Edit/ }).click();
      const box = dialog(page, 'Edit privacy zone');
      await expect(box).toBeVisible();
      await expect(
        box.getByRole('button', { name: 'Save zone' }),
      ).toBeVisible();
      await expectNoBlockingAxeViolations(page);
      // A phone gets the whole screen.
      if (width < 640) {
        const size = await box.boundingBox();
        expect(size?.width ?? 0).toBeGreaterThanOrEqual(width - 1);
      }
    });
  }
}
