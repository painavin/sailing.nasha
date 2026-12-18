/*
 * Module Name
 *
 *      PostCard.test.tsx
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 4
 *
 * Abstract
 *
 *      Tests: a card shows one small decorative thumbnail (the cover, else the
 *      first Ready photo of the text) and never the full-size photos of the
 *      text.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { PostCard, thumbnailOf } from '@site/components/journal/PostCard';
import type {
  PostMediaResponse,
  PostResponse,
} from '@site/components/journal/post-model';

const photo = (
  mediaId: string,
  over: Partial<PostMediaResponse> = {},
): PostMediaResponse => ({
  mediaId,
  status: 'Ready',
  fileName: `${mediaId}.jpg`,
  contentType: 'image/jpeg',
  sizeBytes: 1,
  url: `https://files.example/${mediaId}.jpg`,
  width: 1600,
  height: 1200,
  ...over,
});

const image = (mediaId: string) => ({ type: 'image', attrs: { mediaId } });
const text = (value: string) => ({
  type: 'paragraph',
  content: [{ type: 'text', text: value }],
});
const body = (...blocks: object[]) =>
  JSON.stringify({
    type: 'doc',
    content: [
      {
        type: 'heading',
        attrs: { level: 1 },
        content: [{ type: 'text', text: 'Title' }],
      },
      ...blocks,
    ],
  });

function post(over: Partial<PostResponse>): PostResponse {
  return {
    postId: 'P1',
    kind: 'blog',
    state: 'Published',
    body: body(text('Hello')),
    audience: 'Public',
    media: [],
    createdAt: '2026-12-14T15:00:00Z',
    updatedAt: '2026-12-14T15:00:00Z',
    publishedAt: '2026-12-14T15:00:00Z',
    ...over,
  };
}

describe('PostCard thumbnail', () => {
  it('prefers the cover, else the first photo of the text, and skips photos not Ready', () => {
    const media = [
      photo('A'),
      photo('B'),
      photo('C', { status: 'Pending', url: null }),
    ];
    expect(
      thumbnailOf(post({ media, coverMediaId: 'B', body: body(image('A')) }))
        ?.mediaId,
    ).toBe('B');
    expect(
      thumbnailOf(post({ media, body: body(image('B'), image('A')) }))?.mediaId,
    ).toBe('B');
    expect(
      thumbnailOf(post({ media, body: body(image('C'), image('A')) })),
    ).toBeUndefined();
    expect(thumbnailOf(post({ media }))).toBeUndefined();
  });

  it('draws one small decorative image in a titled card, however many photos the text has', () => {
    const html = renderToStaticMarkup(
      <PostCard
        post={post({
          media: [photo('A'), photo('B')],
          body: body(text('Hello'), image('A'), image('B')),
        })}
      />,
    );
    expect(html.match(/<img/g)).toHaveLength(1);
    expect(html).toContain('alt=""');
    expect(html).toContain('post-thumb');
  });

  it('draws an untitled journal note as its text with a thumbnail, not its photos', () => {
    const note = post({
      kind: 'journal',
      media: [photo('A'), photo('B')],
      body: JSON.stringify({
        type: 'doc',
        content: [
          { type: 'heading', attrs: { level: 1 } },
          text('Anchored at last.'),
          image('A'),
          image('B'),
        ],
      }),
    });
    const html = renderToStaticMarkup(<PostCard post={note} />);
    expect(html).toContain('Anchored at last.');
    expect(html.match(/<img/g)).toHaveLength(1);
    expect(html).not.toContain('<figure');
  });
});
