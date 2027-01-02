/*
 * Module Name
 *
 *      logbook-links.spec.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 3
 *      docs/architecture/logbook/photos-and-attachments.md section 2
 *
 * Abstract
 *
 *      Links on a note: added through the Attach menu and the attachment route
 *      like a file, shown, removed by id, the click-to-play YouTube player,
 *      and the one Edit control that changes a link's title or a file's
 *      caption, against a stateful stub of the notes API.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page, Route } from '@playwright/test';
import {
  SAMPLE_NOW,
  sampleAllNotes,
  sampleDetails,
  sampleListItems,
  sampleSettings,
} from '../unit/components/logbook/data/fixtures';
import {
  expect,
  expectNoBlockingAxeViolations,
  stubSignIn,
  test,
} from './support';

const API = '/api/vessels/nasha';
const VIDEO = 'dQw4w9WgXcQ';

interface Sent {
  text: string;
}

interface SentLink {
  kind: string;
  url: string;
  title: string | null;
}

type Note = ReturnType<typeof sampleAllNotes>[number];

function json(route: Route, status: number, body: unknown) {
  return route.fulfill({
    status,
    contentType:
      status >= 400 ? 'application/problem+json' : 'application/json',
    body: JSON.stringify(body),
  });
}

// What the server does with a link: https only here, the kind from the host,
// the id from the address.
function attachmentsOf(links: Pick<SentLink, 'url' | 'title'>[]) {
  return links.map((link, linkIdx) => {
    const url = new URL(link.url);
    const videoId =
      url.hostname === 'youtu.be'
        ? url.pathname.slice(1)
        : url.hostname.endsWith('youtube.com')
          ? url.searchParams.get('v')
          : null;
    return {
      id: `link-${String(linkIdx)}-${String(Date.now())}`,
      kind: videoId === null ? 'Link' : 'YouTube',
      fileName: '',
      contentType: '',
      sizeBytes: 0,
      isMoney: false,
      status: 'Ready',
      url: url.href,
      title: link.title,
      videoId,
    };
  });
}

// Attach > Link, then the new row's address (and title behind "Add a title").
async function addLink(page: Page, url: string, title?: string) {
  await page.getByRole('button', { name: 'Attach' }).click();
  await page.getByRole('menuitem', { name: /Link/ }).click();
  const address = page.getByLabel('Link address (https only)').last();
  await expect(address).toBeFocused();
  await address.fill(url);
  if (title !== undefined) {
    await page
      .getByRole('button', { name: /Add a title/ })
      .last()
      .click();
    await page.getByLabel('Title, optional').last().fill(title);
  }
}

interface MockOptions {
  withLinks?: boolean;
  // Also a Ready PDF and a Ready photo on the first note.
  withFiles?: boolean;
  role?: 'owner' | 'crew';
  // The server refuses a text of this value (400).
  refuse?: string;
}

const PDF = {
  id: 'att-pdf',
  kind: 'Document',
  fileName: 'manual.pdf',
  contentType: 'application/pdf',
  sizeBytes: 1000,
  isMoney: false,
  status: 'Ready',
};

const PHOTO = {
  ...PDF,
  id: 'att-photo',
  kind: 'Photo',
  fileName: 'bow.jpg',
  contentType: 'image/jpeg',
};

async function mockNotes(page: Page, options: MockOptions | boolean = false) {
  const {
    withLinks = false,
    withFiles = false,
    role = 'owner',
    refuse,
  }: MockOptions = typeof options === 'boolean'
    ? { withLinks: options }
    : options;
  await page.clock.setFixedTime(SAMPLE_NOW);
  const base = sampleDetails('owner')[0];
  if (base === undefined) {
    throw new Error('The sample has no project.');
  }
  let notes: Note[] = sampleAllNotes('owner');
  if (withLinks) {
    notes = notes.map((note, noteIdx) =>
      noteIdx === 0
        ? ({
            ...note,
            attachments: attachmentsOf([
              { url: `https://youtu.be/${VIDEO}`, title: 'Install video' },
              { url: 'https://example.com/manual', title: null },
            ]),
          } as Note)
        : note,
    );
  }
  if (withFiles) {
    notes = notes.map((note, noteIdx) =>
      noteIdx === 0
        ? ({
            ...note,
            attachments: [...note.attachments, PDF, PHOTO],
          } as Note)
        : note,
    );
  }
  const bodies: unknown[] = [];
  const texts: { attachmentId: string; body: unknown }[] = [];
  const added: SentLink[] = [];
  const removed: string[] = [];
  const youtubeRequests: string[] = [];
  await page.route('https://www.youtube-nocookie.com/**', async (route) => {
    youtubeRequests.push(route.request().url());
    await route.fulfill({ contentType: 'text/html', body: '<p>player</p>' });
  });
  await page.route('**/api/**', async (route) => {
    const request = route.request();
    const path = new URL(request.url()).pathname;
    const method = request.method();
    if (path === `${API}/logbook/settings`) {
      return json(route, 200, sampleSettings(role));
    }
    if (path === `${API}/projects`) {
      return json(route, 200, { projects: sampleListItems('owner') });
    }
    const noteId = /\/projects\/watermaker\/notes\/([^/]+)$/.exec(path)?.[1];
    if (path.endsWith('/projects/watermaker/notes') && method === 'GET') {
      return json(route, 200, { notes });
    }
    if (path.endsWith('/projects/watermaker/notes') && method === 'POST') {
      const sent = request.postDataJSON() as Sent;
      bodies.push(sent);
      const created = {
        ...sampleAllNotes('owner')[0],
        id: 'n-new',
        text: sent.text,
        cost: null,
        attachments: [],
        recordedAt: SAMPLE_NOW.toISOString(),
        updatedAt: SAMPLE_NOW.toISOString(),
        etag: '"note-new"',
      } as Note;
      notes = [created, ...notes];
      return json(route, 200, created);
    }
    const attachmentPath =
      /\/projects\/watermaker\/notes\/([^/]+)\/attachments(?:\/([^/]+))?$/.exec(
        path,
      );
    if (attachmentPath !== null && method === 'POST') {
      const sent = request.postDataJSON() as SentLink;
      added.push(sent);
      const link = attachmentsOf([sent])[0];
      notes = notes.map((note) =>
        note.id === attachmentPath[1]
          ? ({
              ...note,
              attachments: [...note.attachments, link],
            } as Note)
          : note,
      );
      return json(route, 200, {
        attachment: link,
        upload: null,
        noteEtag: '"note-new"',
      });
    }
    if (attachmentPath !== null && method === 'PUT') {
      const sent = request.postDataJSON() as {
        caption?: string;
        title?: string;
      };
      const text = sent.caption ?? sent.title;
      if (text === refuse) {
        return json(route, 400, {
          status: 400,
          title: 'Bad Request',
          detail: 'That text is not accepted.',
        });
      }
      texts.push({ attachmentId: attachmentPath[2] ?? '', body: sent });
      notes = notes.map((note) =>
        note.id === attachmentPath[1]
          ? {
              ...note,
              attachments: note.attachments.map((attachment) =>
                attachment.id === attachmentPath[2]
                  ? { ...attachment, ...sent }
                  : attachment,
              ),
            }
          : note,
      );
      return json(
        route,
        200,
        notes.find((note) => note.id === attachmentPath[1]),
      );
    }
    if (attachmentPath !== null && method === 'DELETE') {
      removed.push(attachmentPath[2] ?? '');
      notes = notes.map((note) =>
        note.id === attachmentPath[1]
          ? {
              ...note,
              attachments: note.attachments.filter(
                (attachment) => attachment.id !== attachmentPath[2],
              ),
            }
          : note,
      );
      return json(
        route,
        200,
        notes.find((note) => note.id === attachmentPath[1]),
      );
    }
    if (noteId !== undefined && method === 'PUT') {
      const sent = request.postDataJSON() as Sent;
      bodies.push(sent);
      notes = notes.map((note) =>
        note.id === noteId ? { ...note, text: sent.text } : note,
      );
      return json(
        route,
        200,
        notes.find((note) => note.id === noteId),
      );
    }
    if (path.endsWith('/projects/watermaker')) {
      return json(route, 200, {
        ...base,
        latestNotes: notes.slice(0, 5),
        notesTotal: notes.length,
      });
    }
    return json(route, 404, {
      status: 404,
      title: 'Not Found',
      detail: 'No such record.',
    });
  });
  await stubSignIn(page, role);
  return { bodies, texts, added, removed, youtubeRequests };
}

test.describe('links on a note', () => {
  test('adds two links to a new note one at a time, and shows them as safe anchors', async ({
    page,
  }) => {
    const { added } = await mockNotes(page);
    await page.goto('/logbook/project/?id=watermaker');
    await page.getByRole('button', { name: 'Add note' }).click();
    await page.getByLabel('New note').fill('Watched the install video.');

    await addLink(page, `https://youtu.be/${VIDEO}?t=5`, 'Install video');
    await addLink(page, 'https://example.com/manual');
    await page.getByRole('button', { name: 'Save note' }).click();

    const entry = page.locator('#note-n-new');
    const video = entry.getByRole('link', { name: /Install video/ });
    await expect(video).toHaveAttribute(
      'href',
      `https://youtu.be/${VIDEO}?t=5`,
    );
    await expect(video).toHaveAttribute('target', '_blank');
    await expect(video).toHaveAttribute('rel', 'noopener noreferrer nofollow');
    await expect(
      entry.getByRole('link', { name: /example\.com/ }),
    ).toHaveAttribute('rel', 'noopener noreferrer nofollow');
    expect(added).toMatchObject([
      {
        kind: 'Link',
        url: `https://youtu.be/${VIDEO}?t=5`,
        title: 'Install video',
      },
      { kind: 'Link', url: 'https://example.com/manual', title: null },
    ]);
  });

  test('refuses a bad address next to its field and sends nothing', async ({
    page,
  }) => {
    const { bodies, added } = await mockNotes(page);
    await page.goto('/logbook/project/?id=watermaker');
    await page.getByRole('button', { name: 'Add note' }).click();
    await page.getByLabel('New note').fill('Bad link.');
    await addLink(page, 'https://example.com');

    for (const bad of [
      'http://example.com',
      'javascript:alert(1)',
      'https://u:p@example.com',
    ]) {
      await page.getByLabel('Link address (https only)').fill(bad);
      await page.getByRole('button', { name: 'Save note' }).click();
      await expect(page.getByLabel('Link address (https only)')).toBeFocused();
      await expect(
        page.getByLabel('Link address (https only)'),
      ).toHaveAttribute('aria-invalid', 'true');
    }
    expect(bodies).toHaveLength(0);
    expect(added).toHaveLength(0);
  });

  test('removes a link from an existing note by its id, and keeps the others', async ({
    page,
  }) => {
    const { bodies, removed } = await mockNotes(page, true);
    await page.goto('/logbook/project/?id=watermaker');
    const entry = page.locator('.lb-entry').first();
    await expect(entry.getByRole('link')).toHaveCount(2);

    await entry.getByRole('button', { name: /^Edit note from/ }).click();
    await page
      .getByRole('button', { name: 'Remove https://example.com/manual' })
      .click();
    await page.getByRole('button', { name: 'Save note' }).click();

    await expect(page.locator('.lb-links a')).toHaveCount(1);
    // The other link is never touched: one delete by id, and the note's own
    // save carries no links.
    expect(removed).toHaveLength(1);
    expect(bodies[0]).not.toHaveProperty('links');
  });

  test('loads nothing from YouTube until Play is pressed, then shows the no-cookie player', async ({
    page,
  }) => {
    const { youtubeRequests } = await mockNotes(page, true);
    await page.goto('/logbook/project/?id=watermaker');
    await expect(
      page.getByRole('link', { name: /Install video/ }),
    ).toBeVisible();

    await expect(page.locator('iframe')).toHaveCount(0);
    expect(youtubeRequests).toHaveLength(0);

    const play = page.getByRole('button', { name: /^Play video/ });
    await play.focus();
    await page.keyboard.press('Enter');

    const frame = page.locator('iframe');
    await expect(frame).toHaveCount(1);
    await expect(frame).toHaveAttribute(
      'src',
      new RegExp(`^https://www\\.youtube-nocookie\\.com/embed/${VIDEO}`),
    );
    await expect(
      page.getByRole('button', { name: /^Close video/ }),
    ).toHaveAttribute('aria-expanded', 'true');
    await expect.poll(() => youtubeRequests.length).toBeGreaterThan(0);

    await page.getByRole('button', { name: /^Close video/ }).click();
    await expect(page.locator('iframe')).toHaveCount(0);
  });

  test('a plain link has no Play control', async ({ page }) => {
    await mockNotes(page, true);
    await page.goto('/logbook/project/?id=watermaker');
    await expect(page.getByRole('button', { name: /^Play video/ })).toHaveCount(
      1,
    );
  });

  test('Edit title changes a link’s title and the focus returns to it', async ({
    page,
  }) => {
    const { texts } = await mockNotes(page, true);
    await page.goto('/logbook/project/?id=watermaker');
    const edit = page.getByRole('button', {
      name: /^Edit title of Install video/,
    });
    await edit.click();

    const dialog = page.getByRole('dialog', { name: 'Change link title' });
    await expect(dialog.getByRole('textbox', { name: 'Title' })).toHaveValue(
      'Install video',
    );
    await dialog
      .getByRole('textbox', { name: 'Title' })
      .fill('  Watermaker install  ');
    await page.keyboard.press('Enter');

    await expect(dialog).toHaveCount(0);
    await expect(
      page.getByRole('link', { name: /Watermaker install/ }),
    ).toBeVisible();
    expect(texts).toEqual([
      {
        attachmentId: expect.any(String),
        body: { title: 'Watermaker install' },
      },
    ]);
    await expect(
      page.getByRole('button', { name: /^Edit title of Watermaker install/ }),
    ).toBeFocused();
  });

  test('Edit caption changes a PDF’s caption with the same control', async ({
    page,
  }) => {
    const { texts } = await mockNotes(page, { withFiles: true });
    await page.goto('/logbook/project/?id=watermaker');
    await page
      .getByRole('button', { name: /^Edit caption of manual\.pdf/ })
      .click();

    const dialog = page.getByRole('dialog', { name: 'Change caption' });
    await dialog
      .getByRole('textbox', { name: 'Caption' })
      .fill('Owner’s manual');
    await dialog.getByRole('button', { name: 'Save' }).click();

    await expect(dialog).toHaveCount(0);
    await expect(page.getByText('Owner’s manual')).toBeVisible();
    expect(texts).toEqual([
      { attachmentId: 'att-pdf', body: { caption: 'Owner’s manual' } },
    ]);
    await expect(
      page.getByRole('button', { name: /^Edit caption of manual\.pdf/ }),
    ).toBeFocused();
  });

  test('a photo’s caption is changed from its viewer, and Cancel sends nothing', async ({
    page,
  }) => {
    const { texts } = await mockNotes(page, { withFiles: true });
    await page.goto('/logbook/project/?id=watermaker');
    await page.getByRole('button', { name: /^Open photo 1 of 1/ }).click();
    const edit = page.getByRole('button', {
      name: /^Edit caption of bow\.jpg/,
    });
    await edit.click();
    const dialog = page.getByRole('dialog', { name: 'Change caption' });
    await dialog.getByRole('textbox', { name: 'Caption' }).fill('Bow roller');
    await page.keyboard.press('ArrowLeft');
    await dialog.getByRole('button', { name: 'Cancel' }).click();
    await expect(dialog).toHaveCount(0);
    await expect(edit).toBeFocused();
    expect(texts).toHaveLength(0);

    await edit.click();
    await dialog.getByRole('textbox', { name: 'Caption' }).fill('Bow roller');
    await dialog.getByRole('button', { name: 'Save' }).click();
    await expect(page.locator('.lb-lb-cap')).toHaveText('Bow roller');
    expect(texts).toEqual([
      { attachmentId: 'att-photo', body: { caption: 'Bow roller' } },
    ]);
  });

  test('a refused text stays in the dialog with the reason, and nothing changes', async ({
    page,
  }) => {
    const { texts } = await mockNotes(page, { withLinks: true, refuse: 'bad' });
    await page.goto('/logbook/project/?id=watermaker');
    await page
      .getByRole('button', { name: /^Edit title of Install video/ })
      .click();
    await page.getByRole('textbox', { name: 'Title' }).fill('bad');
    await page.getByRole('button', { name: 'Save' }).click();

    await expect(page.getByRole('alert')).toContainText(
      'That text is not accepted.',
    );
    await expect(
      page.getByRole('dialog', { name: 'Change link title' }),
    ).toBeVisible();
    expect(texts).toHaveLength(0);
  });

  test('Crew get no Edit control on a link, a PDF or a photo', async ({
    page,
  }) => {
    await mockNotes(page, { withLinks: true, withFiles: true, role: 'crew' });
    await page.goto('/logbook/project/?id=watermaker');
    await expect(
      page.getByRole('link', { name: /Install video/ }),
    ).toBeVisible();
    await expect(
      page.getByRole('button', { name: /^Edit (title|caption)/ }),
    ).toHaveCount(0);
    await page.getByRole('button', { name: /^Open photo 1 of 1/ }).click();
    await expect(
      page.getByRole('button', { name: /^Edit (title|caption)/ }),
    ).toHaveCount(0);
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`axe is fine with the Edit form open (${colorScheme})`, async ({
      page,
    }, testInfo) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await mockNotes(page, { withLinks: true, withFiles: true });
      await page.goto('/logbook/project/?id=watermaker');
      await page
        .getByRole('button', { name: /^Edit title of Install video/ })
        .click();
      const dialog = page.getByRole('dialog', { name: 'Change link title' });
      await expect(dialog).toBeVisible();
      await expectNoBlockingAxeViolations(page);
      await page.screenshot({
        path: testInfo.outputPath(`edit-title-${colorScheme}.png`),
      });
      await dialog.getByRole('button', { name: 'Cancel' }).click();
      await page.getByRole('button', { name: /^Open photo 1 of 1/ }).click();
      await expect(
        page.getByRole('button', { name: /^Edit caption of bow\.jpg/ }),
      ).toBeVisible();
      await expectNoBlockingAxeViolations(page);
      await page.screenshot({
        path: testInfo.outputPath(`edit-viewer-${colorScheme}.png`),
      });
    });
  }

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`axe and layout are fine with links, the form and the player open (${colorScheme})`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.setViewportSize({ width: 375, height: 800 });
      await mockNotes(page, true);
      await page.goto('/logbook/project/?id=watermaker');
      await page.getByRole('button', { name: /^Play video/ }).click();
      await expect(page.locator('iframe')).toHaveCount(1);
      await page.getByRole('button', { name: 'Add note' }).click();
      await addLink(page, 'nope');
      await page.getByRole('button', { name: 'Save note' }).click();
      await expect(
        page.getByText('A link must start with https://.'),
      ).toBeVisible();

      await expectNoBlockingAxeViolations(page);
      const overflow = await page.evaluate(
        () =>
          document.documentElement.scrollWidth -
          document.documentElement.clientWidth,
      );
      expect(overflow).toBeLessThanOrEqual(0);
    });
  }
});
