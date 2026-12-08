// The logbook pages against a mocked /api (the real one needs sign-in and stream A's operations).
// page.route answers in the browser, so this runs against `pnpm preview` and NashaWeb alike.
import { expect, test, type Page, type Route } from '@playwright/test';
import {
  SAMPLE_NOW,
  sampleAllNotes,
  sampleDetails,
  sampleListItems,
  sampleSettings,
} from '../src/components/logbook/fixtures';
import { expectNoBlockingAxeViolations, stubSignIn, type SignInState } from './support';

type Role = 'owner' | 'crew';
type Handler = (route: Route, method: string, path: string) => Promise<boolean> | boolean;

const API = '/api/vessels/nasha';

function json(route: Route, status: number, body: unknown) {
  return route.fulfill({
    status,
    contentType: status >= 400 ? 'application/problem+json' : 'application/json',
    body: JSON.stringify(body),
  });
}

// Answers the logbook routes from the fixtures; `override` sees each call first. /.auth/me and
// /api/me say the person is signed in with that role, unless `signIn` says otherwise.
async function mockLogbook(page: Page, role: Role, override?: Handler, signIn: SignInState = role) {
  await page.clock.setFixedTime(SAMPLE_NOW);
  const details = sampleDetails(role);
  const calls: { method: string; path: string; body: unknown }[] = [];
  await page.route('**/api/**', async (route) => {
    const request = route.request();
    const path = new URL(request.url()).pathname;
    const method = request.method();
    calls.push({ method, path, body: request.postDataJSON() as unknown });
    if (override !== undefined && (await override(route, method, path))) {
      return;
    }
    if (path === `${API}/logbook/settings`) {
      return json(route, 200, sampleSettings(role));
    }
    if (path === `${API}/projects`) {
      return json(route, 200, { projects: sampleListItems(role) });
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
    return json(route, 404, { status: 404, title: 'Not Found', detail: 'No such record.' });
  });
  // Registered after the catch-all, so it answers /api/me and /.auth/me first.
  await stubSignIn(page, signIn);
  return calls;
}

test.describe('logbook landing page', () => {
  test('shows the count panels, the list and the money for an Owner', async ({ page }) => {
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/');

    await expect(page.getByRole('heading', { level: 1, name: 'Projects' })).toBeVisible();
    await expect(page.getByRole('button', { name: /Blocked/ }).first()).toBeVisible();
    await expect(page.getByRole('group', { name: 'Money, open projects' })).toBeVisible();
    await expect(page.getByRole('columnheader', { name: /Spent of budget/ })).toBeVisible();
    await expect(page.getByRole('link', { name: 'Watermaker install' }).first()).toBeVisible();
    await expect(page.locator('meta[name="robots"]')).toHaveAttribute('content', 'noindex');
  });

  test('gives Crew no money and no edit controls', async ({ page }) => {
    await mockLogbook(page, 'crew');
    await page.goto('/logbook/');

    await expect(page.getByRole('link', { name: 'Watermaker install' }).first()).toBeVisible();
    await expect(page.getByRole('group', { name: 'Money, open projects' })).toHaveCount(0);
    await expect(page.getByRole('columnheader', { name: /budget/i })).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'New project' })).toHaveCount(0);
    await expect(page.locator('[data-money]')).toHaveCount(0);
  });

  test('keeps the Tasks for filter and the sort in the URL', async ({ page }) => {
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/');

    await page.getByRole('radio', { name: 'Alex Sample' }).check();
    await expect(page).toHaveURL(/\?who=u-3f9a$/);
    await expect(page.getByText('Projects with tasks for')).toBeVisible();

    await page.getByRole('columnheader', { name: 'Due' }).getByRole('button').click();
    await expect(page).toHaveURL(/who=u-3f9a&sort=due/);
    await expect(page.getByRole('columnheader', { name: 'Due' })).toHaveAttribute(
      'aria-sort',
      'ascending',
    );

    await page.reload();
    await expect(page.getByRole('radio', { name: 'Alex Sample' })).toBeChecked();
    await expect(page.getByRole('columnheader', { name: 'Due' })).toHaveAttribute(
      'aria-sort',
      'ascending',
    );
  });

  test('a panel filters the list and says so', async ({ page }) => {
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/');

    await page.getByRole('button', { name: /Overdue tasks/ }).click();
    await expect(page).toHaveURL(/tile=overdue/);
    await expect(page.getByRole('button', { name: /Overdue tasks/ })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    await page.getByRole('button', { name: 'Clear panel filter' }).click();
    await expect(page).not.toHaveURL(/tile=/);
  });

  test('on a phone the rows become cards with a Sort menu', async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/');

    const sort = page.getByRole('combobox', { name: 'Sort' });
    await expect(sort).toBeVisible();
    await sort.selectOption('title');
    await expect(page).toHaveURL(/sort=title/);
    await expect(page.getByText('Project due').first()).toBeVisible();
  });

  test('Back from a project returns to the list as it was', async ({ page }) => {
    await mockLogbook(page, 'owner');
    await page.goto('/logbook/?who=u-3f9a');

    await page.getByRole('link', { name: 'Watermaker install' }).first().click();
    await expect(page).toHaveURL(/\/logbook\/project\/\?id=watermaker$/);
    await expect(page.getByRole('heading', { level: 1, name: 'Watermaker install' })).toBeFocused();

    await page.getByRole('link', { name: 'All projects' }).click();
    await expect(page).toHaveURL(/\/logbook\/\?who=u-3f9a$/);
    await expect(page.getByRole('radio', { name: 'Alex Sample' })).toBeChecked();
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`axe finds no serious or critical violations (${colorScheme})`, async ({ page }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await mockLogbook(page, 'owner');
      await page.goto('/logbook/');
      await expect(page.getByRole('link', { name: 'Watermaker install' }).first()).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });
  }
});

test.describe('project page', () => {
  test('shows the dates, Blocked reason and tasks', async ({ page }) => {
    await mockLogbook(page, 'crew');
    await page.goto('/logbook/project/?id=lifepo4');

    await expect(
      page.getByRole('heading', { level: 1, name: 'LiFePO4 house battery upgrade' }),
    ).toBeVisible();
    await expect(page.getByText('Blocked because')).toBeVisible();
    for (const term of ['Created', 'Due', 'Started', 'Finished']) {
      await expect(page.getByRole('term').filter({ hasText: term })).toBeVisible();
    }
    await expect(page.getByText('Overdue 3 days').first()).toBeVisible();
    await expect(page.getByRole('button', { name: /Edit/ })).toHaveCount(0);
  });

  test('shows the latest notes and loads the older ones on request', async ({ page }) => {
    await mockLogbook(page, 'crew');
    await page.goto('/logbook/project/?id=watermaker');

    const log = page.locator('#lb-log > li');
    await expect(log).toHaveCount(5);
    await page.getByRole('button', { name: 'Show 2 older notes' }).click();
    await expect(log).toHaveCount(7);
    await expect(page.getByRole('button', { name: 'Show only the latest notes' })).toHaveAttribute(
      'aria-expanded',
      'true',
    );
  });

  test('Add note posts the text and focuses the new entry', async ({ page }) => {
    let added = false;
    const calls = await mockLogbook(page, 'owner', async (route, method, path) => {
      if (method === 'POST' && path.endsWith('/projects/watermaker/notes')) {
        added = true;
        await json(route, 200, { ...sampleAllNotes('owner')[0], id: 'n-new', text: 'Tee fitted.' });
        return true;
      }
      if (added && method === 'GET' && path.endsWith('/projects/watermaker')) {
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
    });
    await page.goto('/logbook/project/?id=watermaker');

    await page.getByRole('button', { name: 'Add note' }).click();
    await expect(page.getByRole('button', { name: 'Attach' })).toHaveAttribute(
      'aria-disabled',
      'true',
    );
    await expect(page.getByText('Photos and documents arrive in the next update.')).toBeVisible();
    await page.getByRole('button', { name: 'Save note' }).click();
    await expect(page.getByText('Write the note before saving.')).toBeVisible();

    await page.getByLabel('New note').fill('Tee fitted.');
    await page.getByRole('button', { name: 'Save note' }).click();
    await expect(page.locator('#note-n-new')).toBeFocused();
    expect(calls.find((call) => call.method === 'POST')?.body).toEqual({
      text: 'Tee fitted.',
      attachments: null,
    });
  });

  test('a 412 on editing a note says someone else changed it and offers Reload', async ({
    page,
  }) => {
    let ifMatch: string | null = null;
    await mockLogbook(page, 'owner', async (route, method) => {
      if (method === 'PUT') {
        ifMatch = route.request().headers()['if-match'] ?? null;
        await json(route, 412, { status: 412, title: 'Precondition Failed', detail: 'Changed.' });
        return true;
      }
      return false;
    });
    await page.goto('/logbook/project/?id=watermaker');

    await page.getByRole('button', { name: /^Edit note from 7 Dec 2026/ }).click();
    await page.getByLabel(/Edit the note from/).fill('Feed line run; tee tomorrow.');
    await page.getByRole('button', { name: 'Save note' }).click();
    await expect(page.getByRole('alert')).toContainText('Someone else changed this');
    await expect(page.getByRole('button', { name: 'Reload' })).toBeVisible();
    expect(ifMatch).toMatch(/^"note-/);
  });

  test('a 403 shows a clear message', async ({ page }) => {
    await mockLogbook(page, 'owner', async (route, method) => {
      if (method === 'DELETE') {
        await json(route, 403, { status: 403, title: 'Forbidden', detail: 'Editor required.' });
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
      route.fulfill({ status: 200, contentType: 'text/html', body: '<title>Sign in</title>' }),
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

    // Back from sign-in and still refused: a Sign in link this time, not another redirect.
    await page.goto('/logbook/project/?id=watermaker');
    await expect(page.getByRole('alert')).toContainText('Your sign-in has ended');
    await expect(page.getByRole('link', { name: 'Sign in', exact: true }).last()).toBeVisible();
    expect(page.url()).toContain('/logbook/project/?id=watermaker');
  });

  test('a 401 while still signed in shows the message instead of looping', async ({ page }) => {
    await mockLogbook(page, 'crew', async (route) => {
      await json(route, 401, { status: 401, title: 'Unauthorized' });
      return true;
    });
    await page.goto('/logbook/');

    await expect(page.getByRole('alert')).toContainText('Your sign-in has ended');
    expect(page.url()).toMatch(/\/logbook\/$/);
  });

  test('a 401 on saving keeps the text and offers sign-in without leaving', async ({ page }) => {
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

  test('an unknown person in the URL falls back to Everyone', async ({ page }) => {
    await mockLogbook(page, 'crew');
    await page.goto('/logbook/?who=someone-gone');

    await expect(page.getByRole('radio', { name: 'Everyone' })).toBeChecked();
    await expect(page).toHaveURL(/\/logbook\/$/);
  });

  test('photos open in a viewer that the arrow keys move through', async ({ page }) => {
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

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`axe finds no serious or critical violations (${colorScheme})`, async ({ page }) => {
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
