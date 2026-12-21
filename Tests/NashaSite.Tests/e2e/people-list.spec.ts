/*
 * Module Name
 *
 *      people-list.spec.ts
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md
 *
 * Abstract
 *
 *      The "Who has which role" list on the settings page (the people list),
 *      against a stubbed /api/settings and /api/settings/people.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page } from '@playwright/test';
import {
  sampleCategories,
  samplePeopleAnswer,
  sampleSetting,
} from '../unit/components/admin/settings/fixtures';
import {
  expect,
  expectNoBlockingAxeViolations,
  stubSignIn,
  test,
  waitForAccount,
} from './support';

const ROLE_LIST = 'Nasha:People:RoleList';

// The server's answers, in memory, and the people calls it saw.
async function stubSettings(page: Page): Promise<{ calls: URLSearchParams[] }> {
  const calls: URLSearchParams[] = [];
  const categories = [
    ...sampleCategories,
    {
      id: 'people',
      label: 'People and access',
      group: 'People and alerts',
      blurb: 'Roles, sign-up and invitations',
    },
  ];
  const roleList = sampleSetting({
    key: ROLE_LIST,
    category: 'people',
    label: 'Who has which role',
    section: 'Roles',
    kind: 'fact',
    type: 'list',
    wired: false,
    value: samplePeopleAnswer(new URLSearchParams()),
  });
  await page.route('**/api/settings**', async (route) => {
    const url = new URL(route.request().url());
    if (url.pathname === '/api/settings/people') {
      calls.push(url.searchParams);
      return route.fulfill({ json: samplePeopleAnswer(url.searchParams) });
    }
    if (url.pathname === '/api/settings') {
      return route.fulfill({ json: { categories, settings: [roleList] } });
    }
    if (url.pathname === '/api/settings/changes') {
      return route.fulfill({ json: { changes: [] } });
    }
    return route.fulfill({ status: 404, json: { title: 'Not Found' } });
  });
  return { calls };
}

async function openPeople(page: Page): Promise<{ calls: URLSearchParams[] }> {
  await stubSignIn(page, 'owner');
  const stub = await stubSettings(page);
  await page.goto('/admin/');
  await waitForAccount(page, 'owner');
  await page
    .getByRole('navigation', { name: 'Settings categories' })
    .getByRole('button', { name: 'People and access', exact: true })
    .click();
  await expect(
    page.getByRole('heading', { level: 2, name: 'People and access' }),
  ).toBeVisible();
  return stub;
}

const region = (page: Page) =>
  page.getByRole('region', { name: 'People by role' });

test.describe('who has which role, desktop', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  test('starts with the summary, the working groups and the Guests folded away', async ({
    page,
  }) => {
    const { calls } = await openPeople(page);
    await expect(
      page.getByText(
        '30 people: 1 Owner, 0 Editors, 1 Lookout, 3 Crew, 25 Guests',
      ),
    ).toBeVisible();
    await expect(
      region(page).getByRole('heading', { name: 'Crew (3)' }),
    ).toBeVisible();
    await expect(region(page).getByText('Cass Crew')).toBeVisible();
    await expect(
      region(page).getByRole('heading', { name: 'Editors (0)' }),
    ).toBeVisible();
    await expect(region(page).getByText('Nobody yet')).toBeVisible();
    const guests = region(page).getByRole('button', {
      name: '25 Guests, show them',
    });
    await expect(guests).toHaveAttribute('aria-expanded', 'false');
    await expect(region(page).getByText('Guest Visitor 01')).toHaveCount(0);
    await expect(page.getByText(/no role/i)).toHaveCount(0);
    // The first load rides on the settings call: nothing was asked of the
    // people route yet.
    expect(calls).toEqual([]);
  });

  test('opening the Guests loads ten, and Show 10 more adds ten and moves focus to the first new row', async ({
    page,
  }) => {
    const { calls } = await openPeople(page);
    await region(page)
      .getByRole('button', { name: '25 Guests, show them' })
      .click();
    const toggle = region(page).getByRole('button', {
      name: '25 Guests, hide them',
    });
    await expect(toggle).toHaveAttribute('aria-expanded', 'true');
    await expect(
      region(page).getByText('Showing 10 of 25 Guests'),
    ).toBeVisible();
    await expect(region(page).locator('[data-row^="guest-"]')).toHaveCount(10);

    await region(page)
      .getByRole('button', { name: /^Show 10 more/ })
      .click();
    await expect(
      region(page).getByText('Showing 20 of 25 Guests'),
    ).toBeVisible();
    await expect(region(page).locator('[data-row^="guest-"]')).toHaveCount(20);
    await expect(region(page).locator('[data-row="guest-10"]')).toBeFocused();
    await expect(
      page.getByRole('status').filter({ hasText: 'Showing 20 of 25 Guests' }),
    ).toBeAttached();

    await region(page)
      .getByRole('button', { name: /^Show 5 more/ })
      .click();
    await expect(
      region(page).getByText('Showing 25 of 25 Guests'),
    ).toBeVisible();
    await expect(
      region(page).getByRole('button', { name: /more/ }),
    ).toHaveCount(0);
    expect(
      calls.map((call) => [
        call.get('role'),
        call.get('take'),
        call.get('after'),
      ]),
    ).toEqual([
      ['guest', '10', null],
      ['guest', '10', '10'],
      ['guest', '10', '20'],
    ]);

    await toggle.click();
    await expect(
      region(page).getByRole('button', { name: '25 Guests, show them' }),
    ).toHaveAttribute('aria-expanded', 'false');
    await expect(region(page).getByText('Guest Visitor 01')).toHaveCount(0);
  });

  test('the search ignores case and accents, opens the Guests and counts the matches', async ({
    page,
  }) => {
    const { calls } = await openPeople(page);
    await page.getByLabel('Search people by name').fill('JOSE');
    await expect(page.locator('[data-people-count]')).toHaveText(
      '1 of 30 matches',
    );
    await expect(region(page).getByText('José García')).toBeVisible();
    await expect(
      region(page).getByRole('heading', { name: 'Guests (1 of 25)' }),
    ).toBeVisible();
    await expect(
      region(page).getByRole('heading', { name: /Crew/ }),
    ).toHaveCount(0);
    // One request for the whole word: typing is debounced.
    await expect.poll(() => calls.length).toBe(1);
    expect(calls[0]?.get('q')).toBe('JOSE');

    await page.getByLabel('Search people by name').fill('visitor');
    await expect(page.locator('[data-people-count]')).toHaveText(
      '24 of 30 match',
    );
    await expect(
      region(page).getByRole('button', { name: /^Show 10 more/ }),
    ).toBeVisible();

    await page.getByLabel('Search people by name').fill('nobody by this name');
    await expect(
      region(page).getByText('Nobody matches that search.'),
    ).toBeVisible();

    await page.getByLabel('Search people by name').fill('');
    await expect(
      region(page).getByRole('heading', { name: 'Crew (3)' }),
    ).toBeVisible();
    await expect(
      region(page).getByRole('button', { name: '25 Guests, show them' }),
    ).toHaveAttribute('aria-expanded', 'false');
  });

  test('has no serious accessibility violations, light and dark, with the Guests open', async ({
    page,
  }) => {
    await openPeople(page);
    await region(page)
      .getByRole('button', { name: '25 Guests, show them' })
      .click();
    await expect(
      region(page).getByText('Showing 10 of 25 Guests'),
    ).toBeVisible();
    await expectNoBlockingAxeViolations(page);
    await page.emulateMedia({ colorScheme: 'dark' });
    await expectNoBlockingAxeViolations(page);
  });
});

for (const size of [
  { name: 'laptop', width: 1024, height: 768 },
  { name: 'phone', width: 390, height: 844 },
]) {
  test.describe(`who has which role, ${size.name}`, () => {
    test.use({ viewport: { width: size.width, height: size.height } });

    test('has no serious accessibility violations, light and dark, searching and with the Guests open', async ({
      page,
    }) => {
      await openPeople(page);
      await region(page)
        .getByRole('button', { name: '25 Guests, show them' })
        .click();
      await expect(
        region(page).getByText('Showing 10 of 25 Guests'),
      ).toBeVisible();
      await expectNoBlockingAxeViolations(page);
      await page.emulateMedia({ colorScheme: 'dark' });
      await expectNoBlockingAxeViolations(page);
      await page.getByLabel('Search people by name').fill('visitor');
      await expect(page.locator('[data-people-count]')).toHaveText(
        '24 of 30 match',
      );
      await expectNoBlockingAxeViolations(page);
    });
  });
}
