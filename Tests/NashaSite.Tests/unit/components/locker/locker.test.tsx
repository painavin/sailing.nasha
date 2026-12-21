/*
 * Module Name
 *
 *      locker.test.tsx
 *
 * Reference
 *
 *      docs/architecture/site/locker.md section 7
 *
 * Abstract
 *
 *      Tests: the guides in A to Z order, where a card opens, the Locker's
 *      loading, empty, error and ready states, the sheet (banner, paper,
 *      footer line, Print button), a post that is not a guide being "not
 *      found", and that the sheet template loads nothing from outside.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { Guides } from '@site/components/locker/LockerIndex';
import {
  guideFrom,
  guideHref,
  guideIdHref,
  NEW_GUIDE_HREF,
  sortGuides,
} from '@site/components/locker/locker-model';
import SheetPage, {
  Sheet,
  SHEET_FOOTER,
} from '@site/components/locker/SheetPage';
import type { PostList } from '@site/components/journal/use-post-list';
import type { PostResponse } from '@site/components/journal/post-model';

function body(title: string, ...paragraphs: string[]): string {
  return JSON.stringify({
    type: 'doc',
    content: [
      {
        type: 'heading',
        attrs: { level: 1 },
        content: [{ type: 'text', text: title }],
      },
      ...paragraphs.map((text) => ({
        type: 'paragraph',
        content: [{ type: 'text', text }],
      })),
    ],
  });
}

function guide(postId: string, title: string, kind = 'guide'): PostResponse {
  return {
    postId,
    kind,
    state: 'Published',
    body: body(title, 'Call on channel 16.'),
    audience: 'Public',
    media: [],
    createdAt: '2026-12-16T00:00:00Z',
    updatedAt: '2026-12-16T00:00:00Z',
    publishedAt: '2026-12-16T00:00:00Z',
  };
}

function list(over: Partial<PostList>): PostList {
  return {
    posts: [],
    phase: 'ready',
    failure: null,
    hasMore: false,
    loadingMore: false,
    moreFailure: null,
    announcement: '',
    loadMore: () => undefined,
    reload: () => undefined,
    ...over,
  };
}

describe('locker model', () => {
  it('lists guides A to Z by title, ignoring case, and drops other kinds', () => {
    const sorted = sortGuides([
      guide('3', 'safety briefing'),
      guide('1', 'Radio emergency protocol'),
      guide('9', 'Aardvark', 'blog'),
      guide('2', 'Anchoring'),
    ]);
    expect(sorted.map((post) => post.postId)).toEqual(['2', '1', '3']);
  });

  it('keeps two guides of one title in a steady order', () => {
    const sorted = sortGuides([guide('b', 'Same'), guide('a', 'Same')]);
    expect(sorted.map((post) => post.postId)).toEqual(['a', 'b']);
  });

  it('opens a card on the sheet page, with the id encoded', () => {
    expect(guideHref(guide('01 A', 'x'))).toBe('/locker/guide/?id=01%20A');
    expect(guideIdHref('sailing-with-us')).toBe(
      '/locker/guide/?id=sailing-with-us',
    );
    expect(NEW_GUIDE_HREF).toBe('/journal/edit/?new=guide');
  });

  it('takes the post of a by-id answer only when it is a guide', () => {
    expect(guideFrom({ posts: [guide('1', 'x')] })?.postId).toBe('1');
    expect(guideFrom({ posts: [guide('1', 'x', 'blog')] })).toBeNull();
    expect(guideFrom({ posts: [] })).toBeNull();
  });
});

describe('Locker cards', () => {
  it('says it is loading', () => {
    const html = renderToStaticMarkup(
      <Guides list={list({ phase: 'loading' })} />,
    );
    expect(html).toContain('Loading the guides');
    expect(html).toContain('role="status"');
  });

  it('says there are no guides yet', () => {
    const html = renderToStaticMarkup(<Guides list={list({})} />);
    expect(html).toContain('No guides yet');
  });

  it('says it failed, with a way to try again', () => {
    const html = renderToStaticMarkup(
      <Guides
        list={list({
          phase: 'failed',
          failure: { ok: false, kind: 'failed', status: 500, problem: null },
        })}
      />,
    );
    expect(html).toContain('role="alert"');
    expect(html).toContain('The guides could not be loaded.');
    expect(html).toContain('Try again');
  });

  it('draws one card per guide, A to Z, each opening its sheet', () => {
    const html = renderToStaticMarkup(
      <Guides
        list={list({
          posts: [guide('B2', 'Safety briefing'), guide('A1', 'Anchoring')],
        })}
      />,
    );
    expect(html.indexOf('Anchoring')).toBeLessThan(
      html.indexOf('Safety briefing'),
    );
    expect(html).toContain('href="/locker/guide/?id=A1"');
    expect(html).toContain('href="/locker/guide/?id=B2"');
    expect(html).not.toContain('/journal/post/');
    expect(html.match(/<article class="post-card /g)).toHaveLength(2);
  });
});

describe('the sheet', () => {
  const html = renderToStaticMarkup(
    <Sheet
      post={guide('A1', 'Radio emergency protocol')}
      onReload={() => undefined}
    />,
  );

  it('draws the title in the banner, the text on the paper and the footer line', () => {
    expect(html).toContain('class="sheet-banner"');
    expect(html).toMatch(/<h1[^>]*>Radio emergency protocol<\/h1>/);
    expect(html).toContain('Call on channel 16.');
    expect(html).toContain('class="sheet-footer"');
    expect(SHEET_FOOTER).toBe('sailingnasha.com · Keep this sheet aboard');
    expect(html).toContain(SHEET_FOOTER);
  });

  it('draws the title once: the body’s own heading is not repeated', () => {
    expect(html.match(/Radio emergency protocol/g)).toHaveLength(1);
  });

  it('has a Print button and a way back, both left off the paper', () => {
    expect(html).toContain('Print this sheet');
    expect(html).toContain('<button type="button"');
    expect(html).toContain('href="/locker/"');
    expect(html).toMatch(/class="sheet-actions[^"]*"[^>]*>.*Print this sheet/s);
    expect(html.indexOf('sheet-actions')).toBeLessThan(
      html.indexOf('locker-sheet'),
    );
  });

  it('prints in the light colours always', () => {
    expect(html).toContain('locker-sheet print-light');
  });

  it('shows only a loading line before the browser has read the address', () => {
    const shell = renderToStaticMarkup(<SheetPage />);
    expect(shell).toContain('Loading the guide');
    expect(shell).not.toContain('sheet-banner');
  });
});

describe('the sheet template', () => {
  const css = readFileSync(
    join(
      import.meta.dirname,
      '..',
      '..',
      '..',
      '..',
      '..',
      'Webs',
      'NashaSite',
      'src',
      'components',
      'locker',
      'sheet.css',
    ),
    'utf8',
  );

  it('has the first print styles: Letter, colours kept, header and footer hidden', () => {
    expect(css).toContain('@page');
    expect(css).toContain('size: Letter');
    expect(css).toContain('print-color-adjust: exact');
    expect(css).toMatch(/body:has\(\.locker-sheet\) > header/);
    expect(css).toMatch(/body:has\(\.locker-sheet\) > footer/);
    expect(css).toContain('.sheet-actions');
    expect(css).toContain('break-inside: avoid');
  });

  it('loads nothing from outside', () => {
    expect(css).not.toMatch(/url\(|@import|https?:/);
  });
});
