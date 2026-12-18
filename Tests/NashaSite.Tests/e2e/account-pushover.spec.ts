/*
 * Module Name
 *
 *      account-pushover.spec.ts
 *
 * Abstract
 *
 *      The Pushover alarms section of the account page and the page Pushover
 *      sends people back to, against stubbed /api calls: CI has no API. The key
 *      is fake, and Pushover itself is never reached: its own address is
 *      answered by the spec.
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
  stubSignIn,
  test,
} from './support';

const FAKE_KEY = 'uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA';
const PUSHOVER_URL =
  'https://pushover.net/subscribe/SVNasha-test?success=https%3A%2F%2Fwww.sailingnasha.com%2Falerts%2Fsubscribed%2F%3Frand%3Dabc';

interface PushoverStub {
  subscribes: number;
  unsubscribes: number;
  returns: {
    rand: string;
    pushoverUserKey: string;
    unsubscribed: boolean;
    declined: boolean;
  }[];
}

interface PushoverOptions {
  subscribed?: boolean;
  // The subscribe call is refused with this problem text (the Owner has not set
  // the address).
  refuse?: string;
  // How the return call is answered.
  returnAnswer?: { status: number; body: unknown };
}

async function stubPushover(
  page: Page,
  options: PushoverOptions = {},
): Promise<PushoverStub> {
  const stub: PushoverStub = { subscribes: 0, unsubscribes: 0, returns: [] };
  await page.route('**/api/alerts/pushover/**', async (route: Route) => {
    const path = new URL(route.request().url()).pathname;
    if (path === '/api/alerts/pushover/me') {
      return route.fulfill({
        json: options.subscribed
          ? { subscribed: true, since: '2026-12-01T12:00:00+00:00' }
          : { subscribed: false, since: null },
      });
    }
    if (
      path === '/api/alerts/pushover/subscribe' ||
      path === '/api/alerts/pushover/unsubscribe'
    ) {
      if (path.endsWith('/subscribe')) stub.subscribes += 1;
      else stub.unsubscribes += 1;
      if (options.refuse) {
        return route.fulfill({
          status: 400,
          contentType: 'application/problem+json',
          json: { title: 'Bad Request', status: 400, detail: options.refuse },
        });
      }
      return route.fulfill({ json: { url: PUSHOVER_URL } });
    }
    if (path === '/api/alerts/pushover/return') {
      stub.returns.push(
        route.request().postDataJSON() as PushoverStub['returns'][number],
      );
      const answer = options.returnAnswer ?? {
        status: 200,
        body: { outcome: 'subscribed' },
      };
      return route.fulfill({
        status: answer.status,
        contentType:
          answer.status === 200
            ? 'application/json'
            : 'application/problem+json',
        json: answer.body,
      });
    }
    return route.fulfill({ status: 404, json: { title: 'Not Found' } });
  });
  // Pushover's own page is not ours to reach in a test.
  await page.route('https://pushover.net/**', (route) =>
    route.fulfill({
      contentType: 'text/html',
      body: '<!doctype html><title>Pushover</title><h1>Pushover</h1>',
    }),
  );
  return stub;
}

test.describe('the Pushover alarms section of the account page', () => {
  for (const state of ['crew', 'lookout', 'editor', 'owner'] as const) {
    test(`is shown to ${state} with the plain explanation`, async ({
      page,
    }) => {
      await stubSignIn(page, state);
      await stubPushover(page);
      await page.goto('/account/');

      const section = page.getByRole('region', { name: 'Pushover alarms' });
      await expect(section.getByText('Not subscribed')).toBeVisible();
      await expect(
        section.getByRole('button', { name: 'Subscribe' }),
      ).toBeVisible();
      await expect(section).toContainText(
        'Pushover will ask you to sign in and confirm',
      );
      await expect(section).toContainText(
        'every phone on your Pushover account',
      );
      await expect(section).toContainText('leave any time');
    });
  }

  test('is not shown to a guest or to someone signed out', async ({ page }) => {
    await stubSignIn(page, 'guest');
    const stub = await stubPushover(page);
    await page.goto('/account/');
    await expect(page.locator('#account-details')).toBeVisible();
    await expect(page.getByText('Pushover alarms')).toHaveCount(0);
    expect(stub.subscribes).toBe(0);
  });

  test('Subscribe asks the server and sends the browser to Pushover', async ({
    page,
  }) => {
    await stubSignIn(page, 'owner');
    const stub = await stubPushover(page);
    await page.goto('/account/');

    await page.getByRole('button', { name: 'Subscribe' }).click();

    await page.waitForURL(/^https:\/\/pushover\.net\/subscribe\/SVNasha-test/);
    expect(stub.subscribes).toBe(1);
  });

  test('a subscribed person sees since when and Unsubscribe, which goes to Pushover too', async ({
    page,
  }) => {
    await stubSignIn(page, 'crew');
    const stub = await stubPushover(page, { subscribed: true });
    await page.goto('/account/');

    await expect(page.getByText(/^Subscribed since/)).toBeVisible();
    await expect(
      page.getByRole('button', { name: 'Subscribe', exact: true }),
    ).toHaveCount(0);
    await page.getByRole('button', { name: 'Unsubscribe' }).click();

    await page.waitForURL(/^https:\/\/pushover\.net\/subscribe\//);
    expect(stub.unsubscribes).toBe(1);
  });

  test('says when the Owner has not set the Pushover address, and stays on the page', async ({
    page,
  }) => {
    await stubSignIn(page, 'crew');
    await stubPushover(page, {
      refuse: 'The Owner must set the Pushover subscription address first.',
    });
    await page.goto('/account/');

    await page.getByRole('button', { name: 'Subscribe' }).click();

    await expect(page.getByRole('alert')).toHaveText(
      'The Owner must set the Pushover subscription address first.',
    );
    expect(page.url()).toContain('/account/');
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`has no blocking accessibility violations, ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await stubSignIn(page, 'owner');
      await stubPushover(page);
      await page.goto('/account/');
      await expect(
        page.getByRole('button', { name: 'Subscribe' }),
      ).toBeVisible();

      await expectNoBlockingAxeViolations(page);
    });
  }
});

test.describe('the page Pushover sends people back to', () => {
  test('a subscription says so, takes the key off the address and sends it once', async ({
    page,
  }) => {
    await stubSignIn(page, 'crew');
    const stub = await stubPushover(page);

    await page.goto(
      `/alerts/subscribed/?rand=abc_DEF-123&pushover_user_key=${FAKE_KEY}`,
    );

    await expect(page.locator('#subscribed-result')).toHaveText(
      'You are subscribed. Alarms will ring your phone.',
    );
    expect(page.url()).not.toContain(FAKE_KEY);
    expect(new URL(page.url()).search).toBe('');
    expect(stub.returns).toEqual([
      {
        rand: 'abc_DEF-123',
        pushoverUserKey: FAKE_KEY,
        unsubscribed: false,
        declined: false,
      },
    ]);
    await expect(
      page.getByRole('link', { name: 'Back to your account' }),
    ).toHaveAttribute('href', '/account/');
  });

  test('leaving Pushover (a blank key) says the person is unsubscribed', async ({
    page,
  }) => {
    await stubSignIn(page, 'crew');
    const stub = await stubPushover(page, {
      returnAnswer: { status: 200, body: { outcome: 'unsubscribed' } },
    });

    await page.goto(
      '/alerts/subscribed/?rand=abc&pushover_user_key=&pushover_unsubscribed=1',
    );

    await expect(page.locator('#subscribed-result')).toHaveText(
      'You are unsubscribed.',
    );
    expect(stub.returns).toEqual([
      { rand: 'abc', pushoverUserKey: '', unsubscribed: true, declined: false },
    ]);
  });

  test('declining says the person did not subscribe', async ({ page }) => {
    await stubSignIn(page, 'crew');
    const stub = await stubPushover(page, {
      returnAnswer: { status: 200, body: { outcome: 'declined' } },
    });

    await page.goto('/alerts/subscribed/?rand=abc&declined=1');

    await expect(page.locator('#subscribed-result')).toHaveText(
      'You did not subscribe.',
    );
    expect(stub.returns[0]?.declined).toBe(true);
  });

  test('an expired or forged link is refused with the one plain message', async ({
    page,
  }) => {
    await stubSignIn(page, 'crew');
    await stubPushover(page, {
      returnAnswer: {
        status: 400,
        body: {
          title: 'Bad Request',
          status: 400,
          detail: 'That link is no longer valid.',
        },
      },
    });

    await page.goto(
      `/alerts/subscribed/?rand=old&pushover_user_key=${FAKE_KEY}`,
    );

    await expect(page.locator('#subscribed-result')).toHaveText(
      'That link is no longer valid. Go back to your account and press Subscribe again.',
    );
  });

  test('a link with no random value says it is no longer valid and sends nothing', async ({
    page,
  }) => {
    await stubSignIn(page, 'crew');
    const stub = await stubPushover(page);

    await page.goto(`/alerts/subscribed/?pushover_user_key=${FAKE_KEY}`);

    await expect(page.locator('#subscribed-result')).toContainText(
      'no longer valid',
    );
    expect(stub.returns).toEqual([]);
    expect(page.url()).not.toContain(FAKE_KEY);
  });

  test('a signed out person is told to sign in and press Subscribe again, and nothing is stored', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    await stubPushover(page, {
      returnAnswer: {
        status: 401,
        body: { title: 'Unauthorized', status: 401, detail: 'Sign in first.' },
      },
    });

    await page.goto(
      `/alerts/subscribed/?rand=abc&pushover_user_key=${FAKE_KEY}`,
    );

    await expect(page.locator('#subscribed-result')).toContainText(
      'You are not signed in, so nothing was saved',
    );
    await expect(page.locator('#subscribed-result')).toContainText(
      'press Subscribe again',
    );
    expect(page.url()).not.toContain(FAKE_KEY);
  });

  test('a server failure says the subscription may not have been saved', async ({
    page,
  }) => {
    await stubSignIn(page, 'crew');
    await stubPushover(page, {
      returnAnswer: {
        status: 500,
        body: { title: 'Server Error', status: 500 },
      },
    });

    await page.goto(
      '/alerts/subscribed/?rand=abc&pushover_user_key=' + FAKE_KEY,
    );

    await expect(page.locator('#subscribed-result')).toContainText(
      'may not have been saved',
    );
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`has no blocking accessibility violations, ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await stubSignIn(page, 'crew');
      await stubPushover(page);
      await page.goto(
        `/alerts/subscribed/?rand=abc&pushover_user_key=${FAKE_KEY}`,
      );
      await expect(page.locator('#subscribed-result')).toContainText(
        'You are subscribed',
      );

      await expectNoBlockingAxeViolations(page);
    });
  }
});
