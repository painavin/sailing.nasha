/*
 * Module Name
 *
 *      inventory.spec.ts
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 4
 *      docs/architecture/inventory/inventory.md section 7
 *
 * Abstract
 *
 *      The Inventory tab against a mocked /api: the cards, the minus and plus
 *      on a row, Bought, Add by hand, the Add item dialog, what Crew can and
 *      cannot do, the phone layout and axe in both themes. Every /api call is
 *      stubbed here.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page, Route } from '@playwright/test';
import {
  sampleSettings,
  SAMPLE_NOW,
} from '../unit/components/logbook/data/fixtures';
import type {
  CreateSpareBody,
  Spare,
  UseSpareBody,
} from '@site/components/inventory/inventory-types';
import {
  answer,
  FILTER,
  FLAGGED,
  IMPELLER,
} from '../unit/components/inventory/inventory-fixtures';
import {
  expect,
  expectNoBlockingAxeViolations,
  stubSignIn,
  test,
} from './support';

const API = '/api/vessels/nasha';

function json(route: Route, status: number, body: unknown) {
  return route.fulfill({
    status,
    contentType:
      status >= 400 ? 'application/problem+json' : 'application/json',
    body: JSON.stringify(body),
  });
}

interface Call {
  method: string;
  path: string;
  search: string;
  body: unknown;
}

// A small stateful inventory: a use changes the count, a create adds a row.
async function mockInventory(page: Page, role: 'owner' | 'crew' = 'owner') {
  await page.clock.setFixedTime(SAMPLE_NOW);
  const spares: Spare[] = [IMPELLER, FILTER, FLAGGED].map((item) => ({
    ...item,
  }));
  const calls: Call[] = [];
  await page.route('**/api/**', async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    const path = url.pathname;
    const method = request.method();
    if (path === '/api/public/site') {
      return json(route, 404, { status: 404, title: 'Ignored by this test' });
    }
    if (path === '/api/visits') {
      return route.fulfill({ status: 204 });
    }
    if (path === `${API}/logbook/settings`) {
      return json(route, 200, {
        ...sampleSettings(role),
        canEdit: role === 'owner',
      });
    }
    calls.push({
      method,
      path,
      search: url.search,
      body: request.postDataJSON() as unknown,
    });
    if (path === `${API}/inventory` && method === 'GET') {
      const q = (url.searchParams.get('q') ?? '').toLowerCase();
      const view = url.searchParams.get('view');
      const shown = spares.filter(
        (item) =>
          item.name.toLowerCase().includes(q) &&
          (view !== 'LowStock' || item.low),
      );
      const all = answer(spares);
      return json(route, 200, { ...all, items: shown });
    }
    if (path === `${API}/inventory` && method === 'POST') {
      const body = request.postDataJSON() as CreateSpareBody;
      const created: Spare = {
        ...FILTER,
        id: 's-new',
        name: body.name,
        category: body.category,
        onHand: body.onHand,
        minimum: body.minimum,
        toBuy: body.toBuy === true,
        changes: [],
      };
      spares.push(created);
      return json(route, 201, created);
    }
    const use = /\/inventory\/([^/]+)\/use$/.exec(path);
    const found = spares.find((item) => item.id === use?.[1]);
    if (found !== undefined && method === 'POST') {
      const body = request.postDataJSON() as UseSpareBody;
      const onHand = found.onHand + (body.delta ?? 0);
      if (onHand < 0) {
        return json(route, 400, {
          status: 400,
          title: 'Bad Request',
          detail: `Only ${String(found.onHand)} on hand`,
          errors: { delta: [`Only ${String(found.onHand)} on hand`] },
        });
      }
      found.onHand = onHand;
      found.low = onHand < found.minimum;
      if (typeof body.toBuy === 'boolean') {
        found.toBuy = body.toBuy;
      }
      return json(route, 200, found);
    }
    return json(route, 404, { status: 404, title: 'Not Found' });
  });
  await stubSignIn(page, role === 'owner' ? 'owner' : 'crew');
  return { calls, spares };
}

const table = (page: Page) => page.getByRole('table', { name: 'All items' });
const rows = (page: Page) => table(page).locator('tbody tr');
const useCalls = (calls: Call[]) =>
  calls.filter((call) => call.path.endsWith('/use'));

test.describe('inventory', () => {
  test('shows the cards, the rows and the To buy panel', async ({ page }) => {
    await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await expect(rows(page)).toHaveCount(3);
    await expect(
      page.getByRole('button', { name: /^3\s*All items/ }),
    ).toBeVisible();
    await expect(
      page.getByRole('button', { name: /^1\s*Low stock/ }),
    ).toBeVisible();
    await expect(
      page.getByRole('button', { name: 'Bought Impeller' }),
    ).toBeVisible();
    await expect(page.getByRole('button', { name: 'Add item' })).toBeVisible();
    await expect(
      page.getByRole('link', { name: 'Maintenance' }),
    ).toHaveAttribute('href', '/logbook/?kind=maintenance');
  });

  test('minus and plus change the count by an amount', async ({ page }) => {
    const { calls } = await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await expect(rows(page)).toHaveCount(3);
    await page.getByRole('button', { name: 'Take one Fuel filter' }).click();
    await expect(rows(page).filter({ hasText: 'Fuel filter' })).toContainText(
      '3',
    );
    await page.getByRole('button', { name: 'Add one Fuel filter' }).click();
    await expect(rows(page).filter({ hasText: 'Fuel filter' })).toContainText(
      '4',
    );
    expect(useCalls(calls).map((call) => call.body)).toEqual([
      { delta: -1 },
      { delta: 1 },
    ]);
  });

  test('the minus stops at zero', async ({ page }) => {
    await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await expect(rows(page)).toHaveCount(3);
    const minus = page.getByRole('button', { name: 'Take one Impeller' });
    await minus.click();
    await expect(rows(page).filter({ hasText: 'Impeller' })).toContainText('0');
    await expect(minus).toBeDisabled();
  });

  test('Bought asks how many and clears the flag', async ({ page }) => {
    const { calls } = await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await page.getByRole('button', { name: 'Bought Impeller' }).click();
    const how = page.getByLabel('How many?');
    await expect(how).toHaveValue('1');
    await how.fill('3');
    await page.getByRole('button', { name: 'Add to stock' }).click();
    await expect(rows(page).filter({ hasText: 'Impeller' })).toContainText('4');
    expect(useCalls(calls)[0]?.body).toEqual({ delta: 3, toBuy: false });
    await expect(
      page.getByRole('button', { name: 'Bought Impeller' }),
    ).toHaveCount(0);
  });

  test('Add by hand flags an existing item', async ({ page }) => {
    const { calls } = await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await page.getByRole('button', { name: 'Add by hand' }).click();
    await page
      .getByLabel('Item', { exact: true })
      .selectOption({ label: 'Fuel filter' });
    await page.getByRole('button', { name: 'Add to list' }).click();
    await expect(
      page.getByRole('button', { name: 'Bought Fuel filter' }),
    ).toBeVisible();
    expect(useCalls(calls)[0]?.body).toEqual({ toBuy: true });
  });

  test('Add item asks for a name, then saves', async ({ page }) => {
    const { calls } = await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await page.getByRole('button', { name: 'Add item' }).click();
    const dialog = page.getByRole('dialog');
    await expect(
      dialog.getByRole('button', { name: 'More details' }),
    ).toHaveAttribute('aria-expanded', 'false');
    const save = dialog.getByRole('button', { name: 'Add item', exact: true });
    await save.click();
    await expect(dialog.getByText('Enter a name.')).toBeVisible();
    await dialog.getByLabel('Name').fill('Zinc anode');
    await dialog.getByLabel('On hand').fill('2');
    await save.click();
    await expect(rows(page).filter({ hasText: 'Zinc anode' })).toBeVisible();
    const created = calls.find(
      (call) => call.method === 'POST' && !call.path.endsWith('/use'),
    );
    expect(created?.body).toMatchObject({ name: 'Zinc anode', onHand: 2 });
  });

  test('search asks the server', async ({ page }) => {
    const { calls } = await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await page
      .getByRole('searchbox', { name: 'Search inventory' })
      .fill('filter');
    await expect(rows(page)).toHaveCount(1);
    expect(calls.some((call) => call.search.includes('q=filter'))).toBe(true);
  });

  test('the edit dialog shows the last changes', async ({ page }) => {
    await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await page.getByRole('button', { name: 'Edit Impeller' }).click();
    await expect(page.getByText('-1 by Navin')).toBeVisible();
  });

  test('Crew read the stock but cannot add, edit or change it', async ({
    page,
  }) => {
    await mockInventory(page, 'crew');
    await page.goto('/logbook/inventory/');
    await expect(rows(page)).toHaveCount(3);
    await expect(page.getByRole('button', { name: 'Add item' })).toHaveCount(0);
    await expect(page.getByRole('button', { name: /^Edit / })).toHaveCount(0);
    await expect(page.getByRole('button', { name: /^Take one / })).toHaveCount(
      0,
    );
    await expect(page.getByRole('button', { name: /^Bought / })).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Add by hand' })).toHaveCount(
      0,
    );
    await page.getByRole('button', { name: 'Details of Impeller' }).click();
    await expect(page.getByText('-1 by Navin')).toBeVisible();
    await expect(page.getByRole('button', { name: 'Delete' })).toHaveCount(0);
  });

  test('the minus and plus are reachable by keyboard', async ({ page }) => {
    await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await expect(rows(page)).toHaveCount(3);
    const plus = page.getByRole('button', { name: 'Add one Fuel filter' });
    await plus.focus();
    await page.keyboard.press('Enter');
    await expect(rows(page).filter({ hasText: 'Fuel filter' })).toContainText(
      '5',
    );
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`has no blocking axe violations, ${colorScheme} theme`, async ({
      page,
    }) => {
      await mockInventory(page);
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.goto('/logbook/inventory/');
      await expect(rows(page)).toHaveCount(3);
      await expectNoBlockingAxeViolations(page);
      await page.getByRole('button', { name: 'Edit Impeller' }).click();
      await expect(page.getByRole('dialog')).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });

    test(`has no blocking axe violations on a phone, ${colorScheme} theme`, async ({
      page,
    }) => {
      await mockInventory(page);
      await page.setViewportSize({ width: 390, height: 844 });
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.goto('/logbook/inventory/');
      await expect(rows(page)).toHaveCount(3);
      await expectNoBlockingAxeViolations(page);
    });
  }
});
