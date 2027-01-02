/*
 * Module Name
 *
 *      our-story.spec.ts
 *
 * Reference
 *
 *      docs/architecture/site/public-files-site.md section 3
 *
 * Abstract
 *
 *      Tests: the Our story photo carousel over the built-in photo (Swiper
 *      coverflow: the photos, the dots, Pause, focus, reduced motion, the
 *      fallback). CI has no API or storage: the token route and the photo files
 *      are stubbed here.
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
  stubSignIn,
  test,
} from './support';

// A 1x1 PNG, so the photos load without any storage behind them.
const PIXEL = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==',
  'base64',
);

async function stubFiles(
  page: Page,
  files: string[] | 'fail',
): Promise<string[]> {
  const asked: string[] = [];
  await page.route('**/api/public-files/token**', (route) => {
    asked.push(route.request().url());
    if (files === 'fail') {
      return route.fulfill({
        status: 500,
        json: { title: 'down', status: 500 },
      });
    }
    return route.fulfill({
      json: {
        baseUrl: '/site-files',
        token: '',
        expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
        files,
        selected: {},
      },
    });
  });
  await page.route('**/site-files/**', (route) =>
    route.fulfill({ status: 200, contentType: 'image/png', body: PIXEL }),
  );
  return asked;
}

function carousel(page: Page) {
  return page.locator('.our-story-carousel');
}

// The real slides, not the copies Swiper makes to fill the sides of a loop.
function slides(page: Page) {
  return carousel(page).locator('.swiper-slide:not(.swiper-slide-duplicate)');
}

function activeAlt(page: Page) {
  return carousel(page).locator('.swiper-slide-active img').first();
}

const BUILT_IN = /Navin and Shannon smiling in a selfie/;
// The photos turn every 5 seconds; give the next one time to arrive.
const TURNS = { timeout: 12_000 };

test.describe('Our story: the photo carousel', () => {
  test.beforeEach(async ({ page }) => {
    await stubSignIn(page, 'signedOut');
  });

  test('shows every photo in the folder, whatever it is called, sorted by name and described from the name, with a dot for each', async ({
    page,
  }) => {
    const asked = await stubFiles(page, [
      'zz-last.jpg',
      'IMG_0042.jpeg',
      '02-at-the-helm.webp',
      'readme.txt',
    ]);
    await page.goto('/our-story/');

    await expect(carousel(page)).toBeVisible();
    expect(new URL(asked[0] ?? '', 'http://x').searchParams.get('folder')).toBe(
      'our-story',
    );
    expect(
      new URL(asked[0] ?? '', 'http://x').searchParams.get('container'),
    ).toBe('site');
    // Hold the turning: Swiper moves slides in the DOM as it turns, so the
    // order is read by each slide's own index, with nothing moving.
    await page.getByRole('button', { name: 'Pause photos' }).click();
    await expect(
      page.getByRole('button', { name: 'Play photos' }),
    ).toBeVisible();
    // Sorted by name; the .txt is not a photo.
    await expect(slides(page)).toHaveCount(3);
    const byIndex = await slides(page).evaluateAll((all) =>
      all
        .map((slide, position) => ({
          index: Number(
            slide.getAttribute('data-swiper-slide-index') ?? position,
          ),
          alt: slide.querySelector('img')?.getAttribute('alt'),
        }))
        .sort((left, right) => left.index - right.index)
        .map((slide) => slide.alt),
    );
    expect(byIndex).toEqual(['at the helm', 'IMG 0042', 'zz last']);
    await expect(
      carousel(page).locator('.swiper-pagination-bullet'),
    ).toHaveCount(3);
  });

  test('turns by itself to the next photo', async ({ page }) => {
    await page.clock.install();
    await stubFiles(page, ['01-one.png', '02-two.png', '03-three.png']);
    await page.goto('/our-story/');

    const first = await activeAlt(page).getAttribute('alt');
    await page.clock.runFor(7_000);
    await expect(activeAlt(page)).not.toHaveAttribute(
      'alt',
      first ?? '',
      TURNS,
    );
  });

  test('Pause stops the turning, is reached by keyboard, and Play starts it again', async ({
    page,
  }) => {
    await page.clock.install();
    await stubFiles(page, ['01-one.png', '02-two.png', '03-three.png']);
    await page.goto('/our-story/');
    await expect(carousel(page)).toBeVisible();

    const pause = page.getByRole('button', { name: 'Pause photos' });
    await pause.focus();
    await page.keyboard.press('Enter');
    await expect(
      page.getByRole('button', { name: 'Play photos' }),
    ).toBeVisible();
    // Take focus off the button too, so only the Pause is holding it.
    await page
      .getByRole('button', { name: 'Play photos' })
      .evaluate((button) => {
        button.blur();
      });
    const before = await activeAlt(page).getAttribute('alt');
    await page.clock.runFor(7_000);
    await expect(activeAlt(page)).toHaveAttribute('alt', before ?? '');

    await page.getByRole('button', { name: 'Play photos' }).click();
    await page
      .getByRole('button', { name: 'Pause photos' })
      .evaluate((button) => {
        button.blur();
      });
    await page.clock.runFor(7_000);
    await expect(activeAlt(page)).not.toHaveAttribute(
      'alt',
      before ?? '',
      TURNS,
    );
  });

  test('keyboard focus inside the carousel also stops the turning', async ({
    page,
  }) => {
    await page.clock.install();
    await stubFiles(page, ['01-one.png', '02-two.png', '03-three.png']);
    await page.goto('/our-story/');
    await expect(carousel(page)).toBeVisible();

    await carousel(page).locator('.swiper-pagination-bullet').first().focus();
    // Whichever photo is showing when the focus lands (a slow load may have
    // turned one already) is the one that must stay.
    const before = await activeAlt(page).getAttribute('alt');
    await page.clock.runFor(7_000);

    await expect(activeAlt(page)).toHaveAttribute('alt', before ?? '');
  });

  test('a dot is a button that goes to its photo', async ({ page }) => {
    await stubFiles(page, ['01-one.png', '02-two.png', '03-three.png']);
    await page.goto('/our-story/');
    await expect(carousel(page)).toBeVisible();

    await carousel(page).locator('.swiper-pagination-bullet').nth(2).click();

    await expect(activeAlt(page)).toHaveAttribute('alt', 'three');
  });

  test('two photos work without a loop, with Pause', async ({ page }) => {
    await page.clock.install();
    await stubFiles(page, ['01-one.png', '02-two.png']);
    await page.goto('/our-story/');
    await expect(slides(page)).toHaveCount(2);
    await expect(carousel(page).locator('.swiper-slide-duplicate')).toHaveCount(
      0,
    );
    await expect(
      page.getByRole('button', { name: 'Pause photos' }),
    ).toBeVisible();
    await page.clock.runFor(7_000);
    await expect(activeAlt(page)).toHaveAttribute('alt', 'two', TURNS);
  });

  test('one photo is shown plain with no dots and no Pause', async ({
    page,
  }) => {
    await stubFiles(page, ['only-one.jpg']);
    await page.goto('/our-story/');

    await expect(slides(page)).toHaveCount(1);
    await expect(activeAlt(page)).toHaveAttribute('alt', 'only one');
    await expect(
      carousel(page).locator('.swiper-pagination-bullet'),
    ).toHaveCount(0);
    await expect(page.getByRole('button', { name: /photos$/ })).toHaveCount(0);
  });

  test('reduced motion has no tilt, no turning and no Pause, and the dots still work', async ({
    page,
  }) => {
    await page.clock.install();
    await page.emulateMedia({ reducedMotion: 'reduce' });
    await stubFiles(page, ['01-one.png', '02-two.png', '03-three.png']);
    await page.goto('/our-story/');

    await expect(activeAlt(page)).toHaveAttribute('alt', 'one');
    await expect(carousel(page).locator('.swiper-3d')).toHaveCount(0);
    await expect(page.getByRole('button', { name: /photos$/ })).toHaveCount(0);
    await page.clock.runFor(7_000);
    await expect(activeAlt(page)).toHaveAttribute('alt', 'one');
    await carousel(page).locator('.swiper-pagination-bullet').nth(1).click();
    await expect(activeAlt(page)).toHaveAttribute('alt', 'two');
  });

  test('keeps the built-in photo when the folder is empty', async ({
    page,
  }) => {
    await stubFiles(page, []);
    await page.goto('/our-story/');
    await page.waitForLoadState('networkidle');

    await expect(page.getByRole('img', { name: BUILT_IN })).toBeVisible();
    await expect(carousel(page)).toHaveCount(0);
  });

  test('keeps the built-in photo, and the whole page, when the route fails', async ({
    page,
  }) => {
    await stubFiles(page, 'fail');
    await page.goto('/our-story/');
    await page.waitForLoadState('networkidle');

    await expect(page.getByRole('img', { name: BUILT_IN })).toBeVisible();
    await expect(page.getByRole('heading', { name: 'The crew' })).toBeVisible();
    await expect(carousel(page)).toHaveCount(0);
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`has no blocking axe violations with the carousel showing, ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme });
      await stubFiles(page, ['01-one.png', '02-two.png', '03-three.png']);
      await page.goto('/our-story/');
      await expect(carousel(page)).toBeVisible();
      await expect(slides(page)).toHaveCount(3);

      await expectNoBlockingAxeViolations(page);
    });
  }
});
