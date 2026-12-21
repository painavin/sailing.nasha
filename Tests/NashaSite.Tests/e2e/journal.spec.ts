/*
 * Module Name
 *
 *      journal.spec.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 3
 *      docs/architecture/site/journal-design.md section 4
 *      docs/architecture/site/journal-design.md section 9
 *
 * Abstract
 *
 *      The Journal index and the post view against a stubbed /api: the first
 *      page of ten, the kind filter, Load more with the cursor, the empty and
 *      error states, a card for each kind, the post page and its photos and
 *      video, and axe in both themes.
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
  postToWire,
  stubSignIn,
  test,
  waitForAccount,
  type SignInState,
} from './support';

const JOURNAL = '**/api/vessels/nasha/journal**';

interface Post {
  postId: string;
  kind: string;
  state: string;
  body: string;
  audience: string;
  media: unknown[];
  createdAt: string;
  updatedAt: string;
  publishedAt: string;
  coverMediaId?: string;
}

// The server stores no title or summary: the page works them out of the body
// (first heading, first paragraph).
interface PostOptions extends Partial<Post> {
  title?: string;
  summary?: string;
}

// A TipTap document as the editor saves it: the server stores and returns it as
// one text.
function pageBody(title: string, summary: string): string {
  return JSON.stringify({
    type: 'doc',
    content: [
      {
        type: 'heading',
        attrs: { level: 1 },
        content: title === '' ? [] : [{ type: 'text', text: title }],
      },
      { type: 'paragraph', content: [{ type: 'text', text: summary }] },
    ],
  });
}

function post(index: number, over: PostOptions = {}): Post {
  const { title, summary, ...rest } = over;
  return {
    postId: `P${String(index)}`,
    kind: 'blog',
    state: 'Published',
    body: pageBody(
      title ?? `Post number ${String(index)}`,
      summary ?? `Summary ${String(index)}`,
    ),
    audience: 'Public',
    media: [],
    createdAt: '2026-12-14T15:00:00Z',
    updatedAt: '2026-12-14T15:00:00Z',
    publishedAt: '2026-12-14T15:00:00Z',
    ...rest,
  };
}

const RICH_BODY = JSON.stringify({
  type: 'doc',
  content: [
    {
      type: 'heading',
      attrs: { level: 1 },
      content: [{ type: 'text', text: 'Refit, part I' }],
    },
    {
      type: 'heading',
      attrs: { level: 2 },
      content: [{ type: 'text', text: 'Parts' }],
    },
    {
      type: 'image',
      attrs: {
        src: 'https://expired.example/old',
        alt: 'the old pump',
        title: 'Pump out',
        mediaId: 'M1',
        width: 800,
        height: 450,
        textAlign: 'center',
      },
    },
    { type: 'youtube', attrs: { src: 'https://youtu.be/dQw4w9WgXcQ' } },
    {
      type: 'paragraph',
      content: [
        {
          type: 'text',
          text: 'the yard',
          marks: [{ type: 'link', attrs: { href: 'https://example.com' } }],
        },
      ],
    },
  ],
});

const PHOTO = {
  mediaId: 'M1',
  // The wire sends the media status as a number: Ready is 1.
  status: 1,
  fileName: 'pump.jpg',
  contentType: 'image/jpeg',
  sizeBytes: 100,
  // A data address, so the spec needs no storage account.
  url: 'data:image/gif;base64,R0lGODlhAQABAAAAACwAAAAAAQABAAA=',
  width: 1600,
  height: 1200,
};

// The stubs write posts with named states; the API sends numbers, so a page of
// posts is converted on the way out.
function ok(route: Route, body: unknown) {
  const posts = (body as { posts?: Post[] }).posts;
  const wire =
    posts === undefined
      ? body
      : { ...(body as object), posts: posts.map((entry) => postToWire(entry)) };
  return route.fulfill({
    status: 200,
    contentType: 'application/json',
    body: JSON.stringify(wire),
  });
}

// Records each request's query so a spec can say what the page asked.
async function stubJournal(
  page: Page,
  answer: (query: URLSearchParams) => object | null,
) {
  const asked: URLSearchParams[] = [];
  // The video player is a real iframe; CI has no internet, so its page is an
  // empty one.
  await page.route('**://www.youtube-nocookie.com/**', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'text/html',
      body: '<!doctype html><title>video</title>',
    }),
  );
  await page.route(JOURNAL, (route) => {
    const query = new URL(route.request().url()).searchParams;
    asked.push(query);
    const body = answer(query);
    if (body === null) {
      return route.fulfill({
        status: 404,
        contentType: 'application/problem+json',
        body: JSON.stringify({ status: 404, title: 'Not found' }),
      });
    }
    return ok(route, body);
  });
  return asked;
}

// Only the Load more button, so a short page does not load the next one by
// itself (docs/guides/e2e-specs.md rule 5).
async function withoutObserver(page: Page) {
  await page.addInitScript(() => {
    Reflect.deleteProperty(window, 'IntersectionObserver');
  });
}

test.describe('Journal index', () => {
  test('draws the first ten complete posts and asks for ten', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    const first = Array.from({ length: 10 }, (_, index) => post(index + 1));
    const asked = await stubJournal(page, () => ({
      posts: first,
      nextCursor: 'c2',
    }));
    await withoutObserver(page);
    await page.goto('/journal/');
    await expect(
      page.getByRole('heading', { level: 1, name: 'Journal' }),
    ).toBeAttached();
    await expect(
      page.getByRole('link', { name: 'Post number 1', exact: true }),
    ).toBeVisible();
    await expect(
      page.getByRole('link', { name: /^Post number \d+$/ }),
    ).toHaveCount(10);
    expect(asked[0]?.get('limit')).toBe('10');
    expect(asked[0]?.has('kind')).toBe(false);
    // The Journal never lists guides: those are the Locker's.
    expect(asked[0]?.get('excludeKind')).toBe('guide');
    // One call drew the page: no call per post.
    expect(asked).toHaveLength(1);
  });

  test('loads the next page with the cursor when Load more is pressed, without repeating a post', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    const asked = await stubJournal(page, (query) =>
      query.get('cursor') === 'c2'
        ? { posts: [post(10), post(11)] }
        : {
            posts: Array.from({ length: 10 }, (_, index) => post(index + 1)),
            nextCursor: 'c2',
          },
    );
    await withoutObserver(page);
    await page.goto('/journal/');
    await page.getByRole('button', { name: 'Load more posts' }).click();
    await expect(
      page.getByRole('link', { name: 'Post number 11', exact: true }),
    ).toBeVisible();
    await expect(
      page.getByRole('link', { name: /^Post number \d+$/ }),
    ).toHaveCount(11);
    expect(asked[1]?.get('cursor')).toBe('c2');
    await expect(
      page.getByRole('button', { name: 'Load more posts' }),
    ).toHaveCount(0);
    await expect(
      page.getByRole('status').filter({ hasText: 'more post' }),
    ).toContainText('1 more post loaded.');
  });

  test('filters by kind with a new first-page call', async ({ page }) => {
    await stubSignIn(page, 'signedOut');
    const asked = await stubJournal(page, (query) => ({
      posts:
        query.get('kind') === 'recipe'
          ? [post(1, { kind: 'recipe', title: 'Banana bread' })]
          : [post(2), post(3, { kind: 'recipe', title: 'Banana bread' })],
    }));
    await withoutObserver(page);
    await page.goto('/journal/');
    await expect(
      page.getByRole('button', { name: 'All', exact: true }),
    ).toHaveAttribute('aria-pressed', 'true');
    await page.getByRole('button', { name: 'Recipe', exact: true }).click();
    await expect(page.getByRole('link', { name: 'Post number 2' })).toHaveCount(
      0,
    );
    await expect(page.getByRole('link', { name: 'Banana bread' })).toHaveCount(
      1,
    );
    expect(asked.at(-1)?.get('kind')).toBe('recipe');
  });

  test('draws a blog post as a card and an untitled journal note as the note itself', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    await stubJournal(page, () => ({
      posts: [
        post(1),
        post(2, {
          kind: 'journal',
          title: '',
          summary: 'Anchored at last.',
          postId: 'J2Z',
        }),
      ],
    }));
    await page.goto('/journal/');
    await expect(
      page.getByRole('heading', { level: 2, name: 'Post number 1' }),
    ).toBeVisible();
    await expect(page.getByText('Anchored at last.')).toBeVisible();
    // The note has no heading of its own: its date is the link.
    await expect(
      page.getByRole('article').getByRole('heading', { level: 2 }),
    ).toHaveCount(1);
    await expect(
      page.getByRole('link', { name: /journal entry/ }),
    ).toHaveAttribute('href', '/journal/post/?id=J2Z');
  });

  test('draws a card with one small thumbnail on the left, not the photos of the text', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    const body = JSON.stringify({
      type: 'doc',
      content: [
        {
          type: 'heading',
          attrs: { level: 1 },
          content: [{ type: 'text', text: 'Pump day' }],
        },
        { type: 'paragraph', content: [{ type: 'text', text: 'It leaked.' }] },
        { type: 'image', attrs: { mediaId: 'M1', width: 1200, height: 900 } },
        { type: 'image', attrs: { mediaId: 'M1', width: 1200, height: 900 } },
      ],
    });
    await stubJournal(page, () => ({
      posts: [post(1, { body, media: [PHOTO] })],
    }));
    await page.goto('/journal/');
    const card = page.getByRole('article');
    await expect(
      card.getByRole('heading', { level: 2, name: 'Pump day' }),
    ).toBeVisible();
    await expect(card.locator('img')).toHaveCount(1);
    const image = await card.locator('img').boundingBox();
    const box = await card.boundingBox();
    expect(image?.width).toBeLessThanOrEqual(200);
    expect(image?.x ?? 999).toBeLessThan((box?.x ?? 0) + 40);
  });

  test('shows who may read a post that is not public', async ({ page }) => {
    await stubSignIn(page, 'crew');
    await stubJournal(page, () => ({ posts: [post(1, { audience: 'Crew' })] }));
    await page.goto('/journal/');
    await expect(
      page.getByRole('article').getByText('Crew', { exact: true }),
    ).toBeVisible();
  });

  test('says so when there are no posts, and when a kind has none', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    await stubJournal(page, () => ({ posts: [] }));
    await page.goto('/journal/');
    await expect(
      page.getByText('The first entries are on their way'),
    ).toBeVisible();
    await page.getByRole('button', { name: 'Blog', exact: true }).click();
    await expect(page.getByText('No Blog posts yet.')).toBeVisible();
  });

  test('shows a failure with Try again that loads the page', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    let failing = true;
    await page.route(JOURNAL, (route) =>
      failing
        ? route.fulfill({
            status: 500,
            contentType: 'application/problem+json',
            body: '{}',
          })
        : ok(route, { posts: [post(1)] }),
    );
    await page.goto('/journal/');
    await expect(
      page.getByText('The posts could not be loaded.'),
    ).toBeVisible();
    failing = false;
    await page.getByRole('button', { name: 'Try again' }).click();
    await expect(
      page.getByRole('link', { name: 'Post number 1' }),
    ).toBeVisible();
  });

  for (const state of [
    'signedOut',
    'crew',
    'editor',
    'owner',
  ] as SignInState[]) {
    test(`shows the Write a post link ${state === 'editor' || state === 'owner' ? 'to' : 'not to'} ${state}`, async ({
      page,
    }) => {
      await stubSignIn(page, state);
      await stubJournal(page, () => ({ posts: [] }));
      await page.goto('/journal/');
      await waitForAccount(page, state);
      const link = page.getByRole('link', { name: 'Write a post' });
      if (state === 'editor' || state === 'owner') {
        await expect(link).toBeVisible();
      } else {
        await expect(link).toBeHidden();
      }
    });
  }

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`has no blocking accessibility violations, ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await stubSignIn(page, 'crew');
      await stubJournal(page, () => ({
        posts: [
          post(1, { audience: 'Crew', summary: 'What came out.' }),
          post(2, { kind: 'recipe', title: 'Banana bread' }),
          post(3, {
            kind: 'journal',
            title: '',
            summary: 'A note.',
            postId: 'N3',
          }),
        ],
        nextCursor: 'c2',
      }));
      await withoutObserver(page);
      await page.goto('/journal/');
      await expect(
        page.getByRole('link', { name: 'Banana bread' }),
      ).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });
  }
});

test.describe('Post view', () => {
  test('reads the id, draws the post with its photo from the media list and the video from youtube-nocookie.com', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    const asked = await stubJournal(page, () => ({
      posts: [
        post(1, {
          body: RICH_BODY,
          media: [PHOTO],
          coverMediaId: 'M1',
        }),
      ],
    }));
    await page.goto('/journal/post/?id=P1');
    await expect(
      page.getByRole('heading', { level: 1, name: 'Refit, part I' }),
    ).toBeVisible();
    expect(asked[0]?.get('postId')).toBe('P1');
    const photo = page.getByRole('img', { name: 'the old pump' });
    await expect(photo).toHaveAttribute('loading', 'lazy');
    // The size saved in the text wins over the file's own.
    await expect(photo).toHaveAttribute('width', '800');
    await expect(page.locator('figure[data-align="center"]')).toBeVisible();
    await expect(page.getByText('Pump out')).toBeVisible();
    await expect(
      page.getByRole('heading', { level: 2, name: 'Parts' }),
    ).toBeVisible();
    await expect(page.getByRole('link', { name: /the yard/ })).toHaveAttribute(
      'rel',
      'noopener noreferrer nofollow',
    );
    await expect(photo).not.toHaveAttribute('src', /expired\.example/);
    await expect(page.locator('iframe')).toHaveAttribute(
      'src',
      /^https:\/\/www\.youtube-nocookie\.com\/embed\/dQw4w9WgXcQ/,
    );
  });

  test('draws a photo once when the cover is the photo that is also in the text', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    const body = JSON.stringify({
      type: 'doc',
      content: [
        {
          type: 'heading',
          attrs: { level: 1 },
          content: [{ type: 'text', text: 'Pump day' }],
        },
        { type: 'paragraph', content: [{ type: 'text', text: 'It leaked.' }] },
        { type: 'image', attrs: { mediaId: 'M1' } },
      ],
    });
    await stubJournal(page, () => ({
      posts: [post(1, { body, media: [PHOTO], coverMediaId: 'M1' })],
    }));
    await page.goto('/journal/post/?id=P1');
    await expect(page.getByText('It leaked.')).toBeVisible();
    await expect(page.locator('article img')).toHaveCount(1);
  });

  test('shows HTML in the text as text and draws a javascript link as plain text', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    await stubJournal(page, () => ({
      posts: [
        post(1, {
          body: JSON.stringify({
            type: 'doc',
            content: [
              {
                type: 'paragraph',
                content: [
                  {
                    type: 'text',
                    text: '<script>window.hacked = true</script> <b>x</b>',
                  },
                  {
                    type: 'text',
                    text: 'bad link',
                    marks: [
                      {
                        type: 'link',
                        attrs: { href: 'javascript:window.hacked = true' },
                      },
                    ],
                  },
                ],
              },
            ],
          }),
        }),
      ],
    }));
    await page.goto('/journal/post/?id=P1');
    await expect(
      page.getByText('<script>window.hacked = true</script>'),
    ).toBeVisible();
    await expect(page.getByRole('link', { name: /bad link/ })).toHaveCount(0);
    expect(await page.evaluate(() => 'hacked' in window)).toBe(false);
  });

  test('says it cannot find a post the API answers 404 for, and when there is no id', async ({
    page,
  }) => {
    await stubSignIn(page, 'signedOut');
    await stubJournal(page, () => null);
    await page.goto('/journal/post/?id=nope');
    await expect(
      page.getByRole('heading', { name: 'We can’t find that post' }),
    ).toBeVisible();
    await page.goto('/journal/post/');
    await expect(
      page.getByRole('heading', { name: 'We can’t find that post' }),
    ).toBeVisible();
    await page.goto('/journal/post/?slug=post-1');
    await expect(
      page.getByRole('heading', { name: 'We can’t find that post' }),
    ).toBeVisible();
  });

  test('has a Print button, and a printed post is the post alone', async ({
    page,
  }) => {
    await stubSignIn(page, 'editor');
    await stubJournal(page, () => ({ posts: [post(1)] }));
    await page.goto('/journal/post/?id=P1');
    await expect(
      page.getByRole('button', { name: 'Print this post' }),
    ).toBeVisible();
    await page.emulateMedia({ media: 'print' });
    await expect(page.locator('body > header')).toBeHidden();
    await expect(page.locator('body > footer')).toBeHidden();
    await expect(
      page.getByRole('button', { name: 'Print this post' }),
    ).toBeHidden();
    await expect(
      page.getByRole('link', { name: 'Edit this post' }),
    ).toBeHidden();
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  });

  test('offers the Edit link to an Editor only', async ({ page }) => {
    await stubSignIn(page, 'editor');
    await stubJournal(page, () => ({ posts: [post(1)] }));
    await page.goto('/journal/post/?id=P1');
    await expect(
      page.getByRole('link', { name: 'Edit this post' }),
    ).toHaveAttribute('href', '/journal/edit/?post=P1');
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`has no blocking accessibility violations, ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await stubSignIn(page, 'signedOut');
      await stubJournal(page, () => ({
        posts: [
          post(1, {
            body: RICH_BODY,
            media: [PHOTO],
          }),
        ],
      }));
      await page.goto('/journal/post/?id=P1');
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
      await expectNoBlockingAxeViolations(page);
    });
  }
});
