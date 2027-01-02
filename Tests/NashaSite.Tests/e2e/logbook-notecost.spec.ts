/*
 * Module Name
 *
 *      logbook-notecost.spec.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 5
 *
 * Abstract
 *
 *      A note's cost and the project's "Spent so far", against a small stateful
 *      stub of the notes API.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page, Route } from '@playwright/test';
import {
  SAMPLE_NOW,
  sampleAllNotes,
  sampleDetails,
  sampleListItems,
  sampleSettings,
} from '../unit/components/logbook/data/fixtures';
import {
  expect,
  expectNoBlockingAxeViolations,
  stubSignIn,
  test,
} from './support';

type Role = 'owner' | 'crew';

const API = '/api/vessels/nasha';

function json(route: Route, status: number, body: unknown) {
  return route.fulfill({
    status,
    contentType:
      status >= 400 ? 'application/problem+json' : 'application/json',
    body: JSON.stringify(body),
  });
}

interface Recorded {
  method: string;
  path: string;
  body: unknown;
}

// Notes live in the stub, so the project's spent total is recomputed from them
// on every read, as the server does.
async function mockNotes(page: Page, role: Role, budget: number | null = 6800) {
  await page.clock.setFixedTime(SAMPLE_NOW);
  const base = sampleDetails(role)[0];
  if (base === undefined) {
    throw new Error('The sample has no project.');
  }
  let notes = sampleAllNotes(role);
  const calls: Recorded[] = [];
  const detail = () => {
    const costs = notes.map((note) => Number(note.cost ?? 0));
    const spent = costs.reduce((sum, cost) => sum + cost, 0);
    return {
      ...base,
      project: {
        ...base.project,
        money: role === 'owner' ? { budget, spent } : null,
      },
      latestNotes: notes.slice(0, 5),
      notesTotal: notes.length,
    };
  };
  await page.route('**/api/**', async (route) => {
    const request = route.request();
    const path = new URL(request.url()).pathname;
    const method = request.method();
    // The visit beacon every page sends is not a call these specs count.
    if (path === '/api/visits') {
      return route.fulfill({ status: 204 });
    }
    calls.push({ method, path, body: request.postDataJSON() as unknown });
    if (path === `${API}/logbook/settings`) {
      return json(route, 200, sampleSettings(role));
    }
    if (path === `${API}/projects`) {
      return json(route, 200, { projects: sampleListItems(role) });
    }
    const noteId = /\/projects\/watermaker\/notes\/([^/]+)$/.exec(path)?.[1];
    if (path.endsWith('/projects/watermaker/notes') && method === 'GET') {
      return json(route, 200, { notes });
    }
    if (path.endsWith('/projects/watermaker/notes') && method === 'POST') {
      const sent = request.postDataJSON() as {
        text: string;
        cost?: number;
        spentOn?: string;
      };
      const created = {
        ...sampleAllNotes(role)[0],
        id: 'n-new',
        text: sent.text,
        cost: sent.cost ?? null,
        spentOn: sent.spentOn ?? null,
        recordedAt: SAMPLE_NOW.toISOString(),
        updatedAt: SAMPLE_NOW.toISOString(),
        etag: '"note-new"',
      };
      notes = [created as (typeof notes)[number], ...notes];
      return json(route, 200, created);
    }
    if (noteId !== undefined && method === 'PUT') {
      const sent = request.postDataJSON() as {
        text: string;
        cost?: number | null;
        spentOn?: string | null;
      };
      notes = notes.map((note) =>
        note.id === noteId
          ? {
              ...note,
              text: sent.text,
              cost: sent.cost ?? null,
              spentOn: sent.spentOn ?? null,
            }
          : note,
      );
      return json(
        route,
        200,
        notes.find((note) => note.id === noteId),
      );
    }
    if (noteId !== undefined && method === 'DELETE') {
      notes = notes.filter((note) => note.id !== noteId);
      return route.fulfill({ status: 204 });
    }
    if (path.endsWith('/projects/watermaker')) {
      return json(route, 200, detail());
    }
    return json(route, 404, {
      status: 404,
      title: 'Not Found',
      detail: 'No such record.',
    });
  });
  await stubSignIn(page, role);
  return calls;
}

const spent = (page: Page) =>
  page.locator('.lb-moneybox .lb-row', { hasText: 'Spent so far' });

test.describe('an Owner and a note’s cost', () => {
  test('adds a note with a cost, and Spent so far follows after a reload', async ({
    page,
  }) => {
    const calls = await mockNotes(page, 'owner');
    await page.goto('/logbook/project/?id=watermaker');
    await expect(spent(page)).toContainText('$5,420');

    await page.getByRole('button', { name: 'Add note' }).click();
    await page.getByLabel('New note').fill('Bought the tee fittings.');
    await page.getByLabel('Cost (USD), optional').fill('$80.50');
    // The Spent on day starts as today aboard (8 December, noon in New
    // York is 17:00 UTC).
    await expect(page.getByLabel('Spent on')).toHaveValue('2026-12-08');
    await page.getByRole('button', { name: 'Save note' }).click();

    await expect(page.locator('#note-n-new')).toContainText('Cost: $80.50');
    expect(calls.find((call) => call.method === 'POST')?.body).toEqual({
      text: 'Bought the tee fittings.',
      cost: 80.5,
      spentOn: '2026-12-08T17:00:00.000Z',
    });
    await page.reload();
    await expect(spent(page)).toContainText('$5,501');
  });

  test('an earlier Spent on day is sent, and the note shows it beside the cost', async ({
    page,
  }) => {
    const calls = await mockNotes(page, 'owner');
    await page.goto('/logbook/project/?id=watermaker');

    await page.getByRole('button', { name: 'Add note' }).click();
    await page.getByLabel('New note').fill('Paid the yard in March.');
    await page.getByLabel('Cost (USD), optional').fill('300');
    await page.getByLabel('Spent on').fill('2026-03-10');
    await page.getByRole('button', { name: 'Save note' }).click();

    await expect(page.locator('#note-n-new')).toContainText(
      /Cost: \$300\.00, spent .*10 Mar 2026/,
    );
    expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({
      cost: 300,
      spentOn: '2026-03-10T16:00:00.000Z',
    });
  });

  test('a note with no cost sends no Spent on day, and editing shows the recorded day', async ({
    page,
  }) => {
    const calls = await mockNotes(page, 'owner');
    await page.goto('/logbook/project/?id=watermaker');

    await page.getByRole('button', { name: 'Add note' }).click();
    await page.getByLabel('New note').fill('Just a remark.');
    await page.getByRole('button', { name: 'Save note' }).click();
    await expect(page.locator('#note-n-new')).toBeVisible();
    expect(calls.find((call) => call.method === 'POST')?.body).toEqual({
      text: 'Just a remark.',
    });

    await page
      .getByRole('button', { name: /^Edit note from 7 Dec 2026/ })
      .click();
    await expect(page.getByLabel('Spent on')).toHaveValue('2026-12-07');
  });

  test('edits a note’s cost and its text, then deletes the note', async ({
    page,
  }) => {
    const calls = await mockNotes(page, 'owner');
    await page.goto('/logbook/project/?id=watermaker');

    await page
      .getByRole('button', { name: /^Edit note from 7 Dec 2026/ })
      .click();
    const cost = page.getByLabel('Cost (USD), optional');
    await expect(cost).toHaveValue('4800');
    await cost.fill('4000');
    await page.getByRole('button', { name: 'Save note' }).click();
    expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({
      cost: 4000,
    });
    await page.reload();
    await expect(spent(page)).toContainText('$4,620');

    await page
      .getByRole('button', { name: /^Delete note from 7 Dec 2026/ })
      .click();
    await page
      .getByRole('button', { name: 'Delete note', exact: true })
      .click();
    await page.reload();
    await expect(spent(page)).toContainText('$620');
  });

  test('clearing the cost sends none', async ({ page }) => {
    const calls = await mockNotes(page, 'owner');
    await page.goto('/logbook/project/?id=watermaker');

    await page
      .getByRole('button', { name: /^Edit note from 7 Dec 2026/ })
      .click();
    await page.getByLabel('Cost (USD), optional').fill('');
    await page.getByRole('button', { name: 'Save note' }).click();

    await expect
      .poll(() => calls.some((call) => call.method === 'PUT'))
      .toBe(true);
    expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({
      text: 'Feed line run to the sea chest. The tee goes in tomorrow.',
      cost: null,
      spentOn: null,
    });
  });

  test('a negative or non-numeric cost shows the field error and sends nothing', async ({
    page,
  }) => {
    const calls = await mockNotes(page, 'owner');
    await page.goto('/logbook/project/?id=watermaker');
    await page.getByRole('button', { name: 'Add note' }).click();
    await page.getByLabel('New note').fill('Parts.');

    await page.getByLabel('Cost (USD), optional').fill('-5');
    await page.getByRole('button', { name: 'Save note' }).click();
    await expect(
      page.getByText('Enter an amount, such as 450, or leave it empty.'),
    ).toBeVisible();
    await expect(page.getByLabel('Cost (USD), optional')).toBeFocused();
    expect(calls.some((call) => call.method === 'POST')).toBe(false);
  });

  test('a project with a budget shows what is left', async ({ page }) => {
    await mockNotes(page, 'owner', 6800);
    await page.goto('/logbook/project/?id=watermaker');
    const box = page.locator('.lb-moneybox');
    await expect(
      box.locator('.lb-row', { hasText: 'Remaining' }),
    ).toContainText('$1,380');
  });

  test('a project without a budget shows only what was spent', async ({
    page,
  }) => {
    await mockNotes(page, 'owner', null);
    await page.goto('/logbook/project/?id=watermaker');
    const box = page.locator('.lb-moneybox');
    await expect(box.locator('.lb-row', { hasText: 'Budget' })).toContainText(
      'Not set',
    );
    await expect(spent(page)).toContainText('$5,420');
    await expect(box.getByText('Remaining')).toHaveCount(0);
  });

  test('the project form has Budget next to Assigned to, no Actual cost, and Spent so far', async ({
    page,
  }) => {
    await mockNotes(page, 'owner');
    await page.goto('/logbook/project/?id=watermaker');
    await page.getByRole('button', { name: 'Edit project' }).click();

    const dialog = page.getByRole('dialog', { name: 'Edit project' });
    await expect(dialog.getByLabel('Actual cost (USD)')).toHaveCount(0);
    await expect(dialog.getByText('Spent so far: $5,420')).toBeVisible();
    const assigned = await dialog.getByLabel('Assigned to').boundingBox();
    const budget = await dialog.getByLabel('Budget (USD)').boundingBox();
    expect(assigned).not.toBeNull();
    expect(budget).not.toBeNull();
    if (assigned !== null && budget !== null) {
      expect(Math.abs(assigned.y - budget.y)).toBeLessThan(4);
      expect(budget.x).toBeGreaterThan(assigned.x);
    }
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`axe finds no serious or critical violations with the cost field open (${colorScheme})`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await mockNotes(page, 'owner');
      await page.goto('/logbook/project/?id=watermaker');
      await page.getByRole('button', { name: 'Add note' }).click();
      await page.getByLabel('Cost (USD), optional').fill('-1');
      await page.getByRole('button', { name: 'Save note' }).click();
      await expect(page.getByLabel('Cost (USD), optional')).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });
  }
});

test.describe('Crew and notes', () => {
  test('see the notes but no cost, budget or total anywhere', async ({
    page,
  }) => {
    const calls = await mockNotes(page, 'crew');
    await page.goto('/logbook/project/?id=watermaker');

    await expect(
      page.getByText('Feed line run to the sea chest'),
    ).toBeVisible();
    await expect(page.getByText('Spent so far')).toHaveCount(0);
    await expect(page.getByText(/Budget/)).toHaveCount(0);
    await expect(page.getByText(/Cost:/)).toHaveCount(0);
    await expect(page.locator('[data-money]')).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Add note' })).toHaveCount(0);
    expect(calls.every((call) => call.method === 'GET')).toBe(true);
  });
});
