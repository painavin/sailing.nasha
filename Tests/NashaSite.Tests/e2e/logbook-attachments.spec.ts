/*
 * Module Name
 *
 *      logbook-attachments.spec.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/logbook/photos-and-attachments.md section 2
 *      docs/architecture/logbook/photos-and-attachments.md section 5
 *
 * Abstract
 *
 *      Photos, PDFs and links on a note, end to end against NashaWeb in Local
 *      mode, which serves the built site, the logbook API and the signed
 *      /api/local-media links that stand in for blob storage.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Run: Nasha__Environment=Local ASPNETCORE_URLS=http://localhost:7181 dotnet
// run --project Apps/NashaWeb E2E_BASE_URL=http://localhost:7181 pnpm exec
// playwright test e2e/logbook-attachments.spec.ts
import type { Page } from '@playwright/test';
import exifr from 'exifr';
import sharp from 'sharp';
import { expect, expectNoBlockingAxeViolations, test } from './support';

// exifr is CommonJS: Node's ESM loader (Playwright) has no named exports for
// it.
const { gps } = exifr;

const API = '/api/vessels/nasha';
const VIDEO = 'dQw4w9WgXcQ';

test.skip(
  !process.env.E2E_BASE_URL,
  'Needs NashaWeb in Local mode: set E2E_BASE_URL to it (for example http://localhost:7181).',
);

async function photoFile(name = 'IMG_0001.jpg', width = 1600, height = 1200) {
  const buffer = await sharp({
    create: {
      width,
      height,
      channels: 3,
      background: { r: 30, g: 90, b: 160 },
    },
  })
    .jpeg()
    .withMetadata({ orientation: 1 })
    .withExif({
      IFD2: {
        DateTimeOriginal: '2026:12:03 18:02:11',
        OffsetTimeOriginal: '-05:00',
      },
      IFD3: {
        GPSLatitudeRef: 'N',
        GPSLatitude: '24/1 33/1 0/1',
        GPSLongitudeRef: 'W',
        GPSLongitude: '81/1 48/1 0/1',
      },
    })
    .toBuffer();
  return { name, mimeType: 'image/jpeg', buffer };
}

const pdfFile = (name = 'manual.pdf') => ({
  name,
  mimeType: 'application/pdf',
  buffer: Buffer.from('%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n'),
});

async function signIn(page: Page, user: 'owner' | 'editor' | 'crew') {
  await page.goto(`/.auth/login/dev?user=${user}`);
}

// Each test makes its own project, so they never meet.
async function newProject(page: Page): Promise<string> {
  const title = `Attach test ${String(Date.now())}-${String(Math.floor(Math.random() * 1e6))}`;
  const response = await page.request.post(`${API}/projects`, {
    data: {
      title,
      description: null,
      category: 'Plumbing',
      priority: 'Normal',
      status: 'Active',
      blockedReason: null,
      startDate: null,
      completedDate: null,
      dueDate: null,
      money: null,
    },
  });
  expect(response.ok()).toBe(true);
  return ((await response.json()) as { id: string }).id;
}

async function attach(
  page: Page,
  entry: RegExp,
  file?: Parameters<Page['setInputFiles']>[1],
) {
  await page.getByRole('button', { name: /^Attach/ }).click();
  if (file === undefined) {
    await page.getByRole('menuitem', { name: entry }).click();
    return;
  }
  const chooser = page.waitForEvent('filechooser');
  await page.getByRole('menuitem', { name: entry }).click();
  await (await chooser).setFiles(file);
}

async function writeNote(page: Page, projectId: string, text: string) {
  await page.goto(`/logbook/project/?id=${projectId}`);
  await page.getByRole('button', { name: 'Add note' }).click();
  await page.getByLabel('New note').fill(text);
}

test.describe('note attachments', () => {
  test('a photo, a PDF and a link in one note: grid, viewer, PDF link, no location in the file', async ({
    page,
  }) => {
    await signIn(page, 'owner');
    const projectId = await newProject(page);
    await writeNote(
      page,
      projectId,
      'Seal kit fitted. Manual: https://example.com/manual.',
    );

    await attach(page, /Choose photos/, await photoFile());
    await expect(
      page.getByText(/Resized to \d+ KB\. Location data kept in the photo\./),
    ).toBeVisible();
    await page.getByLabel(/^Caption, optional/).fill('Saildrive seal');
    await page.getByLabel(/Receipt or invoice/).check();
    await attach(page, /PDF or document/, pdfFile());
    await expect(page.getByText(/^PDF, /)).toBeVisible();
    await attach(page, /Link/);
    await page
      .getByLabel('Link address (https only)')
      .fill(`https://youtu.be/${VIDEO}`);
    await page.getByRole('button', { name: /Add a title/ }).click();
    await page.getByLabel('Title, optional').fill('Seal video');
    await page.getByRole('button', { name: 'Save note' }).click();

    const entry = page.locator('.lb-entry').first();
    const tile = entry.getByRole('button', {
      name: /Open photo 1 of 1: Saildrive seal/,
    });
    await expect(tile).toBeVisible();
    await expect(tile.locator('img')).toHaveAttribute(
      'src',
      /\/api\/local-media\//,
    );
    await expect(
      entry.getByText('Money', { exact: false }).first(),
    ).toBeVisible();
    // The pasted address in the text is a plain, safe link; the typed YouTube
    // link has Play video.
    await expect(
      entry.getByRole('link', { name: /example\.com\/manual/ }),
    ).toHaveAttribute('rel', 'noopener noreferrer nofollow');
    await expect(entry.getByRole('link', { name: /Open PDF/ })).toHaveAttribute(
      'href',
      /\/api\/local-media\//,
    );
    await expect(entry.getByRole('link', { name: /Open PDF/ })).toHaveAttribute(
      'rel',
      'noopener',
    );
    await expect(
      entry.getByRole('button', { name: /^Play video/ }),
    ).toBeVisible();

    // The stored file is a fresh JPEG that keeps the original EXIF, GPS
    // included.
    const src = (await tile.locator('img').getAttribute('src')) ?? '';
    const stored = await page.request.get(src);
    const bytes = await stored.body();
    expect(bytes[0]).toBe(0xff);
    expect(bytes.includes(Buffer.from('Exif\0\0'))).toBe(true);
    const where = await gps(bytes);
    expect(where.latitude).toBeCloseTo(24.55, 3);
    expect(where.longitude).toBeCloseTo(-81.8, 3);

    await tile.click();
    const viewer = page.getByRole('dialog');
    await expect(viewer.getByText('Photo 1 of 1')).toBeVisible();
    await expect(viewer.getByText('Photo location is saved.')).toBeVisible();
    await expect(viewer.getByText(/Taken .*2026/)).toBeVisible();
    await expect(
      viewer.getByRole('img', { name: 'Saildrive seal' }),
    ).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(viewer).toHaveCount(0);
    await expect(tile).toBeFocused();
  });

  test('the viewer moves between photos with the arrow keys, and Crew see no receipts or capture data', async ({
    page,
    browser,
  }) => {
    await signIn(page, 'owner');
    const projectId = await newProject(page);
    await writeNote(page, projectId, 'Two photos, one a receipt.');
    await attach(page, /Choose photos/, [
      await photoFile('a.jpg', 800, 600),
      await photoFile('b.jpg', 800, 600),
    ]);
    await expect(page.getByText(/Resized to/)).toHaveCount(2);
    await page
      .getByLabel(/Receipt or invoice/)
      .last()
      .check();
    await page.getByRole('button', { name: 'Save note' }).click();

    const entry = page.locator('.lb-entry').first();
    await expect(entry.locator('.lb-thumb')).toHaveCount(2);
    await entry.locator('.lb-thumb').first().click();
    const viewer = page.getByRole('dialog');
    await expect(viewer.getByText('Photo 1 of 2')).toBeVisible();
    await page.keyboard.press('ArrowRight');
    await expect(viewer.getByText('Photo 2 of 2')).toBeVisible();
    await page.keyboard.press('ArrowRight');
    await expect(viewer.getByText('Photo 1 of 2')).toBeVisible();
    await page.keyboard.press('Escape');

    const crew = await browser.newContext();
    const crewPage = await crew.newPage();
    await signIn(crewPage, 'crew');
    await crewPage.goto(`/logbook/project/?id=${projectId}`);
    const crewEntry = crewPage.locator('.lb-entry').first();
    await expect(crewEntry.locator('.lb-thumb')).toHaveCount(1);
    await expect(crewPage.getByText('Money')).toHaveCount(0);
    await expect(crewPage.getByRole('button', { name: /^Attach/ })).toHaveCount(
      0,
    );
    await crewEntry.locator('.lb-thumb').click();
    const crewViewer = crewPage.getByRole('dialog');
    await expect(crewViewer.getByText('Photo 1 of 1')).toBeVisible();
    await expect(crewViewer.getByText(/location/i)).toHaveCount(0);
    await expect(crewViewer.getByText(/Taken/)).toHaveCount(0);
    await crew.close();
  });

  test('a photo that can’t be decoded is refused in plain words and nothing is uploaded', async ({
    page,
  }) => {
    await signIn(page, 'owner');
    const projectId = await newProject(page);
    await writeNote(page, projectId, 'Unreadable photo.');
    const uploads: string[] = [];
    page.on('request', (request) => {
      if (
        request.url().includes('/api/local-media/') ||
        request.url().endsWith('/attachments')
      ) {
        uploads.push(request.url());
      }
    });
    await attach(page, /Choose photos/, {
      name: 'IMG_2231.heic',
      mimeType: 'image/heic',
      buffer: Buffer.from('not really an image'),
    });
    await expect(
      page.getByText('This photo can’t be read. Choose a JPEG.'),
    ).toBeVisible();
    await page.getByRole('button', { name: 'Save note' }).click();
    await expect(
      page.getByText('Remove the files that can’t be used, then save.'),
    ).toBeVisible();
    await page.getByRole('button', { name: /^Remove IMG_2231/ }).click();
    await expect(page.getByText('This photo can’t be read.')).toHaveCount(0);
    expect(uploads).toEqual([]);
  });

  test('more than twelve attachments fold behind Show all, and an attachment can be removed', async ({
    page,
  }) => {
    await signIn(page, 'owner');
    const projectId = await newProject(page);
    const links = Array.from({ length: 14 }, (_, linkIdx) => ({
      url: `https://example.com/page-${String(linkIdx)}`,
      title: `Page ${String(linkIdx)}`,
    }));
    const made = await page.request.post(`${API}/projects/${projectId}/notes`, {
      data: { text: 'Lots of links.', attachments: null },
    });
    expect(made.ok()).toBe(true);
    const noteId = ((await made.json()) as { id: string }).id;
    for (const link of links) {
      const added = await page.request.post(
        `${API}/projects/${projectId}/notes/${noteId}/attachments`,
        { data: { kind: 'Link', ...link } },
      );
      expect(added.ok()).toBe(true);
    }
    await page.goto(`/logbook/project/?id=${projectId}`);
    const entry = page.locator('.lb-entry').first();
    await expect(entry.locator('.lb-links a')).toHaveCount(12);
    await entry
      .getByRole('button', { name: 'Show all 14 attachments' })
      .click();
    await expect(entry.locator('.lb-links a')).toHaveCount(14);
    await entry.getByRole('button', { name: 'Show fewer' }).click();
    await expect(entry.locator('.lb-links a')).toHaveCount(12);

    // Add a photo to the note, then take it off again.
    await entry.getByRole('button', { name: /^Edit note from/ }).click();
    await attach(page, /Choose photos/, await photoFile('c.jpg', 600, 400));
    await expect(page.getByText(/Resized to/)).toBeVisible();
    await page.getByRole('button', { name: 'Save note' }).click();
    await expect(entry.locator('.lb-thumb')).toHaveCount(1);
    await entry.getByRole('button', { name: /^Edit note from/ }).click();
    await page.getByRole('button', { name: /^Remove c\.jpg/ }).click();
    await expect(
      page.getByText('Will be removed when you save the note.'),
    ).toBeVisible();
    await page.getByRole('button', { name: 'Save note' }).click();
    await expect(entry.locator('.lb-thumb')).toHaveCount(0);
  });

  test('nothing loads from YouTube until Play is pressed', async ({ page }) => {
    await signIn(page, 'owner');
    const projectId = await newProject(page);
    const made = await page.request.post(`${API}/projects/${projectId}/notes`, {
      data: { text: 'Video.', attachments: null },
    });
    const noteId = ((await made.json()) as { id: string }).id;
    await page.request.post(
      `${API}/projects/${projectId}/notes/${noteId}/attachments`,
      {
        data: {
          kind: 'Link',
          url: `https://youtu.be/${VIDEO}`,
          title: 'Seal video',
        },
      },
    );
    const requests: string[] = [];
    await page.route('https://www.youtube-nocookie.com/**', async (route) => {
      requests.push(route.request().url());
      await route.fulfill({ contentType: 'text/html', body: '<p>player</p>' });
    });
    await page.goto(`/logbook/project/?id=${projectId}`);
    await expect(page.getByRole('link', { name: /Seal video/ })).toBeVisible();
    expect(requests).toEqual([]);
    await expect(page.locator('iframe')).toHaveCount(0);
    await page.getByRole('button', { name: /^Play video/ }).click();
    await expect(page.locator('iframe')).toHaveCount(1);
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`axe and layout at 375 px with the form and a full note (${colorScheme})`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.setViewportSize({ width: 375, height: 800 });
      await signIn(page, 'owner');
      const projectId = await newProject(page);
      await writeNote(page, projectId, 'Layout check.');
      await attach(
        page,
        /Choose photos/,
        await photoFile('wide.jpg', 800, 600),
      );
      await expect(page.getByText(/Resized to/)).toBeVisible();
      await attach(
        page,
        /PDF or document/,
        pdfFile('a-rather-long-file-name-for-a-phone-screen.pdf'),
      );
      await attach(page, /Link/);
      await page
        .getByLabel('Link address (https only)')
        .fill('https://example.com/a/very/long/path/that/keeps/going');
      await page.getByRole('button', { name: /^Attach/ }).click();
      await expectNoBlockingAxeViolations(page);
      await page.keyboard.press('Escape');
      let overflow = await page.evaluate(
        () =>
          document.documentElement.scrollWidth -
          document.documentElement.clientWidth,
      );
      expect(overflow).toBeLessThanOrEqual(0);

      await page.getByRole('button', { name: 'Save note' }).click();
      const entry = page.locator('.lb-entry').first();
      await expect(entry.locator('.lb-thumb')).toHaveCount(1);
      await expect(entry.getByRole('link', { name: /Open PDF/ })).toBeVisible();
      await expectNoBlockingAxeViolations(page);
      overflow = await page.evaluate(
        () =>
          document.documentElement.scrollWidth -
          document.documentElement.clientWidth,
      );
      expect(overflow).toBeLessThanOrEqual(0);
      await entry.locator('.lb-thumb').click();
      await expectNoBlockingAxeViolations(page);
    });
  }
});
