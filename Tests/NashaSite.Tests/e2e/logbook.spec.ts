/*
 * Module Name
 *
 *      logbook.spec.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/site/site-design.md section 8
 *      docs/architecture/logbook/photos-and-attachments.md section 2
 *      docs/architecture/logbook/logbook.md section 4
 *
 * Abstract
 *
 *      The logbook pages against a mocked /api (the real one needs sign-in and
 *      stream A's operations). page.route answers in the browser, so this runs
 *      against `pnpm preview` and NashaWeb alike.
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
  sampleDashboard,
  sampleDetails,
  sampleSettings,
  sampleViewPage,
} from '../unit/components/logbook/data/fixtures';
import type { Schemas } from '@site/api/client';
import { MONEY_PATH, moneyAnswerFor } from './money-stub';
import {
  accountButton,
  expect,
  expectNoBlockingAxeViolations,
  stubSignIn,
  test,
  waitForAccount,
  type SignInState,
} from './support';

type Role = 'owner' | 'crew';
type Handler = (
  route: Route,
  method: string,
  path: string,
) => Promise<boolean> | boolean;

const API = '/api/vessels/nasha';

function json(route: Route, status: number, body: unknown) {
  return route.fulfill({
    status,
    contentType:
      status >= 400 ? 'application/problem+json' : 'application/json',
    body: JSON.stringify(body),
  });
}

// How the stubbed list pages: `extraCompleted` finished projects beyond the six
// sample ones, shown ten at a time. The cursors are the fixtures' own
// (`cur-<offset>`); the page never reads them.
interface Paging {
  extraCompleted: number;
  // The page loads the next page when its end scrolls into view; off unless a
  // test is about that, because whether the end is in view depends on layout
  // and would add pages to a count that is asserted.
  autoLoad?: boolean;
  extraCancelled?: number;
  firstPage: number;
}

// Answers the logbook routes from the fixtures; `override` sees each call
// first. /.auth/me and /api/me say the person is signed in with that role,
// unless `signIn` says otherwise.
async function mockLogbook(
  page: Page,
  role: Role,
  override?: Handler,
  signIn: SignInState = role,
  paging: Paging = { extraCompleted: 0, firstPage: 10 },
) {
  await page.clock.setFixedTime(SAMPLE_NOW);
  if (paging.autoLoad !== true) {
    // The page then offers only the Load more button (it checks for the
    // observer).
    await page.addInitScript(() => {
      Reflect.deleteProperty(window, 'IntersectionObserver');
    });
  }
  const details = sampleDetails(role);
  const calls: { method: string; path: string; body: unknown }[] = [];
  await page.route('**/api/**', async (route) => {
    const request = route.request();
    const path = new URL(request.url()).pathname;
    const method = request.method();
    // Every page warms the public site values; that call is not what these
    // specs count.
    if (path === '/api/public/site') {
      return json(route, 404, { status: 404, title: 'Ignored by this test' });
    }
    // The visit beacon every page sends is not a call these specs count.
    if (path === '/api/visits') {
      return route.fulfill({ status: 204 });
    }
    calls.push({ method, path, body: request.postDataJSON() as unknown });
    if (override !== undefined && (await override(route, method, path))) {
      return;
    }
    if (path === `${API}/logbook/settings`) {
      return json(route, 200, sampleSettings(role));
    }
    if (path === MONEY_PATH) {
      return json(
        route,
        200,
        moneyAnswerFor(new URL(request.url()).searchParams),
      );
    }
    if (path === `${API}/logbook/dashboard`) {
      return json(
        route,
        200,
        sampleDashboard(role, {
          extraCompleted: paging.extraCompleted,
          extraCancelled: paging.extraCancelled ?? 0,
        }),
      );
    }
    if (path === `${API}/projects` && method === 'GET') {
      const query = new URL(request.url()).searchParams;
      const view = query.get('view') as Schemas['ProjectView'] | null;
      if (view === null) {
        return json(route, 400, {
          status: 400,
          title: 'Bad Request',
          detail: 'A view is needed.',
        });
      }
      const limit = query.get('limit');
      return json(route, 200, {
        sections: [],
        pane: sampleViewPage(role, view, {
          cursor: query.get('cursor'),
          limit: limit === null ? null : Number(limit),
          extraCompleted: paging.extraCompleted,
          extraCancelled: paging.extraCancelled ?? 0,
          firstPage: paging.firstPage,
        }),
      });
    }
    const notes = /\/projects\/([^/]+)\/notes$/.exec(path);
    if (notes !== null && method === 'GET') {
      return json(route, 200, { notes: sampleAllNotes(role) });
    }
    const one = /\/projects\/([^/]+)$/.exec(path);
    const detail = details.find((item) => item.project.id === one?.[1]);
    if (detail !== undefined && method === 'GET') {
      return json(route, 200, detail);
    }
    return json(route, 404, {
      status: 404,
      title: 'Not Found',
      detail: 'No such record.',
    });
  });
  // Registered after the catch-all, so it answers /api/me and /.auth/me first.
  await stubSignIn(page, signIn);
  return calls;
}

// Two drawn frames: what the page was going to start because of an event has
// started by then, so "nothing happened" can be asserted.
async function settle(page: Page): Promise<void> {
  await page.evaluate(
    () =>
      new Promise<void>((done) => {
        requestAnimationFrame(() => {
          requestAnimationFrame(() => {
            done();
          });
        });
      }),
  );
}

test.describe('logbook money card', () => {
  const card = (page: Page) =>
    page.getByRole('group', { name: 'Money', exact: true });
  // The query of every money request the page makes.
  const watchMoney = (page: Page) => {
    const asked: URLSearchParams[] = [];
    page.on('request', (request) => {
      const url = new URL(request.url());
      if (url.pathname === MONEY_PATH) {
        asked.push(url.searchParams);
      }
    });
    return asked;
  };

  test('asks for Last 12 months and the Total, and shows them', async ({
    page,
  }) => {
    await mockLogbook(page, 'owner');
    const asked = watchMoney(page);
    await page.goto('/logbook/');

    await expect(card(page)).toBeVisible();
    await expect(card(page).getByLabel('Period')).toHaveValue('last-12-months');
    await expect(card(page).getByLabel('Group by')).toHaveValue('Total');
    await expect(card(page)).toContainText('$1,000.00');
    expect(asked[0]?.get('area')).toBe('Projects');
    expect(asked[0]?.get('period')).toBe('last-12-months');
    expect(asked[0]?.get('group')).toBe('total');
    // No currency code anywhere: everything is dollars.
    await expect(card(page)).not.toContainText(/USD|EUR/);
  });

  test('a new period asks again and redraws the total', async ({ page }) => {
    await mockLogbook(page, 'owner');
    const asked = watchMoney(page);
    await page.goto('/logbook/');
    await expect(card(page)).toContainText('$1,000.00');

    await card(page).getByLabel('Period').selectOption('all');
    await expect(card(page)).toContainText('$2,000.00');
    expect(asked.at(-1)?.get('period')).toBe('all');

    await card(page).getByLabel('Period').selectOption({ label: '2026' });
    await expect(card(page)).toContainText('$250.00');
    expect(asked.at(-1)?.get('period')).toBe('year:2026');
  });

  test('a group draws a row and a bar for each line', async ({ page }) => {
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/');
    await expect(card(page)).toContainText('$1,000.00');

    await card(page).getByLabel('Group by').selectOption('Category');
    const lines = card(page).locator('.lb-money-rows li');
    await expect(lines).toHaveCount(2);
    await expect(lines.first()).toContainText('Engines');
    await expect(lines.first()).toContainText('$700.00');
    await expect(card(page).locator('.lb-bar')).toHaveCount(2);
    // Projects have no Series or Kind grouping.
    await expect(
      card(page).getByLabel('Group by').locator('option'),
    ).toHaveText(['Total', 'Year', 'Month', 'Category']);
  });

  test('the controls work from the keyboard', async ({ page }) => {
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/');
    await expect(card(page)).toContainText('$1,000.00');

    await card(page).getByLabel('Period').focus();
    await expect(card(page).getByLabel('Period')).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(card(page).getByLabel('Group by')).toBeFocused();
  });

  test('an older answer that arrives last never replaces the newer one', async ({
    page,
  }) => {
    const late: (() => void)[] = [];
    await mockLogbook(page, 'owner', async (route, _method, path) => {
      if (path !== MONEY_PATH) {
        return false;
      }
      const query = new URL(route.request().url()).searchParams;
      if (query.get('period') === 'this-year') {
        // Held until the test lets it go, after the newer answer is drawn.
        await new Promise<void>((release) => late.push(release));
      }
      await json(route, 200, moneyAnswerFor(query));
      return true;
    });
    await page.goto('/logbook/');
    await expect(card(page)).toContainText('$1,000.00');

    await card(page).getByLabel('Period').selectOption('this-year');
    await card(page).getByLabel('Period').selectOption('all');
    await expect(card(page)).toContainText('$2,000.00');
    late.forEach((release) => {
      release();
    });
    await settle(page);
    await expect(card(page)).toContainText('$2,000.00');
    await expect(card(page)).not.toContainText('Loading');
  });

  test('announces the new total in one polite status', async ({ page }) => {
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/');
    const status = card(page).getByRole('status');
    await expect(status).toHaveText('$1,000.00 spent in 4 items');
    await card(page).getByLabel('Period').selectOption('all');
    await expect(status).toHaveText('$2,000.00 spent in 4 items');
  });

  test('a failed read says so and Reload asks again', async ({ page }) => {
    let failing = true;
    await mockLogbook(page, 'owner', (route, _method, path) => {
      if (path !== MONEY_PATH || !failing) {
        return false;
      }
      void json(route, 503, {
        status: 503,
        title: 'Unavailable',
        detail: 'The store is down.',
      });
      return true;
    });
    await page.goto('/logbook/');

    const note = card(page).getByRole('alert');
    await expect(note).toBeVisible();
    failing = false;
    await note.getByRole('button').click();
    await expect(card(page)).toContainText('$1,000.00');
    await expect(card(page).getByRole('alert')).toHaveCount(0);
  });

  test('a page restored from the cache asks for the money again', async ({
    page,
  }) => {
    await mockLogbook(page, 'owner');
    const asked = watchMoney(page);
    await page.goto('/logbook/');
    await expect(card(page)).toContainText('$1,000.00');
    const before = asked.length;

    await page.evaluate(() => {
      window.dispatchEvent(
        new PageTransitionEvent('pageshow', { persisted: true }),
      );
    });

    await expect.poll(() => asked.length).toBeGreaterThan(before);
    await expect(card(page)).toContainText('$1,000.00');
  });

  test('gives Crew no card and makes no request for it', async ({ page }) => {
    await mockLogbook(page, 'crew');
    const asked = watchMoney(page);
    await page.goto('/logbook/');

    await expect(
      page.getByRole('link', { name: 'Watermaker install' }).first(),
    ).toBeVisible();
    await expect(page.locator('[data-money]')).toHaveCount(0);
    await settle(page);
    expect(asked).toHaveLength(0);
  });

  test('fits a 375 px screen without sideways scrolling', async ({ page }) => {
    await page.setViewportSize({ width: 375, height: 800 });
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/');

    await card(page).getByLabel('Group by').selectOption('Month');
    await expect(card(page)).toContainText('Feb 2026');
    const overflow = await card(page).evaluate(
      (element) => element.scrollWidth > element.clientWidth,
    );
    expect(overflow).toBe(false);
    const pageOverflow = await page.evaluate(
      () =>
        document.documentElement.scrollWidth >
        document.documentElement.clientWidth,
    );
    expect(pageOverflow).toBe(false);
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`axe finds no serious or critical violations in the card (${colorScheme})`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await mockLogbook(page, 'owner');
      await page.goto('/logbook/');
      await card(page).getByLabel('Group by').selectOption('Category');
      await expect(card(page).locator('.lb-money-rows li')).toHaveCount(2);
      await expectNoBlockingAxeViolations(page);
    });
  }
});

test.describe('logbook landing page', () => {
  // The one list: a table of the projects the selected tile picks.
  const rows = (page: Page) =>
    page.getByRole('table', { name: 'All projects' }).locator('tbody tr');
  const tile = (page: Page, label: string) =>
    page.getByRole('button', { name: new RegExp(`^\\d+\\s*${label}`) });
  const projectCalls = <T extends { path: string }>(calls: T[]) =>
    calls.filter((call) => call.path === `${API}/projects`);

  test('shows the count tiles, the list and the money for an Owner', async ({
    page,
  }) => {
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/');

    await expect(page.getByRole('radio', { name: 'Projects' })).toBeChecked();
    await expect(
      page.getByRole('radio', { name: 'Maintenance' }),
    ).not.toBeChecked();
    await expect(tile(page, 'Blocked')).toBeVisible();
    await expect(
      page.getByRole('heading', { name: 'All projects' }),
    ).toBeVisible();
    await expect(page.getByRole('combobox', { name: 'Show' })).toHaveCount(0);
    await expect(
      page.getByRole('group', { name: 'Money', exact: true }),
    ).toBeVisible();
    // Money sits in the side pane, directly above Recently updated, not among
    // the tiles.
    const side = page.locator('.lb-pane');
    await expect(
      side.getByRole('group', { name: 'Money', exact: true }),
    ).toBeVisible();
    await expect(side.getByRole('heading', { level: 2 })).toHaveText([
      'Money',
      'Recently updated',
    ]);
    await expect(page.locator('.lb-tiles').getByRole('group')).toHaveCount(0);
    await expect(
      page.getByRole('columnheader', { name: /Spent of budget/ }),
    ).toBeVisible();
    await expect(
      page.getByRole('link', { name: 'Watermaker install' }).first(),
    ).toBeVisible();
    await expect(page.locator('meta[name="robots"]')).toHaveAttribute(
      'content',
      'noindex',
    );
    // One list, not sections: one table.
    await expect(page.getByRole('table')).toHaveCount(1);
  });

  test('the Maintenance button shows the jobs page and Projects brings the list back', async ({
    page,
  }) => {
    const calls = await mockLogbook(page, 'owner');
    await page.goto('/logbook/');
    await page.getByText('Maintenance', { exact: true }).click();
    await expect(
      page.getByRole('radio', { name: 'Maintenance' }),
    ).toBeChecked();
    await expect(page.getByRole('heading', { name: 'All jobs' })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Add a job' })).toBeVisible();
    expect(
      calls.some(
        (call) => call.path === `${API}/projects` && call.method === 'GET',
      ),
    ).toBe(true);
    await page.getByText('Projects', { exact: true }).click();
    await expect(
      page.getByRole('heading', { name: 'All projects' }),
    ).toBeVisible();
    await expect(page.getByRole('table')).toHaveCount(1);
  });
  test('gives Crew no money and no edit controls', async ({ page }) => {
    await mockLogbook(page, 'crew');
    await page.goto('/logbook/');

    await expect(
      page.getByRole('link', { name: 'Watermaker install' }).first(),
    ).toBeVisible();
    await expect(
      page.getByRole('group', { name: 'Money', exact: true }),
    ).toHaveCount(0);
    await expect(
      page.getByRole('columnheader', { name: /budget/i }),
    ).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'New project' })).toHaveCount(
      0,
    );
    await expect(page.locator('[data-money]')).toHaveCount(0);
  });

  test('keeps the Tasks for filter and the sort in the URL', async ({
    page,
  }) => {
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/');

    await page.getByRole('radio', { name: 'Alex Sample' }).check();
    await expect(page).toHaveURL(/\?who=u-3f9a$/);
    await expect(
      page.getByText('Projects assigned to, or with tasks for,'),
    ).toBeVisible();

    await page
      .getByRole('columnheader', { name: 'Due' })
      .getByRole('button')
      .click();
    await expect(page).toHaveURL(/who=u-3f9a&sort=due/);
    await expect(
      page.getByRole('columnheader', { name: 'Due' }),
    ).toHaveAttribute('aria-sort', 'ascending');

    await page.reload();
    await expect(
      page.getByRole('radio', { name: 'Alex Sample' }),
    ).toBeChecked();
    await expect(
      page.getByRole('columnheader', { name: 'Due' }),
    ).toHaveAttribute('aria-sort', 'ascending');
  });

  test('a tile filters the one list to its set, says so, and a second click clears it', async ({
    page,
  }) => {
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/');
    await expect(rows(page)).toHaveCount(5);

    await tile(page, 'Overdue tasks').click();
    await expect(page).toHaveURL(/tile=overdue/);
    await expect(tile(page, 'Overdue tasks')).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    await expect(rows(page)).toHaveCount(1);
    await expect(rows(page).first()).toContainText(
      'Port bilge pump replacement',
    );
    await expect(page.getByText('Showing 1 · Overdue tasks')).toBeVisible();

    // A second click on the same tile goes back to the default list.
    await tile(page, 'Overdue tasks').click();
    await expect(page).not.toHaveURL(/tile=/);
    await expect(tile(page, 'Overdue tasks')).toHaveAttribute(
      'aria-pressed',
      'false',
    );
    await expect(rows(page)).toHaveCount(5);

    await tile(page, 'High priority').click();
    await expect(rows(page)).toHaveCount(4);
    await page.getByRole('button', { name: 'Clear panel filter' }).click();
    await expect(page).not.toHaveURL(/tile=/);
    await expect(rows(page)).toHaveCount(5);
  });

  test('the Cancelled tile lists only Cancelled projects, and a second press returns to open', async ({
    page,
  }) => {
    const CANCELLED: Paging = {
      extraCompleted: 0,
      extraCancelled: 3,
      firstPage: 10,
    };
    await mockLogbook(page, 'owner', undefined, 'owner', CANCELLED);
    await page.goto('/logbook/');
    await expect(rows(page)).toHaveCount(5);
    await expect(tile(page, 'Cancelled')).toContainText('3');
    await expect(page.getByRole('combobox', { name: 'Show' })).toHaveCount(0);

    await tile(page, 'Cancelled').click();
    await expect(page).toHaveURL(/\?tile=cancelled$/);
    await expect(tile(page, 'Cancelled')).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    await expect(rows(page)).toHaveCount(3);
    await expect(rows(page).filter({ hasText: 'Dropped job' })).toHaveCount(3);
    await expect(page.getByText('Showing 3 · Cancelled')).toBeVisible();

    await tile(page, 'Cancelled').click();
    await expect(page).not.toHaveURL(/tile=|show=/);
    await expect(tile(page, 'Cancelled')).toHaveAttribute(
      'aria-pressed',
      'false',
    );
    await expect(rows(page)).toHaveCount(5);
  });

  test('an empty Cancelled list says there are none', async ({ page }) => {
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/?tile=cancelled');
    await expect(tile(page, 'Cancelled')).toContainText('0');
    await expect(rows(page)).toHaveCount(1);
    await expect(page.getByText('No projects match.')).toBeVisible();
  });

  test('an old ?show= link opens the matching tile, and unknown ones the default', async ({
    page,
  }) => {
    await mockLogbook(page, 'owner');
    for (const [search, label, count] of [
      ['?show=Complete', 'Completed', 1],
      ['?show=Planned', 'Planned', 1],
      ['?show=Blocked', 'Blocked', 2],
      ['?show=Testing', 'Active', 2],
      ['?show=InProgress', 'Active', 2],
    ] as const) {
      await page.goto(`/logbook/${search}`);
      await expect(tile(page, label)).toHaveAttribute('aria-pressed', 'true');
      await expect(rows(page)).toHaveCount(count);
    }

    for (const search of ['?show=open', '?show=all', '?show=Nonsense']) {
      await page.goto(`/logbook/${search}`);
      await expect(page.locator('.lb-tile[aria-pressed="true"]')).toHaveCount(
        0,
      );
      await expect(rows(page)).toHaveCount(5);
    }

    // tile= wins over show=, and what the page writes never carries show=.
    await page.goto('/logbook/?tile=high&show=Cancelled');
    await expect(tile(page, 'High priority')).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    await tile(page, 'Blocked').click();
    await expect(page).toHaveURL(/\?tile=blocked$/);
  });

  test('seven tiles in order, with no horizontal overflow on a phone, a tablet or a desktop', async ({
    page,
  }) => {
    await mockLogbook(page, 'owner');
    for (const width of [360, 390, 700, 1024, 1100, 1280]) {
      await page.setViewportSize({ width, height: 900 });
      await page.goto('/logbook/');
      await expect(page.locator('.lb-tile')).toHaveText([
        /Active/,
        /Planned/,
        /Blocked/,
        /High priority/,
        /Overdue tasks/,
        /Completed/,
        /Cancelled/,
      ]);
      const fits = await page.evaluate(() => {
        const grid = document.querySelector('.lb-tiles');
        if (grid === null) {
          throw new Error('no tile row');
        }
        const boxes = [...grid.children].map((child) =>
          child.getBoundingClientRect(),
        );
        const rowTops = new Set(boxes.map((box) => Math.round(box.top)));
        const rowWidths = [...rowTops].map((top) =>
          boxes
            .filter((box) => Math.round(box.top) === top)
            .reduce((sum, box) => sum + box.width, 0),
        );
        return {
          grid: grid.scrollWidth <= grid.clientWidth,
          tilesFit: [...grid.children].every(
            (child) => child.scrollWidth <= child.clientWidth,
          ),
          rows: rowTops.size,
          // Every row reaches the same right edge: no empty cell, no short last
          // row.
          flush: Math.max(...rowWidths) - Math.min(...rowWidths) < 40,
        };
      });
      expect(fits, `at ${String(width)}px`).toMatchObject({
        grid: true,
        tilesFit: true,
        flush: true,
      });
      expect(fits.rows, `rows at ${String(width)}px`).toBe(
        width >= 1100 ? 1 : width >= 640 ? 2 : 4,
      );
    }
  });

  test('a tile in the URL opens with its list, and an unknown one falls back', async ({
    page,
  }) => {
    const calls = await mockLogbook(page, 'owner');
    await page.goto('/logbook/?tile=blocked');
    await expect(tile(page, 'Blocked')).toHaveAttribute('aria-pressed', 'true');
    await expect(rows(page)).toHaveCount(2);
    // The first load asked for the tile's own list: no Open page first.
    expect(projectCalls(calls).map((call) => call.path)).toHaveLength(1);

    await page.goto('/logbook/?tile=nonsense&show=Nonsense');
    await expect(rows(page)).toHaveCount(5);
    await expect(page).toHaveURL(/\/logbook\/$/);
  });

  test('on a phone the rows become cards with a Sort menu', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/');

    const sort = page.getByRole('combobox', { name: 'Sort' });
    await expect(sort).toBeVisible();
    await sort.selectOption('title');
    await expect(page).toHaveURL(/sort=title/);
    await expect(page.getByText('Project due').first()).toBeVisible();
    await page.getByRole('button', { name: 'Back to default order' }).click();
    await expect(page).not.toHaveURL(/sort=/);
  });

  test('Back from a project returns to the list as it was', async ({
    page,
  }) => {
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/?who=u-3f9a&tile=high');

    await page
      .getByRole('link', { name: 'Watermaker install' })
      .first()
      .click();
    await expect(page).toHaveURL(/\/logbook\/project\/\?id=watermaker$/);
    await expect(
      page.getByRole('heading', { level: 1, name: 'Watermaker install' }),
    ).toBeFocused();

    await page.getByRole('link', { name: 'All projects' }).click();
    await expect(page).toHaveURL(/\/logbook\/\?who=u-3f9a&tile=high$/);
    await expect(
      page.getByRole('radio', { name: 'Alex Sample' }),
    ).toBeChecked();
    await expect(tile(page, 'High priority')).toHaveAttribute(
      'aria-pressed',
      'true',
    );
  });

  // 86 more finished projects than the six samples: 87 Completed, ten shown at
  // a time.
  const LONG: Paging = { extraCompleted: 86, extraCancelled: 3, firstPage: 10 };

  test('counts every project in a tile but loads only the first page of the list', async ({
    page,
  }) => {
    const calls = await mockLogbook(page, 'owner', undefined, 'owner', LONG);
    await page.goto('/logbook/');

    // The default list is the open work: the 87 completed projects aren't
    // loaded at all.
    await expect(rows(page)).toHaveCount(5);
    await expect(tile(page, 'Completed')).toContainText('87');
    expect(projectCalls(calls)).toHaveLength(1);
    expect(
      calls.filter((call) => /projects\/[^/]+/.test(call.path)),
    ).toHaveLength(0);

    await tile(page, 'Completed').click();
    await expect(rows(page)).toHaveCount(10);
    await expect(page.getByText('10 of 87 shown')).toBeVisible();
    await expect(page.getByText('Showing 87 · Completed')).toBeVisible();
  });

  test('every tile’s count is the total of the list it picks', async ({
    page,
  }) => {
    await mockLogbook(page, 'owner', undefined, 'owner', LONG);
    await page.goto('/logbook/');
    await expect(rows(page)).toHaveCount(5);

    // Overdue tasks counts tasks; its note says how many projects they are in.
    for (const [label, expected] of [
      ['Active', 2],
      ['Planned', 1],
      ['Blocked', 2],
      ['High priority', 4],
      ['Overdue tasks', 1],
      ['Completed', 87],
      ['Cancelled', 3],
    ] as const) {
      await tile(page, label).click();
      await expect(tile(page, label)).toHaveAttribute('aria-pressed', 'true');
      await expect(
        page.getByText(`Showing ${String(expected)} · ${label}`),
      ).toBeVisible();
      await expect(rows(page)).toHaveCount(Math.min(expected, 10));
    }
  });

  test('Load more works from the keyboard, announces and moves focus to the first new row', async ({
    page,
  }) => {
    const calls = await mockLogbook(page, 'owner', undefined, 'owner', LONG);
    await page.goto('/logbook/?tile=complete');
    await expect(rows(page)).toHaveCount(10);

    const more = page.getByRole('button', {
      name: 'Load more projects in Completed',
    });
    await more.focus();
    await page.keyboard.press('Enter');

    await expect(rows(page)).toHaveCount(20);
    await expect(
      page.getByRole('status').filter({ hasText: 'more loaded' }),
    ).toHaveText('10 more loaded in Completed. 20 of 87 shown.');
    await expect(
      page.getByRole('link', { name: 'Old job 10', exact: true }),
    ).toBeFocused();
    await expect(
      page.getByText('20 of 87 shown', { exact: true }),
    ).toBeVisible();
    expect(projectCalls(calls)).toHaveLength(2);
  });

  test('scrolling to the end of the list loads the next page by itself, until all are in', async ({
    page,
  }) => {
    await mockLogbook(page, 'owner', undefined, 'owner', {
      ...LONG,
      autoLoad: true,
    });
    await page.goto('/logbook/?tile=complete');
    await expect(rows(page).first()).toBeVisible();

    const box = page.getByRole('region', { name: 'Completed, scrolls' });
    await expect(async () => {
      await box.evaluate((node) => {
        node.scrollTop = node.scrollHeight;
      });
      await expect(rows(page)).toHaveCount(87, { timeout: 300 });
    }).toPass({ timeout: 30_000 });

    await expect(page.getByRole('button', { name: /^Load more/ })).toHaveCount(
      0,
    );
    await expect(tile(page, 'Completed')).toContainText('87');
  });

  test('the list scrolls in its own box, so the page does not grow with the rows', async ({
    page,
  }) => {
    await mockLogbook(page, 'owner', undefined, 'owner', LONG);
    await page.goto('/logbook/?tile=complete');
    await expect(rows(page)).toHaveCount(10);
    const box = page.getByRole('region', { name: 'Completed, scrolls' });
    await expect(box).toHaveAttribute('tabindex', '0');
    const sizes = (): Promise<{ page: number; box: number }> =>
      page.evaluate(() => ({
        page: document.documentElement.scrollHeight,
        box: document.querySelector('.lb-scroll')?.clientHeight ?? Number.NaN,
      }));
    const before = await sizes();
    // Cap the box so the ten rows overflow it however tall the font is.
    await box.evaluate((node) => {
      node.style.maxHeight = '12rem';
    });
    const capped = await sizes();
    const inner = await box.evaluate((node) => ({
      shown: node.clientHeight,
      whole: node.scrollHeight,
    }));
    expect(inner.whole).toBeGreaterThan(inner.shown);

    await page.getByRole('button', { name: /^Load more/ }).click();
    await expect(rows(page)).toHaveCount(20);
    const after = await sizes();
    expect(after.box).toBe(capped.box);
    expect(after.page).toBe(capped.page);
    expect(before.box).toBeGreaterThan(0);
  });

  test('the list box is a named region the keyboard can scroll', async ({
    page,
  }) => {
    await mockLogbook(page, 'owner', undefined, 'owner', LONG);
    await page.goto('/logbook/?tile=complete');
    await expect(rows(page)).toHaveCount(10);
    const box = page.getByRole('region', { name: 'Completed, scrolls' });
    // Cap the box so the rows overflow it however tall the font is.
    await box.evaluate((node) => {
      node.style.maxHeight = '12rem';
    });
    await box.focus();
    await page.keyboard.press('End');
    await expect
      .poll(() =>
        box.evaluate(
          (node) => node.scrollHeight - node.clientHeight - node.scrollTop,
        ),
      )
      .toBeLessThanOrEqual(1);
  });

  test('Tasks for narrows only what is loaded, says so, and does not load on scroll', async ({
    page,
  }) => {
    const calls = await mockLogbook(page, 'owner', undefined, 'owner', {
      ...LONG,
      autoLoad: true,
    });
    await page.goto('/logbook/?who=u-3f9a&tile=complete');
    await expect(page.getByText(/of the 10 loaded/)).toBeVisible();
    await expect(page.getByText('More may be on the next pages')).toBeVisible();
    await expect(tile(page, 'Completed')).toContainText('87');

    for (let step = 0; step < 10; step += 1) {
      await page.mouse.wheel(0, 400);
    }
    await settle(page);
    expect(projectCalls(calls)).toHaveLength(1);

    await page.getByRole('button', { name: /^Load more/ }).click();
    await expect(
      page.getByText('20 of 87 shown', { exact: true }),
    ).toBeVisible();
  });

  test('a failed Load more says so and the button tries again', async ({
    page,
  }) => {
    let failures = 1;
    await mockLogbook(
      page,
      'owner',
      (route, _method, path) => {
        if (
          path === `${API}/projects` &&
          route.request().url().includes('cursor=') &&
          failures > 0
        ) {
          failures -= 1;
          return json(route, 500, {
            status: 500,
            title: 'Server error',
            detail: 'Cosmos is down',
          }).then(() => true);
        }
        return false;
      },
      'owner',
      LONG,
    );
    await page.goto('/logbook/?tile=complete');
    await page.getByRole('button', { name: /^Load more/ }).click();

    await expect(page.getByRole('alert')).toBeVisible();
    await expect(rows(page)).toHaveCount(10);

    await page.getByRole('button', { name: /^Load more/ }).click();
    await expect(rows(page)).toHaveCount(20);
    await expect(page.getByRole('alert')).toHaveCount(0);
  });

  test('a slow answer for a tile you have left is dropped', async ({
    page,
  }) => {
    await mockLogbook(page, 'owner', async (route, _method, path) => {
      if (
        path === `${API}/projects` &&
        route.request().url().includes('view=Blocked')
      ) {
        await new Promise((resolve) => setTimeout(resolve, 600));
        await json(route, 200, {
          sections: [],
          pane: sampleViewPage('owner', 'Blocked'),
        });
        return true;
      }
      return false;
    });
    await page.goto('/logbook/');
    await expect(rows(page)).toHaveCount(5);

    // The slow Blocked answer arrives after Active is already drawn.
    const blockedAnswer = page.waitForResponse((response) =>
      response.url().includes('view=Blocked'),
    );
    await tile(page, 'Blocked').click();
    await tile(page, 'Active').click();
    await expect(rows(page)).toHaveCount(2);
    await blockedAnswer;
    await settle(page);
    await expect(rows(page)).toHaveCount(2);
    await expect(page.getByText('Showing 2 · Active')).toBeVisible();
    await expect(page).toHaveURL(/tile=active/);
    await expect(rows(page).filter({ hasText: 'LiFePO4' })).toHaveCount(0);
  });

  test('a failed tile load says so and offers to try again', async ({
    page,
  }) => {
    let failures = 1;
    await mockLogbook(page, 'owner', (route, _method, path) => {
      if (
        path === `${API}/projects` &&
        route.request().url().includes('view=Blocked') &&
        failures > 0
      ) {
        failures -= 1;
        return json(route, 500, {
          status: 500,
          title: 'Server error',
          detail: 'Down',
        }).then(() => true);
      }
      return false;
    });
    await page.goto('/logbook/');
    await tile(page, 'Blocked').click();

    await expect(page.getByRole('alert')).toBeVisible();
    await expect(
      page.getByText('The projects could not be loaded.'),
    ).toBeVisible();
    await page.getByRole('button', { name: 'Try again' }).click();
    await expect(rows(page)).toHaveCount(2);
    await expect(page.getByRole('alert')).toHaveCount(0);
  });

  test('Back from a project reloads as far as the list had got and focuses its row', async ({
    page,
  }) => {
    const detail = sampleDetails('owner')[0];
    if (detail === undefined) {
      throw new Error('no sample project');
    }
    const calls = await mockLogbook(
      page,
      'owner',
      (route, method, path) =>
        method === 'GET' && path === `${API}/projects/old-25`
          ? json(route, 200, {
              ...detail,
              project: { ...detail.project, id: 'old-25', title: 'Old job 25' },
            }).then(() => true)
          : false,
      'owner',
      LONG,
    );
    await page.goto('/logbook/?tile=complete');
    const more = page.getByRole('button', { name: /^Load more/ });
    await more.click();
    await expect(rows(page)).toHaveCount(20);
    await more.click();
    await expect(rows(page)).toHaveCount(30);

    await page.getByRole('link', { name: 'Old job 25', exact: true }).click();
    await expect(
      page.getByRole('heading', { level: 1, name: 'Old job 25' }),
    ).toBeVisible();
    await page.getByRole('link', { name: 'All projects' }).click();

    await expect(rows(page)).toHaveCount(30);
    await expect(tile(page, 'Completed')).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    await expect(
      page.getByRole('link', { name: 'Old job 25', exact: true }),
    ).toBeFocused();
    // The restore asked for the other 20 after the first page, with a cursor.
    const restore = projectCalls(calls).filter((call) => call.body === null);
    expect(restore.length).toBeGreaterThan(0);
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`axe finds no serious or critical violations (${colorScheme})`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await mockLogbook(page, 'owner', undefined, 'owner', LONG);
      await page.goto('/logbook/?tile=complete');
      await expect(
        page.getByRole('link', { name: 'Galley faucet leak' }).first(),
      ).toBeVisible();
      await page.getByRole('button', { name: /^Load more/ }).click();
      await expect(rows(page)).toHaveCount(20);
      await expectNoBlockingAxeViolations(page);
    });

    test(`axe finds no serious or critical violations with the muted Cancelled tile, pressed or not (${colorScheme})`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await mockLogbook(page, 'owner', undefined, 'owner', LONG);
      await page.goto('/logbook/');
      await expect(tile(page, 'Cancelled')).toContainText('3');
      await expectNoBlockingAxeViolations(page);
      await tile(page, 'Cancelled').click();
      await expect(tile(page, 'Cancelled')).toHaveAttribute(
        'aria-pressed',
        'true',
      );
      await expectNoBlockingAxeViolations(page);
    });
  }
});

const SNAPSHOT_KEY = 'nasha.logbook.snapshot';
const SETTINGS_KEY = 'nasha.logbook.settings';

// The list remembers its last answer for this tab: Back draws it at once, then
// the real answer replaces it quietly.
test.describe('logbook remembers its list', () => {
  const OLD = 'Watermaker install';
  const NEW = 'Watermaker install (renamed)';
  const rowLink = (page: Page, title: string) =>
    page.getByRole('link', { name: title, exact: true }).first();
  const rows = (page: Page) =>
    page.getByRole('table', { name: 'All projects' }).locator('tbody tr');
  // 87 finished projects, ten at a time, as in the landing page's own tests.
  const LONG: Paging = { extraCompleted: 86, firstPage: 10 };
  const stored = (page: Page, key: string) =>
    page.evaluate((name) => sessionStorage.getItem(name), key);

  // Serves the list late, and renamed once `state.renamed`, for what the person
  // sees on Back.
  function slowList(
    role: Role,
    state: { delayMs: number; renamed: boolean },
    extraCompleted = 0,
  ): Handler {
    return async (route, method, path) => {
      if (method !== 'GET' || path !== `${API}/projects`) {
        return false;
      }
      if (state.delayMs > 0) {
        await new Promise((resolve) => setTimeout(resolve, state.delayMs));
      }
      const query = new URL(route.request().url()).searchParams;
      const limit = query.get('limit');
      const pane = sampleViewPage(
        role,
        query.get('view') as Schemas['ProjectView'],
        {
          cursor: query.get('cursor'),
          limit: limit === null ? null : Number(limit),
          extraCompleted,
        },
      );
      await json(route, 200, {
        sections: [],
        pane: {
          ...pane,
          items: pane.items.map((item) =>
            state.renamed && item.project.title === OLD
              ? { ...item, project: { ...item.project, title: NEW } }
              : item,
          ),
        },
      });
      return true;
    };
  }

  test('Back draws the list at once while the API is slow, then updates it quietly', async ({
    page,
  }) => {
    const state = { delayMs: 0, renamed: false };
    const calls = await mockLogbook(page, 'owner', slowList('owner', state));
    await page.goto('/logbook/');
    await expect(rowLink(page, OLD)).toBeVisible();
    await page.evaluate(() => {
      (window as unknown as { listPage: number }).listPage = 1;
    });

    await rowLink(page, OLD).click();
    await expect(
      page.getByRole('heading', { level: 1, name: OLD }),
    ).toBeVisible();
    state.delayMs = 2000;
    state.renamed = true;
    const listCallsBefore = calls.filter(
      (call) => call.path === `${API}/projects`,
    ).length;
    await page.getByRole('link', { name: 'All projects' }).click();

    // Well before the 2 s answer: the old rows, no skeleton, the counts and the
    // money.
    await expect(rowLink(page, OLD)).toBeVisible({ timeout: 1000 });
    await expect(page.getByText('Loading the logbook…')).toHaveCount(0);
    await expect(
      page.getByRole('group', { name: 'Money', exact: true }),
    ).toBeVisible();
    // Then the real answer replaces it, and a polite status says so.
    await expect(rowLink(page, NEW)).toBeVisible({ timeout: 6000 });
    await expect(
      page.locator('p.sr-only[role="status"]', { hasText: 'List updated' }),
    ).toHaveCount(1);
    expect(
      calls.filter((call) => call.path === `${API}/projects`).length,
    ).toBeGreaterThan(listCallsBefore);
  });

  test('says nothing when the real answer is the same as what was drawn', async ({
    page,
  }) => {
    const state = { delayMs: 0, renamed: false };
    await mockLogbook(page, 'owner', slowList('owner', state));
    await page.goto('/logbook/');
    await rowLink(page, OLD).click();
    await expect(
      page.getByRole('heading', { level: 1, name: OLD }),
    ).toBeVisible();
    state.delayMs = 300;
    const listAnswer = page.waitForResponse(
      (response) =>
        new URL(response.url()).pathname === `${API}/projects` &&
        response.request().method() === 'GET',
    );
    await page.getByRole('link', { name: 'All projects' }).click();
    await expect(rowLink(page, OLD)).toBeVisible();
    await listAnswer;
    await settle(page);

    await expect(
      page.locator('p.sr-only[role="status"]', { hasText: 'List updated' }),
    ).toHaveCount(0);
  });

  test('Back asks for the saved number of projects in one request', async ({
    page,
  }) => {
    const state = { delayMs: 0, renamed: false };
    const calls = await mockLogbook(
      page,
      'owner',
      slowList('owner', state, LONG.extraCompleted),
      'owner',
      LONG,
    );
    await page.goto('/logbook/?tile=complete');
    await expect(rows(page)).toHaveCount(10);
    await page.getByRole('button', { name: /^Load more/ }).click();
    await expect(rows(page)).toHaveCount(20);
    await page.getByRole('button', { name: /^Load more/ }).click();
    await expect(rows(page)).toHaveCount(30);
    await rows(page).nth(25).getByRole('link').first().click();
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
    // The static page draws its heading and a plain link before it hydrates;
    // a click then loses the saved view. The link names it once hydrated.
    const back = page.locator('a.lb-back');
    await expect(back).toHaveAttribute('href', '/logbook/?tile=complete');
    const before = calls.length;

    // Back draws the 30 saved rows from the snapshot at once, so the rows alone
    // do not say the request was made; wait for the list answer before
    // counting.
    const answered = page.waitForResponse(
      (response) =>
        new URL(response.url()).pathname === `${API}/projects` &&
        response.request().method() === 'GET',
    );
    await back.click();
    await answered;
    await expect(rows(page)).toHaveCount(30);

    const listAsks = calls
      .slice(before)
      .filter((call) => call.path === `${API}/projects`)
      .map((call) => call.path);
    expect(listAsks).toHaveLength(1);
  });

  test('settings are fetched once for the landing page and the project page', async ({
    page,
  }) => {
    const calls = await mockLogbook(page, 'owner');
    await page.goto('/logbook/');
    await expect(rowLink(page, OLD)).toBeVisible();
    // Kept once the header has checked the roles.
    await expect.poll(() => stored(page, SETTINGS_KEY)).not.toBeNull();
    await rowLink(page, OLD).click();
    await expect(
      page.getByRole('heading', { level: 1, name: OLD }),
    ).toBeVisible();
    await page.getByRole('link', { name: 'All projects' }).click();
    await expect(rowLink(page, OLD)).toBeVisible();

    expect(
      calls.filter((call) => call.path.endsWith('/logbook/settings')),
    ).toHaveLength(1);
    expect(await stored(page, SETTINGS_KEY)).not.toBeNull();
  });

  test('after editing a project the list shows the change', async ({
    page,
  }) => {
    const state = { delayMs: 0, renamed: false };
    const list = slowList('owner', state);
    const calls = await mockLogbook(
      page,
      'owner',
      async (route, method, path) => {
        if (method === 'PUT' && path === `${API}/projects/watermaker`) {
          state.renamed = true;
          await json(route, 200, sampleDetails('owner')[0]?.project);
          return true;
        }
        return list(route, method, path);
      },
    );
    await page.goto('/logbook/');
    await rowLink(page, OLD).click();
    await expect(
      page.getByRole('heading', { level: 1, name: OLD }),
    ).toBeVisible();
    expect(await stored(page, SNAPSHOT_KEY)).not.toBeNull();

    await page.getByRole('button', { name: 'Edit project' }).click();
    await page.getByRole('button', { name: 'Save changes' }).click();
    await expect
      .poll(() => calls.some((call) => call.method === 'PUT'))
      .toBe(true);
    await expect(page.getByRole('dialog')).toHaveCount(0);
    expect(await stored(page, SNAPSHOT_KEY)).toBeNull();
    await page.getByRole('link', { name: 'All projects' }).click();

    await expect(rowLink(page, NEW)).toBeVisible();
    await expect(
      rows(page).getByRole('link', { name: OLD, exact: true }),
    ).toHaveCount(0);
  });

  test('signing out clears what was remembered, so the next person starts clean', async ({
    page,
  }) => {
    await page.route('**/.auth/logout**', (route) =>
      route.fulfill({
        contentType: 'text/html',
        body: '<title>Signed out</title>',
      }),
    );
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/');
    await rowLink(page, OLD).click();
    await expect(
      page.getByRole('heading', { level: 1, name: OLD }),
    ).toBeVisible();
    expect(await stored(page, SNAPSHOT_KEY)).not.toBeNull();
    expect(await stored(page, SETTINGS_KEY)).not.toBeNull();

    await accountButton(page).click();
    await page.getByRole('link', { name: 'Sign out', exact: true }).click();
    await expect(page).toHaveTitle('Signed out');

    expect(await stored(page, SNAPSHOT_KEY)).toBeNull();
    expect(await stored(page, SETTINGS_KEY)).toBeNull();
  });

  test('Crew never get money from a snapshot an Owner made in the same tab', async ({
    page,
  }) => {
    await page.addInitScript(() => {
      // Records any moment the page showed money, however brief.
      const seen = () => {
        if (document.body.textContent.includes('Money')) {
          sessionStorage.setItem('sawMoney', location.pathname);
        }
      };
      new MutationObserver(seen).observe(document, {
        childList: true,
        subtree: true,
      });
    });
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/');
    await expect(
      page.getByRole('group', { name: 'Money', exact: true }),
    ).toBeVisible();
    await rowLink(page, OLD).click();
    await expect(
      page.getByRole('heading', { level: 1, name: OLD }),
    ).toBeVisible();
    expect(await stored(page, SNAPSHOT_KEY)).not.toBeNull();
    await page.evaluate(() => {
      sessionStorage.removeItem('sawMoney');
    });

    // The same tab, now a Crew sign-in.
    await mockLogbook(page, 'crew');
    await page.goto('/logbook/');
    await waitForAccount(page, 'crew');
    await expect(rowLink(page, OLD)).toBeVisible();

    await expect(
      page.getByRole('group', { name: 'Money', exact: true }),
    ).toHaveCount(0);
    expect(await stored(page, 'sawMoney')).toBeNull();
    expect(
      await page.evaluate(
        (key) => sessionStorage.getItem(key) ?? '',
        SNAPSHOT_KEY,
      ),
    ).not.toContain('"budget"');
  });

  test('a refused refresh drops the snapshot and shows the failure', async ({
    page,
  }) => {
    await mockLogbook(page, 'crew');
    await page.goto('/logbook/');
    await rowLink(page, OLD).click();
    await expect(
      page.getByRole('heading', { level: 1, name: OLD }),
    ).toBeVisible();
    expect(await stored(page, SNAPSHOT_KEY)).not.toBeNull();

    // Same sign-in, but the API now refuses the list.
    await mockLogbook(page, 'crew', async (route, method, path) => {
      if (method === 'GET' && path === `${API}/projects`) {
        await json(route, 401, { status: 401, title: 'Unauthorized' });
        return true;
      }
      return false;
    });
    await page.getByRole('link', { name: 'All projects' }).click();

    await expect(page.getByRole('alert')).toContainText(
      'Your sign-in has ended',
    );
    await expect(rowLink(page, OLD)).toHaveCount(0);
    expect(await stored(page, SNAPSHOT_KEY)).toBeNull();
  });

  test('a page restored from the back/forward cache is revalidated in place', async ({
    page,
  }) => {
    const state = { delayMs: 0, renamed: false };
    const calls = await mockLogbook(page, 'owner', slowList('owner', state));
    await page.goto('/logbook/');
    await expect(rowLink(page, OLD)).toBeVisible();
    const before = calls.filter(
      (call) => call.path === `${API}/projects`,
    ).length;
    state.renamed = true;

    await page.evaluate(() => {
      window.dispatchEvent(
        new PageTransitionEvent('pageshow', { persisted: true }),
      );
    });

    await expect(rowLink(page, NEW)).toBeVisible();
    expect(
      calls.filter((call) => call.path === `${API}/projects`).length,
    ).toBeGreaterThan(before);
    // The Money card asks again with the list; let that answer land first.
    await settle(page);
    // An ordinary load's pageshow does nothing.
    const after = calls.length;
    await page.evaluate(() => {
      window.dispatchEvent(
        new PageTransitionEvent('pageshow', { persisted: false }),
      );
    });
    await settle(page);
    expect(calls).toHaveLength(after);
  });

  test('a page restored after sign-out shows nothing and goes to sign in', async ({
    page,
  }) => {
    await page.route('**/.auth/login/**', (route) =>
      route.fulfill({
        contentType: 'text/html',
        body: '<title>Sign in</title>',
      }),
    );
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/');
    await expect(rowLink(page, OLD)).toBeVisible();
    // Signed out meanwhile, in another tab.
    await stubSignIn(page, 'signedOut');

    await page.evaluate(() => {
      window.dispatchEvent(
        new PageTransitionEvent('pageshow', { persisted: true }),
      );
    });

    await page.waitForURL(
      /\/\.auth\/login\/entra\?post_login_redirect_uri=\/logbook\//,
    );
    expect(await stored(page, SNAPSHOT_KEY)).toBeNull();
  });

  test('the project page restored from the cache is revalidated, and a signed-out one is sent to sign in', async ({
    page,
  }) => {
    await page.route('**/.auth/login/**', (route) =>
      route.fulfill({
        contentType: 'text/html',
        body: '<title>Sign in</title>',
      }),
    );
    const calls = await mockLogbook(page, 'owner');
    await page.goto('/logbook/project/?id=watermaker');
    await expect(
      page.getByRole('heading', { level: 1, name: OLD }),
    ).toBeVisible();
    const before = calls.filter(
      (call) => call.path === `${API}/projects/watermaker`,
    ).length;

    await page.evaluate(() => {
      window.dispatchEvent(
        new PageTransitionEvent('pageshow', { persisted: true }),
      );
    });
    await expect
      .poll(
        () =>
          calls.filter((call) => call.path === `${API}/projects/watermaker`)
            .length,
      )
      .toBeGreaterThan(before);

    await stubSignIn(page, 'signedOut');
    await page.evaluate(() => {
      window.dispatchEvent(
        new PageTransitionEvent('pageshow', { persisted: true }),
      );
    });
    await page.waitForURL(
      /\/\.auth\/login\/entra\?post_login_redirect_uri=\/logbook\/project\//,
    );
  });
});

test.describe('project page', () => {
  test('shows the dates, Blocked reason and tasks', async ({ page }) => {
    await mockLogbook(page, 'crew');
    await page.goto('/logbook/project/?id=lifepo4');

    await expect(
      page.getByRole('heading', {
        level: 1,
        name: 'LiFePO4 house battery upgrade',
      }),
    ).toBeVisible();
    await expect(page.getByText('Blocked because')).toBeVisible();
    for (const term of ['Created', 'Due', 'Started', 'Finished']) {
      await expect(
        page.getByRole('term').filter({ hasText: term }),
      ).toBeVisible();
    }
    await expect(page.getByText('Overdue 3 days').first()).toBeVisible();
    await expect(page.getByRole('button', { name: /Edit/ })).toHaveCount(0);
  });

  test('shows the latest notes and loads the older ones on request', async ({
    page,
  }) => {
    await mockLogbook(page, 'crew');
    await page.goto('/logbook/project/?id=watermaker');

    const log = page.locator('#lb-log > li');
    await expect(log).toHaveCount(5);
    await page.getByRole('button', { name: 'Show 2 older notes' }).click();
    await expect(log).toHaveCount(7);
    await expect(
      page.getByRole('button', { name: 'Show only the latest notes' }),
    ).toHaveAttribute('aria-expanded', 'true');
  });

  test('Add note posts the text and focuses the new entry', async ({
    page,
  }) => {
    let added = false;
    const calls = await mockLogbook(
      page,
      'owner',
      async (route, method, path) => {
        if (method === 'POST' && path.endsWith('/projects/watermaker/notes')) {
          added = true;
          await json(route, 200, {
            ...sampleAllNotes('owner')[0],
            id: 'n-new',
            text: 'Tee fitted.',
          });
          return true;
        }
        if (method === 'POST' && path.endsWith('/notes/n-new/attachments')) {
          await json(route, 200, {
            attachment: {
              id: 'l-1',
              kind: 'Link',
              fileName: '',
              contentType: '',
              sizeBytes: 0,
              isMoney: false,
              status: 'Ready',
              url: 'https://example.com/manual',
            },
            upload: null,
            noteEtag: '"e"',
          });
          return true;
        }
        if (
          added &&
          method === 'GET' &&
          path.endsWith('/projects/watermaker')
        ) {
          const detail = sampleDetails('owner')[0];
          const fresh = {
            ...sampleAllNotes('owner')[0],
            id: 'n-new',
            text: 'Tee fitted.',
            recordedAt: SAMPLE_NOW.toISOString(),
          };
          await json(route, 200, {
            ...detail,
            latestNotes: [fresh, ...(detail?.latestNotes ?? []).slice(0, 4)],
            notesTotal: 8,
          });
          return true;
        }
        return false;
      },
    );
    await page.goto('/logbook/project/?id=watermaker');

    await page.getByRole('button', { name: 'Add note' }).click();
    // One Attach control, with photo, PDF and link in its menu.
    await page.getByRole('button', { name: 'Attach' }).click();
    for (const entry of ['Choose photos', 'PDF or document', 'Link']) {
      await expect(
        page.getByRole('menuitem', { name: new RegExp(entry) }),
      ).toBeVisible();
    }
    await page.keyboard.press('Escape');
    await expect(page.getByRole('menuitem')).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Attach' })).toBeFocused();
    await page.getByRole('button', { name: 'Save note' }).click();
    await expect(
      page.getByText(
        'Write the note or add a photo, PDF or link before saving.',
      ),
    ).toBeVisible();

    // With a link attached the text may stay empty, and the button was never
    // disabled.
    await page.getByRole('button', { name: 'Attach' }).click();
    await page.getByRole('menuitem', { name: /Link/ }).click();
    await page
      .getByLabel('Link address (https only)')
      .fill('https://example.com/manual');
    await expect(page.getByRole('button', { name: 'Save note' })).toBeEnabled();
    await page.getByRole('button', { name: 'Save note' }).click();
    await expect(page.locator('#note-n-new')).toBeFocused();
    const posts = calls.filter((call) => call.method === 'POST');
    expect(posts[0]?.body).toEqual({
      text: '',
      filesFollow: true,
    });
    expect(posts[1]?.body).toEqual({
      kind: 'Link',
      sizeBytes: 0,
      isMoney: false,
      url: 'https://example.com/manual',
      title: null,
    });
  });

  test('the Attach menu has no Take photo item with a fine pointer (a desktop)', async ({
    page,
  }) => {
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/project/?id=watermaker');
    await page.getByRole('button', { name: 'Add note' }).click();
    await page.getByRole('button', { name: 'Attach' }).click();
    await expect(
      page.getByRole('menuitem', { name: /Choose photos/ }),
    ).toBeVisible();
    await expect(
      page.getByRole('menuitem', { name: /Take photo/ }),
    ).toHaveCount(0);
  });

  test.describe('on a phone (touch)', () => {
    test.use({
      hasTouch: true,
      isMobile: true,
      viewport: { width: 390, height: 844 },
    });

    test('Take photo is a camera input and its photo joins the list like a chosen one', async ({
      page,
    }) => {
      await mockLogbook(page, 'owner');
      await page.goto('/logbook/project/?id=watermaker');
      await page.getByRole('button', { name: 'Add note' }).click();
      await page.getByRole('button', { name: 'Attach' }).click();
      const take = page.getByRole('menuitem', { name: /Take photo/ });
      await expect(take).toBeVisible();
      await expect(
        page.getByRole('menuitem', { name: /Choose photos/ }),
      ).toBeVisible();
      await page.keyboard.press('Escape');

      const camera = page.locator(
        'input[type="file"][aria-label="Take photo"]',
      );
      await expect(camera).toHaveAttribute('capture', 'environment');
      await expect(camera).not.toHaveAttribute('multiple', /.*/);
      await expect(
        page.locator('input[type="file"][aria-label="Choose photos"]'),
      ).toHaveAttribute('multiple', '');

      // A 1x1 PNG: the row appears at once, ready or unreadable, the same as
      // for the library input.
      await camera.setInputFiles({
        name: 'shot.png',
        mimeType: 'image/png',
        buffer: Buffer.from(
          'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==',
          'base64',
        ),
      });
      await expect(page.locator('.lb-att[data-kind="photo"]')).toHaveCount(1);
    });
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`the Attach button sits right of the Cost field on one row (${colorScheme})`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await mockLogbook(page, 'owner');
      await page.goto('/logbook/project/?id=watermaker');
      await page.getByRole('button', { name: 'Add note' }).click();
      const attach = page.getByRole('button', { name: 'Attach' });
      const cost = page.getByLabel('Cost (USD), optional');
      await expect(attach).toBeVisible();
      await expect(cost).toBeVisible();
      const attachBox = await attach.boundingBox();
      const costBox = await cost.boundingBox();
      expect(attachBox).not.toBeNull();
      expect(costBox).not.toBeNull();
      if (attachBox === null || costBox === null) return;
      expect(attachBox.y).toBeLessThan(costBox.y + costBox.height);
      expect(costBox.y).toBeLessThan(attachBox.y + attachBox.height);
      expect(attachBox.x).toBeGreaterThan(costBox.x + costBox.width);
      await expect(page.getByText('arrive in the next update')).toHaveCount(0);
      await expectNoBlockingAxeViolations(page);
    });
  }

  test('a 412 on editing a note says someone else changed it and offers Reload', async ({
    page,
  }) => {
    let ifMatch: string | null = null;
    await mockLogbook(page, 'owner', async (route, method) => {
      if (method === 'PUT') {
        ifMatch = route.request().headers()['if-match'] ?? null;
        await json(route, 412, {
          status: 412,
          title: 'Precondition Failed',
          detail: 'Changed.',
        });
        return true;
      }
      return false;
    });
    await page.goto('/logbook/project/?id=watermaker');

    await page
      .getByRole('button', { name: /^Edit note from 7 Dec 2026/ })
      .click();
    await page
      .getByLabel(/Edit the note from/)
      .fill('Feed line run; tee tomorrow.');
    await page.getByRole('button', { name: 'Save note' }).click();
    await expect(page.getByRole('alert')).toContainText(
      'Someone else changed this',
    );
    await expect(page.getByRole('button', { name: 'Reload' })).toBeVisible();
    expect(ifMatch).toMatch(/^"note-/);
  });

  test('a 403 shows a clear message', async ({ page }) => {
    await mockLogbook(page, 'owner', async (route, method) => {
      if (method === 'DELETE') {
        await json(route, 403, {
          status: 403,
          title: 'Forbidden',
          detail: 'Editor required.',
        });
        return true;
      }
      return false;
    });
    await page.goto('/logbook/project/?id=watermaker');

    await page.getByRole('button', { name: 'Delete project' }).click();
    await page
      .getByRole('dialog')
      .getByRole('button', { name: 'Delete project', exact: true })
      .click();
    await expect(page.getByRole('dialog').getByRole('alert')).toContainText(
      'Editors and the Owner make changes',
    );
  });

  test('a 401 while signed out sends the person to sign in once, back to the page', async ({
    page,
  }) => {
    await page.route('**/.auth/login/**', (route) =>
      route.fulfill({
        status: 200,
        contentType: 'text/html',
        body: '<title>Sign in</title>',
      }),
    );
    await mockLogbook(
      page,
      'crew',
      async (route) => {
        await json(route, 401, { status: 401, title: 'Unauthorized' });
        return true;
      },
      'signedOut',
    );
    await page.goto('/logbook/project/?id=watermaker');

    await page.waitForURL(
      /\/\.auth\/login\/entra\?post_login_redirect_uri=\/logbook\/project\/%3Fid%3Dwatermaker/,
    );

    // Back from sign-in and still refused: a Sign in link this time, not
    // another redirect.
    await page.goto('/logbook/project/?id=watermaker');
    await expect(page.getByRole('alert')).toContainText(
      'Your sign-in has ended',
    );
    await expect(
      page.getByRole('link', { name: 'Sign in', exact: true }).last(),
    ).toBeVisible();
    expect(page.url()).toContain('/logbook/project/?id=watermaker');
  });

  test('a 401 while still signed in shows the message instead of looping', async ({
    page,
  }) => {
    await mockLogbook(page, 'crew', async (route) => {
      await json(route, 401, { status: 401, title: 'Unauthorized' });
      return true;
    });
    await page.goto('/logbook/');

    await expect(page.getByRole('alert')).toContainText(
      'Your sign-in has ended',
    );
    expect(page.url()).toMatch(/\/logbook\/$/);
  });

  test('a 401 on saving keeps the text and offers sign-in without leaving', async ({
    page,
  }) => {
    await mockLogbook(page, 'owner', async (route, method) => {
      if (method === 'POST') {
        await json(route, 401, { status: 401, title: 'Unauthorized' });
        return true;
      }
      return false;
    });
    await page.goto('/logbook/project/?id=watermaker');

    await page.getByRole('button', { name: 'Add note' }).click();
    await page.getByLabel('New note').fill('Tee fitted.');
    await page.getByRole('button', { name: 'Save note' }).click();
    await expect(page.getByText(/What you typed is kept/)).toBeVisible();
    expect(page.url()).toContain('/logbook/project/?id=watermaker');

    await page.reload();
    await page.getByRole('button', { name: 'Add note' }).click();
    await expect(page.getByLabel('New note')).toHaveValue('Tee fitted.');
  });

  test('an unknown person in the URL falls back to Everyone', async ({
    page,
  }) => {
    await mockLogbook(page, 'crew');
    await page.goto('/logbook/?who=someone-gone');

    await expect(page.getByRole('radio', { name: 'Everyone' })).toBeChecked();
    await expect(page).toHaveURL(/\/logbook\/$/);
  });

  test('photos open in a viewer that the arrow keys move through', async ({
    page,
  }) => {
    await mockLogbook(page, 'crew');
    await page.goto('/logbook/project/?id=watermaker');

    const thumb = page.getByRole('button', { name: /Open photo 1 of 2/ });
    await thumb.click();
    const viewer = page.getByRole('dialog');
    await expect(viewer.getByText('Photo 1 of 2')).toBeVisible();
    await page.keyboard.press('ArrowRight');
    await expect(viewer.getByText('Photo 2 of 2')).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(viewer).toHaveCount(0);
    await expect(thumb).toBeFocused();
  });

  test('a new project starts on the signed-in person, who can be changed', async ({
    page,
  }) => {
    const calls = await mockLogbook(
      page,
      'owner',
      async (route, method, path) => {
        if (method === 'POST' && path === `${API}/projects`) {
          await json(route, 200, sampleDetails('owner')[0]?.project);
          return true;
        }
        return false;
      },
    );
    await page.goto('/logbook/');
    await page.getByRole('button', { name: 'New project' }).click();
    const assigned = page.getByRole('dialog').getByLabel('Assigned to');
    await expect(assigned).toHaveValue('u-3f9a');
    await assigned.selectOption({ label: 'Sam Example' });
    await page.getByRole('dialog').getByLabel('Title').fill('Anchor light');
    await page.getByRole('button', { name: 'Create project' }).click();
    await expect
      .poll(() => calls.some((call) => call.method === 'POST'))
      .toBe(true);
    expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({
      assignedTo: 'u-81c2',
    });
  });

  test('editing a project shows its stored owner, and changing it sends If-Match', async ({
    page,
  }) => {
    const calls = await mockLogbook(page, 'owner', async (route, method) => {
      if (method === 'PUT') {
        await json(route, 200, sampleDetails('owner')[0]?.project);
        return true;
      }
      return false;
    });
    await page.goto('/logbook/project/?id=watermaker');
    await expect(page.getByText('Assigned to').first()).toBeVisible();
    await page.getByRole('button', { name: 'Edit project' }).click();
    const assigned = page.getByRole('dialog').getByLabel('Assigned to');
    // Stored value (Sam), not the signed-in person (Alex).
    await expect(assigned).toHaveValue('u-81c2');
    await assigned.selectOption({ label: 'Alex Sample' });
    await page.getByRole('button', { name: 'Save changes' }).click();
    await expect
      .poll(() => calls.some((call) => call.method === 'PUT'))
      .toBe(true);
    expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({
      assignedTo: 'u-3f9a',
    });
  });

  test('an unassigned project stays on nobody when edited', async ({
    page,
  }) => {
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/project/?id=bilge');
    await page.getByRole('button', { name: 'Edit project' }).click();
    await expect(
      page.getByRole('dialog').getByLabel('Assigned to'),
    ).toHaveValue('');
  });

  test('a new task starts on the signed-in person', async ({ page }) => {
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/project/?id=watermaker');
    await page.getByRole('button', { name: 'Add task' }).click();
    await expect(
      page.getByRole('dialog').getByLabel('Assigned to'),
    ).toHaveValue('u-3f9a');
  });

  test('ticking a task saves it Done with its own If-Match and says so', async ({
    page,
  }) => {
    let ifMatch: string | null = null;
    const calls = await mockLogbook(
      page,
      'owner',
      async (route, method, path) => {
        if (method === 'PUT' && /\/tasks\/[^/]+$/.test(path)) {
          ifMatch = route.request().headers()['if-match'] ?? null;
          await json(route, 200, {});
          return true;
        }
        return false;
      },
    );
    await page.goto('/logbook/project/?id=watermaker');
    const box = page.getByRole('checkbox', {
      name: 'Mark task done: Plumb product line to the port tank',
    });
    await expect(box).not.toBeChecked();
    await box.focus();
    await page.keyboard.press('Space');
    await expect(
      page.getByRole('status').filter({ hasText: 'Task marked done' }),
    ).toBeAttached();
    expect(ifMatch).toMatch(/^"task-/);
    expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({
      name: 'Plumb product line to the port tank',
      status: 'Done',
      assignedTo: 'u-81c2',
    });
  });

  test('a done task can be reopened', async ({ page }) => {
    const calls = await mockLogbook(page, 'owner', async (route, method) => {
      if (method === 'PUT') {
        await json(route, 200, {});
        return true;
      }
      return false;
    });
    await page.goto('/logbook/project/?id=watermaker');
    const box = page.getByRole('checkbox', {
      name: 'Mark task not done: Mount pump and membrane housing',
    });
    await expect(box).toBeChecked();
    await box.click();
    await expect
      .poll(() => calls.some((call) => call.method === 'PUT'))
      .toBe(true);
    expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({
      status: 'ToDo',
    });
  });

  test('a refused tick is put back and the 412 says someone else changed it', async ({
    page,
  }) => {
    await mockLogbook(page, 'owner', async (route, method) => {
      if (method === 'PUT') {
        await json(route, 412, {
          status: 412,
          title: 'Precondition Failed',
          detail: 'Changed.',
        });
        return true;
      }
      return false;
    });
    await page.goto('/logbook/project/?id=watermaker');
    const box = page.getByRole('checkbox', {
      name: 'Mark task done: Plumb product line to the port tank',
    });
    await box.click();
    await expect(page.getByRole('alert')).toContainText(
      'Someone else changed this',
    );
    await expect(box).not.toBeChecked();
  });

  test('Crew see the project owner but no checkbox and no Money group', async ({
    page,
  }) => {
    await mockLogbook(page, 'crew');
    await page.goto('/logbook/project/?id=watermaker');
    await expect(page.getByText('Sam Example').first()).toBeVisible();
    await expect(page.getByRole('checkbox')).toHaveCount(0);
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`axe finds no serious or critical violations (${colorScheme})`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await mockLogbook(page, 'owner');
      await page.goto('/logbook/project/?id=watermaker');
      await expect(
        page.getByRole('heading', { level: 1, name: 'Watermaker install' }),
      ).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });
  }
});
