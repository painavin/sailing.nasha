/*
 * Module Name
 *
 *      alert-people.spec.ts
 *
 * Abstract
 *
 *      The "Who is alerted" card on the Owner's settings page, against stubbed
 *      /api/settings and /api/alerts calls: CI has no API. Made-up people only;
 *      the key and the token are fake.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Nothing here ever shows an unmasked email or a Pushover key.
import type { Page, Route } from '@playwright/test';
import {
  sampleResponse,
  sampleSetting,
} from '../unit/components/admin/settings/fixtures';
import type { SettingView } from '@site/components/admin/settings/model';
import {
  expect,
  expectNoBlockingAxeViolations,
  stubSignIn,
  test,
  waitForAccount,
} from './support';

const RECIPIENTS = 'Nasha:Alerts:Recipients';
const FAKE_TOKEN = 'T'.repeat(30);
const OWNER_ID = '00000000-0000-4000-8000-00000000d001';
const CREW_ID = '00000000-0000-4000-8000-00000000c001';
const LOOKOUT_ID = '00000000-0000-4000-8000-00000000d004';
const EDITOR_ID = '00000000-0000-4000-8000-00000000d003';

interface Person {
  personId: string;
  name: string;
  roles: string[];
  subscribed: boolean;
  email: string | null;
}

interface Stub {
  recipientPuts: { value: string[]; confirm: boolean }[];
  emailPuts: { personId: string; email: string }[];
  emailDeletes: string[];
  pushoverDeletes: string[];
  tokenPuts: string[];
  checks: number;
}

// Fresh for every test: the stub changes them as the page does.
const freshPeople = (): Person[] => [
  {
    personId: OWNER_ID,
    name: 'Dev Owner',
    roles: ['owner'],
    subscribed: true,
    email: 'o•••@example.com',
  },
  {
    personId: CREW_ID,
    name: 'Alex Sample',
    roles: ['crew'],
    subscribed: true,
    email: null,
  },
  {
    personId: LOOKOUT_ID,
    name: 'Sam Lookout',
    roles: ['lookout'],
    subscribed: true,
    email: null,
  },
  {
    personId: EDITOR_ID,
    name: 'Sam Editor',
    roles: ['editor'],
    subscribed: false,
    email: null,
  },
];

function recipientsRow(value: string[]): SettingView {
  return sampleSetting({
    key: RECIPIENTS,
    category: 'alerts',
    section: 'Who is alerted',
    label: 'Alarm recipients, in order',
    help: 'People who have subscribed to Pushover alarms, first to last.',
    type: 'list',
    value,
    default: [],
    isDefault: value.length === 0,
    maxItems: 5,
    sensitive: true,
    confirmation: 'always',
  });
}

function addressRow(): SettingView {
  return sampleSetting({
    key: 'Nasha:Alerts:PushoverSubscriptionUrl',
    category: 'alerts',
    section: 'Who is alerted',
    label: 'Pushover subscription address',
    help: 'The address Pushover gave this site’s alarm app.',
    value: '',
    default: '',
    maxLength: 120,
    allowEmpty: true,
    sensitive: true,
    confirmation: 'always',
  });
}

async function stubAll(
  page: Page,
  initial: string[] = [OWNER_ID, CREW_ID],
): Promise<Stub> {
  const people = freshPeople();
  const stub: Stub = {
    recipientPuts: [],
    emailPuts: [],
    emailDeletes: [],
    pushoverDeletes: [],
    tokenPuts: [],
    checks: 0,
  };
  let ids = [...initial];
  let tokenSet = false;
  let tokenAt: string | null = null;
  let eTagCount = 0;
  const response = sampleResponse();
  const view = () => {
    const row = recipientsRow(ids);
    row.eTag = `"v${String(eTagCount)}"`;
    return row;
  };
  const answer = () => ({
    ...response,
    settings: [...response.settings, view(), addressRow()],
  });
  const peopleAnswer = () => ({
    people: people
      .filter(
        (person) =>
          person.subscribed ||
          ids.includes(person.personId) ||
          person.email !== null,
      )
      .map((person) => ({
        personId: person.personId,
        name: person.name,
        roles: person.roles,
        pushover: {
          subscribed: person.subscribed,
          since: person.subscribed ? '2026-12-01T12:00:00+00:00' : null,
        },
        email: person.email,
        onList: ids.includes(person.personId),
        position: ids.includes(person.personId)
          ? ids.indexOf(person.personId) + 1
          : null,
        eligible: true,
      })),
  });

  await page.route('**/api/settings**', async (route: Route) => {
    const url = new URL(route.request().url());
    const method = route.request().method();
    if (url.pathname === '/api/settings' && method === 'GET') {
      return route.fulfill({ json: answer() });
    }
    if (url.pathname === '/api/settings/changes') {
      return route.fulfill({ json: { changes: [] } });
    }
    if (
      decodeURIComponent(url.pathname) === `/api/settings/${RECIPIENTS}` &&
      method === 'PUT'
    ) {
      const body = route.request().postDataJSON() as {
        value: string[];
        confirm: boolean;
      };
      stub.recipientPuts.push(body);
      ids = body.value;
      eTagCount += 1;
      return route.fulfill({ json: view() });
    }
    return route.fulfill({ status: 404, json: { title: 'Not Found' } });
  });

  await page.route('**/api/alerts/**', async (route: Route) => {
    const url = new URL(route.request().url());
    const method = route.request().method();
    const path = url.pathname;
    if (path === '/api/alerts/people') {
      return route.fulfill({ json: peopleAnswer() });
    }
    if (path === '/api/alerts/pushover/me') {
      return route.fulfill({
        json: { subscribed: true, since: '2026-12-01T12:00:00+00:00' },
      });
    }
    const email = /^\/api\/alerts\/people\/([^/]+)\/email$/.exec(path);
    if (email) {
      const person = people.find(
        (candidate) => candidate.personId === email[1],
      );
      if (method === 'PUT') {
        const body = route.request().postDataJSON() as { email: string };
        stub.emailPuts.push({ personId: email[1] ?? '', email: body.email });
        if (person) person.email = 's•••@example.com';
      } else {
        stub.emailDeletes.push(email[1] ?? '');
        if (person) person.email = null;
      }
      return route.fulfill({
        json: peopleAnswer().people.find(
          (candidate) => candidate.personId === email[1],
        ),
      });
    }
    const pushover = /^\/api\/alerts\/people\/([^/]+)\/pushover$/.exec(path);
    if (pushover && method === 'DELETE') {
      stub.pushoverDeletes.push(pushover[1] ?? '');
      const person = people.find(
        (candidate) => candidate.personId === pushover[1],
      );
      if (person) person.subscribed = false;
      return route.fulfill({
        json: {
          message: 'Their stored Pushover key is removed.',
          person: peopleAnswer().people.find(
            (candidate) => candidate.personId === pushover[1],
          ),
        },
      });
    }
    if (path === '/api/alerts/check-subscribers') {
      stub.checks += 1;
      return route.fulfill({
        json: {
          people: [
            {
              personId: OWNER_ID,
              name: 'Dev Owner',
              status: 'ok',
              detail: null,
            },
            {
              personId: LOOKOUT_ID,
              name: 'Sam Lookout',
              status: 'cleared',
              detail: null,
            },
          ],
        },
      });
    }
    if (path === '/api/alerts/pushover-token' && method === 'GET') {
      return route.fulfill({ json: { set: tokenSet, updatedAt: tokenAt } });
    }
    if (path === '/api/alerts/pushover-token' && method === 'PUT') {
      const body = route.request().postDataJSON() as { token: string };
      stub.tokenPuts.push(body.token);
      tokenSet = true;
      tokenAt = '2026-12-11T12:00:00+00:00';
      // Only whether it is set and when: the token is never answered.
      return route.fulfill({ json: { set: true, updatedAt: tokenAt } });
    }
    return route.fulfill({ status: 404, json: { title: 'Not Found' } });
  });
  return stub;
}

async function openCard(page: Page, initial?: string[]): Promise<Stub> {
  await stubSignIn(page, 'owner');
  const stub = await stubAll(page, initial);
  await page.goto('/admin/');
  await waitForAccount(page, 'owner');
  await page
    .getByRole('navigation', { name: 'Settings categories' })
    .getByRole('button', { name: 'Alerts and devices', exact: true })
    .click();
  await expect(
    page.getByRole('heading', { level: 4, name: /On the alert list/ }),
  ).toBeVisible();
  return stub;
}

function person(page: Page, name: string) {
  return page
    .getByRole('listitem')
    .filter({ has: page.getByText(name, { exact: false }) })
    .filter({ has: page.getByRole('button', { name: /Move up/ }) });
}

test.describe('the Who is alerted card, desktop', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  test('lists the people in the order they are alerted, with their channels and a masked email', async ({
    page,
  }) => {
    await openCard(page);

    const first = person(page, 'Dev Owner');
    await expect(first).toContainText('1.');
    await expect(first).toContainText('Subscribed since');
    await expect(first).toContainText('o•••@example.com');
    const second = person(page, 'Alex Sample');
    await expect(second).toContainText('2.');
    await expect(second).toContainText('No email');
    // Nobody's address or key is in the page.
    await expect(page.locator('body')).not.toContainText('person@example.com');
    await expect(page.locator('body')).not.toContainText('uAAAA');
  });

  test('moving someone down asks for the alarm confirmation and then saves the new order', async ({
    page,
  }) => {
    const stub = await openCard(page);

    await person(page, 'Dev Owner')
      .getByRole('button', { name: /Move down/ })
      .click();
    await expect(page.getByText(/is an alarm setting/)).toBeVisible();
    expect(stub.recipientPuts).toEqual([]);
    await page.getByRole('button', { name: 'Confirm' }).click();

    await expect(page.getByText('Saved', { exact: true })).toBeVisible();
    expect(stub.recipientPuts).toEqual([
      { value: [CREW_ID, OWNER_ID], confirm: true },
    ]);
    await expect(person(page, 'Alex Sample')).toContainText('1.');
  });

  test('Add to the alert list offers only people who have subscribed and are not on the list', async ({
    page,
  }) => {
    const stub = await openCard(page);

    const select = page.getByLabel('Add to the alert list');
    await expect(select.locator('option')).toHaveText([
      'Choose a person',
      'Sam Lookout',
    ]);
    await select.selectOption({ label: 'Sam Lookout' });
    await page.getByRole('button', { name: 'Add', exact: true }).click();
    await page.getByRole('button', { name: 'Confirm' }).click();

    await expect(page.getByText('Saved', { exact: true })).toBeVisible();
    expect(stub.recipientPuts).toEqual([
      { value: [OWNER_ID, CREW_ID, LOOKOUT_ID], confirm: true },
    ]);
  });

  test('Remove from list asks first and removes only them from the list', async ({
    page,
  }) => {
    const stub = await openCard(page);

    await person(page, 'Alex Sample')
      .getByRole('button', { name: /Remove from list/ })
      .click();
    await page.getByRole('button', { name: 'Confirm' }).click();

    await expect(page.getByText('Saved', { exact: true })).toBeVisible();
    expect(stub.recipientPuts).toEqual([{ value: [OWNER_ID], confirm: true }]);
    expect(stub.pushoverDeletes).toEqual([]);
  });

  test('an email is added and removed per person, and only the masked form comes back', async ({
    page,
  }) => {
    const stub = await openCard(page);

    const crew = person(page, 'Alex Sample');
    await crew.getByLabel(/Add an email/).fill('person@example.com');
    await crew.getByRole('button', { name: /Save email/ }).click();
    await expect(crew).toContainText('s•••@example.com');
    expect(stub.emailPuts).toEqual([
      { personId: CREW_ID, email: 'person@example.com' },
    ]);
    await expect(crew.getByLabel(/Replace the email/)).toHaveValue('');

    await crew.getByRole('button', { name: /Remove email/ }).click();
    await expect(crew).toContainText('No email');
    expect(stub.emailDeletes).toEqual([CREW_ID]);
  });

  test('removing a subscriber says it does not unsubscribe them at Pushover', async ({
    page,
  }) => {
    const stub = await openCard(page);

    await person(page, 'Alex Sample')
      .getByRole('button', { name: /Remove subscriber/ })
      .click();
    await expect(
      page.getByText(/does not unsubscribe them at Pushover/),
    ).toBeVisible();
    await page
      .getByRole('button', { name: 'Remove subscriber', exact: true })
      .click();

    await expect(person(page, 'Alex Sample')).toContainText('Not subscribed');
    expect(stub.pushoverDeletes).toEqual([CREW_ID]);
  });

  test('Check subscribers says in plain words which work and which were removed', async ({
    page,
  }) => {
    const stub = await openCard(page);

    await page
      .getByRole('button', { name: 'Check subscribers', exact: true })
      .click();

    await expect(page.getByText('Dev Owner: works')).toBeVisible();
    await expect(
      page.getByText(
        /Sam Lookout: Pushover no longer accepts their subscription, so it was removed/,
      ),
    ).toBeVisible();
    expect(stub.checks).toBe(1);
  });

  test('the token field is a blank password field, saves, and is empty and never shown afterwards', async ({
    page,
  }) => {
    const stub = await openCard(page);

    const input = page.getByLabel('New token');
    await expect(input).toHaveAttribute('type', 'password');
    await expect(input).toHaveValue('');
    await expect(page.locator('#alert-token-status')).toHaveText('Not set');

    await input.fill(FAKE_TOKEN);
    await page.getByRole('button', { name: 'Save token' }).click();

    await expect(page.locator('#alert-token-status')).toContainText('Set on');
    await expect(input).toHaveValue('');
    expect(stub.tokenPuts).toEqual([FAKE_TOKEN]);
    await expect(page.locator('body')).not.toContainText(FAKE_TOKEN);
  });

  test("a token Pushover does not accept shows the server's words and is not reported saved", async ({
    page,
  }) => {
    await openCard(page);
    await page.route('**/api/alerts/pushover-token', (route) =>
      route.request().method() === 'PUT'
        ? route.fulfill({
            status: 400,
            contentType: 'application/problem+json',
            json: {
              title: 'Bad Request',
              status: 400,
              detail:
                'Pushover says that application token is not valid. Nothing was changed.',
            },
          })
        : route.fallback(),
    );

    await page.getByLabel('New token').fill(FAKE_TOKEN);
    await page.getByRole('button', { name: 'Save token' }).click();

    await expect(
      page.getByText('Pushover says that application token is not valid.'),
    ).toBeVisible();
    await expect(page.locator('#alert-token-status')).toHaveText('Not set');
  });

  test('a token of the wrong shape is refused before it is sent', async ({
    page,
  }) => {
    const stub = await openCard(page);

    await page.getByLabel('New token').fill('too-short');
    await page.getByRole('button', { name: 'Save token' }).click();

    await expect(
      page.getByText('A Pushover token is 30 letters and digits.'),
    ).toBeVisible();
    expect(stub.tokenPuts).toEqual([]);
  });

  test('the Owner’s own Pushover state and button are on the card', async ({
    page,
  }) => {
    await openCard(page);

    await expect(page.locator('#alert-own-pushover-status')).toContainText(
      'Subscribed since',
    );
    await expect(page.locator('#alert-own-heading')).toBeVisible();
    await expect(
      page.getByRole('button', { name: 'Unsubscribe' }),
    ).toBeVisible();
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`has no blocking accessibility violations with a confirmation open, ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await openCard(page);
      await person(page, 'Dev Owner')
        .getByRole('button', { name: /Move down/ })
        .click();
      await expect(page.getByText(/is an alarm setting/)).toBeVisible();

      await expectNoBlockingAxeViolations(page);
    });
  }
});
