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
 *      Links on a note: added through the Attach menu, shown, removed, and the
 *      click-to-play YouTube player, against a stateful stub of the notes API.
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
  links?: { url: string; title: string | null }[];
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
function attachmentsOf(links: NonNullable<Sent['links']>) {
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

async function mockNotes(page: Page, withLinks = false) {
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
  const bodies: unknown[] = [];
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
      return json(route, 200, sampleSettings('owner'));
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
        attachments: attachmentsOf(sent.links ?? []),
        recordedAt: SAMPLE_NOW.toISOString(),
        updatedAt: SAMPLE_NOW.toISOString(),
        etag: '"note-new"',
      } as Note;
      notes = [created, ...notes];
      return json(route, 200, created);
    }
    if (noteId !== undefined && method === 'PUT') {
      const sent = request.postDataJSON() as Sent;
      bodies.push(sent);
      notes = notes.map((note) =>
        note.id === noteId
          ? ({
              ...note,
              text: sent.text,
              attachments:
                sent.links === undefined
                  ? note.attachments
                  : attachmentsOf(sent.links),
            } as Note)
          : note,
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
  await stubSignIn(page, 'owner');
  return { bodies, youtubeRequests };
}

test.describe('links on a note', () => {
  test('adds two links to a new note, and shows them as safe anchors', async ({
    page,
  }) => {
    const { bodies } = await mockNotes(page);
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
    expect(bodies[0]).toMatchObject({
      links: [
        { url: `https://youtu.be/${VIDEO}?t=5`, title: 'Install video' },
        { url: 'https://example.com/manual', title: null },
      ],
    });
  });

  test('refuses a bad address next to its field and sends nothing', async ({
    page,
  }) => {
    const { bodies } = await mockNotes(page);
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
  });

  test('removes a link from an existing note, and keeps the others', async ({
    page,
  }) => {
    const { bodies } = await mockNotes(page, true);
    await page.goto('/logbook/project/?id=watermaker');
    const entry = page.locator('.lb-entry').first();
    await expect(entry.getByRole('link')).toHaveCount(2);

    await entry.getByRole('button', { name: /^Edit note from/ }).click();
    await page
      .getByRole('button', { name: 'Remove https://example.com/manual' })
      .click();
    await page.getByRole('button', { name: 'Save note' }).click();

    await expect(page.locator('.lb-links a')).toHaveCount(1);
    expect(bodies[0]).toMatchObject({
      links: [{ url: `https://youtu.be/${VIDEO}`, title: 'Install video' }],
    });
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
