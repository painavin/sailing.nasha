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
 *      on a row, Bought, Add by hand, the Add item dialog, Tools (the kind
 *      choice, the All / Spares / Tools / Equipment switch, the Tool tag, a
 *      price and the Files area), what Crew can and cannot do, the phone
 *      layout and axe in both themes. Every /api call is stubbed here.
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
  UpdateSpareBody,
  UseSpareBody,
} from '@site/components/inventory/inventory-types';
import {
  answer,
  DRILL,
  VHF,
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

import { MONEY_PATH, moneyAnswerFor } from './money-stub';

const API = '/api/vessels/nasha';

// The item's name opens the view; Edit inside it switches to the form.
async function openView(page: Page, name: string) {
  await page.getByRole('button', { name, exact: true }).click();
  await expect(page.getByRole('dialog', { name })).toBeVisible();
}

async function openEdit(page: Page, name: string) {
  await openView(page, name);
  await page.getByRole('button', { name: 'Edit', exact: true }).click();
  await expect(page.getByRole('dialog', { name: 'Edit item' })).toBeVisible();
}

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

// A small stateful inventory: a use changes the count, a create adds a row,
// and an item's files go through the upload steps.
// Like the server: the default part is 50 rows, and the cursor is a place.
const PART = 50;

async function mockInventory(
  page: Page,
  role: 'owner' | 'crew' = 'owner',
  // Extra spares after the four, to make a table longer than one part.
  extraRows = 0,
  // Equipment and the like, added to the four.
  extra: Spare[] = [],
) {
  await page.clock.setFixedTime(SAMPLE_NOW);
  const spares: Spare[] = [IMPELLER, FILTER, FLAGGED, DRILL, ...extra].map(
    (item) => ({
      ...item,
      ...(item.attachments === undefined
        ? {}
        : { attachments: item.attachments.map((file) => ({ ...file })) }),
    }),
  );
  for (let extraIdx = 0; extraIdx < extraRows; extraIdx++) {
    const n = String(extraIdx).padStart(3, '0');
    spares.push({
      ...FILTER,
      id: `s-extra-${n}`,
      name: `Zz extra ${n}`,
      attachments: [],
    });
  }
  const calls: Call[] = [];
  const money = role === 'owner';
  // What the server sends: Crew get no price and no receipt.
  const seen = (item: Spare): Spare => {
    if (money) {
      return item;
    }
    const rest: Spare = { ...item };
    delete rest.paid;
    delete rest.purchasedAt;
    return {
      ...rest,
      attachments: (item.attachments ?? []).filter((file) => !file.isMoney),
    };
  };
  let nextFile = 0;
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
    if (path === MONEY_PATH) {
      return json(route, 200, moneyAnswerFor(url.searchParams));
    }
    calls.push({
      method,
      path,
      search: url.search,
      body:
        method === 'GET' ||
        method === 'DELETE' ||
        path.startsWith('/api/local-media/')
          ? null
          : (request.postDataJSON() as unknown),
    });
    if (path.startsWith('/api/local-media/') && method === 'PUT') {
      return route.fulfill({ status: 201 });
    }
    if (path === `${API}/inventory` && method === 'GET') {
      const q = (url.searchParams.get('q') ?? '').toLowerCase();
      const view = url.searchParams.get('view');
      const kind = url.searchParams.get('kind');
      const ofKind = spares.filter(
        (item) => kind === null || (item.kind ?? 'Spare') === kind,
      );
      const shown = ofKind.filter(
        (item) =>
          item.name.toLowerCase().includes(q) &&
          (view !== 'LowStock' || item.low),
      );
      const all = answer(ofKind);
      const cursor = url.searchParams.get('cursor');
      const start = cursor === null ? 0 : Number(cursor.slice(1));
      const limit = Math.min(
        Number(url.searchParams.get('limit') ?? PART),
        100,
      );
      const end = start + limit;
      return json(route, 200, {
        ...all,
        items: shown.slice(start, end).map(seen),
        total: shown.length,
        nextCursor: end < shown.length ? `c${String(end)}` : null,
      });
    }
    if (path === `${API}/inventory` && method === 'POST') {
      const body = request.postDataJSON() as CreateSpareBody;
      const created: Spare = {
        ...FILTER,
        id: 's-new',
        name: body.name,
        category: body.category,
        kind: body.kind ?? 'Spare',
        onHand: body.onHand,
        minimum: body.minimum,
        toBuy: body.toBuy === true,
        changes: [],
        attachments: [],
        ...(body.paid == null ? {} : { paid: body.paid }),
      };
      spares.push(created);
      return json(route, 201, created);
    }
    const one = /\/inventory\/([^/]+)$/.exec(path);
    const target = spares.find((item) => item.id === one?.[1]);
    if (target !== undefined && method === 'PUT') {
      const body = request.postDataJSON() as UpdateSpareBody;
      Object.assign(target, { name: body.name, minimum: body.minimum });
      return json(route, 200, seen(target));
    }
    const file =
      /\/inventory\/([^/]+)\/attachments(?:\/([^/]+)(?:\/(upload|complete))?)?$/.exec(
        path,
      );
    const owner = spares.find((item) => item.id === file?.[1]);
    if (file !== null && owner !== undefined) {
      const [, , fileId, step] = file;
      const list = owner.attachments ?? [];
      if (fileId === undefined && method === 'POST') {
        const sent = request.postDataJSON() as {
          kind: 'Photo' | 'Document' | 'Link';
          fileName: string;
          contentType: string;
          sizeBytes: number;
          isMoney: boolean;
          url?: string;
          title?: string | null;
        };
        if (sent.kind === 'Link') {
          const link = {
            id: `l-${String(list.length)}`,
            kind: 'Link' as const,
            fileName: '',
            contentType: '',
            sizeBytes: 0,
            isMoney: false,
            status: 'Ready' as const,
            url: sent.url ?? '',
            title: sent.title ?? null,
          };
          owner.attachments = [...list, link];
          return json(route, 200, { attachment: link, upload: null });
        }
        nextFile += 1;
        const id = `a-up-${String(nextFile)}`;
        const attachment = { ...sent, id, status: 'Pending' as const };
        owner.attachments = [...list, attachment];
        return json(route, 200, {
          attachment,
          upload: {
            url: `/api/local-media/${id}`,
            method: 'PUT',
            headers: { 'x-ms-blob-type': 'BlockBlob' },
            expiresAt: '2099-01-01T00:00:00Z',
            blockUpload: false,
            blockSizeBytes: 4194304,
          },
        });
      }
      if (step === 'complete' && method === 'POST') {
        owner.attachments = list.map((item) =>
          item.id === fileId ? { ...item, status: 'Ready' as const } : item,
        );
        return json(route, 200, seen(owner));
      }
      if (fileId !== undefined && step === undefined && method === 'GET') {
        const hidden = list.find((item) => item.id === fileId)?.isMoney;
        return hidden === true && !money
          ? json(route, 404, { status: 404, title: 'Not Found' })
          : json(route, 200, {
              url: `/api/local-media/read/${fileId}`,
              expiresAt: '2099-01-01T00:00:00Z',
            });
      }
      if (fileId !== undefined && step === undefined && method === 'PUT') {
        const sent = request.postDataJSON() as {
          caption?: string;
          title?: string;
        };
        owner.attachments = list.map((item) =>
          item.id === fileId ? { ...item, ...sent } : item,
        );
        return json(route, 200, seen(owner));
      }
      if (fileId !== undefined && step === undefined && method === 'DELETE') {
        owner.attachments = list.filter((item) => item.id !== fileId);
        return json(route, 200, seen(owner));
      }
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
const scrollBox = (page: Page) =>
  page.getByRole('region', { name: 'All items, scrolls' });
const useCalls = (calls: Call[]) =>
  calls.filter((call) => call.path.endsWith('/use'));

test.describe('inventory', () => {
  test('shows the cards, the rows and the To buy panel', async ({ page }) => {
    await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await expect(rows(page)).toHaveCount(4);
    await expect(
      page.getByRole('button', { name: /^4\s*All items/ }),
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
    await expect(rows(page)).toHaveCount(4);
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
    await expect(rows(page)).toHaveCount(4);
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
    await openEdit(page, 'Impeller');
    await expect(page.getByText('-1 by Navin')).toBeVisible();
  });

  test('Crew read the stock but cannot add, edit or change it', async ({
    page,
  }) => {
    await mockInventory(page, 'crew');
    await page.goto('/logbook/inventory/');
    await expect(rows(page)).toHaveCount(4);
    await expect(page.getByRole('button', { name: 'Add item' })).toHaveCount(0);
    await expect(page.getByRole('button', { name: /^Edit / })).toHaveCount(0);
    await expect(page.getByRole('button', { name: /^Details / })).toHaveCount(
      0,
    );
    await expect(page.getByRole('button', { name: /^Take one / })).toHaveCount(
      0,
    );
    await expect(page.getByRole('button', { name: /^Bought / })).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Add by hand' })).toHaveCount(
      0,
    );
    await openView(page, 'Impeller');
    await expect(page.getByText('-1 by Navin')).toBeVisible();
    await expect(page.getByRole('button', { name: 'Delete' })).toHaveCount(0);
  });

  test('clicking an item opens its view with the PDF and the link', async ({
    page,
  }) => {
    await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await expect(page.getByRole('button', { name: /^Edit / })).toHaveCount(0);
    await openView(page, 'Cordless drill');
    const dialog = page.getByRole('dialog');
    await expect(
      dialog.getByText('drill-manual.pdf', { exact: true }).first(),
    ).toBeVisible();
    await expect(
      dialog.getByRole('link', { name: /Drill support page/ }),
    ).toHaveAttribute('href', 'https://example.com/drill');
    await expect(
      dialog.getByRole('button', { name: 'Edit', exact: true }),
    ).toBeVisible();
    await expect(dialog.getByLabel('Name')).toHaveCount(0);
  });

  test('Edit inside the view switches to the form', async ({ page }) => {
    await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await openEdit(page, 'Impeller');
    await expect(page.getByRole('dialog').getByLabel('Name')).toHaveValue(
      'Impeller',
    );
  });

  test('Crew get the view with no Edit button', async ({ page }) => {
    await mockInventory(page, 'crew');
    await page.goto('/logbook/inventory/');
    await openView(page, 'Impeller');
    await expect(
      page.getByRole('dialog').getByRole('button', { name: 'Edit' }),
    ).toHaveCount(0);
  });

  test('the item name opens by keyboard, Escape closes, focus returns', async ({
    page,
  }) => {
    await mockInventory(page);
    await page.goto('/logbook/inventory/');
    const opener = page.getByRole('button', { name: 'Impeller', exact: true });
    await opener.focus();
    await page.keyboard.press('Enter');
    await expect(page.getByRole('dialog', { name: 'Impeller' })).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(page.getByRole('dialog')).toHaveCount(0);
    await expect(opener).toBeFocused();
  });

  test('the minus and plus are reachable by keyboard', async ({ page }) => {
    await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await expect(rows(page)).toHaveCount(4);
    const plus = page.getByRole('button', { name: 'Add one Fuel filter' });
    await plus.focus();
    await page.keyboard.press('Enter');
    await expect(rows(page).filter({ hasText: 'Fuel filter' })).toContainText(
      '5',
    );
  });

  test('a Tool has a tag, dashes for Minimum and Fits, and the same minus and plus', async ({
    page,
  }) => {
    await mockInventory(page);
    await page.goto('/logbook/inventory/');
    const drill = rows(page).filter({ hasText: 'Cordless drill' });
    await expect(drill.locator('.inv-kind-tag')).toHaveText('Tool');
    await expect(drill.locator('.inv-c-min')).toHaveText('-');
    await expect(drill.locator('.inv-c-fits')).toHaveText('-');
    await expect(rows(page).filter({ hasText: 'Impeller' })).not.toContainText(
      'Tool',
    );
    await expect(
      page.getByRole('button', { name: 'Take one Cordless drill' }),
    ).toBeVisible();
    await expect(
      page.getByRole('button', { name: 'Add one Cordless drill' }),
    ).toBeVisible();
  });

  // The radios sit under their labels, so the label is clicked.
  async function kindSwitch(page: Page, name: string) {
    await page
      .locator('fieldset.inv-kinds label')
      .filter({ hasText: new RegExp(`^${name}$`) })
      .click();
    await expect(page.getByRole('radio', { name, exact: true })).toBeChecked();
  }

  test('the All / Spares / Tools switch sends the kind and the cards follow', async ({
    page,
  }) => {
    const { calls } = await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await expect(rows(page)).toHaveCount(4);
    await kindSwitch(page, 'Tools');
    await expect(rows(page)).toHaveCount(1);
    await expect(
      page.getByRole('button', { name: /^1\s*All items/ }),
    ).toBeVisible();
    expect(calls.at(-1)?.search).toContain('kind=Tool');
    await kindSwitch(page, 'Spares');
    await expect(rows(page)).toHaveCount(3);
    expect(calls.at(-1)?.search).toContain('kind=Spare');
    await kindSwitch(page, 'All');
    await expect(rows(page)).toHaveCount(4);
    expect(calls.at(-1)?.search).not.toContain('kind=');
  });

  test('the next part loads when the table is scrolled to its end', async ({
    page,
  }) => {
    const { calls } = await mockInventory(page, 'owner', 60);
    await page.goto('/logbook/inventory/');
    await expect(rows(page)).toHaveCount(PART);
    await expect(page.getByText(`${String(PART)} of 64 shown`)).toBeVisible();
    await scrollBox(page).evaluate((box) => {
      box.scrollTop = box.scrollHeight;
    });
    await expect(rows(page)).toHaveCount(64);
    expect(
      calls.filter((call) => call.search.includes('cursor=')),
    ).toHaveLength(1);
    await expect(page.getByRole('button', { name: /Load more/ })).toHaveCount(
      0,
    );
  });

  test('the list scrolls in its own box, so the page does not grow with the rows', async ({
    page,
  }) => {
    await mockInventory(page, 'owner', 60);
    await page.goto('/logbook/inventory/');
    await expect(rows(page)).toHaveCount(PART);
    const box = scrollBox(page);
    const sizes = (): Promise<{ page: number; box: number; rows: number }> =>
      page.evaluate(() => ({
        page: document.documentElement.scrollHeight,
        box: document.querySelector('.lb-scroll')?.clientHeight ?? Number.NaN,
        rows: document.querySelectorAll('tr[data-spare-id]').length,
      }));
    const before = await sizes();
    const inner = await box.evaluate((node) => ({
      shown: node.clientHeight,
      whole: node.scrollHeight,
    }));
    expect(inner.whole).toBeGreaterThan(inner.shown);

    await box.evaluate((node) => {
      node.scrollTop = node.scrollHeight;
    });
    await expect(rows(page)).toHaveCount(64);
    const after = await sizes();
    expect(after.rows).toBeGreaterThan(before.rows);
    expect(after.box).toBe(before.box);
    expect(after.page).toBe(before.page);
  });

  test('the list box is a named region the keyboard can scroll', async ({
    page,
  }) => {
    await mockInventory(page, 'owner', 60);
    await page.goto('/logbook/inventory/');
    await expect(rows(page)).toHaveCount(PART);
    const box = scrollBox(page);
    await expect(box).toHaveAttribute('tabindex', '0');
    await box.focus();
    await page.keyboard.press('End');
    await expect(rows(page)).toHaveCount(64);
  });

  test('Load more is a button for the keyboard', async ({ page }) => {
    await mockInventory(page, 'owner', 60);
    await page.goto('/logbook/inventory/');
    await expect(rows(page)).toHaveCount(PART);
    const more = page.getByRole('button', { name: /Load more/ });
    await more.focus();
    await page.keyboard.press('Enter');
    await expect(rows(page)).toHaveCount(64);
  });

  test('a new search starts again from the first part', async ({ page }) => {
    const { calls } = await mockInventory(page, 'owner', 60);
    await page.goto('/logbook/inventory/');
    await expect(rows(page)).toHaveCount(PART);
    await page.getByRole('button', { name: /Load more/ }).click();
    await expect(rows(page)).toHaveCount(64);
    await page.getByLabel('Search inventory').fill('Zz');
    await expect(rows(page)).toHaveCount(PART);
    const last = calls.at(-1);
    expect(last?.search).toContain('q=Zz');
    expect(last?.search).not.toContain('cursor=');
  });

  test('a change keeps the rows that were loaded', async ({ page }) => {
    // Only the button loads more: the card arriving moves the page, and an
    // observer would load the rest on its own and race the click.
    await page.addInitScript(() => {
      Reflect.deleteProperty(window, 'IntersectionObserver');
    });
    const { calls } = await mockInventory(page, 'owner', 60);
    await page.goto('/logbook/inventory/');
    await page.getByRole('button', { name: /Load more/ }).click();
    await expect(rows(page)).toHaveCount(64);
    await page.getByRole('button', { name: 'Add one Fuel filter' }).click();
    await expect(rows(page).filter({ hasText: 'Fuel filter' })).toContainText(
      '5',
    );
    await expect(rows(page)).toHaveCount(64);
    expect(calls.at(-1)?.search).toContain('limit=64');
  });

  test('sorting by a column loads every row first', async ({ page }) => {
    await mockInventory(page, 'owner', 60);
    await page.goto('/logbook/inventory/');
    await expect(rows(page)).toHaveCount(PART);
    await table(page).getByRole('button', { name: 'On hand' }).click();
    await expect(rows(page)).toHaveCount(64);
  });

  test('the Money card is shown to the Owner, by Kind', async ({ page }) => {
    await mockInventory(page);
    const asked: URLSearchParams[] = [];
    page.on('request', (request) => {
      const url = new URL(request.url());
      if (url.pathname === MONEY_PATH) {
        asked.push(url.searchParams);
      }
    });
    await page.goto('/logbook/inventory/');
    const card = page.getByRole('group', { name: 'Money' });
    await expect(card.getByRole('heading', { name: 'Money' })).toBeVisible();
    await expect(card).toContainText('$1,000.00');
    expect(asked[0]?.get('area')).toBe('Inventory');
    await expect(card.getByLabel('Group by').locator('option')).toHaveText([
      'Total',
      'Year',
      'Month',
      'Category',
      'Kind',
    ]);
    await card.getByLabel('Group by').selectOption('Kind');
    await expect(card.getByText('Tools', { exact: true })).toBeVisible();
    await expect(card.getByText('$750.00')).toBeVisible();
  });

  test('a list refresh keeps the card figures until the new ones arrive', async ({
    page,
  }) => {
    await mockInventory(page);
    let hold: (() => void) | null = null;
    let asks = 0;
    await page.route(`**${MONEY_PATH}*`, async (route) => {
      asks += 1;
      if (asks > 1) {
        await new Promise<void>((release) => {
          hold = release;
        });
      }
      await json(
        route,
        200,
        moneyAnswerFor(new URL(route.request().url()).searchParams),
      );
    });
    await page.goto('/logbook/inventory/');
    const card = page.getByRole('group', { name: 'Money' });
    await expect(card).toContainText('$1,000.00');
    await page.getByRole('button', { name: 'Add one Fuel filter' }).click();
    await expect.poll(() => asks).toBeGreaterThan(1);
    await expect(card).toContainText('$1,000.00');
    await expect(card).not.toContainText('Loading');
    (hold as (() => void) | null)?.();
  });

  test('the Money card is above To buy in the right-hand column', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1280, height: 900 });
    await mockInventory(page);
    await page.goto('/logbook/inventory/');
    const card = await page.getByRole('group', { name: 'Money' }).boundingBox();
    const toBuy = await page.locator('.inv-tobuy').boundingBox();
    const list = await page.locator('.lb-list').boundingBox();
    if (card === null || toBuy === null || list === null) {
      throw new Error('The card, To buy and the list should all be drawn.');
    }
    expect(card.y).toBeLessThan(toBuy.y);
    expect(card.x).toBeGreaterThan(list.x + list.width - 1);
  });

  test('Crew see no Money card, no price and no receipt, but the files and links', async ({
    page,
  }) => {
    await mockInventory(page, 'crew');
    const asked: string[] = [];
    page.on('request', (request) => {
      if (new URL(request.url()).pathname === MONEY_PATH) {
        asked.push(request.url());
      }
    });
    await page.goto('/logbook/inventory/');
    await expect(rows(page)).toHaveCount(4);
    await expect(page.getByRole('group', { name: 'Money' })).toHaveCount(0);
    expect(asked).toHaveLength(0);
    await openView(page, 'Cordless drill');
    const dialog = page.getByRole('dialog');
    await expect(dialog.getByText('Tool', { exact: true })).toBeVisible();
    await expect(
      dialog.getByText('drill-manual.pdf', { exact: true }).first(),
    ).toBeVisible();
    await expect(
      dialog.getByRole('link', { name: /Drill support page/ }),
    ).toBeVisible();
    await expect(
      dialog.getByText('drill-receipt.pdf', { exact: true }).first(),
    ).toHaveCount(0);
    await expect(dialog.getByText('Paid')).toHaveCount(0);
    await expect(dialog.getByText('Purchased')).toHaveCount(0);
    await expect(dialog.getByRole('button', { name: /Attach/ })).toHaveCount(0);
    await expect(dialog.getByRole('button', { name: 'Delete' })).toHaveCount(0);
  });

  test('the Owner sees the price, the date and the receipt in the file list', async ({
    page,
  }) => {
    await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await openEdit(page, 'Cordless drill');
    const dialog = page.getByRole('dialog');
    await dialog.getByRole('button', { name: 'More details' }).click();
    await expect(dialog.getByLabel('Paid (USD)')).toHaveValue('129.99');
    await expect(dialog.getByLabel('Purchase date')).toHaveValue('2026-11-03');
    await expect(
      dialog.getByText('drill-receipt.pdf', { exact: true }).first(),
    ).toBeVisible();
    await expect(dialog.getByText(/Receipt or invoice/)).toBeVisible();
  });

  test('Tool in the Add dialog hides Minimum and Critical and sends a price', async ({
    page,
  }) => {
    const { calls } = await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await page.getByRole('button', { name: 'Add item' }).click();
    const dialog = page.getByRole('dialog');
    await expect(dialog.getByLabel('Minimum')).toBeVisible();
    await dialog.getByRole('radio', { name: 'Tool' }).check();
    await expect(dialog.getByLabel('Minimum')).toHaveCount(0);
    await dialog.getByRole('button', { name: 'More details' }).click();
    await expect(dialog.getByLabel(/Critical spare/)).toBeHidden();
    await dialog.getByLabel('Name').fill('Hand saw');
    await dialog.getByLabel('Paid (USD)').fill('1.234');
    await dialog.getByRole('button', { name: 'Add item', exact: true }).click();
    await expect(dialog.getByText(/at most two decimals/)).toBeVisible();
    await dialog.getByLabel('Paid (USD)').fill('24.5');
    await dialog.getByLabel('Purchase date').fill('2026-12-01');
    await dialog.getByRole('button', { name: 'Add item', exact: true }).click();
    await expect(rows(page).filter({ hasText: 'Hand saw' })).toBeVisible();
    const created = calls.find(
      (call) => call.method === 'POST' && call.path === `${API}/inventory`,
    );
    expect(created?.body).toMatchObject({
      kind: 'Tool',
      minimum: 0,
      critical: false,
      paid: 24.5,
    });
    expect((created?.body as { purchasedAt: string }).purchasedAt).toMatch(
      /^2026-12-01T/,
    );
  });

  test('the switch has an Equipment choice that sends kind=Equipment', async ({
    page,
  }) => {
    const { calls } = await mockInventory(page, 'owner', 0, [VHF]);
    await page.goto('/logbook/inventory/');
    await kindSwitch(page, 'Equipment');
    await expect(rows(page)).toHaveCount(1);
    await expect(rows(page).first()).toContainText('Handheld VHF');
    await expect(rows(page).first().locator('.inv-kind-tag')).toHaveText(
      'Equipment',
    );
    await expect(rows(page).first().locator('.inv-c-min')).toHaveText('-');
    expect(calls.at(-1)?.search).toContain('kind=Equipment');
  });

  test('Crew see no Money card with Equipment aboard', async ({ page }) => {
    await mockInventory(page, 'crew', 0, [VHF]);
    await page.goto('/logbook/inventory/');
    await expect(page.getByRole('group', { name: 'Money' })).toHaveCount(0);
  });

  test('Equipment in the Add dialog hints at the notes and sends a price', async ({
    page,
  }) => {
    const { calls } = await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await page.getByRole('button', { name: 'Add item' }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByRole('radio', { name: 'Equipment' }).check();
    await expect(dialog.getByLabel('Minimum')).toHaveCount(0);
    await dialog.getByRole('button', { name: 'More details' }).click();
    await expect(dialog.getByLabel(/Critical spare/)).toBeHidden();
    await expect(dialog.getByText(/serial number, install date/)).toBeVisible();
    await dialog.getByLabel('Name').fill('Binoculars');
    await dialog.getByLabel('Paid (USD)').fill('90');
    await dialog.getByRole('button', { name: 'Add item', exact: true }).click();
    await expect(rows(page).filter({ hasText: 'Binoculars' })).toBeVisible();
    const created = calls.find(
      (call) => call.method === 'POST' && call.path === `${API}/inventory`,
    );
    expect(created?.body).toMatchObject({
      kind: 'Equipment',
      minimum: 0,
      critical: false,
      paid: 90,
    });
  });

  test('a Spare has no price fields', async ({ page }) => {
    await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await openEdit(page, 'Impeller');
    const dialog = page.getByRole('dialog');
    await dialog.getByRole('button', { name: 'More details' }).click();
    await expect(dialog.getByLabel('Paid (USD)')).toHaveCount(0);
    await expect(dialog.getByLabel(/Critical spare/)).toBeVisible();
  });

  test('attachments: a new PDF and a link are added after the item is saved, one at a time', async ({
    page,
  }) => {
    const { calls } = await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await openEdit(page, 'Cordless drill');
    const dialog = page.getByRole('dialog');
    await dialog.getByRole('button', { name: /^Attach/ }).click();
    const chooser = page.waitForEvent('filechooser');
    await page.getByRole('menuitem', { name: /PDF or document/ }).click();
    await (
      await chooser
    ).setFiles({
      name: 'warranty.pdf',
      mimeType: 'application/pdf',
      buffer: Buffer.from('%PDF-1.4\n%%EOF\n'),
    });
    await expect(
      dialog.getByText('warranty.pdf', { exact: true }).first(),
    ).toBeVisible();
    await dialog.getByRole('button', { name: /^Attach/ }).click();
    await page.getByRole('menuitem', { name: /Link/ }).click();
    await dialog
      .getByLabel('Link address (https only)')
      .last()
      .fill('https://example.com/warranty');
    await dialog.getByRole('button', { name: 'Save changes' }).click();
    await expect(dialog).toBeHidden();
    const steps = calls
      .filter((call) => call.path !== `${API}/inventory`)
      // The view asked for the PDFs' read addresses before Edit.
      .filter((call) => call.method !== 'GET')
      .map((call) => `${call.method} ${call.path.replace(API, '')}`)
      .filter((step) => !step.includes('logbook/settings'));
    expect(steps).toEqual([
      'PUT /inventory/s-drill',
      'POST /inventory/s-drill/attachments',
      'PUT /api/local-media/a-up-1',
      'POST /inventory/s-drill/attachments/a-up-1/complete',
      'POST /inventory/s-drill/attachments',
    ]);
    const saved = calls.find((call) => call.method === 'PUT');
    expect(saved?.body).toMatchObject({ kind: 'Tool', minimum: 0 });
    expect(saved?.body).not.toHaveProperty('links');
    const posts = calls.filter(
      (call) =>
        call.method === 'POST' &&
        call.path === `${API}/inventory/s-drill/attachments`,
    );
    expect(posts[1]?.body).toMatchObject({
      kind: 'Link',
      url: 'https://example.com/warranty',
      title: null,
    });
  });

  test('deleting a file asks first, then removes it from the item', async ({
    page,
  }) => {
    const { calls } = await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await openEdit(page, 'Cordless drill');
    const dialog = page.getByRole('dialog').first();
    await dialog
      .getByRole('button', { name: /Remove drill-manual\.pdf/ })
      .click();
    const confirm = page.getByRole('dialog', { name: 'Delete this file?' });
    await expect(confirm).toBeVisible();
    await confirm.getByRole('button', { name: 'Cancel' }).click();
    expect(calls.some((call) => call.method === 'DELETE')).toBe(false);
    await dialog
      .getByRole('button', { name: /Remove drill-manual\.pdf/ })
      .click();
    await confirm.getByRole('button', { name: 'Delete file' }).click();
    await expect(
      dialog.getByText('drill-manual.pdf', { exact: true }).first(),
    ).toHaveCount(0);
    expect(
      calls.filter((call) => call.method === 'DELETE').map((call) => call.path),
    ).toEqual([`${API}/inventory/s-drill/attachments/a-manual`]);
  });

  test('an Editor changes a PDF’s caption and a link’s title from the item view', async ({
    page,
  }) => {
    const { calls } = await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await openView(page, 'Cordless drill');
    const view = page.getByRole('dialog', { name: 'Cordless drill' });

    const editLink = view.getByRole('button', {
      name: /^Edit title of Drill support page/,
    });
    await editLink.click();
    const titleDialog = page.getByRole('dialog', { name: 'Change link title' });
    await titleDialog
      .getByRole('textbox', { name: 'Title' })
      .fill('Drill manual online');
    await titleDialog.getByRole('button', { name: 'Save' }).click();
    await expect(titleDialog).toHaveCount(0);
    await expect(
      view.getByRole('link', { name: /Drill manual online/ }),
    ).toBeVisible();

    const editPdf = view.getByRole('button', {
      name: /^Edit caption of drill-manual\.pdf/,
    });
    await editPdf.focus();
    await page.keyboard.press('Enter');
    const captionDialog = page.getByRole('dialog', { name: 'Change caption' });
    await captionDialog
      .getByRole('textbox', { name: 'Caption' })
      .fill('Quick start');
    await page.keyboard.press('Enter');
    await expect(captionDialog).toHaveCount(0);
    await expect(view.getByText('Quick start')).toBeVisible();
    await expect(editPdf).toBeFocused();

    expect(
      calls
        .filter((call) => call.method === 'PUT')
        .map((call) => [call.path, call.body]),
    ).toEqual([
      [
        `${API}/inventory/s-drill/attachments/a-link`,
        { title: 'Drill manual online' },
      ],
      [
        `${API}/inventory/s-drill/attachments/a-manual`,
        { caption: 'Quick start' },
      ],
    ]);
  });

  test('Crew get no Edit control on an item’s files and links', async ({
    page,
  }) => {
    await mockInventory(page, 'crew');
    await page.goto('/logbook/inventory/');
    await openView(page, 'Cordless drill');
    await expect(
      page
        .getByRole('dialog')
        .getByRole('link', { name: /Drill support page/ }),
    ).toBeVisible();
    await expect(
      page.getByRole('button', { name: /^Edit (title|caption)/ }),
    ).toHaveCount(0);
  });

  test('the view is cards: Details, Money, Files and Recent changes', async ({
    page,
  }) => {
    await mockInventory(page);
    await page.goto('/logbook/inventory/');
    await openView(page, 'Cordless drill');
    const dialog = page.getByRole('dialog');
    for (const name of ['Details', 'Money', 'Files', 'Recent changes']) {
      await expect(dialog.getByRole('heading', { name })).toBeVisible();
    }
    const money = dialog.getByRole('region', { name: 'Money' });
    await expect(money.getByText('$129.99')).toBeVisible();
    await expect(money.getByText('Purchased')).toBeVisible();
    await expect(dialog.getByText('No changes yet.')).toBeVisible();
    await expect(
      dialog.getByRole('button', { name: 'Close', exact: true }),
    ).toBeVisible();
  });

  test('Crew see no Money card in the view', async ({ page }) => {
    await mockInventory(page, 'crew');
    await page.goto('/logbook/inventory/');
    await openView(page, 'Cordless drill');
    const dialog = page.getByRole('dialog');
    await expect(
      dialog.getByRole('heading', { name: 'Details' }),
    ).toBeVisible();
    await expect(dialog.getByRole('heading', { name: 'Money' })).toHaveCount(0);
  });

  for (const viewport of [
    { width: 1280, height: 900 },
    { width: 375, height: 812 },
  ]) {
    test(`a long file name stays inside the view, ${String(viewport.width)} wide`, async ({
      page,
    }) => {
      const name = 'invoice-112-7563808-8019447-with-a-very-long-tail.pdf';
      const DRILL_MANUAL = DRILL.attachments?.find(
        (file) => file.id === 'a-manual',
      );
      if (DRILL_MANUAL === undefined) {
        throw new Error('The drill fixture should have its manual.');
      }
      const longName: Spare = {
        ...DRILL,
        id: 's-long',
        name: 'Long file item',
        attachments: [{ ...DRILL_MANUAL, fileName: name }],
      };
      await page.setViewportSize(viewport);
      await mockInventory(page, 'owner', 0, [longName]);
      await page.goto('/logbook/inventory/');
      await openView(page, 'Long file item');
      const dialog = page.getByRole('dialog');
      const file = dialog.getByText(name, { exact: true }).first();
      await expect(file).toBeVisible();
      const inside = await file.evaluate((node) => {
        const box = node.getBoundingClientRect();
        const card = node.closest('dialog');
        return (
          card !== null &&
          box.right <= card.getBoundingClientRect().right &&
          card.scrollWidth <= card.clientWidth
        );
      });
      expect(inside).toBe(true);
    });
  }

  test('the phone view has no sideways scroll, with the dialog open too', async ({
    page,
  }) => {
    await mockInventory(page);
    await page.setViewportSize({ width: 375, height: 812 });
    await page.goto('/logbook/inventory/');
    await expect(rows(page)).toHaveCount(4);
    const overflows = () =>
      page.evaluate(
        () => document.documentElement.scrollWidth > window.innerWidth,
      );
    expect(await overflows()).toBe(false);
    await openEdit(page, 'Cordless drill');
    await expect(page.getByRole('dialog')).toBeVisible();
    expect(await overflows()).toBe(false);
    const dialogOverflows = await page
      .getByRole('dialog')
      .evaluate((node) => node.scrollWidth > node.clientWidth);
    expect(dialogOverflows).toBe(false);
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`has no blocking axe violations, ${colorScheme} theme`, async ({
      page,
    }) => {
      await mockInventory(page);
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.goto('/logbook/inventory/');
      await expect(rows(page)).toHaveCount(4);
      await expectNoBlockingAxeViolations(page);
      await openEdit(page, 'Impeller');
      await expect(page.getByRole('dialog')).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });

    test(`has no blocking axe violations with Load more, ${colorScheme} theme`, async ({
      page,
    }) => {
      await mockInventory(page, 'owner', 60);
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.goto('/logbook/inventory/');
      await expect(rows(page)).toHaveCount(PART);
      await expect(
        page.getByRole('button', { name: /Load more/ }),
      ).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });

    test(`has no blocking axe violations in the Money card by Kind, ${colorScheme} theme`, async ({
      page,
    }) => {
      await mockInventory(page);
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.goto('/logbook/inventory/');
      const card = page.getByRole('group', { name: 'Money' });
      await card.getByLabel('Group by').selectOption('Kind');
      await expect(card.locator('.lb-money-rows li')).toHaveCount(2);
      await expectNoBlockingAxeViolations(page);
    });

    test(`has no blocking axe violations in the Tool dialogs, ${colorScheme} theme`, async ({
      page,
    }) => {
      await mockInventory(page);
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.goto('/logbook/inventory/');
      await expect(rows(page)).toHaveCount(4);
      await openEdit(page, 'Cordless drill');
      const dialog = page.getByRole('dialog');
      await dialog.getByRole('button', { name: 'More details' }).click();
      await expect(dialog.getByLabel('Paid (USD)')).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });

    test(`has no blocking axe violations in the Details view of a Tool, ${colorScheme} theme`, async ({
      page,
    }) => {
      await mockInventory(page, 'crew');
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.goto('/logbook/inventory/');
      await openView(page, 'Cordless drill');
      await expect(
        page.getByText('drill-manual.pdf', { exact: true }).first(),
      ).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });

    test(`has no blocking axe violations in the view with a Money card, ${colorScheme} theme`, async ({
      page,
    }) => {
      await mockInventory(page);
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.goto('/logbook/inventory/');
      await openView(page, 'Cordless drill');
      await expect(
        page.getByRole('dialog').getByRole('heading', { name: 'Money' }),
      ).toBeVisible();
      await expectNoBlockingAxeViolations(page);
      await page.setViewportSize({ width: 375, height: 812 });
      await expectNoBlockingAxeViolations(page);
    });

    test(`has no blocking axe violations with the Edit caption form open, ${colorScheme} theme`, async ({
      page,
    }, testInfo) => {
      await mockInventory(page);
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.goto('/logbook/inventory/');
      await openView(page, 'Cordless drill');
      await page
        .getByRole('button', { name: /^Edit caption of drill-manual\.pdf/ })
        .click();
      await expect(
        page.getByRole('dialog', { name: 'Change caption' }),
      ).toBeVisible();
      await expectNoBlockingAxeViolations(page);
      await page.screenshot({
        path: testInfo.outputPath(`edit-caption-${colorScheme}.png`),
      });
    });

    test(`has no blocking axe violations on a phone, ${colorScheme} theme`, async ({
      page,
    }) => {
      await mockInventory(page);
      await page.setViewportSize({ width: 390, height: 844 });
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.goto('/logbook/inventory/');
      await expect(rows(page)).toHaveCount(4);
      await expectNoBlockingAxeViolations(page);
      await openEdit(page, 'Cordless drill');
      await expect(page.getByRole('dialog')).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });
  }
});
