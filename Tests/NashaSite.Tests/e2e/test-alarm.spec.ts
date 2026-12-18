/*
 * Module Name
 *
 *      test-alarm.spec.ts
 *
 * Abstract
 *
 *      The Test alarm row on the Owner's settings page, against a stubbed /api:
 *      CI has no API behind the site. The server rings real phones; here the
 *      whole conversation is made up (names only, as the server sends them).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page, Route } from '@playwright/test';
import {
  sampleChanges,
  sampleFinishedTestAlarm,
  sampleFinishedWithEmailOnly,
  sampleFinishedWithNotRung,
  sampleResponse,
  sampleRunningTestAlarm,
} from '../unit/components/admin/settings/fixtures';
import {
  expect,
  expectNoBlockingAxeViolations,
  stubSignIn,
  test,
  waitForAccount,
} from './support';

type Phase = 'idle' | 'running' | 'finished';

interface AlarmStub {
  posts: unknown[];
  setPhase: (next: Phase) => void;
}

interface StubOptions {
  // What the POST answers instead of starting a test.
  refuse?: { status: number; title: string; detail: string };
  // The test is already running when the page opens.
  running?: boolean;
}

async function stubAlarm(
  page: Page,
  options: StubOptions = {},
): Promise<AlarmStub> {
  let phase: Phase = options.running ? 'running' : 'idle';
  const stub: AlarmStub = {
    posts: [],
    setPhase: (next) => {
      phase = next;
    },
  };
  const answer = () => ({
    current:
      phase === 'running'
        ? sampleRunningTestAlarm
        : phase === 'finished'
          ? sampleFinishedTestAlarm
          : null,
    previous:
      phase === 'idle'
        ? []
        : phase === 'finished'
          ? []
          : [sampleFinishedTestAlarm],
    cooldownSeconds: 120,
  });
  await page.route('**/api/alerts/test', async (route: Route) => {
    if (route.request().method() === 'POST') {
      stub.posts.push(route.request().postDataJSON());
      if (options.refuse) {
        const { status, title, detail } = options.refuse;
        return route.fulfill({
          status,
          contentType: 'application/problem+json',
          json: { title, status, detail },
        });
      }
      phase = 'running';
    }
    return route.fulfill({ json: answer() });
  });
  return stub;
}

async function stubSettings(page: Page): Promise<void> {
  await page.route('**/api/settings**', async (route: Route) => {
    const url = new URL(route.request().url());
    if (url.pathname === '/api/settings') {
      return route.fulfill({ json: sampleResponse() });
    }
    if (url.pathname === '/api/settings/changes') {
      return route.fulfill({ json: { changes: sampleChanges } });
    }
    return route.fulfill({ status: 404, json: { title: 'Not Found' } });
  });
}

// Opens Alerts and devices as the Owner and returns the Test alarm row.
async function openRow(page: Page) {
  await stubSignIn(page, 'owner');
  await stubSettings(page);
  await page.goto('/admin/');
  await waitForAccount(page, 'owner');
  const phone = (page.viewportSize()?.width ?? 1280) < 768;
  if (phone) {
    await page
      .getByRole('button', { name: 'Alerts and devices', exact: true })
      .first()
      .click();
  } else {
    await page
      .getByRole('navigation', { name: 'Settings categories' })
      .getByRole('button', { name: 'Alerts and devices', exact: true })
      .click();
  }
  return page.locator('#settings-row-Nasha-Alerts-SendTest');
}

test.describe('Test alarm row, desktop', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  test('shows a working button and no results yet, and the weekly test stays Coming soon', async ({
    page,
  }) => {
    await stubAlarm(page);
    const row = await openRow(page);

    await expect(
      row.getByRole('button', { name: 'Send test alarm now' }),
    ).toBeEnabled();
    await expect(
      row.getByText('No test alarm has been sent yet.'),
    ).toBeVisible();
    await expect(row.getByText('Coming soon')).toHaveCount(0);
    await expect(
      page
        .locator('#settings-row-Nasha-Alerts-WeeklyTest')
        .getByText('Coming soon'),
    ).toBeVisible();
  });

  test('asks first, sends nothing on Cancel, and sends the confirmed request on Ring the phones', async ({
    page,
  }) => {
    const alarm = await stubAlarm(page);
    const row = await openRow(page);

    await row.getByRole('button', { name: 'Send test alarm now' }).click();
    await expect(
      row.getByText(/ring the phones of everyone on the alert list/),
    ).toBeVisible();
    await row.getByRole('button', { name: 'Cancel' }).click();
    await expect(row.getByText(/ring the phones of everyone/)).toHaveCount(0);
    expect(alarm.posts).toEqual([]);

    await row.getByRole('button', { name: 'Send test alarm now' }).click();
    await row.getByRole('button', { name: 'Ring the phones' }).click();

    await expect(row.getByText('Running now')).toBeVisible();
    await expect(row.getByText(/Ada/).first()).toBeVisible();
    // The boat's zone (New York in the sample settings): 17:00 UTC is noon.
    const running = row.getByRole('region', { name: 'Test alarm running' });
    await expect(running.getByText(/acknowledged at 12:00/)).toBeVisible();
    await expect(running.getByText('rung, not acknowledged yet')).toBeVisible();
    await expect(
      row.getByRole('button', { name: 'Send test alarm now' }),
    ).toBeDisabled();
    expect(alarm.posts).toEqual([{ confirm: true }]);
  });

  test('follows a running test until it ends and then lists it in the last results', async ({
    page,
  }) => {
    const alarm = await stubAlarm(page, { running: true });
    const row = await openRow(page);
    await expect(row.getByText('Running now')).toBeVisible();

    alarm.setPhase('finished');

    // The page looks again every few seconds; the earlier test is already
    // listed while this one runs.
    await expect(row.getByText('Running now')).toHaveCount(0, {
      timeout: 20_000,
    });
    await expect(row.getByText('Last results')).toBeVisible();
    await expect(
      row.getByText(/1 of 2 acknowledged. No acknowledgement from Ben./),
    ).toBeVisible();
    await expect(row.getByText('did not acknowledge')).toBeVisible();
    await expect(
      row.getByRole('button', { name: 'Send test alarm now' }),
    ).toBeEnabled();
  });

  test('names a listed person who was not rung, with the reason', async ({
    page,
  }) => {
    await page.route('**/api/alerts/test', (route: Route) =>
      route.fulfill({
        json: {
          current: sampleFinishedWithNotRung,
          previous: [],
          cooldownSeconds: 120,
        },
      }),
    );
    const row = await openRow(page);

    await expect(row.getByText(/Not rung: Lars\./)).toBeVisible();
    await expect(
      row.getByText('could not be rung: No longer on the team.'),
    ).toBeVisible();
    await expect(
      row.getByRole('button', { name: 'Send test alarm now' }),
    ).toBeEnabled();
  });

  test('names an email-only person as not rung and the result still says everyone acknowledged', async ({
    page,
  }) => {
    await page.route('**/api/alerts/test', (route: Route) =>
      route.fulfill({
        json: {
          current: sampleFinishedWithEmailOnly,
          previous: [],
          cooldownSeconds: 120,
        },
      }),
    );
    const row = await openRow(page);

    await expect(
      row.getByText(/Everyone acknowledged the test alarm\./),
    ).toBeVisible();
    await expect(
      row.getByText('Lars: email only, not rung.', { exact: false }),
    ).toBeVisible();
    await expect(row.getByText('@')).toHaveCount(0);
  });

  test("shows the server's own words when it refuses", async ({ page }) => {
    await stubAlarm(page, {
      refuse: {
        status: 400,
        title: 'Bad Request',
        detail:
          'Nobody on the alert list has a working Pushover subscription, so no test alarm was sent.',
      },
    });
    const row = await openRow(page);

    await row.getByRole('button', { name: 'Send test alarm now' }).click();
    await row.getByRole('button', { name: 'Ring the phones' }).click();

    await expect(
      row.getByText(
        'Nobody on the alert list has a working Pushover subscription, so no test alarm was sent.',
      ),
    ).toBeVisible();
    await expect(
      row.getByRole('button', { name: 'Send test alarm now' }),
    ).toBeEnabled();
  });

  test('says a test is already running when the server answers 409', async ({
    page,
  }) => {
    await stubAlarm(page, {
      refuse: {
        status: 409,
        title: 'Conflict',
        detail: 'A test alarm is already running. Wait for it to finish.',
      },
    });
    const row = await openRow(page);

    await row.getByRole('button', { name: 'Send test alarm now' }).click();
    await row.getByRole('button', { name: 'Ring the phones' }).click();

    await expect(
      row.getByText('A test alarm is already running. Wait for it to finish.'),
    ).toBeVisible();
  });

  test('can be reached and used from the keyboard', async ({ page }) => {
    const alarm = await stubAlarm(page);
    const row = await openRow(page);

    await row.getByRole('button', { name: 'Send test alarm now' }).focus();
    await page.keyboard.press('Enter');
    await expect(
      row.getByRole('button', { name: 'Ring the phones' }),
    ).toBeVisible();
    await row.getByRole('button', { name: 'Ring the phones' }).focus();
    await page.keyboard.press('Enter');

    await expect(row.getByText('Running now')).toBeVisible();
    expect(alarm.posts).toEqual([{ confirm: true }]);
  });
});

for (const scheme of ['light', 'dark'] as const) {
  test.describe(`Test alarm row, ${scheme} theme`, () => {
    test.use({ viewport: { width: 1280, height: 800 } });

    test(`has no serious accessibility violations while a test runs and with the last results (${scheme})`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme: scheme });
      await stubAlarm(page, { running: true });
      const row = await openRow(page);
      await expect(row.getByText('Running now')).toBeVisible();
      await expect(row.getByText('Last results')).toBeVisible();

      await expectNoBlockingAxeViolations(page);
    });

    test(`has no serious accessibility violations in the confirmation (${scheme})`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme: scheme });
      await stubAlarm(page);
      const row = await openRow(page);
      await row.getByRole('button', { name: 'Send test alarm now' }).click();
      await expect(
        row.getByText(/ring the phones of everyone on the alert list/),
      ).toBeVisible();

      await expectNoBlockingAxeViolations(page);
    });
  });
}

test.describe('Test alarm row, phone', () => {
  test.use({ viewport: { width: 390, height: 800 } });

  test('works on a phone', async ({ page }) => {
    await stubAlarm(page, { running: true });
    const row = await openRow(page);

    await expect(row.getByText('Running now')).toBeVisible();
    await expectNoBlockingAxeViolations(page);
  });
});
