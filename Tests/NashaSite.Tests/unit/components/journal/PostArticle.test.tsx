/*
 * Module Name
 *
 *      PostArticle.test.tsx
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 3
 *
 * Abstract
 *
 *      Tests: the post page draws the cover above the text only when the same
 *      photo is not already in the text.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { PostArticle } from '@site/components/journal/PostArticle';
import type {
  PostMediaResponse,
  PostResponse,
} from '@site/components/journal/post-model';

const photo = (mediaId: string): PostMediaResponse => ({
  mediaId,
  status: 'Ready',
  fileName: `${mediaId}.jpg`,
  contentType: 'image/jpeg',
  sizeBytes: 1,
  url: `https://files.example/${mediaId}.jpg`,
  width: 800,
  height: 600,
});

function post(coverMediaId: string): PostResponse {
  return {
    postId: 'P1',
    kind: 'blog',
    state: 'Published',
    body: JSON.stringify({
      type: 'doc',
      content: [
        {
          type: 'heading',
          attrs: { level: 1 },
          content: [{ type: 'text', text: 'Title' }],
        },
        { type: 'paragraph', content: [{ type: 'text', text: 'Text.' }] },
        { type: 'image', attrs: { mediaId: 'A' } },
      ],
    }),
    audience: 'Public',
    media: [photo('A'), photo('B')],
    coverMediaId,
    createdAt: '2026-12-14T15:00:00Z',
    updatedAt: '2026-12-14T15:00:00Z',
    publishedAt: '2026-12-14T15:00:00Z',
  };
}

const imagesOf = (html: string): number => html.match(/<img/g)?.length ?? 0;

describe('PostArticle cover', () => {
  it('draws a photo once when the cover is also in the text', () => {
    expect(
      imagesOf(
        renderToStaticMarkup(<PostArticle post={post('A')} canEdit={false} />),
      ),
    ).toBe(1);
  });

  it('draws a cover that is not in the text above it', () => {
    expect(
      imagesOf(
        renderToStaticMarkup(<PostArticle post={post('B')} canEdit={false} />),
      ),
    ).toBe(2);
  });

  it('has a Print button and marks what the printed page leaves out', () => {
    const html = renderToStaticMarkup(
      <PostArticle post={post('m1')} canEdit={false} />,
    );
    expect(html).toContain('Print this post');
    expect(html).toContain('journal-post print-light');
    expect(html).toContain('post-actions');
  });
});
