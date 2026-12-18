/*
 * Module Name
 *
 *      logbook-search.spec.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 7
 *
 * Abstract
 *
 *      The logbook search box in the "All projects" card header, against a
 *      stubbed /api: what it asks, what it shows for a result, no result, a
 *      cut-off list and "too many searches", and that clearing brings the list
 *      back.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Locator, Page, Route } from '@playwright/test';
import {
  SAMPLE_NOW,
  sampleDashboard,
  sampleListItems,
  sampleSettings,
  sampleViewPage,
} from '../unit/components/logbook/data/fixtures';
import type { Schemas } from '@site/api/client';
import {
  expect,
  expectNoBlockingAxeViolations,
  stubSignIn,
  test,
  type SignInState,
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

type Source = Schemas['LogbookSearchSource'];

// Answers the landing page and the search; `q` of the request decides the
// answer. Returns the searches asked.
async function mockSearch(
  page: Page,
  role: 'owner' | 'crew',
  signIn: SignInState = role,
) {
  await page.clock.setFixedTime(SAMPLE_NOW);
  // Only the Load more button, so the list does not load a page by itself
  // (docs/guides/e2e-specs.md rule 5).
  await page.addInitScript(() => {
    Reflect.deleteProperty(window, 'IntersectionObserver');
  });
  const items = sampleListItems(role);
  const asked: string[] = [];
  const hit = (index: number, matchedIn: Source[]) => {
    const item = items[index];
    if (item === undefined) {
      throw new Error('The sample has too few projects.');
    }
    return { item, matchedIn };
  };
  await page.route('**/api/**', async (route) => {
    const url = new URL(route.request().url());
    const path = url.pathname;
    if (path === `${API}/logbook/settings`) {
      return json(route, 200, sampleSettings(role));
    }
    if (path === `${API}/logbook/dashboard`) {
      return json(route, 200, sampleDashboard(role));
    }
    if (path === `${API}/projects`) {
      const view = url.searchParams.get('view') as
        Schemas['ProjectView'] | null;
      if (view === null) {
        return json(route, 400, { status: 400, title: 'Bad Request' });
      }
      // The tiles' sets are fixed here: Active holds the first sample project,
      // Blocked the second.
      const inTile =
        view === 'Active'
          ? items[0]
          : view === 'Blocked'
            ? items[1]
            : undefined;
      return json(route, 200, {
        sections: [],
        pane:
          inTile === undefined
            ? sampleViewPage(role, view)
            : { view, items: [inTile], total: 1, nextCursor: null },
      });
    }
    if (path === `${API}/logbook/search`) {
      const q = url.searchParams.get('q') ?? '';
      asked.push(q);
      switch (q) {
        case 'watermaker':
          return json(route, 200, {
            results: [hit(0, ['Note', 'Project']), hit(1, ['Task'])],
            total: 2,
            truncated: false,
          });
        case 'many':
          return json(route, 200, {
            results: [hit(0, ['Project']), hit(1, ['Task']), hit(2, ['Note'])],
            total: 900,
            truncated: true,
          });
        case 'nothing':
          return json(route, 200, { results: [], total: 0, truncated: false });
        case 'slow':
          return json(route, 429, { status: 429, title: 'Too Many Requests' });
        default:
          return json(route, 400, { status: 400, title: 'Bad Request' });
      }
    }
    return json(route, 404, { status: 404, title: 'Not Found' });
  });
  await stubSignIn(page, signIn);
  return asked;
}

async function boxOf(locator: Locator) {
  const found = await locator.boundingBox();
  if (found === null) {
    throw new Error('The element is not on the page.');
  }
  return found;
}

test.describe('logbook search box', () => {
  const box = (page: Page) =>
    page.getByRole('searchbox', { name: 'Search projects, tasks and notes' });
  const rows = (page: Page) =>
    page.getByRole('table', { name: 'All projects' }).locator('tbody tr');
  const tile = (page: Page, label: string) =>
    page.getByRole('button', { name: new RegExp(`^\\d+\\s*${label}`) });
  const searchButton = (page: Page) =>
    page.getByRole('button', { name: 'Search', exact: true });

  test('sits in the All projects header between the title and New project', async ({
    page,
  }) => {
    await mockSearch(page, 'owner');
    await page.goto('/logbook/');

    const card = page.locator('section.lb-list');
    await expect(card.getByRole('search')).toBeVisible();
    const title = await boxOf(
      card.getByRole('heading', { name: 'All projects' }),
    );
    const field = await boxOf(box(page));
    const create = await boxOf(
      page.getByRole('button', { name: 'New project' }),
    );
    // Relations only: the box is to the right of the title and to the left of
    // the button, on one row.
    expect(field.x).toBeGreaterThan(title.x + title.width - 1);
    expect(field.x + field.width).toBeLessThan(create.x + 1);
    expect(Math.abs(field.y - create.y)).toBeLessThan(create.height);
  });

  test('wraps below the title on a phone', async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await mockSearch(page, 'crew');
    await page.goto('/logbook/');

    const title = await boxOf(
      page
        .locator('section.lb-list')
        .getByRole('heading', { name: 'All projects' }),
    );
    const field = await boxOf(box(page));
    expect(field.y).toBeGreaterThan(title.y + title.height - 1);
  });

  test('searches on Enter, not on each key, and shows where each project matched', async ({
    page,
  }) => {
    const asked = await mockSearch(page, 'crew');
    await page.goto('/logbook/');
    await expect(rows(page).first()).toBeVisible();

    await box(page).pressSequentially('watermaker');
    await expect(box(page)).toHaveValue('watermaker');
    expect(asked).toEqual([]);

    await box(page).press('Enter');
    await expect(
      page.getByRole('status').filter({ hasText: '2 of all projects match' }),
    ).toBeVisible();
    expect(asked).toEqual(['watermaker']);
    await expect(rows(page)).toHaveCount(2);
    await expect(rows(page).first()).toContainText(
      'Matched in the project and its notes',
    );
    await expect(rows(page).nth(1)).toContainText('Matched in its tasks');
    // The tiles stay: they say which projects the search covers.
    await expect(page.locator('.lb-tiles')).toBeVisible();
  });

  test('searches only the selected tile, and says so', async ({ page }) => {
    const asked = await mockSearch(page, 'crew');
    await page.goto('/logbook/');

    await tile(page, 'Active').click();
    await box(page).fill('watermaker');
    await box(page).press('Enter');

    await expect(
      page
        .getByRole('status')
        .filter({ hasText: '1 of the Active projects match “watermaker”.' }),
    ).toBeVisible();
    await expect(rows(page)).toHaveCount(1);
    await expect(rows(page).first()).toContainText(
      'Matched in the project and its notes',
    );
    expect(asked).toEqual(['watermaker']);
  });

  test('choosing another tile, or none, re-applies the same words without searching again', async ({
    page,
  }) => {
    const asked = await mockSearch(page, 'crew');
    await page.goto('/logbook/');
    await tile(page, 'Active').click();
    await box(page).fill('watermaker');
    await box(page).press('Enter');
    await expect(rows(page)).toHaveCount(1);

    await tile(page, 'Blocked').click();
    await expect(
      page
        .getByRole('status')
        .filter({ hasText: '1 of the Blocked projects match' }),
    ).toBeVisible();
    await expect(rows(page).first()).toContainText('Matched in its tasks');

    await tile(page, 'Blocked').click();
    await expect(tile(page, 'Blocked')).toHaveAttribute(
      'aria-pressed',
      'false',
    );
    await expect(
      page.getByRole('status').filter({ hasText: '2 of all projects match' }),
    ).toBeVisible();
    await expect(rows(page)).toHaveCount(2);
    expect(asked).toEqual(['watermaker']);
  });

  test('says the scope when nothing matches and when the list was cut short', async ({
    page,
  }) => {
    await mockSearch(page, 'crew');
    await page.goto('/logbook/');
    await tile(page, 'Active').click();

    await box(page).fill('nothing');
    await box(page).press('Enter');
    await expect(
      page
        .getByRole('status')
        .filter({ hasText: 'No Active projects match “nothing”.' }),
    ).toBeVisible();

    await box(page).fill('many');
    await box(page).press('Enter');
    await expect(
      page.getByRole('status').filter({
        hasText:
          'Showing 1 of the Active projects that match “many”, from the first 3 of 900',
      }),
    ).toBeVisible();
  });

  test('the Search button searches too', async ({ page }) => {
    const asked = await mockSearch(page, 'crew');
    await page.goto('/logbook/');

    await box(page).fill('  watermaker ');
    await searchButton(page).click();

    await expect(rows(page)).toHaveCount(2);
    expect(asked).toEqual(['watermaker']);
  });

  test('clearing returns to the normal list and keeps the focus in the box', async ({
    page,
  }) => {
    await mockSearch(page, 'crew');
    await page.goto('/logbook/');
    await expect(page.locator('.lb-tiles')).toBeVisible();

    await box(page).fill('watermaker');
    await box(page).press('Enter');
    await expect(rows(page)).toHaveCount(2);

    await page.getByRole('button', { name: 'Clear search' }).click();
    await expect(box(page)).toHaveValue('');
    await expect(box(page)).toBeFocused();
    await expect(page.locator('.lb-tiles')).toBeVisible();
    await expect(
      page.getByRole('button', { name: 'Clear search' }),
    ).toHaveCount(0);
    await expect(page.getByText('Matched in')).toHaveCount(0);
  });

  test('clearing the search keeps the selected tile', async ({ page }) => {
    await mockSearch(page, 'crew');
    await page.goto('/logbook/');
    await tile(page, 'Active').click();
    await box(page).fill('watermaker');
    await box(page).press('Enter');
    await expect(rows(page)).toHaveCount(1);

    await page.getByRole('button', { name: 'Clear search' }).click();

    await expect(tile(page, 'Active')).toHaveAttribute('aria-pressed', 'true');
    await expect(page.getByText('Matched in')).toHaveCount(0);
  });

  test('Escape clears a search', async ({ page }) => {
    await mockSearch(page, 'crew');
    await page.goto('/logbook/');

    await box(page).fill('watermaker');
    await box(page).press('Enter');
    await expect(rows(page)).toHaveCount(2);
    await box(page).press('Escape');

    await expect(box(page)).toHaveValue('');
    await expect(page.locator('.lb-tiles')).toBeVisible();
  });

  test('says when nothing matches, in words and with no table', async ({
    page,
  }) => {
    await mockSearch(page, 'crew');
    await page.goto('/logbook/');

    await box(page).fill('nothing');
    await box(page).press('Enter');

    await expect(
      page
        .getByRole('status')
        .filter({ hasText: 'No projects match “nothing”.' }),
    ).toBeVisible();
    await expect(page.getByRole('table')).toHaveCount(0);
  });

  test('says the list was cut short when the server truncated it', async ({
    page,
  }) => {
    await mockSearch(page, 'crew');
    await page.goto('/logbook/');

    await box(page).fill('many');
    await box(page).press('Enter');

    await expect(
      page
        .getByRole('status')
        .filter({ hasText: 'Showing the first 3 of 900 projects that match' }),
    ).toBeVisible();
    await expect(rows(page)).toHaveCount(3);
  });

  test('tells the person to wait when there are too many searches, and the box still works', async ({
    page,
  }) => {
    await mockSearch(page, 'crew');
    await page.goto('/logbook/');

    await box(page).fill('slow');
    await box(page).press('Enter');

    await expect(
      page
        .getByRole('status')
        .filter({ hasText: 'Too many searches. Wait a minute' }),
    ).toBeVisible();
    await box(page).fill('nothing');
    await box(page).press('Enter');
    await expect(
      page.getByRole('status').filter({ hasText: 'No projects match' }),
    ).toBeVisible();
  });

  test('an empty box searches for nothing', async ({ page }) => {
    const asked = await mockSearch(page, 'crew');
    await page.goto('/logbook/');
    await expect(rows(page).first()).toBeVisible();

    await box(page).fill('   ');
    await box(page).press('Enter');

    expect(asked).toEqual([]);
    await expect(page.locator('.lb-tiles')).toBeVisible();
  });

  test('has no blocking accessibility violations, with results showing', async ({
    page,
  }) => {
    await mockSearch(page, 'owner');
    await page.goto('/logbook/');
    await box(page).fill('watermaker');
    await box(page).press('Enter');
    await expect(rows(page)).toHaveCount(2);

    await expectNoBlockingAxeViolations(page);
  });
});
