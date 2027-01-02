/*
 * Module Name
 *
 *      journal-editor.spec.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 5
 *      docs/architecture/site/journal-design.md section 4.3
 *      docs/architecture/content/posts.md section 5.5
 *
 * Abstract
 *
 *      The post editor against a stubbed /api: the list, a new post's first
 *      save (Create, no If-Match), autosave of a Draft and none of a Published
 *      post, the public confirmation, publish, unpublish, delete, the live
 *      preview, a refused photo, and axe in both themes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Page, Request, Route } from '@playwright/test';
import {
  expect,
  expectNoBlockingAxeViolations,
  postFromWire,
  postToWire,
  stubSignIn,
  test,
} from './support';

function at<T>(list: readonly T[], index: number): T {
  const found = list.at(index);
  if (found === undefined) {
    throw new Error(`Nothing at position ${String(index)}.`);
  }
  return found;
}

const JOURNAL = '**/api/vessels/nasha/journal**';

// The test site is served over plain http, where the browser has no
// crypto.randomUUID; the template's upload block needs it.
async function withRandomUuid(page: Page) {
  await page.addInitScript(() => {
    if (typeof crypto.randomUUID !== 'function') {
      Object.defineProperty(crypto, 'randomUUID', {
        value: () =>
          `00000000-0000-4000-8000-${String(Date.now()).padStart(12, '0')}`,
      });
    }
  });
}
const POST = '**/api/vessels/nasha/posts/*';

interface StoredPost {
  postId: string;
  kind: string;
  state: string;
  body: string;
  audience: string;
  media: unknown[];
  createdAt: string;
  updatedAt: string;
  publishedAt?: string;
  coverMediaId?: string;
}

// A TipTap document as the editor saves it; the server keeps it as one text.
function doc(title: string, text: string, ...more: object[]): string {
  return JSON.stringify({
    type: 'doc',
    content: [
      {
        type: 'heading',
        attrs: { level: 1 },
        content: title === '' ? [] : [{ type: 'text', text: title }],
      },
      { type: 'paragraph', content: [{ type: 'text', text }] },
      ...more,
    ],
  });
}

// Types into the TipTap page, replacing what is there: the first line is the
// title, the next the text.
async function write(page: Page, title: string, text: string) {
  await page.getByLabel('Text of the post').click();
  await page.keyboard.press('ControlOrMeta+a');
  await page.keyboard.type(title);
  await page.keyboard.press('Enter');
  await page.keyboard.type(text);
}

function stored(over: Partial<StoredPost> = {}): StoredPost {
  return {
    postId: 'P1',
    kind: 'blog',
    state: 'Draft',
    body: doc('Refit, part I', 'Some text.'),
    audience: 'Owner',
    media: [],
    createdAt: '2026-12-14T15:00:00Z',
    updatedAt: '2026-12-14T15:00:00Z',
    ...over,
  };
}

function json(route: Route, status: number, body: unknown) {
  return route.fulfill({
    status,
    contentType:
      status >= 400 ? 'application/problem+json' : 'application/json',
    body: JSON.stringify(body),
  });
}

interface Server {
  puts: Request[];
  deletes: Request[];
  lists: URLSearchParams[];
}

// A small in-memory server: the PUT stores the body as the post and answers it,
// the GET answers by postId or list.
async function stubServer(
  page: Page,
  posts: StoredPost[],
  failPut?: () => number | null,
): Promise<Server> {
  const server: Server = { puts: [], deletes: [], lists: [] };
  await page.route(JOURNAL, (route) => {
    const query = new URL(route.request().url()).searchParams;
    server.lists.push(query);
    const id = query.get('postId');
    const found =
      id === null ? posts : posts.filter((entry) => entry.postId === id);
    if (id !== null && found.length === 0) {
      return json(route, 404, { status: 404, title: 'Not found' });
    }
    return json(route, 200, { posts: found.map((entry) => postToWire(entry)) });
  });
  await page.route(POST, async (route) => {
    const request = route.request();
    const id = decodeURIComponent(
      new URL(request.url()).pathname.split('/').at(-1) ?? '',
    );
    if (request.method() === 'DELETE') {
      server.deletes.push(request);
      const at = posts.findIndex((entry) => entry.postId === id);
      if (at >= 0) {
        posts.splice(at, 1);
      }
      return route.fulfill({ status: 204 });
    }
    if (request.method() !== 'PUT') {
      return route.fallback();
    }
    server.puts.push(request);
    const refused = failPut?.() ?? null;
    if (refused !== null) {
      return json(route, refused, { status: refused, title: 'Refused' });
    }
    const sent = request.postDataJSON() as {
      state: number;
      audience: number;
      create?: boolean;
    };
    const body = postFromWire(sent) as unknown as Partial<StoredPost> & {
      create?: boolean;
    };
    const index = posts.findIndex((entry) => entry.postId === id);
    const wasPublished = index >= 0 && posts[index]?.state === 'Published';
    const next = stored({
      ...(index >= 0 ? posts[index] : {}),
      ...body,
      postId: id,
      updatedAt: '2026-12-16T10:00:00Z',
      ...(body.state === 'Published'
        ? { publishedAt: '2026-12-16T10:00:00Z' }
        : {}),
    });
    delete (next as { create?: boolean }).create;
    if (index >= 0) {
      posts[index] = next;
    } else {
      posts.push(next);
    }
    return json(
      route,
      wasPublished || index >= 0 ? 200 : 201,
      postToWire(next),
    );
  });
  return server;
}

test.describe('Editor list', () => {
  test('lists the posts with their state and offers a new post of each kind', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    const server = await stubServer(page, [
      stored({ postId: 'P1', state: 'Published' }),
      stored({
        postId: 'P2',
        body: doc('', 'A note.'),
        kind: 'journal',
        state: 'Draft',
      }),
    ]);
    await page.goto('/journal/edit/');
    await expect(
      page.getByRole('heading', { level: 1, name: 'Write a post' }),
    ).toBeVisible();
    expect(server.lists[0]?.get('state')).toBe('All');
    await expect(page.getByText('Untitled journal note').first()).toBeVisible();
    await expect(
      page.getByRole('link', { name: /Edit Refit, part I/ }),
    ).toHaveAttribute('href', '/journal/edit/?post=P1');
    await expect(page.getByRole('link', { name: 'New post' })).toHaveAttribute(
      'href',
      '/journal/edit/?new=blog',
    );
    await expect(
      page.getByRole('link', { name: /^New (blog post|journal note|recipe)/ }),
    ).toHaveCount(0);
    await page.getByRole('button', { name: 'Draft', exact: true }).click();
    await expect(page.getByText('Refit, part I')).toHaveCount(0);
    await expect(page.getByText('Untitled journal note').first()).toBeVisible();
  });
});

test.describe('Editor', () => {
  test('makes the post on the first autosave with Create, then saves without it, and never sends If-Match or a media list', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    await page.clock.install();
    const server = await stubServer(page, []);
    await page.goto('/journal/edit/?new=journal');
    await expect(
      page.getByRole('heading', { level: 1, name: 'New post' }),
    ).toBeVisible();
    await write(page, 'Landfall', 'Anchored at last.');
    await expect(page.getByText(/^\d+ of 200,000 characters/)).toBeVisible();
    await expect(page.getByText('Unsaved changes…')).toBeVisible();
    await page.clock.runFor(2500);
    await expect(page.getByText(/^Saved at /)).toBeVisible();
    expect(server.puts).toHaveLength(1);
    const first = at(server.puts, 0);
    expect(first.headers()['if-match']).toBeUndefined();
    const sentFirst = first.postDataJSON() as { body: string };
    expect(sentFirst).toMatchObject({
      create: true,
      state: 0,
      kind: 'journal',
      audience: 3,
    });
    // No title, summary, slug or media list: the server stores the text and
    // nothing derived from it.
    for (const name of ['media', 'title', 'summary', 'slug']) {
      expect(Object.keys(sentFirst)).not.toContain(name);
    }
    const sentDoc = JSON.parse(sentFirst.body) as {
      content: { type: string; content?: { text?: string }[] }[];
    };
    expect(sentDoc.content.map((node) => node.type)).toEqual([
      'heading',
      'paragraph',
    ]);
    expect(sentDoc.content[0]?.content?.[0]?.text).toBe('Landfall');
    expect(sentDoc.content[1]?.content?.[0]?.text).toBe('Anchored at last.');
    // The address now names the post, so a reload opens it.
    await expect(page).toHaveURL(/\/journal\/edit\/\?post=[0-9A-Z]{26}$/);
    await write(page, 'Landfall', 'Anchored at last. Then ashore.');
    await page.clock.runFor(2500);
    await expect(page.getByText(/^Saved at /)).toBeVisible();
    expect(server.puts).toHaveLength(2);
    expect(at(server.puts, 1).postDataJSON()).not.toHaveProperty('create');
  });

  test('offers an address name for a new guide only, and saves the guide under it', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    await page.clock.install();
    const server = await stubServer(page, []);
    await page.goto('/journal/edit/?new=blog');
    await expect(page.getByLabel('Address name (optional)')).toHaveCount(0);
    await page.getByLabel('Kind').selectOption('guide');
    await page.getByLabel('Address name (optional)').fill('float-plan');
    await write(page, 'Float plan', 'Where we are going.');
    await page.clock.runFor(2500);
    await expect(page.getByText(/^Saved at /)).toBeVisible();
    expect(server.puts).toHaveLength(1);
    expect(at(server.puts, 0).url()).toMatch(/\/posts\/float-plan$/);
    expect(at(server.puts, 0).postDataJSON()).toMatchObject({
      create: true,
      kind: 'guide',
    });
    await expect(page).toHaveURL(/\/journal\/edit\/\?post=float-plan$/);
    // The name is fixed once the guide exists.
    await expect(page.getByLabel('Address name (optional)')).toHaveCount(0);
    await expect(page.getByText('float-plan', { exact: true })).toBeVisible();
  });

  test('uses a generated id for a new guide with no address name', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    await page.clock.install();
    const server = await stubServer(page, []);
    await page.goto('/journal/edit/?new=guide');
    await write(page, 'Float plan', 'Where we are going.');
    await page.clock.runFor(2500);
    await expect(page.getByText(/^Saved at /)).toBeVisible();
    expect(at(server.puts, 0).url()).toMatch(/\/posts\/[0-9A-Z]{26}$/);
  });

  test('refuses a wrong address name in words without calling the server, and says when a name is taken', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    await page.clock.install();
    let taken = true;
    const server = await stubServer(page, [], () => (taken ? 409 : null));
    await page.goto('/journal/edit/?new=guide');
    const name = page.getByLabel('Address name (optional)');
    await name.fill('Float Plan');
    await write(page, 'Float plan', 'Where we are going.');
    await page.clock.runFor(2500);
    await expect(
      page.getByText(/lower-case letters, digits/i).last(),
    ).toBeVisible();
    expect(server.puts).toHaveLength(0);
    await name.fill('float-plan');
    await page.clock.runFor(2500);
    await expect(
      page
        .getByRole('alert')
        .getByText(/already taken/)
        .first(),
    ).toBeVisible();
    expect(server.puts).toHaveLength(1);
    taken = false;
    await name.fill('float-plan-2');
    await page.clock.runFor(2500);
    await expect(page.getByText(/^Saved at /)).toBeVisible();
    expect(at(server.puts, 1).url()).toMatch(/\/posts\/float-plan-2$/);
  });

  test('creates nothing until the post has something in it', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    await page.clock.install();
    const server = await stubServer(page, []);
    await page.goto('/journal/edit/?new=blog');
    await page.getByLabel('Kind').selectOption('recipe');
    await page.clock.runFor(5000);
    expect(server.puts).toHaveLength(0);
    await expect(page.getByText(/Not saved yet/)).toBeVisible();
  });

  test('is one page: no Title or Summary fields and no preview, and the template toolbar makes bold, a heading and a link', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    // No fake clock here: TipTap hands focus back to the text on a frame
    // callback.
    const server = await stubServer(page, []);
    await page.goto('/journal/edit/?new=blog');
    await expect(page.getByRole('region', { name: 'Preview' })).toHaveCount(0);
    await expect(page.getByLabel('Summary')).toHaveCount(0);
    await expect(page.getByLabel('Title', { exact: true })).toHaveCount(0);
    for (const name of [
      'Undo',
      'Redo',
      'Format text as heading',
      'List options',
      'Blockquote',
      'Code Block',
      'Bold',
      'Italic',
      'Strike',
      'Code',
      'Underline',
      'Highlight',
      'Link',
      'Superscript',
      'Subscript',
      'Align left',
      'Align center',
      'Align right',
      'Align justify',
      'Add a photo, a video or a table',
      'Search and replace',
    ]) {
      await expect(
        page.getByRole('button', { name, exact: true }),
        name,
      ).toBeVisible();
    }
    // The first block is the title: its type is not changed from the menu.
    await page.getByLabel('Text of the post').locator('h1').click();
    await expect(
      page.getByRole('button', { name: 'Format text as heading' }),
    ).toBeDisabled();
    await page.keyboard.type('Refit');
    await page.keyboard.press('Enter');
    await page.keyboard.type('the yard');
    await expect(
      page.getByRole('button', { name: 'Format text as heading' }),
    ).toBeEnabled();
    await page.getByRole('button', { name: 'Format text as heading' }).click();
    await page.getByRole('menuitem', { name: 'Heading 2' }).click();
    await expect(
      page
        .getByLabel('Text of the post')
        .getByRole('heading', { level: 2, name: 'the yard' }),
    ).toBeVisible();
    await page.keyboard.press('ControlOrMeta+a');
    await page.getByRole('button', { name: 'Link', exact: true }).click();
    await page.getByPlaceholder('Paste a link...').fill('https://example.com');
    await page.keyboard.press('Enter');
    await expect(page.getByText(/^Saved at /)).toBeVisible();
    const sent = JSON.parse(
      (at(server.puts, -1).postDataJSON() as { body: string }).body,
    ) as {
      content: { type: string }[];
    };
    expect(sent.content.map((node) => node.type)).toEqual([
      'heading',
      'heading',
    ]);
    expect(JSON.stringify(sent)).toContain('"href":"https://example.com"');
  });

  test('choosing Public applies at once and the Publish button names it', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    await stubServer(page, [stored()]);
    await page.goto('/journal/edit/?post=P1');
    const audience = page.getByLabel('Who can read it');
    await expect(audience).toHaveValue('Owner');
    await audience.selectOption('Public');
    await expect(audience).toHaveValue('Public');
    await expect(page.getByText(/Make this post public\?/)).toHaveCount(0);
    await expect(
      page.getByRole('button', { name: /^Publish to everyone/ }),
    ).toBeVisible();
  });

  test('a published guide links to its sheet page, not the post page', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    await stubServer(page, [
      stored({ postId: 'sailing-with-us', kind: 'guide' }),
    ]);
    await page.goto('/journal/edit/?post=sailing-with-us');
    await page.getByRole('button', { name: 'Publish to Owner only' }).click();
    await expect(
      page.getByRole('link', { name: 'View the post' }),
    ).toHaveAttribute('href', '/locker/guide/?id=sailing-with-us');
  });

  test('publishes with the whole post, then has no autosave and a Publish changes button', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    await page.clock.install();
    const server = await stubServer(page, [stored()]);
    await page.goto('/journal/edit/?post=P1');
    await expect(page.getByLabel('Text of the post')).toContainText(
      'Refit, part I',
    );
    await page.getByRole('button', { name: 'Publish to Owner only' }).click();
    await expect(
      page.getByRole('link', { name: 'View the post' }),
    ).toHaveAttribute('href', '/journal/post/?id=P1');
    const confirmation = page
      .getByRole('status')
      .filter({ hasText: 'Published. Only the Owner' });
    await expect(confirmation).toBeVisible();
    await expect(
      confirmation.getByRole('link', { name: 'Open the post' }),
    ).toHaveAttribute('href', '/journal/post/?id=P1');
    const publishRequest = at(server.puts, -1).postDataJSON() as object;
    expect(publishRequest).toMatchObject({ state: 1, kind: 'blog' });
    expect(Object.keys(publishRequest)).not.toContain('title');
    const putsAfterPublish = server.puts.length;
    await write(page, 'Refit, part I', 'Edited after publishing.');
    await expect(page.getByText('Changes not published.')).toBeVisible();
    await page.clock.runFor(10_000);
    expect(server.puts).toHaveLength(putsAfterPublish);
    await page
      .getByRole('button', { name: 'Publish changes to Owner only' })
      .click();
    await expect(page.getByText(/^Published\. Saved at /)).toBeVisible();
    await expect(
      page.getByRole('status').filter({ hasText: 'Changes published.' }),
    ).toBeVisible();
    expect(server.puts).toHaveLength(putsAfterPublish + 1);
    // A published post cannot be deleted from here.
    await expect(page.getByRole('button', { name: 'Delete' })).toBeDisabled();
  });

  test('republishes an opened published post with the title and every paragraph', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    await page.clock.install();
    const server = await stubServer(page, [
      stored({
        state: 'Published',
        body: doc('Refit, part I', 'First paragraph.', {
          type: 'paragraph',
          content: [{ type: 'text', text: 'Second paragraph.' }],
        }),
      }),
    ]);
    await page.goto('/journal/edit/?post=P1');
    const editor = page.getByLabel('Text of the post');
    await expect(editor).toContainText('Second paragraph.');
    await editor.getByText('First paragraph.').click();
    await page.keyboard.press('End');
    await page.keyboard.type(' Edited.');
    await page
      .getByRole('button', { name: 'Publish changes to Owner only' })
      .click();
    await expect(page.getByText(/^Published\. Saved at /)).toBeVisible();
    const sent = at(server.puts, -1).postDataJSON() as {
      body: string;
      state: number;
    };
    expect(sent.state).toBe(1);
    expect(sent.body).toContain('Refit, part I');
    expect(sent.body).toContain('First paragraph. Edited.');
    expect(sent.body).toContain('Second paragraph.');
  });

  test('refuses to publish a blog post with no heading at the top, in plain words, without calling the server', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    const server = await stubServer(page, [
      stored({ body: doc('', 'Only a paragraph.') }),
    ]);
    await page.goto('/journal/edit/?post=P1');
    await page.getByRole('button', { name: 'Publish to Owner only' }).click();
    await expect(
      page.getByText('The post needs a heading at the top.').first(),
    ).toBeVisible();
    expect(server.puts).toHaveLength(0);
  });

  test('lets a journal note publish with no heading, and a photo needs no description', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    const photo = { type: 'image', attrs: { mediaId: 'M1' } };
    const server = await stubServer(page, [
      stored({ postId: 'P1', kind: 'journal', body: doc('', 'A note.') }),
      stored({ postId: 'P2', body: doc('Refit', 'Text.', photo) }),
    ]);
    await page.goto('/journal/edit/?post=P1');
    await page.getByRole('button', { name: 'Publish to Owner only' }).click();
    await expect(
      page.getByRole('link', { name: 'View the post' }),
    ).toBeVisible();
    await page.goto('/journal/edit/?post=P2');
    await page.getByRole('button', { name: 'Publish to Owner only' }).click();
    await expect(
      page.getByRole('link', { name: 'View the post' }),
    ).toBeVisible();
    expect(server.puts).toHaveLength(2);
  });

  test('adds a table from the Add menu and saves it in the text', async ({
    page,
  }) => {
    await page.clock.install();
    await stubSignIn(page, 'editor');
    const server = await stubServer(page, []);
    await page.goto('/journal/edit/?new=blog');
    await write(page, 'Stores', 'List:');
    await page
      .getByRole('button', { name: 'Add a photo, a video or a table' })
      .click();
    await page.getByRole('menuitem', { name: 'A table', exact: true }).click();
    await expect(page.locator('.simple-editor table')).toBeVisible();
    await expect(
      page.getByRole('menuitem', { name: 'A table', exact: true }),
    ).toHaveCount(0);
    // The first save (after the 2 second autosave delay) must not redraw the
    // page: an open menu stays open.
    await page
      .getByRole('button', { name: 'Add a photo, a video or a table' })
      .click();
    await page.clock.runFor(2600);
    await expect.poll(() => server.puts.length).toBeGreaterThan(0);
    await page.getByRole('menuitem', { name: 'Table actions' }).click();
    await page
      .getByRole('menuitem', { name: 'Table: add a row below' })
      .click();
    await expect(page.locator('.simple-editor tr')).toHaveCount(4);
    await expect(page.getByText(/^Saved at /)).toBeVisible({ timeout: 8000 });
    const sent = at(server.puts, -1).postDataJSON() as { body: string };
    expect(sent.body).toContain('"type":"table"');
  });

  test('unpublishes a published post', async ({ page }) => {
    await stubSignIn(page, 'editor');
    const server = await stubServer(page, [stored({ state: 'Published' })]);
    await page.goto('/journal/edit/?post=P1');
    await page.getByRole('button', { name: 'Unpublish' }).click();
    await expect(page.getByRole('button', { name: 'Unpublish' })).toHaveCount(
      0,
    );
    await expect(
      page
        .getByRole('status')
        .filter({ hasText: 'Unpublished. Only the people allowed to edit' }),
    ).toBeVisible();
    expect(at(server.puts, -1).postDataJSON()).toMatchObject({ state: 2 });
    await expect(page.getByRole('button', { name: 'Delete' })).toBeEnabled();
  });

  test('deletes a draft after a confirmation and returns to the list', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    const server = await stubServer(page, [stored()]);
    await page.goto('/journal/edit/?post=P1');
    await page.getByRole('button', { name: 'Delete' }).click();
    await expect(
      page.getByText(/Delete this post and its photos\?/),
    ).toBeVisible();
    expect(server.deletes).toHaveLength(0);
    await page.getByRole('button', { name: 'Delete the post' }).click();
    await expect(page).toHaveURL(/\/journal\/edit\/$/);
    expect(server.deletes).toHaveLength(1);
  });

  test('says so when a later save finds the post gone, and when the server is down it offers Try again', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    await page.clock.install();
    let refuse: number | null = 404;
    const server = await stubServer(page, [stored()], () => refuse);
    await page.goto('/journal/edit/?post=P1');
    await write(page, 'Refit, part I', 'More text.');
    await page.clock.runFor(2500);
    await expect(
      page.getByText(/no longer on the server/).first(),
    ).toBeVisible();
    refuse = 503;
    await write(page, 'Refit, part I', 'Even more text.');
    await page.clock.runFor(2500);
    await expect(page.getByRole('button', { name: 'Try again' })).toBeVisible();
    refuse = null;
    await page.getByRole('button', { name: 'Try again' }).click();
    await expect(page.getByText(/^Saved at /)).toBeVisible();
    expect(server.puts.length).toBeGreaterThanOrEqual(3);
  });

  test('shows no confirmation when Publish fails, only the error, and clears it on the next edit', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    let refuse: number | null = 503;
    await stubServer(page, [stored()], () => refuse);
    await page.goto('/journal/edit/?post=P1');
    await page.getByRole('button', { name: 'Publish to Owner only' }).click();
    await expect(page.getByRole('button', { name: 'Try again' })).toBeVisible();
    await expect(page.getByText(/^Published\. /)).toHaveCount(0);
    refuse = null;
    await page.getByRole('button', { name: 'Try again' }).click();
    await expect(
      page.getByText('Published. Only the Owner can read it now.'),
    ).toBeVisible();
    await page.getByLabel('Text of the post').click();
    await page.keyboard.type(' more');
    await expect(
      page.getByText('Published. Only the Owner can read it now.'),
    ).toHaveCount(0);
  });

  test('refuses a photo the browser cannot read, in words, without calling the upload route', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    await withRandomUuid(page);
    let uploadAsked = false;
    await page.route(/\/api\/vessels\/nasha\/posts\/[^/]+\/media$/, (route) => {
      uploadAsked = true;
      return route.fulfill({ status: 500 });
    });
    await stubServer(page, [stored()]);
    await page.goto('/journal/edit/?post=P1');
    await page
      .getByRole('button', { name: 'Add a photo, a video or a table' })
      .click();
    await page.getByRole('menuitem', { name: 'Upload a photo' }).click();
    await page.locator('input[type=file]').setInputFiles({
      name: 'broken.jpg',
      mimeType: 'image/jpeg',
      buffer: Buffer.from('this is not a photo'),
    });
    await expect(
      page.getByRole('alert').filter({ hasText: /photo/i }),
    ).toBeVisible();
    expect(uploadAsked).toBe(false);
  });

  test('uploads a photo in place through the pipeline and saves a mediaId and no address', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    await withRandomUuid(page);
    const photoWire = {
      mediaId: 'M9',
      status: 1,
      fileName: 'a.jpg',
      contentType: 'image/jpeg',
      sizeBytes: 100,
      url: 'data:image/gif;base64,R0lGODlhAQABAAAAACwAAAAAAQABAAA=',
    };
    await page.route(/\/api\/vessels\/nasha\/posts\/[^/]+\/media$/, (route) =>
      json(route, 200, {
        media: { ...photoWire, status: 0, url: null },
        upload: {
          url: 'https://svnashastorage.blob.core.windows.net/media/nasha/posts/P1/M9',
          method: 'PUT',
          headers: {},
          expiresAt: '2026-12-16T12:30:00Z',
          blockUpload: false,
          blockSizeBytes: 4_194_304,
        },
      }),
    );
    await page.route(
      'https://svnashastorage.blob.core.windows.net/media/nasha/posts/P1/M9',
      (route) => route.fulfill({ status: 201 }),
    );
    let afterComplete = false;
    await page.route(
      /\/api\/vessels\/nasha\/posts\/[^/]+\/media\/M9\/complete$/,
      (route) => {
        afterComplete = true;
        return json(route, 200, { media: photoWire });
      },
    );
    const server = await stubServer(page, [stored({ postId: 'P1' })]);
    await page.goto('/journal/edit/?post=P1');
    await page
      .getByRole('button', { name: 'Add a photo, a video or a table' })
      .click();
    await page.getByRole('menuitem', { name: 'Upload a photo' }).click();
    const png = Buffer.from(
      'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==',
      'base64',
    );
    await page
      .locator('input[type=file]')
      .setInputFiles({ name: 'a.png', mimeType: 'image/png', buffer: png });
    await expect(page.locator('.simple-editor img')).toBeVisible();
    expect(afterComplete).toBe(true);
    await expect(page.getByText(/^Saved at /)).toBeVisible();
    const sent = at(server.puts, -1).postDataJSON() as { body: string };
    expect(sent.body).toContain('"mediaId":"M9"');
    expect(sent.body).not.toMatch(/"alt":"/);
    expect(sent.body).not.toContain('"src"');
    expect(sent.body).not.toContain('data:image');
  });

  test('adds a PDF from the Add menu as a file block, uploaded as it is, with a note about what a PDF can carry', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    await withRandomUuid(page);
    const pdfWire = {
      mediaId: 'F9',
      status: 1,
      fileName: 'card.pdf',
      contentType: 'application/pdf',
      sizeBytes: 108,
      url: 'https://svnashastorage.blob.core.windows.net/read/F9',
    };
    let asked: { contentType?: string } = {};
    await page.route(/\/api\/vessels\/nasha\/posts\/[^/]+\/media$/, (route) => {
      asked = route.request().postDataJSON() as { contentType?: string };
      return json(route, 200, {
        media: { ...pdfWire, status: 0, url: null },
        upload: {
          url: 'https://svnashastorage.blob.core.windows.net/media/nasha/posts/P1/F9',
          method: 'PUT',
          headers: {},
          expiresAt: '2026-12-16T12:30:00Z',
          blockUpload: false,
          blockSizeBytes: 4_194_304,
        },
      });
    });
    await page.route(
      'https://svnashastorage.blob.core.windows.net/media/nasha/posts/P1/F9',
      (route) => route.fulfill({ status: 201 }),
    );
    await page.route(
      /\/api\/vessels\/nasha\/posts\/[^/]+\/media\/F9\/complete$/,
      (route) => json(route, 200, { media: pdfWire }),
    );
    const server = await stubServer(page, [stored({ postId: 'P1' })]);
    await page.goto('/journal/edit/?post=P1');
    await expect(
      page.getByText(
        /A PDF is published as it is: it can carry embedded photos/,
      ),
    ).toBeVisible();
    await page
      .getByRole('button', { name: 'Add a photo, a video or a table' })
      .click();
    const chooser = page.waitForEvent('filechooser');
    await page.getByRole('menuitem', { name: 'A PDF' }).click();
    await (
      await chooser
    ).setFiles({
      name: 'card.pdf',
      mimeType: 'application/pdf',
      buffer: Buffer.from('%PDF-1.7 a small card'),
    });
    await expect(page.locator('.simple-editor .post-file')).toBeVisible();
    expect(asked.contentType).toBe('application/pdf');
    await expect(page.getByText(/^Saved at /)).toBeVisible();
    const sent = at(server.puts, -1).postDataJSON() as { body: string };
    expect(sent.body).toContain('"type":"file"');
    expect(sent.body).toContain('"mediaId":"F9"');
    expect(sent.body).not.toContain('blob.core.windows.net');
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`has no blocking accessibility violations, list and editor, ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await stubSignIn(page, 'owner');
      await stubServer(page, [
        stored({ postId: 'P1', state: 'Published' }),
        stored({ postId: 'P2', state: 'Draft', body: doc('', 'No heading.') }),
      ]);
      await page.goto('/journal/edit/');
      await expect(page.getByText('Untitled post').first()).toBeVisible();
      await expectNoBlockingAxeViolations(page);
      await page.goto('/journal/edit/?post=P1');
      await expect(page.getByLabel('Text of the post')).toContainText(
        'Refit, part I',
      );
      await page.getByLabel('Who can read it').selectOption('Public');
      await expect(page.getByLabel('Who can read it')).toHaveValue('Public');
      await expectNoBlockingAxeViolations(page);
    });
  }
});
