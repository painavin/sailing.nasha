/*
 * Module Name
 *
 *      logbook-maintenance.spec.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/maintenance.md section 5
 *      docs/architecture/logbook/maintenance.md section 7
 *
 * Abstract
 *
 *      The Maintenance view of the logbook against a mocked /api: the jobs
 *      page, the job form, completing a job, the series link and the empty
 *      state. Every /api call is stubbed here.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page, Route } from '@playwright/test';
import { MONEY_PATH, moneyAnswerFor } from './money-stub';
import { SAMPLE_NOW } from '../unit/components/logbook/data/fixtures';
import {
  jobDashboard,
  jobById,
  jobPane,
  jobSettings,
  METER_ROWS,
  sampleJobs,
} from '../unit/components/logbook/data/job-fixtures';
import type { Schemas } from '@site/api/client';
import {
  expect,
  expectNoBlockingAxeViolations,
  stubSignIn,
  test,
} from './support';

const API = '/api/vessels/nasha';
type Project = Schemas['ProjectResponse'];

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

// A small stateful logbook of jobs: completing one adds its next job.
async function mockJobs(
  page: Page,
  options: { empty?: boolean; noMeters?: boolean; renewal?: boolean } = {},
) {
  await page.clock.setFixedTime(SAMPLE_NOW);
  await page.addInitScript(() => {
    Reflect.deleteProperty(window, 'IntersectionObserver');
  });
  const jobs: Project[] = options.empty ? [] : sampleJobs('owner');
  if (options.renewal === true) {
    // The life raft service is the renewal: it is due soon.
    for (const job of jobs.filter((found) => found.id === 'raft')) {
      Object.assign(job.maintenance ?? {}, { renewal: true });
    }
  }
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
    if (path === MONEY_PATH) {
      return json(route, 200, moneyAnswerFor(url.searchParams));
    }
    if (path === '/api/readings') {
      return json(route, 200, {
        series: options.noMeters === true ? [] : METER_ROWS,
      });
    }
    calls.push({
      method,
      path,
      search: url.search,
      body: request.postDataJSON() as unknown,
    });
    if (/\/readings\/series\/[^/]+\/readings$/.test(path)) {
      return json(route, 200, { ...METER_ROWS[0], value: 4400 });
    }
    if (path === `${API}/logbook/settings`) {
      return json(route, 200, jobSettings('owner'));
    }
    if (path === `${API}/logbook/dashboard`) {
      return json(route, 200, jobDashboard('owner', jobs));
    }
    if (path === `${API}/projects` && method === 'GET') {
      const query = url.searchParams;
      const view = query.get('view') as Schemas['ProjectView'];
      return json(route, 200, {
        sections: [],
        pane: jobPane('owner', view, query.get('series'), jobs),
      });
    }
    if (path === `${API}/projects` && method === 'POST') {
      const body = request.postDataJSON() as Schemas['ProjectRequest'];
      const created = {
        ...jobById('oil'),
        id: 'new-job',
        title: body.title,
        status: body.status,
        etag: '"job-new"',
      };
      jobs.push(created);
      return json(route, 201, created);
    }
    const one = /\/projects\/([^/]+)$/.exec(path);
    const found = jobs.find((job) => job.id === one?.[1]);
    if (path.endsWith('/notes') && method === 'GET') {
      return json(route, 200, { notes: [] });
    }
    if (found !== undefined && method === 'GET') {
      return json(route, 200, {
        project: found,
        tasks: [],
        latestNotes: [],
        notesTotal: 0,
      });
    }
    if (found !== undefined && method === 'PUT') {
      const body = request.postDataJSON() as Schemas['ProjectRequest'];
      found.status = body.status;
      found.etag = `"${found.id}-${body.status}"`;
      if (body.status === 'Complete') {
        jobs.push({
          ...found,
          id: 'oil-next',
          status: 'Planned',
          completedDate: null,
          dueDate: '2027-12-08T17:00:00Z',
          etag: '"oil-next"',
        });
      }
      return json(route, 200, found);
    }
    return json(route, 404, { status: 404, title: 'Not Found' });
  });
  await stubSignIn(page, 'owner');
  return { calls, jobs };
}

const table = (page: Page) => page.getByRole('table', { name: 'All jobs' });
const rows = (page: Page) => table(page).locator('tbody tr');
const listCalls = (calls: Call[]) =>
  calls.filter(
    (call) => call.path === `${API}/projects` && call.method === 'GET',
  );

test.describe('logbook maintenance', () => {
  test('the Maintenance button shows the cards and the list for the kind', async ({
    page,
  }) => {
    const { calls } = await mockJobs(page);
    await page.goto('/logbook/');
    await expect(
      page.getByRole('heading', { name: 'All projects' }),
    ).toBeVisible();
    calls.length = 0;
    await page.getByText('Maintenance', { exact: true }).click();

    await expect(page.getByRole('heading', { name: 'All jobs' })).toBeVisible();
    await expect(rows(page)).toHaveCount(2);
    await expect(page.getByRole('button', { name: 'Add a job' })).toBeVisible();
    await expect(
      page.getByRole('button', { name: /^1\s*Skipped/ }),
    ).toBeVisible();
    await expect(
      page.getByRole('button', { name: /^1\s*Overdue/ }),
    ).toBeVisible();
    await expect(page).toHaveURL(/kind=maintenance/);
    // Every list and dashboard call carries the kind.
    const asked = calls.filter(
      (call) =>
        call.path === `${API}/logbook/dashboard` ||
        call.path === `${API}/projects`,
    );
    expect(asked.length).toBeGreaterThan(0);
    for (const call of asked) {
      expect(call.search).toContain('kind=Maintenance');
    }
    await expect(page.getByText('Spent of budget')).toHaveCount(0);
  });

  test('the Money card asks for the jobs and offers Series', async ({
    page,
  }) => {
    await mockJobs(page);
    const asked: URLSearchParams[] = [];
    page.on('request', (request) => {
      const url = new URL(request.url());
      if (url.pathname === MONEY_PATH) {
        asked.push(url.searchParams);
      }
    });
    await page.goto('/logbook/?kind=maintenance');
    const card = page.getByRole('group', { name: 'Money', exact: true });
    await expect(card).toContainText('$1,000.00');
    expect(asked[0]?.get('area')).toBe('Maintenance');

    await card.getByLabel('Group by').selectOption('Series');
    await expect(card).toContainText('Port engine oil');
    await expect(card).toContainText('Not in a series');
    expect(asked.at(-1)?.get('group')).toBe('series');
    await expect(card.getByLabel('Group by').locator('option')).toHaveText([
      'Total',
      'Year',
      'Month',
      'Category',
      'Series',
    ]);
  });

  test('completing a renewal asks for the new date', async ({ page }) => {
    const { calls } = await mockJobs(page, { renewal: true });
    await page.goto('/logbook/project/?id=raft');
    await page.getByRole('button', { name: 'Edit job' }).click();
    const dialog = page.getByRole('dialog', { name: 'Edit job' });
    await expect(dialog.getByLabel(/This is a renewal/)).toBeChecked();
    await expect(dialog.getByLabel('New date')).toHaveCount(0);
    // The raft is Active, so More details is already open on an edit.
    await dialog.getByLabel('Status').selectOption('Complete');
    await expect(dialog.getByLabel('New date')).toHaveValue('2029-12-14');
    await dialog.getByLabel('Not renewing').check();
    await expect(dialog.getByLabel('New date')).toHaveCount(0);
    await dialog.getByRole('button', { name: 'Save changes' }).click();
    await expect(dialog).toBeHidden();
    const put = calls.find((call) => call.method === 'PUT');
    expect(put?.body).toMatchObject({
      status: 'Complete',
      maintenance: { renewal: true, notRenewing: true },
    });
  });

  test('shows the Overdue and Due soon chips and the due reading on the rows', async ({
    page,
  }) => {
    await mockJobs(page);
    await page.goto('/logbook/?kind=maintenance');
    const oil = rows(page).filter({ hasText: 'Port engine oil and filter' });
    await expect(oil).toContainText('Overdue');
    await expect(oil).toContainText('Due at 4370.5, 70.5 to go');
    await expect(
      rows(page).filter({ hasText: 'Life raft service' }),
    ).toContainText('Due soon');
  });

  test('words Cancelled as Skipped and loads that view for the kind', async ({
    page,
  }) => {
    const { calls } = await mockJobs(page);
    await page.goto('/logbook/?kind=maintenance');
    await page.getByRole('button', { name: /^1\s*Skipped/ }).click();
    await expect(rows(page)).toHaveCount(1);
    await expect(rows(page).first()).toContainText('Skipped');
    const skipped = listCalls(calls).filter((call) =>
      call.search.includes('view=Cancelled'),
    );
    expect(skipped[0]?.search).toContain('kind=Maintenance');
  });

  test('searches jobs with the kind', async ({ page }) => {
    await mockJobs(page);
    const searched: string[] = [];
    await page.route('**/api/vessels/nasha/logbook/search**', (route) => {
      searched.push(new URL(route.request().url()).search);
      return json(route, 200, { results: [], total: 0, truncated: false });
    });
    await page.goto('/logbook/?kind=maintenance');
    const box = page.getByRole('searchbox', {
      name: 'Search jobs, tasks and notes',
    });
    await box.fill('outboard');
    await box.press('Enter');
    await expect(page.getByText('No jobs match “outboard”.')).toBeVisible();
    expect(searched).toEqual(['?q=outboard&kind=Maintenance']);
  });

  test('adds a job with the repeat rule in place of the budget', async ({
    page,
  }) => {
    const { calls } = await mockJobs(page);
    await page.goto('/logbook/?kind=maintenance');
    await page.getByRole('button', { name: 'Add a job' }).click();
    const dialog = page.getByRole('dialog', { name: 'New job' });
    await expect(dialog).toBeVisible();
    await expect(dialog.getByLabel('Budget (USD)')).toHaveCount(0);
    await dialog.getByLabel('Title').fill('Raft repack');
    await expect(dialog.getByLabel('Remind me before (days)')).toHaveValue(
      '14',
    );
    await dialog.getByLabel('Repeat every (days)').fill('1095');
    await dialog.getByRole('button', { name: 'Create job' }).click();
    await page.waitForURL(/project\/\?id=new-job/);
    const create = calls.find(
      (call) => call.method === 'POST' && call.path === `${API}/projects`,
    );
    expect(create?.body).toMatchObject({
      kind: 'Maintenance',
      title: 'Raft repack',
      maintenance: { repeatDays: 1095 },
    });
  });

  test('completing a job with a meter asks for the reading and adds the next job', async ({
    page,
  }) => {
    const { calls } = await mockJobs(page);
    await page.goto('/logbook/project/?id=oil');
    await expect(page.getByRole('heading', { level: 1 })).toHaveText(
      'Port engine oil and filter',
    );
    await expect(page.getByText('Overdue').first()).toBeVisible();
    await page.getByRole('button', { name: 'Edit job' }).click();
    const dialog = page.getByRole('dialog', { name: 'Edit job' });
    await expect(dialog.getByLabel('Meter reading when done')).toHaveCount(0);
    await dialog.getByRole('button', { name: 'More details' }).click();
    await dialog.getByLabel('Status').selectOption('Complete');
    await expect(dialog.getByLabel('Date done')).toHaveValue('2026-12-08');
    await dialog.getByRole('button', { name: 'Save changes' }).click();
    await expect(
      dialog.getByText(/meter reading when the job was done/i),
    ).toBeVisible();
    await dialog.getByLabel('Meter reading when done').fill('4301.5');
    await dialog.getByRole('button', { name: 'Save changes' }).click();
    await expect(dialog).toBeHidden();

    const put = calls.find((call) => call.method === 'PUT');
    expect(put?.body).toMatchObject({
      status: 'Complete',
      maintenance: { doneReading: 4301.5 },
    });
    await expect(
      page.getByText('The next job was added to the series.'),
    ).toBeAttached();

    await page.getByRole('link', { name: 'All jobs' }).first().click();
    await expect(page.getByRole('heading', { name: 'All jobs' })).toBeVisible();
    // The finished job leaves the open list; its next job is on it.
    await expect(rows(page)).toHaveCount(2);
    await expect(
      rows(page).filter({ hasText: 'Port engine oil and filter' }),
    ).toHaveCount(1);
  });

  test('the series link lists every time the job came due', async ({
    page,
  }) => {
    const { calls } = await mockJobs(page);
    await page.goto('/logbook/project/?id=oil');
    await page
      .getByRole('link', { name: 'Earlier jobs in this series' })
      .click();
    await expect(page.getByRole('heading', { name: 'All jobs' })).toBeVisible();
    await expect(rows(page)).toHaveCount(2);
    await expect(page.getByText('Showing one series of jobs')).toBeVisible();
    const asked = listCalls(calls).filter((call) =>
      call.search.includes('series=s-oil'),
    );
    expect(asked[0]?.search).toContain('view=All');
    expect(asked[0]?.search).toContain('kind=Maintenance');
  });

  test('the job form offers the counters of Readings and sends the chosen one', async ({
    page,
  }) => {
    const { calls } = await mockJobs(page);
    await page.goto('/logbook/?kind=maintenance');
    await page.getByRole('button', { name: 'Add a job' }).click();
    const dialog = page.getByRole('dialog', { name: 'New job' });
    const toggle = dialog.getByRole('button', { name: 'Repeat by a meter' });
    await expect(toggle).toHaveAttribute('aria-expanded', 'false');
    await toggle.click();
    await expect(toggle).toHaveAttribute('aria-expanded', 'true');
    const meter = dialog.getByLabel('Meter');
    await expect(meter.locator('option')).toHaveText([
      'No meter',
      'Port engine hours (h)',
      'Generator hours (h)',
    ]);
    await meter.selectOption('m-aaaaaaaa');
    await expect(
      dialog.getByText(/Port engine hours, now 4,300 h \(/),
    ).toBeVisible();
    await dialog.getByLabel('Title').fill('Oil');
    await dialog.getByLabel('Repeat every (units)').fill('250');
    await dialog.getByLabel('Due at reading').fill('4550');
    await dialog.getByRole('button', { name: 'Create job' }).click();
    await page.waitForURL(/project\/\?id=new-job/);
    const create = calls.find(
      (call) => call.method === 'POST' && call.path === `${API}/projects`,
    );
    expect(create?.body).toMatchObject({
      maintenance: { meterId: 'm-aaaaaaaa', repeatUsage: 250 },
    });
  });

  test('with no meters the form shows no meter fields', async ({ page }) => {
    await mockJobs(page, { noMeters: true });
    await page.goto('/logbook/?kind=maintenance');
    await page.getByRole('button', { name: 'Add a job' }).click();
    const dialog = page.getByRole('dialog', { name: 'New job' });
    await expect(dialog.getByLabel('Repeat every (days)')).toBeVisible();
    await expect(
      dialog.getByRole('button', { name: 'Repeat by a meter' }),
    ).toHaveCount(0);
    await expect(dialog.getByText('No meters yet')).toHaveCount(0);
    await expect(dialog.getByLabel('Meter')).toHaveCount(0);
  });

  test('Add reading opens the Readings dialog and saves the reading', async ({
    page,
  }) => {
    const { calls } = await mockJobs(page);
    await page.goto('/logbook/?kind=maintenance');
    await page.getByRole('button', { name: 'Add reading' }).click();
    const dialog = page.getByRole('dialog', { name: 'Add a reading' });
    await expect(dialog.getByLabel('Meter')).toHaveValue('m-aaaaaaaa');
    await dialog.getByLabel(/^Reading/).fill('4400');
    await dialog.getByRole('button', { name: 'Save' }).click();
    await expect(dialog).toBeHidden();
    const saved = calls.find(
      (call) =>
        call.method === 'POST' &&
        call.path === `${API}/readings/series/m-aaaaaaaa/readings`,
    );
    expect(saved?.body).toMatchObject({ value: 4400 });
  });

  test('the Projects page has no Add reading button', async ({ page }) => {
    await mockJobs(page);
    await page.goto('/logbook/');
    await expect(
      page.getByRole('heading', { name: 'All projects' }),
    ).toBeVisible();
    await expect(page.getByRole('button', { name: 'Add reading' })).toHaveCount(
      0,
    );
  });

  test('a job names its meter with the latest reading and its age', async ({
    page,
  }) => {
    await mockJobs(page);
    await page.goto('/logbook/project/?id=oil');
    await expect(page.locator('[data-job-meter]')).toContainText(
      'Meter: Port engine hours, now 4,300 h (',
    );
  });

  test('says there are no jobs yet', async ({ page }) => {
    await mockJobs(page, { empty: true });
    await page.goto('/logbook/?kind=maintenance');
    await expect(
      page.getByText('No jobs yet. Use “Add a job” to add the first.'),
    ).toBeVisible();
  });

  test('fits a phone', async ({ page }) => {
    await mockJobs(page);
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto('/logbook/?kind=maintenance');
    await expect(rows(page)).toHaveCount(2);
    const fits = await page.evaluate(
      () => document.documentElement.scrollWidth <= window.innerWidth,
    );
    expect(fits).toBe(true);
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`the New job dialog has no blocking axe violations, folds closed and open (${colorScheme})`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await mockJobs(page);
      await page.goto('/logbook/?kind=maintenance');
      await page.getByRole('button', { name: 'Add a job' }).click();
      const dialog = page.getByRole('dialog', { name: 'New job' });
      await expect(dialog).toBeVisible();
      const folds = [
        dialog.getByRole('button', { name: 'Repeat by a meter' }),
        dialog.getByRole('button', { name: 'More details' }),
      ];
      for (const fold of folds) {
        await expect(fold).toHaveAttribute('aria-expanded', 'false');
      }
      await expectNoBlockingAxeViolations(page);
      for (const fold of folds) {
        await fold.click();
        await expect(fold).toHaveAttribute('aria-expanded', 'true');
      }
      await expect(dialog.getByLabel('Meter')).toBeVisible();
      await expect(dialog.getByLabel('Description')).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });
  }

  test('the New job dialog works by keyboard and returns focus to its opener', async ({
    page,
  }) => {
    await mockJobs(page);
    await page.goto('/logbook/?kind=maintenance');
    const opener = page.getByRole('button', { name: 'Add a job' });
    await opener.focus();
    await page.keyboard.press('Enter');
    const dialog = page.getByRole('dialog', { name: 'New job' });
    await expect(dialog).toBeVisible();
    // The meter fold appears when the readings arrive; tabbing before that
    // walks past its place.
    await expect(
      dialog.getByRole('button', { name: 'Repeat by a meter' }),
    ).toBeVisible();

    // Tab through the dialog; the folds and buttons must all be reached,
    // in page order, and focus must stay inside the modal.
    const wanted = [
      'Repeat by a meter',
      'More details',
      'Create job',
      'Cancel',
    ];
    const reached: string[] = [];
    const readFocus = () =>
      page.evaluate(() => {
        const el = document.activeElement;
        return {
          inDialog: el?.closest('dialog') != null,
          name: (el?.textContent ?? '').trim(),
          isButton: el instanceof HTMLButtonElement,
        };
      });
    // Focus must be inside the modal before the first Tab (it can lag
    // under load); after each Tab, poll until it has settled there.
    await expect.poll(async () => (await readFocus()).inDialog).toBe(true);
    for (let step = 0; step < 40 && reached.length < wanted.length; step++) {
      await page.keyboard.press('Tab');
      await expect.poll(async () => (await readFocus()).inDialog).toBe(true);
      const focus = await readFocus();
      if (focus.isButton && wanted.includes(focus.name)) {
        reached.push(focus.name);
      }
    }
    expect(reached).toEqual(wanted);

    for (const key of ['Enter', 'Space']) {
      const fold = dialog.getByRole('button', { name: 'More details' });
      await fold.focus();
      await page.keyboard.press(key);
      await expect(fold).toHaveAttribute('aria-expanded', 'true');
      await expect(dialog.getByLabel('Description')).toBeVisible();
      await page.keyboard.press(key);
      await expect(fold).toHaveAttribute('aria-expanded', 'false');
      await expect(dialog.getByLabel('Description')).toBeHidden();
    }
    const meter = dialog.getByRole('button', { name: 'Repeat by a meter' });
    await meter.focus();
    await page.keyboard.press('Enter');
    await expect(meter).toHaveAttribute('aria-expanded', 'true');
    await page.keyboard.press('Space');
    await expect(meter).toHaveAttribute('aria-expanded', 'false');

    await page.keyboard.press('Escape');
    await expect(dialog).toBeHidden();
    await expect(opener).toBeFocused();
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`axe finds no serious or critical violations (${colorScheme})`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await mockJobs(page);
      await page.goto('/logbook/?kind=maintenance');
      await expect(rows(page)).toHaveCount(2);
      await expectNoBlockingAxeViolations(page);
      await page.goto('/logbook/project/?id=oil');
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
      await expectNoBlockingAxeViolations(page);
      await page.goto('/logbook/?kind=maintenance');
      await page.getByRole('button', { name: 'Add reading' }).click();
      await expect(
        page.getByRole('dialog', { name: 'Add a reading' }),
      ).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });
  }
});
