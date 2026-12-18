/*
 * Module Name
 *
 *      logbook-dialogs.spec.ts
 *
 * Abstract
 *
 *      The Edit project dialog sits in the middle of the viewport, desktop and
 *      phone (Tailwind preflight once pinned it top left).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page } from '@playwright/test';
import {
  SAMPLE_NOW,
  sampleDetails,
  sampleList,
  sampleSettings,
} from '../unit/components/logbook/data/fixtures';
import { expect, stubSignIn, test } from './support';

const API = '/api/vessels/nasha';

async function stub(page: Page) {
  await page.clock.setFixedTime(SAMPLE_NOW);
  const details = sampleDetails('owner');
  await page.route('**/api/**', async (route) => {
    const path = new URL(route.request().url()).pathname;
    let body: unknown = { status: 404, title: 'Not Found' };
    let status = 404;
    if (path === `${API}/logbook/settings`) {
      body = sampleSettings('owner');
      status = 200;
    } else if (path === `${API}/projects`) {
      body = sampleList('owner');
      status = 200;
    } else {
      const detail = details.find((item) =>
        path.endsWith(`/projects/${item.project.id}`),
      );
      if (detail !== undefined && route.request().method() === 'GET') {
        body = detail;
        status = 200;
      }
    }
    await route.fulfill({
      status,
      contentType: 'application/json',
      body: JSON.stringify(body),
    });
  });
  await stubSignIn(page, 'owner');
}

const viewports = [
  { name: 'desktop', width: 1280, height: 800 },
  { name: 'phone', width: 390, height: 664 },
];

for (const viewport of viewports) {
  test(`Edit project dialog is centered on ${viewport.name}`, async ({
    page,
  }) => {
    await page.setViewportSize({
      width: viewport.width,
      height: viewport.height,
    });
    await stub(page);
    await page.goto('/logbook/project/?id=watermaker');
    await page.getByRole('button', { name: 'Edit project' }).click();
    const dialog = page.getByRole('dialog', { name: 'Edit project' });
    await expect(dialog).toBeVisible();

    const box = await dialog.boundingBox();
    if (box === null) {
      throw new Error('The dialog has no bounding box.');
    }
    const { x, y, width, height } = box;
    expect(x).toBeGreaterThanOrEqual(0);
    expect(y).toBeGreaterThanOrEqual(0);
    expect(x + width).toBeLessThanOrEqual(viewport.width);
    expect(y + height).toBeLessThanOrEqual(viewport.height);
    expect(Math.abs(x + width / 2 - viewport.width / 2)).toBeLessThan(3);
    expect(Math.abs(y + height / 2 - viewport.height / 2)).toBeLessThan(3);
  });
}
