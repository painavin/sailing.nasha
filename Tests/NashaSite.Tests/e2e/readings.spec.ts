/*
 * Module Name
 *
 *      readings.spec.ts
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 7
 *
 * Abstract
 *
 *      Tests: the On board today card on the Stats page draws tiles grouped by
 *      category from GET /api/readings, the add and correction icons appear
 *      for an Editor and the Owner only, the Add reading dialog (preselected
 *      meter, the Last line, the lower-than-latest confirmation, Enter and
 *      Escape, focus back on the icon), the in-place correction, the Owner's
 *      Add a meter dialog and tile menu, the empty and failed states, a phone
 *      width, and axe in both themes. Every /api call is stubbed.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page, Route } from '@playwright/test';
import {
  expect,
  expectNoBlockingAxeViolations,
  ignoreApi,
  stubSignIn,
  test,
  type SignInState,
} from './support';

const MINUTES_AGO = (minutes: number): string =>
  new Date(Date.now() - minutes * 60_000).toISOString();

interface Tile {
  id: string;
  name: string;
  kind: 'Counter' | 'Gauge' | 'Event';
  unit: string;
  category: string;
  value: number | null;
  at: string | null;
  source: 'Manual' | 'Push' | null;
  audience?: string;
  runsLast24Hours?: number;
}

function tiles(): Tile[] {
  return [
    {
      id: 'm-engine01',
      name: 'Port engine hours',
      kind: 'Counter',
      unit: 'h',
      category: 'Engines',
      value: 1340.5,
      at: MINUTES_AGO(2),
      source: 'Push',
      audience: 'Public',
    },
    {
      id: 'm-water001',
      name: 'Fresh water',
      kind: 'Counter',
      unit: 'L',
      category: 'Water',
      value: 310,
      at: MINUTES_AGO(60 * 24 * 40),
      source: 'Manual',
      audience: 'Crew',
    },
    {
      id: 'm-fridge01',
      name: 'Fridge temperature',
      kind: 'Gauge',
      unit: '°C',
      category: 'Refrigeration',
      value: 3.5,
      at: MINUTES_AGO(1),
      source: 'Push',
      audience: 'Public',
    },
    {
      id: 'm-bilge001',
      name: 'Bilge pump runs',
      kind: 'Event',
      unit: 's',
      category: 'Other',
      value: 40,
      at: MINUTES_AGO(125),
      source: 'Push',
      audience: 'Public',
      runsLast24Hours: 3,
    },
  ];
}

// What the server sends the public: no audience.
function asPublic(rows: Tile[]): object[] {
  return rows.map((row) => {
    const copy: Partial<Tile> = { ...row };
    delete copy.audience;
    return copy;
  });
}

interface Calls {
  posts: Record<string, unknown>[];
  puts: Record<string, unknown>[];
  series: { id: string; body: Record<string, unknown> }[];
  deletes: string[];
}

// The readings answer and the four write routes, with every call recorded.
async function stubReadings(
  page: Page,
  options: {
    rows?: Tile[];
    status?: number;
    deleteStatus?: number;
    seenPaths?: string[];
    full?: boolean;
  } = {},
): Promise<Calls> {
  const calls: Calls = { posts: [], puts: [], series: [], deletes: [] };
  const rows = options.rows ?? tiles();
  await page.route('**/api/readings', async (route: Route) => {
    if (options.status !== undefined && options.status !== 200) {
      await route.fulfill({
        status: options.status,
        json: { title: 'No', status: options.status },
      });
      return;
    }
    await route.fulfill({
      json:
        options.full === true
          ? {
              series: rows,
              ...(options.seenPaths === undefined
                ? {}
                : { seenPaths: options.seenPaths }),
            }
          : { series: asPublic(rows) },
    });
  });
  await page.route('**/api/vessels/nasha/logbook/settings', (route) =>
    route.fulfill({ json: { boatTimeZone: 'America/New_York' } }),
  );
  await page.route(
    '**/api/vessels/nasha/readings/series/**',
    async (route: Route) => {
      const request = route.request();
      const url = new URL(request.url());
      const id = url.pathname.split('/')[6] ?? '';
      const row = rows.find((candidate) => candidate.id === id) ?? rows[0];
      if (request.method() === 'DELETE') {
        calls.deletes.push(id);
        await route.fulfill(
          options.deleteStatus === 409
            ? {
                status: 409,
                json: {
                  title: 'Conflict',
                  status: 409,
                  detail: 'It is used by 2 maintenance job(s).',
                },
              }
            : { status: 204 },
        );
        return;
      }
      const body = request.postDataJSON() as Record<string, unknown>;
      if (url.pathname.endsWith('/readings')) {
        calls.posts.push({ id, ...body });
        await route.fulfill({
          json: { ...row, value: body.value, source: 'Manual' },
        });
      } else if (url.pathname.endsWith('/latest')) {
        calls.puts.push({ id, ...body });
        await route.fulfill({ json: { ...row, value: body.value } });
      } else {
        calls.series.push({ id, body });
        await route.fulfill({ json: { ...row, ...body, id } });
      }
    },
  );
  return calls;
}

async function openStats(page: Page, state: SignInState): Promise<void> {
  await stubSignIn(page, state);
  await ignoreApi(page, '**/api/stats/visits');
  await page.goto('/stats/');
  await expect(
    page.getByRole('region', { name: 'On board today' }),
  ).toBeVisible();
}

const card = (page: Page) =>
  page.getByRole('region', { name: 'On board today' });

test('the public sees tiles under a heading for each category that has one', async ({
  page,
}) => {
  await stubReadings(page);
  await openStats(page, 'signedOut');

  const groups = card(page).getByRole('heading', { level: 3 });
  await expect(groups).toHaveText([
    'Engines',
    'Water',
    'Refrigeration',
    'Other',
  ]);
  const engine = card(page).locator('[data-series="m-engine01"]');
  await expect(engine).toContainText('Port engine hours');
  await expect(engine).toContainText('1,340.5 h');
  await expect(engine).toContainText('boat, 2 minutes ago');
  await expect(card(page).locator('[data-series="m-fridge01"]')).toContainText(
    '3.5 °C',
  );
  const bilge = card(page).locator('[data-series="m-bilge001"]');
  await expect(bilge).toContainText('40 s');
  await expect(bilge).toContainText('3 runs in the last 24 hours');
  await expect(bilge).toContainText('last run, boat, 2 hours ago');
  // No icon, no button and no audience label for the public.
  await expect(card(page).getByRole('button')).toHaveCount(0);
  await expect(card(page)).not.toContainText('Seen by');
});

test('a manual series that went quiet says so in words, and the removed sample block is gone', async ({
  page,
}) => {
  await stubReadings(page);
  await openStats(page, 'signedOut');

  const water = card(page).locator('[data-series="m-water001"]');
  await expect(water).toContainText('manual, 40 days ago');
  await expect(water.getByText('Not read for a while:')).toBeAttached();
  await expect(page.getByText('Sample data', { exact: true })).toHaveCount(0);
  await expect(page.getByText('Solar today')).toHaveCount(0);
});

test('an empty answer shows the empty state, and a failed one can be tried again', async ({
  page,
}) => {
  await stubReadings(page, { rows: [] });
  await openStats(page, 'signedOut');
  await expect(card(page)).toContainText('No readings have been added yet.');
});

test('a failed load shows a message and Try again asks again', async ({
  page,
}) => {
  let answer = false;
  await stubReadings(page, { status: 500 });
  await page.route('**/api/readings', async (route) => {
    await route.fulfill(
      answer
        ? { json: { series: asPublic(tiles()) } }
        : { status: 500, json: { title: 'No', status: 500 } },
    );
  });
  await openStats(page, 'signedOut');

  await expect(card(page).getByRole('alert')).toContainText(
    'could not be loaded',
  );
  answer = true;
  await card(page).getByRole('button', { name: 'Try again' }).click();
  await expect(card(page).locator('[data-series]')).toHaveCount(4);
});

test('Crew get no icons and no buttons', async ({ page }) => {
  await stubReadings(page, { full: true });
  await openStats(page, 'crew');
  await expect(card(page).getByRole('button')).toHaveCount(0);
});

test('an Editor sees the audience on each tile, and the two icons where they apply', async ({
  page,
}) => {
  await stubReadings(page, { full: true });
  await openStats(page, 'editor');

  const water = card(page).locator('[data-series="m-water001"]');
  await expect(water).toContainText(
    'Seen by: Crew, Lookouts, Editors and the Owner',
  );
  await expect(
    water.getByRole('button', { name: 'Add a reading for Fresh water' }),
  ).toBeVisible();
  await expect(
    water.getByRole('button', {
      name: 'Correct the latest Fresh water reading',
    }),
  ).toBeVisible();
  // The boat's reading may be corrected by the Owner only.
  const engine = card(page).locator('[data-series="m-engine01"]');
  await expect(
    engine.getByRole('button', { name: 'Add a reading for Port engine hours' }),
  ).toBeVisible();
  await expect(
    engine.getByRole('button', {
      name: 'Correct the latest Port engine hours reading',
    }),
  ).toHaveCount(0);
  await expect(
    card(page).getByRole('button', { name: 'Add a meter' }),
  ).toHaveCount(0);
});

test('the add icon opens the dialog with the meter chosen and the Last line, Enter saves and focus comes back', async ({
  page,
}) => {
  const calls = await stubReadings(page, { full: true });
  await openStats(page, 'editor');
  const icon = card(page).getByRole('button', {
    name: 'Add a reading for Fresh water',
  });

  await icon.click();
  const dialog = page.getByRole('dialog', { name: 'Add a reading' });
  await expect(dialog).toBeVisible();
  await expect(dialog.getByLabel('Meter')).toHaveValue('m-water001');
  await expect(
    dialog.getByText(/^Last: 310 L, manual, 40 days ago/),
  ).toBeVisible();
  await expect(dialog.getByLabel('Reading (L)')).toBeFocused();
  await expect(dialog.getByLabel('Reading (L)')).toHaveAttribute(
    'inputmode',
    'decimal',
  );

  await dialog.getByLabel('Reading (L)').fill('355,5');
  await dialog.getByLabel('Reading (L)').press('Enter');

  await expect(dialog).toBeHidden();
  expect(calls.posts).toHaveLength(1);
  expect(calls.posts[0]).toMatchObject({
    id: 'm-water001',
    value: 355.5,
    acceptLower: false,
  });
  await expect(icon).toBeFocused();
});

test('a value below the latest asks to save anyway before it is sent', async ({
  page,
}) => {
  const calls = await stubReadings(page, { full: true });
  await openStats(page, 'editor');
  await card(page)
    .getByRole('button', { name: 'Add a reading for Fresh water' })
    .click();
  const dialog = page.getByRole('dialog', { name: 'Add a reading' });

  await dialog.getByLabel('Reading (L)').fill('12');
  await dialog.getByRole('button', { name: 'Save', exact: true }).click();

  await expect(dialog.getByRole('alert')).toContainText(
    'Lower than the last reading. Save anyway?',
  );
  expect(calls.posts).toHaveLength(0);
  await dialog.getByRole('button', { name: 'Save anyway' }).click();
  await expect(dialog).toBeHidden();
  expect(calls.posts[0]).toMatchObject({ value: 12, acceptLower: true });
});

test('a bad number is refused in the dialog, and Escape cancels and returns focus', async ({
  page,
}) => {
  const calls = await stubReadings(page, { full: true });
  await openStats(page, 'editor');
  const icon = card(page).getByRole('button', {
    name: 'Add a reading for Port engine hours',
  });
  await icon.click();
  const dialog = page.getByRole('dialog', { name: 'Add a reading' });

  await dialog.getByLabel('Reading (h)').fill('abc');
  await dialog.getByLabel('Reading (h)').press('Enter');
  await expect(dialog).toContainText('Type the reading as a number');
  await dialog.getByLabel('Reading (h)').press('Escape');

  await expect(dialog).toBeHidden();
  expect(calls.posts).toHaveLength(0);
  await expect(icon).toBeFocused();
});

test('adding to an event asks for a start and a length in seconds', async ({
  page,
}) => {
  const calls = await stubReadings(page, { full: true });
  await openStats(page, 'editor');
  await card(page)
    .getByRole('button', { name: 'Add a reading for Bilge pump runs' })
    .click();
  const dialog = page.getByRole('dialog', { name: 'Add a reading' });

  await expect(dialog.getByLabel('Length (seconds)')).toBeVisible();
  await expect(dialog.getByLabel('Started (boat time)')).toBeVisible();
  await expect(dialog.getByText(/^Last run: 40 s/)).toBeVisible();
  await dialog.getByLabel('Length (seconds)').fill('52');
  await dialog.getByLabel('Length (seconds)').press('Enter');

  await expect(dialog).toBeHidden();
  expect(calls.posts[0]).toMatchObject({ id: 'm-bilge001', value: 52 });
});

test('the correction icon turns the value into a box in place; Enter saves and Escape cancels', async ({
  page,
}) => {
  const calls = await stubReadings(page, { full: true });
  await openStats(page, 'editor');
  const water = card(page).locator('[data-series="m-water001"]');

  await water
    .getByRole('button', { name: 'Correct the latest Fresh water reading' })
    .click();
  const box = water.getByLabel('Corrected value for Fresh water (L)');
  await expect(box).toBeFocused();
  await expect(box).toHaveValue('310');
  await box.press('Escape');
  await expect(box).toHaveCount(0);
  expect(calls.puts).toHaveLength(0);

  await water
    .getByRole('button', { name: 'Correct the latest Fresh water reading' })
    .click();
  await water.getByLabel('Corrected value for Fresh water (L)').fill('305.25');
  await water.getByLabel('Corrected value for Fresh water (L)').press('Enter');

  await expect.poll(() => calls.puts.length).toBe(1);
  expect(calls.puts[0]).toMatchObject({ id: 'm-water001', value: 305.25 });
});

test('the Owner corrects a reading from the boat, with the note that the boat replaces it', async ({
  page,
}) => {
  await stubReadings(page, { full: true });
  await openStats(page, 'owner');
  const engine = card(page).locator('[data-series="m-engine01"]');

  await engine
    .getByRole('button', {
      name: 'Correct the latest Port engine hours reading',
    })
    .click();

  await expect(engine).toContainText(
    'The boat will replace this at its next update.',
  );
});

test('the Owner makes a meter with a kind, a category and an audience', async ({
  page,
}) => {
  const calls = await stubReadings(page, {
    full: true,
    seenPaths: ['environment.wind.speedTrue'],
  });
  await openStats(page, 'owner');

  await card(page).getByRole('button', { name: 'Add a meter' }).click();
  const dialog = page.getByRole('dialog', { name: 'Add a meter' });
  await expect(dialog.getByLabel('Who sees this meter')).toHaveValue('Crew');
  await expect(dialog.getByLabel('Category')).toHaveValue('Other');
  await dialog.getByRole('button', { name: 'Save' }).click();
  await expect(dialog).toContainText('Give the meter a name.');
  await expect(dialog).toContainText('Give the unit');

  await dialog.getByLabel('Name').fill('Generator hours');
  await dialog.getByLabel('Unit').fill('h');
  await dialog.getByLabel('Kind').selectOption('Gauge');
  await dialog.getByLabel('Category').selectOption('Power');
  await dialog.getByLabel('Who sees this meter').selectOption('Lookout');
  await dialog.getByLabel('Feed from the boat').check();
  await dialog.getByLabel('The boat’s path').fill('environment.wind.speedTrue');
  await dialog.getByRole('button', { name: 'Save' }).click();

  await expect(dialog).toBeHidden();
  expect(calls.series).toHaveLength(1);
  expect(calls.series[0]?.body).toMatchObject({
    name: 'Generator hours',
    unit: 'h',
    kind: 'Gauge',
    category: 'Power',
    audience: 'Lookout',
    feed: { path: 'environment.wind.speedTrue', scale: 1, offset: 0 },
  });
  expect(calls.series[0]?.id).toMatch(/^m-[a-z0-9]{8}$/);
});

test('the tile menu edits a meter and deletes it after a confirmation, and a refusal is shown', async ({
  page,
}) => {
  const calls = await stubReadings(page, { full: true, deleteStatus: 409 });
  await openStats(page, 'owner');
  const water = card(page).locator('[data-series="m-water001"]');

  await water
    .getByRole('button', { name: 'Change the Fresh water meter' })
    .click();
  await page.getByRole('menuitem', { name: 'Edit the meter' }).click();
  const edit = page.getByRole('dialog', { name: 'Edit the meter' });
  await expect(edit.getByLabel('Name')).toHaveValue('Fresh water');
  await expect(edit.getByLabel('Kind')).toBeDisabled();
  await edit.getByLabel('Category').selectOption('Fuel');
  await edit.getByRole('button', { name: 'Save' }).click();
  await expect(edit).toBeHidden();
  expect(calls.series[0]?.body).toMatchObject({ category: 'Fuel' });

  await water
    .getByRole('button', { name: 'Change the Fresh water meter' })
    .click();
  await page.getByRole('menuitem', { name: 'Delete the meter' }).click();
  const confirm = page.getByRole('dialog', { name: 'Delete the meter' });
  await confirm.getByRole('button', { name: 'Delete', exact: true }).click();
  await expect(confirm.getByRole('alert')).toContainText(
    'used by 2 maintenance job(s)',
  );
  expect(calls.deletes).toEqual(['m-water001']);
});

test('on a phone the dialog is a sheet that fits the width with a decimal keypad', async ({
  page,
}) => {
  await page.setViewportSize({ width: 375, height: 800 });
  await stubReadings(page, { full: true });
  await openStats(page, 'editor');

  await card(page)
    .getByRole('button', { name: 'Add a reading for Fresh water' })
    .click();
  const dialog = page.getByRole('dialog', { name: 'Add a reading' });

  await expect(dialog).toBeVisible();
  const box = await dialog.boundingBox();
  expect(box?.width).toBeGreaterThan(340);
  expect(box?.width).toBeLessThanOrEqual(375);
  await expect(dialog.getByLabel('Reading (L)')).toHaveAttribute(
    'inputmode',
    'decimal',
  );
});

for (const colorScheme of ['light', 'dark'] as const) {
  test(`has no blocking axe violations with tiles, icons and the dialogs open, ${colorScheme} theme`, async ({
    page,
  }) => {
    await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
    await stubReadings(page, { full: true });
    await openStats(page, 'owner');
    await expectNoBlockingAxeViolations(page);

    await card(page).getByRole('button', { name: 'Add a meter' }).click();
    await expect(
      page.getByRole('dialog', { name: 'Add a meter' }),
    ).toBeVisible();
    await expectNoBlockingAxeViolations(page);
    await page.keyboard.press('Escape');

    await card(page)
      .getByRole('button', { name: 'Add a reading for Fresh water' })
      .click();
    await expect(
      page.getByRole('dialog', { name: 'Add a reading' }),
    ).toBeVisible();
    await expectNoBlockingAxeViolations(page);
  });
}
