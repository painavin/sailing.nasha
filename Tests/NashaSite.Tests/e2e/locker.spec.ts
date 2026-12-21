/*
 * Module Name
 *
 *      locker.spec.ts
 *
 * Reference
 *
 *      docs/architecture/site/locker.md section 7
 *
 * Abstract
 *
 *      The Captain's Locker against a stubbed /api: the list of guide cards
 *      A to Z and what it asks for, a card opening its sheet, the sheet's
 *      banner, footer line and Print button, an unreadable guide as "not
 *      found", the Boat page card, the Write a guide link for an Editor only,
 *      keyboard use, and axe in both themes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page } from '@playwright/test';
import {
  expect,
  expectNoBlockingAxeViolations,
  postToWire,
  stubSignIn,
  test,
} from './support';

const JOURNAL = '**/api/vessels/nasha/journal**';

interface Guide {
  postId: string;
  kind: string;
  state: string;
  body: string;
  audience: string;
  media: unknown[];
  createdAt: string;
  updatedAt: string;
  publishedAt: string;
}

function body(title: string, summary: string): string {
  return JSON.stringify({
    type: 'doc',
    content: [
      {
        type: 'heading',
        attrs: { level: 1 },
        content: [{ type: 'text', text: title }],
      },
      { type: 'paragraph', content: [{ type: 'text', text: summary }] },
      {
        type: 'callout',
        attrs: { variant: 'gold' },
        content: [
          {
            type: 'paragraph',
            content: [{ type: 'text', text: 'Know your radio.' }],
          },
        ],
      },
    ],
  });
}

function guide(postId: string, title: string, summary = 'Call on 16.'): Guide {
  return {
    postId,
    kind: 'guide',
    state: 'Published',
    body: body(title, summary),
    audience: 'Public',
    media: [],
    createdAt: '2026-12-14T15:00:00Z',
    updatedAt: '2026-12-14T15:00:00Z',
    publishedAt: '2026-12-14T15:00:00Z',
  };
}

// Records each request's query; a null answer is the 404 of an unreadable
// post.
async function stubLocker(
  page: Page,
  answer: (query: URLSearchParams) => Guide[] | null,
) {
  const asked: URLSearchParams[] = [];
  await page.route(JOURNAL, (route) => {
    const query = new URL(route.request().url()).searchParams;
    asked.push(query);
    const posts = answer(query);
    if (posts === null) {
      return route.fulfill({
        status: 404,
        contentType: 'application/problem+json',
        body: JSON.stringify({ status: 404, title: 'Not found' }),
      });
    }
    return route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({ posts: posts.map((entry) => postToWire(entry)) }),
    });
  });
  return asked;
}

const SAFETY = guide('G2', 'Safety briefing');
const ANCHORING = guide('G1', 'Anchoring');
const RADIO = guide('G3', 'Radio emergency protocol');
const GUIDES = [SAFETY, ANCHORING, RADIO];

test.describe('Captain’s Locker list', () => {
  test('asks for the guide kind and draws one card per guide, A to Z', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    const asked = await stubLocker(page, () => GUIDES);
    await page.goto('/locker/');
    await expect(
      page.getByRole('heading', { level: 1, name: 'Captain’s Locker' }),
    ).toBeVisible();
    const titles = page.getByRole('article').getByRole('heading', { level: 2 });
    await expect(titles).toHaveText([
      'Anchoring',
      'Radio emergency protocol',
      'Safety briefing',
    ]);
    expect(asked[0]?.get('kind')).toBe('guide');
    expect(asked[0]?.get('limit')).toBe('20');
  });

  test('opens a card on its sheet page', async ({ page }) => {
    await stubSignIn(page, 'signedOut');
    await stubLocker(page, (query) =>
      query.get('postId') === 'G1' ? [ANCHORING] : GUIDES,
    );
    await page.goto('/locker/');
    await page.getByRole('link', { name: 'Anchoring' }).click();
    await expect(page).toHaveURL('/locker/guide/?id=G1');
    await expect(
      page.getByRole('heading', { level: 1, name: 'Anchoring' }),
    ).toBeVisible();
  });

  test('says there are no guides yet', async ({ page }) => {
    await stubSignIn(page, 'signedOut');
    await stubLocker(page, () => []);
    await page.goto('/locker/');
    await expect(page.getByText('No guides yet')).toBeVisible();
  });

  test('says the guides could not be loaded, and tries again', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    let calls = 0;
    await page.route(JOURNAL, (route) => {
      calls += 1;
      if (calls === 1) {
        return route.fulfill({
          status: 500,
          contentType: 'application/problem+json',
          body: JSON.stringify({ status: 500, title: 'Error' }),
        });
      }
      return route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          posts: [postToWire(guide('G1', 'Anchoring'))],
        }),
      });
    });
    await page.goto('/locker/');
    await expect(
      page.getByText('The guides could not be loaded.'),
    ).toBeVisible();
    await page.getByRole('button', { name: 'Try again' }).click();
    await expect(page.getByRole('link', { name: 'Anchoring' })).toBeVisible();
  });

  for (const state of ['signedOut', 'crew', 'editor', 'owner'] as const) {
    test(`shows Write a guide to Editor and Owner only (${state})`, async ({
      page,
    }) => {
      await stubSignIn(page, state);
      await stubLocker(page, () => GUIDES);
      await page.goto('/locker/');
      const link = page.getByRole('link', { name: 'Write a guide' });
      if (state === 'editor' || state === 'owner') {
        await expect(link).toBeVisible();
        await expect(link).toHaveAttribute('href', '/journal/edit/?new=guide');
      } else {
        await expect(link).toBeHidden();
      }
    });
  }

  test('is reached from the Boat page card, and works by keyboard', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    await stubLocker(page, () => GUIDES);
    await page.goto('/the-boat/');
    await page.getByRole('link', { name: 'Open the Captain’s Locker' }).click();
    await expect(page).toHaveURL('/locker/');
    const first = page.getByRole('link', { name: 'Anchoring' });
    await expect(first).toBeVisible();
    await first.focus();
    await expect(first).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL('/locker/guide/?id=G1');
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`has no blocking accessibility violations, ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await stubSignIn(page, 'signedOut');
      await stubLocker(page, () => GUIDES);
      await page.goto('/locker/');
      await expect(page.getByRole('link', { name: 'Anchoring' })).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });
  }
});

test.describe('Guide sheet', () => {
  test('draws the banner, the text, the footer line and a Print button', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    const asked = await stubLocker(page, () => [RADIO]);
    await page.goto('/locker/guide/?id=G3');
    await expect(
      page.getByRole('heading', { level: 1, name: 'Radio emergency protocol' }),
    ).toBeVisible();
    await expect(page.getByText('Call on 16.')).toBeVisible();
    await expect(page.getByText('Know your radio.')).toBeVisible();
    await expect(
      page.getByText('sailingnasha.com · Keep this sheet aboard'),
    ).toBeVisible();
    await expect(
      page.getByRole('button', { name: 'Print this sheet' }),
    ).toBeVisible();
    expect(asked[0]?.get('postId')).toBe('G3');
  });

  test('hides the site header, the footer and the buttons when printed', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    await stubLocker(page, () => [RADIO]);
    await page.goto('/locker/guide/?id=G3');
    await expect(
      page.getByRole('button', { name: 'Print this sheet' }),
    ).toBeVisible();
    await page.emulateMedia({ media: 'print' });
    await expect(page.locator('#site-header')).toBeHidden();
    await expect(page.locator('body > footer')).toBeHidden();
    await expect(
      page.getByRole('button', { name: 'Print this sheet' }),
    ).toBeHidden();
    await expect(page.locator('.sheet-banner')).toBeVisible();
  });

  test('says it cannot find a guide the server answers 404 for', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    await stubLocker(page, () => null);
    await page.goto('/locker/guide/?id=NOPE');
    await expect(
      page.getByRole('heading', { name: 'We can’t find that guide' }),
    ).toBeVisible();
    await expect(
      page.getByRole('link', { name: 'Back to the Captain’s Locker' }),
    ).toHaveAttribute('href', '/locker/');
  });

  test('says it cannot find a post that is not a guide', async ({ page }) => {
    await stubSignIn(page, 'signedOut');
    await stubLocker(page, () => [{ ...guide('B1', 'A blog'), kind: 'blog' }]);
    await page.goto('/locker/guide/?id=B1');
    await expect(
      page.getByRole('heading', { name: 'We can’t find that guide' }),
    ).toBeVisible();
  });

  test('says it cannot find a guide with no id in the address', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    await page.goto('/locker/guide/');
    await expect(
      page.getByRole('heading', { name: 'We can’t find that guide' }),
    ).toBeVisible();
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`has no blocking accessibility violations, ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await stubSignIn(page, 'signedOut');
      await stubLocker(page, () => [RADIO]);
      await page.goto('/locker/guide/?id=G3');
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });
  }
});
