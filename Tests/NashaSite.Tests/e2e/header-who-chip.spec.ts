/*
 * Module Name
 *
 *      header-who-chip.spec.ts
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md section 7.3
 *
 * Abstract
 *
 *      Tests: no shift of the theme toggle across the swap, ${colorScheme},
 *      ${String(viewport.width)} px.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page } from '@playwright/test';
import {
  accountButton,
  expect,
  expectNoBlockingAxeViolations,
  ignoreApi,
  personName,
  stubSignIn,
  test,
  waitForAccount,
} from './support';

// After a tab click the header draws a same-size chip with the remembered name
// at first paint, so the theme toggle never moves when /.auth/me answers.
// Samples every animation frame.
interface Frame {
  chip: { left: number; width: number } | null;
  button: { left: number; width: number } | null;
  signInVisible: boolean;
  toggleLeft: number | null;
  fontsLoaded: number;
}

async function installSampler(page: Page): Promise<void> {
  await page.addInitScript(() => {
    const frames: Frame[] = [];
    (window as unknown as { __frames: Frame[] }).__frames = frames;
    const box = (element: Element | null) => {
      if (!element) return null;
      const rect = element.getBoundingClientRect();
      const style = getComputedStyle(element);
      const shown =
        rect.width > 0 &&
        style.display !== 'none' &&
        style.visibility === 'visible';
      return shown ? { left: rect.left, width: rect.width } : null;
    };
    const sample = () => {
      const toggle = document.querySelector('.theme-toggle');
      if (toggle) {
        frames.push({
          chip: box(document.querySelector('[data-account-placeholder]')),
          button: box(document.querySelector('button[aria-controls]')),
          signInVisible:
            box(document.querySelector('a[data-account-checking]')) !== null ||
            box(document.querySelector('header a[href*="/.auth/login"]')) !==
              null,
          toggleLeft: toggle.getBoundingClientRect().left,
          fontsLoaded: [...document.fonts].filter(
            (font) => font.status === 'loaded',
          ).length,
        });
      }
      if (frames.length < 400) requestAnimationFrame(sample);
    };
    requestAnimationFrame(sample);
  });
}

async function frames(page: Page): Promise<Frame[]> {
  return page.evaluate(
    () => (window as unknown as { __frames: Frame[] }).__frames,
  );
}

for (const colorScheme of ['light', 'dark'] as const) {
  for (const viewport of [
    { width: 1280, height: 800 },
    { width: 375, height: 800 },
  ]) {
    test(`no shift of the theme toggle across the swap, ${colorScheme}, ${String(viewport.width)} px`, async ({
      page,
    }) => {
      await page.setViewportSize(viewport);
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await stubSignIn(page, 'crew', { authMeMs: 600 });
      await ignoreApi(page, '**/api/vessels/**'); // the logbook page asks; only the header is measured
      await page.goto('/');
      await waitForAccount(page, 'crew');
      await installSampler(page);

      for (const path of ['/logbook/', '/account/', '/']) {
        await page.goto(path);
        await expect(accountButton(page)).toBeVisible();
        // The sampler runs on animation frames, which a busy machine delivers
        // late: wait for the swap to be recorded.
        await expect
          .poll(async () =>
            (await frames(page)).some((frame) => frame.button !== null),
          )
          .toBe(true);
        const seen = await frames(page);
        const firstChip = seen.findIndex((frame) => frame.chip !== null);
        const firstButton = seen.findIndex((frame) => frame.button !== null);
        // Frames before the chip exist only while the page is still being
        // parsed (no first paint yet).
        expect(firstChip, `chip drawn on ${path}`).toBeGreaterThanOrEqual(0);
        expect(firstButton, `button drawn on ${path}`).toBeGreaterThan(
          firstChip,
        );
        const swap = seen.slice(firstChip);
        // From the first chip frame to the swap there is always a chip, and
        // Sign in never shows.
        expect(
          swap
            .slice(0, firstButton - firstChip)
            .every((frame) => frame.chip !== null),
        ).toBe(true);
        expect(swap.some((frame) => frame.signInVisible)).toBe(false);

        // A web font arriving swaps text widths (3 px on macOS, about 20 px on
        // Linux's wider fallback font; seen in CI on a cold /logbook/) and is
        // not the chip swap. So compare each frame only with the previous one
        // when no font arrived between them: nothing else may move the toggle.
        let before: Frame | undefined;
        for (const [frameIdx, frame] of swap.entries()) {
          if (before?.fontsLoaded === frame.fontsLoaded) {
            expect(
              Math.abs((frame.toggleLeft ?? 0) - (before.toggleLeft ?? 0)),
              `toggle moved between frames ${String(frameIdx - 1)} and ${String(frameIdx)} on ${path}`,
            ).toBeLessThanOrEqual(0.5);
          }
          before = frame;
        }
        // The swap frame itself must come after the fonts settled, or its check
        // would prove nothing.
        expect(
          seen[firstButton]?.fontsLoaded,
          `font arrived with the swap on ${path}`,
        ).toBe(seen[firstButton - 1]?.fontsLoaded);
        const lastChip = seen[firstButton - 1];
        const button = seen[firstButton];
        expect(button?.toggleLeft).toBeCloseTo(lastChip?.toggleLeft ?? -1, 0);
        expect(button?.button?.width).toBeCloseTo(
          lastChip?.chip?.width ?? -1,
          0,
        );
        expect(button?.button?.left).toBeCloseTo(lastChip?.chip?.left ?? -1, 0);
      }
    });
  }
}

test('the chip shows the remembered name, is hidden from assistive tech and not focusable', async ({
  page,
}) => {
  await stubSignIn(page, 'crew', { authMeMs: 1500 });
  await ignoreApi(page, '**/api/vessels/**'); // the logbook page asks; only the header is checked
  await page.goto('/');
  await waitForAccount(page, 'crew');
  await page.goto('/logbook/', { waitUntil: 'commit' });

  const chip = page.locator('[data-account-placeholder]');
  await expect(chip).toBeVisible();
  await expect(chip).toContainText(personName('crew'));
  await expect(chip).toHaveAttribute('aria-hidden', 'true');
  await expect(chip.locator('a, button, [tabindex]')).toHaveCount(0);
  await expectNoBlockingAxeViolations(page);
  await expect(accountButton(page)).toBeVisible();
  await expect(chip).toBeHidden();
});

test('signed out: nothing remembered, so Sign in shows and no chip is drawn', async ({
  page,
}) => {
  await stubSignIn(page, 'signedOut');
  await page.goto('/');
  await page.waitForLoadState('networkidle');
  await expect(
    page.getByRole('link', { name: 'Sign in', exact: true }),
  ).toBeVisible();
  await expect(page.locator('[data-account-placeholder]')).toBeHidden();
});
