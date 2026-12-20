/*
 * Module Name
 *
 *      admin-settings.spec.ts
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md section 4
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      The Owner's settings page, against a stubbed /api/settings: CI has no
 *      API.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page, Route } from '@playwright/test';
import {
  sampleChanges,
  sampleLastRun,
  sampleResponse,
  sampleRun,
  sampleSetting,
} from '../unit/components/admin/settings/fixtures';
import {
  expect,
  expectNoBlockingAxeViolations,
  stubSignIn,
  test,
  waitForAccount,
} from './support';

// The sidebar's own buttons, never the Home tiles with the same names.
function nav(page: Page) {
  return page.getByRole('navigation', { name: 'Settings categories' });
}

interface Stub {
  puts: {
    key: string;
    ifMatch: string | undefined;
    body: { value: unknown; confirm: boolean };
  }[];
}

// What the API answers, in memory. `conflictOnce` makes the first save of that
// key a 412 carrying someone else's value.
interface StubOptions {
  conflictOnce?: string;
  // The first save of that key is a 409 Busy, as while processing runs.
  busyOnce?: string;
  // The delay row starts at 00:00 (the public privacy rules off).
  rulesOff?: boolean;
  // A save of 0 without confirm is answered like the server does: 400 with the
  // words of the confirmation.
  confirmZero?: boolean;
}

const BUSY_TEXT = 'Processing is running, try again in a few minutes.';

const DELAY_KEY = 'Nasha:Public:DelayMinutes';

const RULES_OFF_CONFIRM =
  'This switches off the public privacy rules: everyone can see every passage, including the one in progress, and privacy zones and the hold-back are ignored. Send confirm to go ahead.';

async function stubSettings(
  page: Page,
  options: StubOptions = {},
): Promise<Stub> {
  const stub: Stub = { puts: [] };
  let conflicted = false;
  let busied = false;
  const response = sampleResponse();
  const delayRow = response.settings.find(
    (setting) => setting.key === DELAY_KEY,
  );
  if (options.rulesOff && delayRow) {
    delayRow.value = 0;
    delayRow.isDefault = false;
  }
  await page.route('**/api/settings**', async (route: Route) => {
    const url = new URL(route.request().url());
    const method = route.request().method();
    if (url.pathname === '/api/settings' && method === 'GET') {
      return route.fulfill({ json: response });
    }
    if (url.pathname === '/api/settings/changes') {
      return route.fulfill({ json: { changes: sampleChanges } });
    }
    const key = decodeURIComponent(url.pathname.replace('/api/settings/', ''));
    const current = response.settings.find((setting) => setting.key === key);
    if (!current || method !== 'PUT') {
      return route.fulfill({ status: 404, json: { title: 'Not Found' } });
    }
    const body = route.request().postDataJSON() as {
      value: unknown;
      confirm: boolean;
    };
    stub.puts.push({
      key,
      ifMatch: route.request().headers()['if-match'],
      body,
    });
    if (
      options.confirmZero &&
      key === DELAY_KEY &&
      body.value === 0 &&
      !body.confirm
    ) {
      return route.fulfill({
        status: 400,
        contentType: 'application/problem+json',
        json: {
          title: 'Bad Request',
          status: 400,
          errors: { confirm: [RULES_OFF_CONFIRM] },
        },
      });
    }
    if (options.busyOnce === key && !busied) {
      busied = true;
      return route.fulfill({
        status: 409,
        contentType: 'application/problem+json',
        json: { title: 'Conflict', status: 409, detail: BUSY_TEXT },
      });
    }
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
      json: {
        ...current,
        value: body.value,
        isDefault: false,
        eTag: '"saved"',
      },
    });
  });
  return stub;
}

interface ProcessBody {
  reprocess: boolean;
  confirm: boolean;
  confirmHidden: boolean;
}

interface ProcessStub {
  posts: ProcessBody[];
  // The failure times the card acknowledged.
  acks: string[];
}

// What GET /api/tracking/process/last answers after a press, one state per read
// (the last one repeats).
type LastState = 'queued' | 'running' | 'done' | 'failedAborted';

const FINISHED_AT = '2026-12-10T15:09:00+00:00';

const failureShown = {
  message:
    'The reprocess failed at step 1 (Passage log). It was not retried. The passages may be incomplete: check them and run Reprocess again.',
  at: FINISHED_AT,
};

function lastIn(state: LastState, late: number) {
  const base = { ...sampleLastRun, lateGpsFixes: late };
  switch (state) {
    case 'queued':
      return { ...base, requested: true };
    case 'running':
      return { ...base, running: true };
    case 'failedAborted':
      return {
        ...base,
        reprocessFailure: failureShown,
        last: {
          ...sampleRun,
          status: 'failed',
          message:
            'The reprocess failed at step 1 (Passage log). It was not retried.',
          finishedAt: FINISHED_AT,
        },
      };
    default:
      return {
        ...base,
        last: {
          ...sampleRun,
          message: 'Done: 3 legs and 4 stays; stats updated.',
          finishedAt: FINISHED_AT,
        },
      };
  }
}

// The Process positions calls: a press answers 202 "queued" at once, then the
// last-run reads go through `states`.
async function stubProcess(
  page: Page,
  options: { states?: LastState[]; hiddenLoss?: number; late?: number } = {},
): Promise<ProcessStub> {
  const stub: ProcessStub = { posts: [], acks: [] };
  const states = options.states ?? ['done'];
  const late = options.late ?? 0;
  let readsSincePress = 0;
  await page.route('**/api/tracking/process**', async (route: Route) => {
    const url = new URL(route.request().url());
    if (url.pathname === '/api/tracking/process/failure/acknowledge') {
      stub.acks.push((route.request().postDataJSON() as { at: string }).at);
      return route.fulfill({ status: 204 });
    }
    if (url.pathname === '/api/tracking/process/last') {
      if (stub.posts.length === 0) {
        return route.fulfill({
          json: { ...sampleLastRun, lateGpsFixes: late },
        });
      }
      const state =
        states[Math.min(readsSincePress, states.length - 1)] ?? 'done';
      readsSincePress += 1;
      const answer = lastIn(state, late);
      // The server clears an acknowledged failure, so no later read carries it.
      return route.fulfill({
        json:
          stub.acks.length > 0 ? { ...answer, reprocessFailure: null } : answer,
      });
    }
    const body = route.request().postDataJSON() as ProcessBody;
    // A reprocess that would make hidden passages visible again is refused until
    // it is confirmed a second time.
    if (body.reprocess && options.hiddenLoss && !body.confirmHidden) {
      stub.posts.push(body);
      return route.fulfill({
        status: 400,
        contentType: 'application/problem+json',
        json: {
          title: 'One or more validation errors occurred.',
          status: 400,
          errors: {
            confirmHidden: [
              `${String(options.hiddenLoss)} hidden passages have no matching leg after this reprocess (no leg starts at the same time). A leg over the same time is hidden in its place; check the passages afterwards and hide again any that you want hidden. Confirm to reprocess anyway.`,
            ],
          },
        },
      });
    }
    stub.posts.push(body);
    readsSincePress = 0;
    return route.fulfill({
      status: 202,
      json: {
        status: 'queued',
        message: body.reprocess
          ? 'Triggered: the reprocess is queued and runs in the background. This card shows the result when it finishes.'
          : 'Triggered: processing is queued and runs in the background. This card shows the result when it finishes.',
        reprocess: body.reprocess,
      },
    });
  });
  return stub;
}

async function open(page: Page, stubOptions: StubOptions = {}): Promise<Stub> {
  await stubSignIn(page, 'owner');
  const stub = await stubSettings(page, stubOptions);
  await page.goto('/admin/');
  await waitForAccount(page, 'owner');
  // A phone starts on the list of categories, and Home is a page you drill
  // into; a desktop shows Home at once.
  const phone = (page.viewportSize()?.width ?? 1280) < 768;
  await expect(
    phone
      ? nav(page).getByRole('button', { name: 'General', exact: true })
      : page.getByRole('heading', { level: 2, name: 'Home' }),
  ).toBeVisible();
  return stub;
}

// The Process positions row with its status line loaded, ready for an
// accessibility check.
async function showProcessRow(page: Page) {
  await nav(page)
    .getByRole('button', { name: 'Map and tracking', exact: true })
    .click();
  const row = page.locator('#settings-row-Nasha-Tracking-ProcessNow');
  await expect(row.getByText(/Last run finished/)).toBeVisible();
  await row.getByRole('button', { name: 'Reprocess…' }).click();
  await expect(
    row.getByText('Reprocess all stored segments with the current settings?'),
  ).toBeVisible();
}

test.describe('settings page, desktop', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  test('Home shows a tile for every category and the recently changed list', async ({
    page,
  }) => {
    await open(page);
    const main = page.locator('#settings-pane');
    for (const label of [
      'General',
      'Public and privacy',
      'Alerts and devices',
      'About',
    ]) {
      await expect(
        main.getByRole('button', { name: new RegExp(label) }).first(),
      ).toBeVisible();
    }
    await expect(
      main.getByRole('heading', { name: 'Recently changed' }),
    ).toBeVisible();
    await expect(main.getByText('48:00 to 24:00')).toBeVisible();
    await expect(
      nav(page).getByRole('button', { name: 'Home', exact: true }),
    ).toHaveAttribute('aria-current', 'page');
  });

  test('a recent change opens its category and flashes its row', async ({
    page,
  }) => {
    await open(page);
    await page.locator('#settings-pane').getByText('48:00 to 24:00').click();
    await expect(
      page.getByRole('heading', { level: 2, name: 'Public and privacy' }),
    ).toBeVisible();
    await expect(
      page.locator('#settings-row-Nasha-Public-DelayMinutes'),
    ).toBeFocused();
  });

  test('a saved text setting is sent with its ETag and shows Saved and published', async ({
    page,
  }) => {
    const stub = await open(page);
    await nav(page)
      .getByRole('button', { name: 'General', exact: true })
      .click();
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

  test('the boat time zone is shown as information, with no control to change it', async ({
    page,
  }) => {
    const stub = await open(page);
    await nav(page)
      .getByRole('button', { name: 'General', exact: true })
      .click();
    const row = page.locator('#settings-row-Nasha-Logbook-BoatTimeZone');
    await expect(row).toContainText('Boat time zone');
    await expect(row).toContainText('America/New_York');
    await expect(row.getByRole('combobox')).toHaveCount(0);
    await expect(row.getByRole('textbox')).toHaveCount(0);
    expect(stub.puts).toEqual([]);
  });

  test('someone else changing it meanwhile offers their version or mine', async ({
    page,
  }) => {
    await open(page, { conflictOnce: 'Nasha:General:CruisingRegion' });
    await nav(page)
      .getByRole('button', { name: 'General', exact: true })
      .click();
    const region = page.getByLabel('Cruising region');
    await region.fill('Gulf Coast');
    await region.blur();

    await expect(
      page.getByText('Someone else changed this while you were editing.'),
    ).toBeVisible();
    await page.getByRole('button', { name: 'Reload their version' }).click();
    await expect(region).toHaveValue('Gulf Coast (Shannon)');
  });

  test("a save while processing runs shows the server's words and keeps the typed value", async ({
    page,
  }) => {
    const stub = await open(page, { busyOnce: 'Nasha:General:CruisingRegion' });
    await nav(page)
      .getByRole('button', { name: 'General', exact: true })
      .click();
    const region = page.getByLabel('Cruising region');
    await region.fill('Gulf Coast');
    await region.blur();

    await expect(page.getByText(BUSY_TEXT)).toBeVisible();
    await expect(region).toHaveValue('Gulf Coast');
    expect(stub.puts).toHaveLength(1);
  });

  test('overwrite with mine sends their ETag', async ({ page }) => {
    const stub = await open(page, {
      conflictOnce: 'Nasha:General:CruisingRegion',
    });
    await nav(page)
      .getByRole('button', { name: 'General', exact: true })
      .click();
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
    await nav(page)
      .getByRole('button', { name: 'Public and privacy', exact: true })
      .click();
    const distance = page
      .getByLabel("Keep clear of the boat's current position", { exact: true })
      .first();
    await distance.fill('600');
    await distance.blur();

    await expect(page.getByText(/Must be at most 500/)).toBeVisible();
    expect(stub.puts).toEqual([]);
  });

  test('a setting nothing reads yet is greyed with a Coming soon badge and cannot be edited', async ({
    page,
  }) => {
    await open(page);
    await nav(page)
      .getByRole('button', { name: 'General', exact: true })
      .click();
    const row = page.locator('#settings-row-Nasha-General-ContactForwardTo');
    await expect(row.getByText('Coming soon')).toBeVisible();
    await expect(row.getByRole('textbox')).toBeDisabled();
  });

  test('read-only facts have no Coming soon badge and no input', async ({
    page,
  }) => {
    await open(page);
    await nav(page).getByRole('button', { name: 'About', exact: true }).click();
    const row = page.locator('#settings-row-Nasha-About-Version');
    await expect(row.getByText('1.2.3')).toBeVisible();
    await expect(row.getByText('Coming soon')).toHaveCount(0);
  });

  test('search finds a setting that is not wired yet; Escape clears it', async ({
    page,
  }) => {
    await open(page);
    const search = page.getByRole('searchbox', { name: 'Search settings' });
    await search.fill('wind');
    await expect(
      page.getByRole('heading', { level: 2, name: 'Results for “wind”' }),
    ).toBeVisible();
    await expect(
      page.locator('#settings-row-Nasha-Alerts-WindKnots'),
    ).toBeVisible();
    await search.press('Escape');
    await expect(search).toHaveValue('');
    await expect(
      page.getByRole('heading', { level: 2, name: 'Home' }),
    ).toBeVisible();
  });

  test('the arrow keys move through the sidebar and keep focus on it', async ({
    page,
  }) => {
    await open(page);
    await nav(page).getByRole('button', { name: 'Home', exact: true }).focus();
    await page.keyboard.press('ArrowDown');
    await expect(
      page.getByRole('heading', { level: 2, name: 'General' }),
    ).toBeVisible();
    await expect(
      nav(page).getByRole('button', { name: 'General', exact: true }),
    ).toBeFocused();
    await page.keyboard.press('End');
    await expect(
      nav(page).getByRole('button', { name: 'About', exact: true }),
    ).toBeFocused();
    await page.keyboard.press('Home');
    await expect(
      page.getByRole('heading', { level: 2, name: 'Home' }),
    ).toBeVisible();
  });

  test('the pane and the sidebar scroll inside the box and never move the page; the page scrolls to the site footer', async ({
    page,
  }) => {
    await open(page);
    await nav(page)
      .getByRole('button', { name: 'Public and privacy', exact: true })
      .click();
    const box = async () =>
      page.evaluate(() => {
        const pane = document.getElementById('settings-pane');
        const sidebar = document.querySelector(
          'nav[aria-label="Settings categories"]',
        );
        if (!pane || !sidebar) {
          throw new Error('The settings layout is missing.');
        }
        return {
          scrollY: Math.round(window.scrollY),
          documentOverflow:
            document.documentElement.scrollHeight - window.innerHeight,
          paneScrollTop: Math.round(pane.scrollTop),
          paneScrolls: getComputedStyle(pane).overflowY === 'auto',
          sidebarTop: Math.round(sidebar.getBoundingClientRect().top),
        };
      });

    // The site footer sits below the box, so the document is taller than the
    // window.
    const before = await box();
    expect(before.documentOverflow).toBeGreaterThan(0);
    expect(before.paneScrolls).toBe(true);
    await expect(page.locator('body > footer')).toBeAttached();

    // Scrolling inside the pane moves the pane, not the document or the
    // sidebar, even past its end (overscroll is contained). The stubbed
    // category is short, so a spacer makes the pane overflow whatever the font
    // and window; the layout is under test, not the rows.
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
    // A wheel scroll is applied after the call returns, so wait until the pane
    // moved and then stopped before measuring.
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

    // The page itself scrolls to reveal the footer, and the box keeps its own
    // scroll positions.
    await page.evaluate(() => {
      window.scrollTo(0, document.documentElement.scrollHeight);
    });
    await expect(page.locator('body > footer')).toBeInViewport();
    expect((await box()).paneScrollTop).toBe(afterWheel.paneScrollTop);
  });

  test('switching category returns the pane to the top', async ({ page }) => {
    await open(page);
    await nav(page)
      .getByRole('button', { name: 'Public and privacy', exact: true })
      .click();
    await page.locator('#settings-pane').evaluate((pane) => {
      pane.scrollTop = 50;
    });
    await nav(page)
      .getByRole('button', { name: 'General', exact: true })
      .click();
    expect(
      await page.locator('#settings-pane').evaluate((pane) => pane.scrollTop),
    ).toBe(0);
  });

  test('Map and tracking has a working Process positions row and no Coming soon duplicate of it', async ({
    page,
  }) => {
    await stubProcess(page);
    await open(page);
    await nav(page)
      .getByRole('button', { name: 'Map and tracking', exact: true })
      .click();
    const row = page.locator('#settings-row-Nasha-Tracking-ProcessNow');
    await expect(
      row.getByRole('button', { name: 'Process positions' }),
    ).toBeEnabled();
    await expect(row.getByRole('button', { name: 'Reprocess…' })).toBeEnabled();
    await expect(row.getByText('Coming soon')).toHaveCount(0);
    await expect(
      row.getByText(/Last run finished .* Done: 13 legs and 13 stays/),
    ).toBeVisible();
    await expect(
      row.getByText(
        'The next run starts about 5 minutes after new positions arrive.',
      ),
    ).toBeVisible();
    // The old placeholder for the same job is gone; a different action that
    // does nothing yet keeps its badge.
    await expect(page.getByText('Recalculate')).toHaveCount(0);
    await expect(
      page.locator('#settings-row-Nasha-Data-Export').getByText('Coming soon'),
    ).toBeVisible();
  });

  test('pressing Process positions says it was triggered at once and follows the run: queued, going, then the result', async ({
    page,
  }) => {
    const process = await stubProcess(page, {
      states: ['queued', 'running', 'done'],
    });
    await open(page);
    await nav(page)
      .getByRole('button', { name: 'Map and tracking', exact: true })
      .click();
    const row = page.locator('#settings-row-Nasha-Tracking-ProcessNow');
    await row.getByRole('button', { name: 'Process positions' }).click();

    // The page is not held: the answer is "triggered", the buttons stay usable
    // and the status line says queued.
    await expect(
      row.getByText(/^Triggered: processing is queued/),
    ).toBeVisible();
    await expect(
      row.getByText('A run is queued: it starts when the queue picks it up.'),
    ).toBeVisible();
    await expect(
      row.getByRole('button', { name: 'Process positions' }),
    ).toBeEnabled();
    // The card asks again about every 5 seconds, so the next states take a real
    // wait.
    await expect(row.getByText('A run is going now.')).toBeVisible({
      timeout: 15_000,
    });
    await expect(
      row.getByRole('button', { name: 'Process positions' }),
    ).toBeDisabled();
    await expect(
      row.getByText(/^Done: 3 legs and 4 stays; stats updated\./),
    ).toBeVisible({
      timeout: 15_000,
    });
    await expect(
      row.getByRole('button', { name: 'Process positions' }),
    ).toBeEnabled();
    expect(process.posts).toEqual([
      { reprocess: false, confirm: false, confirmHidden: false },
    ]);
  });

  test('the Process card says how many GPS fixes arrived late and that a Reprocess takes them in', async ({
    page,
  }) => {
    await stubProcess(page, { late: 3 });
    await open(page);
    await nav(page)
      .getByRole('button', { name: 'Map and tracking', exact: true })
      .click();
    const row = page.locator('#settings-row-Nasha-Tracking-ProcessNow');
    await expect(
      row.getByText(
        '3 GPS fixes arrived that are older than the newest segment: run Reprocess.',
      ),
    ).toBeVisible();
  });

  test('Reprocess asks first, sends nothing on Cancel, and sends the confirm on Reprocess', async ({
    page,
  }) => {
    const process = await stubProcess(page);
    await open(page);
    await nav(page)
      .getByRole('button', { name: 'Map and tracking', exact: true })
      .click();
    const row = page.locator('#settings-row-Nasha-Tracking-ProcessNow');
    await row.getByRole('button', { name: 'Reprocess…' }).click();
    await expect(
      row.getByText('Reprocess all stored segments with the current settings?'),
    ).toBeVisible();
    await row.getByRole('button', { name: 'Cancel' }).click();
    await expect(row.getByText('Reprocess all stored segments')).toHaveCount(0);
    expect(process.posts).toEqual([]);

    await row.getByRole('button', { name: 'Reprocess…' }).click();
    await row.getByRole('button', { name: 'Reprocess', exact: true }).click();
    await expect(row.getByText(/^Done: 3 legs and 4 stays/)).toBeVisible();
    expect(process.posts).toEqual([
      { reprocess: true, confirm: true, confirmHidden: false },
    ]);
  });

  test('a reprocess that would make hidden passages visible asks again with the count and sends the second confirm only on Reprocess anyway', async ({
    page,
  }) => {
    const process = await stubProcess(page, { hiddenLoss: 2 });
    await open(page);
    await nav(page)
      .getByRole('button', { name: 'Map and tracking', exact: true })
      .click();
    const row = page.locator('#settings-row-Nasha-Tracking-ProcessNow');
    await row.getByRole('button', { name: 'Reprocess…' }).click();
    await row.getByRole('button', { name: 'Reprocess', exact: true }).click();
    await expect(
      row.getByText(/^2 hidden passages have no matching leg/),
    ).toBeVisible();
    await expect(
      row.getByText(/hide again any that you want hidden/),
    ).toBeVisible();
    await row.getByRole('button', { name: 'Cancel' }).click();
    await expect(
      row.getByText(/hidden passages have no matching leg/),
    ).toHaveCount(0);
    expect(process.posts).toEqual([
      { reprocess: true, confirm: true, confirmHidden: false },
    ]);

    await row.getByRole('button', { name: 'Reprocess…' }).click();
    await row.getByRole('button', { name: 'Reprocess', exact: true }).click();
    await row.getByRole('button', { name: 'Reprocess anyway' }).click();
    await expect(row.getByText(/^Done: 3 legs and 4 stays/)).toBeVisible();
    expect(process.posts.at(-1)).toEqual({
      reprocess: true,
      confirm: true,
      confirmHidden: true,
    });
  });

  test('a queued Reprocess that fails is shown as an error, not retried, and acknowledged once so it is not shown again', async ({
    page,
  }) => {
    const process = await stubProcess(page, { states: ['failedAborted'] });
    await open(page);
    await nav(page)
      .getByRole('button', { name: 'Map and tracking', exact: true })
      .click();
    const row = page.locator('#settings-row-Nasha-Tracking-ProcessNow');
    await row.getByRole('button', { name: 'Reprocess…' }).click();
    await row.getByRole('button', { name: 'Reprocess', exact: true }).click();
    const alert = row.getByTestId('process-failure');
    await expect(alert).toContainText(
      'The reprocess failed at step 1 (Passage log). It was not retried.',
    );
    await expect(alert).toContainText('The passages may be incomplete');
    await expect(row.getByText('Nothing was left half done')).toHaveCount(0);
    // The card cleared it on the server after rendering it; a fresh page load
    // then shows no failure.
    await expect.poll(() => process.acks).toEqual([failureShown.at]);
    await page.reload();
    await nav(page)
      .getByRole('button', { name: 'Map and tracking', exact: true })
      .click();
    await expect(row.getByText(/Last run finished/)).toBeVisible();
    await expect(row.getByTestId('process-failure')).toHaveCount(0);
    expect(process.acks).toHaveLength(1);
  });

  test('has no serious accessibility violations', async ({ page }) => {
    await stubProcess(page);
    await open(page);
    await expectNoBlockingAxeViolations(page);
    await nav(page)
      .getByRole('button', { name: 'Public and privacy', exact: true })
      .click();
    await expectNoBlockingAxeViolations(page);
    await nav(page)
      .getByRole('button', { name: 'General', exact: true })
      .click();
    await expect(
      page.locator('#settings-row-Nasha-Logbook-BoatTimeZone'),
    ).toContainText('America/New_York');
    await expectNoBlockingAxeViolations(page);
    await showProcessRow(page);
    await expectNoBlockingAxeViolations(page);
  });

  test('has no serious accessibility violations in the dark theme', async ({
    page,
  }) => {
    await page.emulateMedia({ colorScheme: 'dark' });
    await stubProcess(page);
    await open(page);
    await expectNoBlockingAxeViolations(page);
    await nav(page)
      .getByRole('button', { name: 'General', exact: true })
      .click();
    await expect(
      page.locator('#settings-row-Nasha-Logbook-BoatTimeZone'),
    ).toContainText('America/New_York');
    await expectNoBlockingAxeViolations(page);
    await showProcessRow(page);
    await expectNoBlockingAxeViolations(page);
  });
});

test.describe('settings page, phone', () => {
  test.use({ viewport: { width: 390, height: 844 } });

  test('the sidebar is a list that drills into a category with a Back button', async ({
    page,
  }) => {
    await open(page);
    await expect(
      nav(page).getByRole('button', { name: 'General', exact: true }),
    ).toBeVisible();
    await nav(page)
      .getByRole('button', { name: 'General', exact: true })
      .click();
    await expect(
      page.getByRole('heading', { level: 2, name: 'General' }),
    ).toBeFocused();
    await page.getByRole('button', { name: 'Settings', exact: true }).click();
    await expect(
      nav(page).getByRole('button', { name: 'General', exact: true }),
    ).toBeFocused();
  });

  test('has no serious accessibility violations', async ({ page }) => {
    await stubProcess(page);
    await open(page);
    await expectNoBlockingAxeViolations(page);
    await nav(page)
      .getByRole('button', { name: 'General', exact: true })
      .click();
    await expect(
      page.locator('#settings-row-Nasha-Logbook-BoatTimeZone'),
    ).toContainText('America/New_York');
    await expectNoBlockingAxeViolations(page);
    // A phone drills into a category; Back returns to the list.
    await page.getByRole('button', { name: 'Settings', exact: true }).click();
    await showProcessRow(page);
    await expectNoBlockingAxeViolations(page);
  });
});

test('the privacy zone editor asks before removing a zone', async ({
  page,
}) => {
  await stubSignIn(page, 'owner');
  const response = sampleResponse();
  const zones = response.settings.find(
    (setting) => setting.key === 'Nasha:Public:PrivacyZones',
  );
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
    const body = route.request().postDataJSON() as {
      value: unknown;
      confirm: boolean;
    };
    sent.push({ confirm: body.confirm });
    if (!body.confirm) {
      return route.fulfill({
        status: 400,
        contentType: 'application/problem+json',
        json: {
          title: 'Bad Request',
          status: 400,
          errors: {
            confirm: [
              'Removing a zone can make positions public. Send confirm to go ahead.',
            ],
          },
        },
      });
    }
    return route.fulfill({
      json: { ...zones, value: body.value, eTag: '"zones2"' },
    });
  });
  await page.setViewportSize({ width: 1280, height: 800 });
  await page.goto('/admin/');
  await waitForAccount(page, 'owner');
  await nav(page)
    .getByRole('button', { name: 'Public and privacy', exact: true })
    .click();

  await page.getByRole('button', { name: /^Remove/ }).click();
  await expect(page.getByText(/can make positions public/)).toBeVisible();
  await page.getByRole('button', { name: 'Confirm' }).click();

  await expect(page.getByText('Saved', { exact: true })).toBeVisible();
  expect(sent).toEqual([{ confirm: false }, { confirm: true }]);
});

// The Process positions row, with its Reprocess confirmation open, in both themes
// at a wide, a middle and a phone width.
for (const scheme of ['light', 'dark'] as const) {
  for (const width of [1280, 1024, 390]) {
    test(`the Process positions row has no blocking accessibility violations, ${scheme}, ${String(width)} px`, async ({
      page,
    }) => {
      await page.setViewportSize({ width, height: 900 });
      await page.emulateMedia({ colorScheme: scheme });
      await stubProcess(page);
      await open(page);
      await showProcessRow(page);
      await expectNoBlockingAxeViolations(page);
    });
  }
}

// The public delay row: a slider and an hh:mm field that stay in step; 00:00
// switches the public privacy rules off.
const DELAY_NOTICE =
  'Public privacy rules are switched off. Everyone can see every passage, including the one in progress. Privacy zones and the hold-back are ignored.';

async function showDelayRow(page: Page) {
  await nav(page)
    .getByRole('button', { name: 'Public and privacy', exact: true })
    .click();
  const row = page.locator('#settings-row-Nasha-Public-DelayMinutes');
  await expect(row).toBeVisible();
  return {
    row,
    field: row.getByRole('textbox', {
      name: 'Public delay after departure as hours and minutes',
    }),
    slider: row.getByRole('slider'),
  };
}

test.describe('the public delay row, desktop', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  test('renders 24:00 on the slider and in the field, with no privacy notice', async ({
    page,
  }) => {
    await open(page);
    const { row, field, slider } = await showDelayRow(page);
    await expect(field).toHaveValue('24:00');
    await expect(slider).toHaveValue('1440');
    await expect(row.getByText('24 hours 0 minutes')).toBeVisible();
    await expect(row.getByText(DELAY_NOTICE)).toHaveCount(0);
  });

  test('moving the slider with the arrow keys steps 5 minutes and updates the field and the save', async ({
    page,
  }) => {
    const stub = await open(page);
    const { field, slider } = await showDelayRow(page);
    await slider.focus();
    await slider.press('ArrowRight');
    await expect(field).toHaveValue('24:05');
    await slider.press('ArrowRight');
    await expect(field).toHaveValue('24:10');
    await expect
      .poll(() => stub.puts.map((put) => put.body.value))
      .toEqual([1450]);
    expect(stub.puts[0]?.key).toBe(DELAY_KEY);
  });

  test('typing 12:30 moves the slider and saves 750 minutes', async ({
    page,
  }) => {
    const stub = await open(page);
    const { field, slider } = await showDelayRow(page);
    await field.fill('12:30');
    await field.blur();
    await expect(slider).toHaveValue('750');
    await expect
      .poll(() => stub.puts.map((put) => put.body.value))
      .toEqual([750]);
  });

  test('a minute that is not on a step stays in the field', async ({
    page,
  }) => {
    const stub = await open(page);
    const { field, slider } = await showDelayRow(page);
    await field.fill('12:32');
    await field.blur();
    await expect(field).toHaveValue('12:32');
    await expect(slider).toHaveValue('750');
    await expect
      .poll(() => stub.puts.map((put) => put.body.value))
      .toEqual([752]);
  });

  test('72:01 shows the message and sends nothing', async ({ page }) => {
    const stub = await open(page);
    const { row, field } = await showDelayRow(page);
    await field.fill('72:01');
    await field.blur();
    await expect(
      row.getByText('Use a time from 00:00 to 72:00.'),
    ).toBeVisible();
    await expect(field).toHaveAttribute('aria-invalid', 'true');
    expect(stub.puts).toEqual([]);
  });

  test('00:00 asks first, then shows the notice that stays while the value is 0', async ({
    page,
  }) => {
    const stub = await open(page, { confirmZero: true });
    const { row, field } = await showDelayRow(page);
    await field.fill('00:00');
    await field.blur();
    await expect(
      row.getByText(/This switches off the public privacy rules/),
    ).toBeVisible();
    await expect(row.getByText(DELAY_NOTICE)).toHaveCount(0);
    await row.getByRole('button', { name: 'Confirm' }).click();
    await expect(row.getByText(DELAY_NOTICE)).toBeVisible();
    await expect(field).toHaveValue('00:00');
    expect(stub.puts.map((put) => put.body)).toEqual([
      { value: 0, confirm: false },
      { value: 0, confirm: true },
    ]);
  });

  test('a delay already at 0 shows the notice on load', async ({ page }) => {
    await open(page, { rulesOff: true });
    const { row, field } = await showDelayRow(page);
    await expect(field).toHaveValue('00:00');
    await expect(row.getByText(DELAY_NOTICE)).toBeVisible();
  });
});

// The delay row with the notice showing, in both themes at a wide, a middle and
// a phone width.
for (const scheme of ['light', 'dark'] as const) {
  for (const width of [1280, 1024, 390]) {
    test(`the public delay row with the notice has no blocking accessibility violations, ${scheme}, ${String(width)} px`, async ({
      page,
    }) => {
      await page.setViewportSize({ width, height: 900 });
      await page.emulateMedia({ colorScheme: scheme });
      await open(page, { rulesOff: true });
      const { row } = await showDelayRow(page);
      await expect(row.getByText(DELAY_NOTICE)).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });
  }
}
