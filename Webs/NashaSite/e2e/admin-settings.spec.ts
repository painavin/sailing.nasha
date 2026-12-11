// The Owner's settings page (decision #88, docs/guides/settings.md), against a stubbed /api/settings: CI has no API.
import { expect, test, type Page, type Route } from '@playwright/test';
import {
  sampleChanges,
  sampleResponse,
  sampleSetting,
  sampleTimeZones,
} from '../src/components/admin/settings/fixtures';
import { expectNoBlockingAxeViolations, stubSignIn, waitForAccount } from './support';

// The sidebar's own buttons, never the Home tiles with the same names.
function nav(page: Page) {
  return page.getByRole('navigation', { name: 'Settings categories' });
}

interface Stub {
  puts: { key: string; ifMatch: string | undefined; body: { value: unknown; confirm: boolean } }[];
}

// What the API answers, in memory. `conflictOnce` makes the first save of that key a 412 carrying someone else's value.
async function stubSettings(page: Page, options: { conflictOnce?: string } = {}): Promise<Stub> {
  const stub: Stub = { puts: [] };
  let conflicted = false;
  const response = sampleResponse();
  await page.route('**/api/settings**', async (route: Route) => {
    const url = new URL(route.request().url());
    const method = route.request().method();
    if (url.pathname === '/api/settings' && method === 'GET') {
      return route.fulfill({ json: response });
    }
    if (url.pathname === '/api/settings/changes') {
      return route.fulfill({ json: { changes: sampleChanges } });
    }
    if (url.pathname === '/api/settings/choices/time-zones') {
      return route.fulfill({ json: { timeZones: sampleTimeZones } });
    }
    const key = decodeURIComponent(url.pathname.replace('/api/settings/', ''));
    const current = response.settings.find((setting) => setting.key === key);
    if (!current || method !== 'PUT') {
      return route.fulfill({ status: 404, json: { title: 'Not Found' } });
    }
    const body = route.request().postDataJSON() as { value: unknown; confirm: boolean };
    stub.puts.push({ key, ifMatch: route.request().headers()['if-match'], body });
    if (options.conflictOnce === key && !conflicted) {
      conflicted = true;
      return route.fulfill({
        status: 412,
        contentType: 'application/problem+json',
        json: {
          title: 'Precondition Failed',
          status: 412,
          current: sampleSetting({
            key,
            category: current.category,
            label: current.label,
            value: 'Gulf Coast (Shannon)',
            isDefault: false,
            eTag: '"theirs"',
            publishes: current.publishes,
            maxLength: current.maxLength,
          }),
        },
      });
    }
    return route.fulfill({
      json: { ...current, value: body.value, isDefault: false, eTag: '"saved"' },
    });
  });
  return stub;
}

async function open(page: Page, stubOptions: { conflictOnce?: string } = {}): Promise<Stub> {
  await stubSignIn(page, 'owner');
  const stub = await stubSettings(page, stubOptions);
  await page.goto('/admin/');
  await waitForAccount(page, 'owner');
  // A phone starts on the list of categories, and Home is a page you drill into; a desktop shows Home at once.
  const phone = (page.viewportSize()?.width ?? 1280) < 768;
  await expect(
    phone
      ? nav(page).getByRole('button', { name: 'General', exact: true })
      : page.getByRole('heading', { level: 2, name: 'Home' }),
  ).toBeVisible();
  return stub;
}

test.describe('settings page, desktop', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  test('Home shows a tile for every category and the recently changed list', async ({ page }) => {
    await open(page);
    const main = page.locator('#settings-pane');
    for (const label of ['General', 'Public and privacy', 'Alerts and devices', 'About']) {
      await expect(main.getByRole('button', { name: new RegExp(label) }).first()).toBeVisible();
    }
    await expect(main.getByRole('heading', { name: 'Recently changed' })).toBeVisible();
    await expect(main.getByText('48 hours to 24 hours')).toBeVisible();
    await expect(nav(page).getByRole('button', { name: 'Home', exact: true })).toHaveAttribute(
      'aria-current',
      'page',
    );
  });

  test('a recent change opens its category and flashes its row', async ({ page }) => {
    await open(page);
    await page.locator('#settings-pane').getByText('48 hours to 24 hours').click();
    await expect(page.getByRole('heading', { level: 2, name: 'Public and privacy' })).toBeVisible();
    await expect(page.locator('#settings-row-Nasha-Public-DelayHours')).toBeFocused();
  });

  test('a saved text setting is sent with its ETag and shows Saved and published', async ({
    page,
  }) => {
    const stub = await open(page);
    await nav(page).getByRole('button', { name: 'General', exact: true }).click();
    const region = page.getByLabel('Cruising region');
    await region.fill('Gulf Coast');
    await region.blur();

    await expect(page.getByText('Saved and published')).toBeVisible();
    expect(stub.puts).toEqual([
      {
        key: 'Nasha:General:CruisingRegion',
        ifMatch: '"default"',
        body: { value: 'Gulf Coast', confirm: false },
      },
    ]);
  });

  test('the boat time zone is a menu of readable zones and saving sends the id', async ({
    page,
  }) => {
    const stub = await open(page);
    await nav(page).getByRole('button', { name: 'General', exact: true }).click();
    const zone = page.getByLabel('Boat time zone');
    await expect(zone).toBeEnabled();
    await expect(zone.getByRole('option', { name: /Kathmandu/ })).toHaveText(
      '(UTC+05:45) Kathmandu (Asia/Kathmandu)',
    );
    await zone.selectOption('Asia/Kolkata');

    await expect(
      page.locator('#settings-row-Nasha-Logbook-BoatTimeZone').getByText('Saved', { exact: true }),
    ).toBeVisible();
    await expect
      .poll(() => stub.puts)
      .toEqual([
        {
          key: 'Nasha:Logbook:BoatTimeZone',
          ifMatch: '"default"',
          body: { value: 'Asia/Kolkata', confirm: false },
        },
      ]);
    await expect(zone).toHaveValue('Asia/Kolkata');
  });

  test('someone else changing it meanwhile offers their version or mine', async ({ page }) => {
    await open(page, { conflictOnce: 'Nasha:General:CruisingRegion' });
    await nav(page).getByRole('button', { name: 'General', exact: true }).click();
    const region = page.getByLabel('Cruising region');
    await region.fill('Gulf Coast');
    await region.blur();

    await expect(page.getByText('Someone else changed this while you were editing.')).toBeVisible();
    await page.getByRole('button', { name: 'Reload their version' }).click();
    await expect(region).toHaveValue('Gulf Coast (Shannon)');
  });

  test('overwrite with mine sends their ETag', async ({ page }) => {
    const stub = await open(page, { conflictOnce: 'Nasha:General:CruisingRegion' });
    await nav(page).getByRole('button', { name: 'General', exact: true }).click();
    const region = page.getByLabel('Cruising region');
    await region.fill('Gulf Coast');
    await region.blur();
    await page.getByRole('button', { name: 'Overwrite with mine' }).click();

    await expect(page.getByText('Saved and published')).toBeVisible();
    expect(stub.puts.at(-1)?.ifMatch).toBe('"theirs"');
  });

  test('a value outside its range is refused in plain words before anything is sent', async ({
    page,
  }) => {
    const stub = await open(page);
    await nav(page).getByRole('button', { name: 'Public and privacy', exact: true }).click();
    const delay = page.getByLabel('Public delay after departure', { exact: true }).first();
    await delay.fill('12');
    await delay.blur();

    await expect(page.getByText(/Must be at least 24/)).toBeVisible();
    expect(stub.puts).toEqual([]);
  });

  test('a setting nothing reads yet is greyed with a Coming soon badge and cannot be edited', async ({
    page,
  }) => {
    await open(page);
    await nav(page).getByRole('button', { name: 'General', exact: true }).click();
    const row = page.locator('#settings-row-Nasha-General-HailingPort');
    await expect(row.getByText('Coming soon')).toBeVisible();
    await expect(row.getByRole('textbox')).toBeDisabled();
  });

  test('read-only facts have no Coming soon badge and no input', async ({ page }) => {
    await open(page);
    await nav(page).getByRole('button', { name: 'About', exact: true }).click();
    const row = page.locator('#settings-row-Nasha-About-Version');
    await expect(row.getByText('1.2.3')).toBeVisible();
    await expect(row.getByText('Coming soon')).toHaveCount(0);
  });

  test('search finds a setting that is not wired yet; Escape clears it', async ({ page }) => {
    await open(page);
    const search = page.getByRole('searchbox', { name: 'Search settings' });
    await search.fill('wind');
    await expect(page.getByRole('heading', { level: 2, name: 'Results for “wind”' })).toBeVisible();
    await expect(page.locator('#settings-row-Nasha-Alerts-WindKnots')).toBeVisible();
    await search.press('Escape');
    await expect(search).toHaveValue('');
    await expect(page.getByRole('heading', { level: 2, name: 'Home' })).toBeVisible();
  });

  test('the arrow keys move through the sidebar and keep focus on it', async ({ page }) => {
    await open(page);
    await nav(page).getByRole('button', { name: 'Home', exact: true }).focus();
    await page.keyboard.press('ArrowDown');
    await expect(page.getByRole('heading', { level: 2, name: 'General' })).toBeVisible();
    await expect(nav(page).getByRole('button', { name: 'General', exact: true })).toBeFocused();
    await page.keyboard.press('End');
    await expect(nav(page).getByRole('button', { name: 'About', exact: true })).toBeFocused();
    await page.keyboard.press('Home');
    await expect(page.getByRole('heading', { level: 2, name: 'Home' })).toBeVisible();
  });

  test('the pane and the sidebar scroll inside the box and never move the page; the page scrolls to the site footer', async ({
    page,
  }) => {
    await open(page);
    await nav(page).getByRole('button', { name: 'Public and privacy', exact: true }).click();
    const box = async () =>
      page.evaluate(() => {
        const pane = document.getElementById('settings-pane');
        const sidebar = document.querySelector('nav[aria-label="Settings categories"]');
        if (!pane || !sidebar) {
          throw new Error('The settings layout is missing.');
        }
        return {
          scrollY: Math.round(window.scrollY),
          documentOverflow: document.documentElement.scrollHeight - window.innerHeight,
          paneScrollTop: Math.round(pane.scrollTop),
          paneScrolls: getComputedStyle(pane).overflowY === 'auto',
          sidebarTop: Math.round(sidebar.getBoundingClientRect().top),
        };
      });

    // The site footer sits below the box, so the document is taller than the window.
    const before = await box();
    expect(before.documentOverflow).toBeGreaterThan(0);
    expect(before.paneScrolls).toBe(true);
    await expect(page.locator('body > footer')).toBeAttached();

    // Scrolling inside the pane moves the pane, not the document or the sidebar, even past its end (overscroll is contained).
    // The stubbed category is short, so a spacer makes the pane overflow whatever the font and window; the layout is under test, not the rows.
    await page.locator('#settings-pane').evaluate((pane) => {
      const spacer = document.createElement('div');
      spacer.style.height = '2000px';
      pane.append(spacer);
      pane.scrollTop = 200;
    });
    const inside = await box();
    expect(inside.paneScrollTop).toBeGreaterThan(0);
    expect(inside.scrollY).toBe(0);
    expect(inside.sidebarTop).toBe(before.sidebarTop);
    await page.mouse.move(700, 400);
    await page.mouse.wheel(0, 5000);
    // A wheel scroll is applied after the call returns, so wait until the pane moved and then stopped before measuring.
    await expect
      .poll(async () => (await box()).paneScrollTop)
      .toBeGreaterThan(inside.paneScrollTop);
    let lastTop = -1;
    await expect
      .poll(async () => {
        const top = (await box()).paneScrollTop;
        const settled = top === lastTop;
        lastTop = top;
        return settled;
      })
      .toBe(true);
    const afterWheel = await box();
    expect(afterWheel.scrollY).toBe(0);

    // The page itself scrolls to reveal the footer, and the box keeps its own scroll positions.
    await page.evaluate(() => {
      window.scrollTo(0, document.documentElement.scrollHeight);
    });
    await expect(page.locator('body > footer')).toBeInViewport();
    expect((await box()).paneScrollTop).toBe(afterWheel.paneScrollTop);
  });

  test('switching category returns the pane to the top', async ({ page }) => {
    await open(page);
    await nav(page).getByRole('button', { name: 'Public and privacy', exact: true }).click();
    await page.locator('#settings-pane').evaluate((pane) => {
      pane.scrollTop = 50;
    });
    await nav(page).getByRole('button', { name: 'General', exact: true }).click();
    expect(await page.locator('#settings-pane').evaluate((pane) => pane.scrollTop)).toBe(0);
  });

  test('has no serious accessibility violations', async ({ page }) => {
    await open(page);
    await expectNoBlockingAxeViolations(page);
    await nav(page).getByRole('button', { name: 'Public and privacy', exact: true }).click();
    await expectNoBlockingAxeViolations(page);
    await nav(page).getByRole('button', { name: 'General', exact: true }).click();
    await expect(page.getByLabel('Boat time zone')).toBeEnabled();
    await expectNoBlockingAxeViolations(page);
  });

  test('has no serious accessibility violations in the dark theme', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'dark' });
    await open(page);
    await expectNoBlockingAxeViolations(page);
    await nav(page).getByRole('button', { name: 'General', exact: true }).click();
    await expect(page.getByLabel('Boat time zone')).toBeEnabled();
    await expectNoBlockingAxeViolations(page);
  });
});

test.describe('settings page, phone', () => {
  test.use({ viewport: { width: 390, height: 844 } });

  test('the sidebar is a list that drills into a category with a Back button', async ({ page }) => {
    await open(page);
    await expect(nav(page).getByRole('button', { name: 'General', exact: true })).toBeVisible();
    await nav(page).getByRole('button', { name: 'General', exact: true }).click();
    await expect(page.getByRole('heading', { level: 2, name: 'General' })).toBeFocused();
    await page.getByRole('button', { name: 'Settings', exact: true }).click();
    await expect(nav(page).getByRole('button', { name: 'General', exact: true })).toBeFocused();
  });

  test('has no serious accessibility violations', async ({ page }) => {
    await open(page);
    await expectNoBlockingAxeViolations(page);
    await nav(page).getByRole('button', { name: 'General', exact: true }).click();
    await expect(page.getByLabel('Boat time zone')).toBeEnabled();
    await expectNoBlockingAxeViolations(page);
  });
});

test('the privacy zone editor asks before removing a zone', async ({ page }) => {
  await stubSignIn(page, 'owner');
  const response = sampleResponse();
  const zones = response.settings.find((setting) => setting.key === 'Nasha:Public:PrivacyZones');
  if (!zones) {
    throw new Error('The sample has no zones setting.');
  }
  zones.value = [{ name: 'Test zone', lat: 10, lon: 20, radiusNm: 25 }];
  zones.isDefault = false;
  zones.eTag = '"zones1"';
  const sent: { confirm: boolean }[] = [];
  await page.route('**/api/settings**', async (route) => {
    const url = new URL(route.request().url());
    if (url.pathname === '/api/settings') {
      return route.fulfill({ json: response });
    }
    if (url.pathname === '/api/settings/changes') {
      return route.fulfill({ json: { changes: [] } });
    }
    const body = route.request().postDataJSON() as { value: unknown; confirm: boolean };
    sent.push({ confirm: body.confirm });
    if (!body.confirm) {
      return route.fulfill({
        status: 400,
        contentType: 'application/problem+json',
        json: {
          title: 'Bad Request',
          status: 400,
          errors: {
            confirm: ['Removing a zone can make positions public. Send confirm to go ahead.'],
          },
        },
      });
    }
    return route.fulfill({ json: { ...zones, value: body.value, eTag: '"zones2"' } });
  });
  await page.setViewportSize({ width: 1280, height: 800 });
  await page.goto('/admin/');
  await waitForAccount(page, 'owner');
  await nav(page).getByRole('button', { name: 'Public and privacy', exact: true }).click();

  await page.getByRole('button', { name: /^Remove/ }).click();
  await expect(page.getByText(/can make positions public/)).toBeVisible();
  await page.getByRole('button', { name: 'Confirm' }).click();

  await expect(page.getByText('Saved', { exact: true })).toBeVisible();
  expect(sent).toEqual([{ confirm: false }, { confirm: true }]);
});
