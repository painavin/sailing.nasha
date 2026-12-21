/*
 * Module Name
 *
 *      PostBody.test.tsx
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 6
 *      docs/architecture/content/posts.md section 7
 *
 * Abstract
 *
 *      Tests: the reader draws TipTap's JSON text with TipTap's static
 *      renderer: photos from the media list by id, a quiet box for an unknown
 *      photo, links of other schemes as text, no script, a no-cookie video, no
 *      HTML set.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { PostBody } from '@site/components/journal/PostBody';
import type { PostMediaResponse } from '@site/components/journal/post-model';

const PHOTO: PostMediaResponse = {
  mediaId: 'M1',
  status: 'Ready',
  fileName: 'pump.jpg',
  contentType: 'image/jpeg',
  sizeBytes: 1,
  url: 'https://files.example/pump.jpg?sig=fresh',
  width: 800,
  height: 600,
};

const draw = (content: unknown[], media: PostMediaResponse[] = [PHOTO]) =>
  renderToStaticMarkup(
    <PostBody body={JSON.stringify({ type: 'doc', content })} media={media} />,
  );

const paragraph = (...inline: unknown[]) => ({
  type: 'paragraph',
  content: inline,
});

describe('PostBody', () => {
  it('draws a photo from the media list, not from the address saved in the text', () => {
    const html = draw([
      {
        type: 'image',
        attrs: {
          src: 'https://expired.example/old',
          alt: 'the old pump',
          title: 'Pump out',
          mediaId: 'M1',
        },
      },
    ]);
    expect(html).toContain('src="https://files.example/pump.jpg?sig=fresh"');
    expect(html).toContain('alt="the old pump"');
    expect(html).toContain('<figcaption>Pump out</figcaption>');
    expect(html).not.toContain('expired.example');
  });

  it('draws the saved width, height and alignment of a photo', () => {
    const html = draw([
      {
        type: 'image',
        attrs: { mediaId: 'M1', width: 400, height: 300, textAlign: 'center' },
      },
    ]);
    expect(html).toContain('width="400"');
    expect(html).toContain('height="300"');
    expect(html).toContain('data-align="center"');
  });

  it('holds a stored photo size to a safe range and ignores an unknown alignment', () => {
    const huge = draw([
      {
        type: 'image',
        attrs: { mediaId: 'M1', width: 99999, height: 1, textAlign: 'justify' },
      },
    ]);
    expect(huge).toContain('width="2400"');
    expect(huge).toContain('height="40"');
    expect(huge).not.toContain('data-align');
    expect(
      draw([
        { type: 'image', attrs: { mediaId: 'M1', width: -5, height: -5 } },
      ]),
    ).toContain('width="40"');
    const plain = draw([{ type: 'image', attrs: { mediaId: 'M1' } }]);
    expect(plain).toContain('width="800"');
    expect(plain).toContain('height="600"');
  });

  it('draws a table with its header cells', () => {
    const cell = (type: string, text: string) => ({
      type,
      content: [paragraph({ type: 'text', text })],
    });
    const html = draw([
      {
        type: 'table',
        content: [
          {
            type: 'tableRow',
            content: [cell('tableHeader', 'Item'), cell('tableHeader', 'Qty')],
          },
          {
            type: 'tableRow',
            content: [cell('tableCell', 'Rope'), cell('tableCell', '2')],
          },
        ],
      },
    ]);
    expect(html).toContain('<table');
    expect(html).toContain('<th');
    expect(html).toContain('<td');
    expect(html).toContain('Rope');
  });

  it('draws the quiet box for a photo that is not in the media list or not Ready', () => {
    const attrs = { src: '', alt: 'gone', title: null };
    const unknown = draw([
      { type: 'image', attrs: { ...attrs, mediaId: 'NOPE' } },
    ]);
    const pending = draw(
      [{ type: 'image', attrs: { ...attrs, mediaId: 'M1' } }],
      [{ ...PHOTO, status: 'Pending' }],
    );
    expect(unknown).toContain('Photo not available: gone');
    expect(pending).toContain('Photo not available: gone');
  });

  it('draws a link of http, https or mailto and the text only of any other scheme', () => {
    const link = (href: string) =>
      draw([
        paragraph({
          type: 'text',
          text: 'go',
          marks: [{ type: 'link', attrs: { href } }],
        }),
      ]);
    expect(link('https://example.com')).toContain('href="https://example.com"');
    expect(link('https://example.com')).toContain(
      'rel="noopener noreferrer nofollow"',
    );
    expect(link('javascript:alert(1)')).not.toContain('<a ');
    expect(link('javascript:alert(1)')).toContain('go');
    expect(link('data:text/html,x')).not.toContain('href');
  });

  it('keeps raw HTML in the text as text, so no script survives', () => {
    const html = draw([
      paragraph({ type: 'text', text: '<script>alert(1)</script>' }),
    ]);
    expect(html).not.toContain('<script>');
    expect(html).toContain('&lt;script&gt;');
  });

  it('draws a YouTube node as a no-cookie player of the id only', () => {
    const html = draw([
      { type: 'youtube', attrs: { src: 'https://youtu.be/dQw4w9WgXcQ' } },
    ]);
    expect(html).toContain(
      'src="https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ"',
    );
    expect(html).toContain('sandbox=');
    expect(
      draw([{ type: 'youtube', attrs: { src: 'https://evil.example/x' } }]),
    ).not.toContain('iframe');
  });

  it('draws text that is not a document as nothing, and the starter kit blocks as elements', () => {
    expect(
      renderToStaticMarkup(<PostBody body="# not json" media={[]} />),
    ).toBe('<div class="post-prose"></div>');
    const html = draw([
      {
        type: 'heading',
        attrs: { level: 2 },
        content: [{ type: 'text', text: 'Parts' }],
      },
      {
        type: 'bulletList',
        content: [
          {
            type: 'listItem',
            content: [paragraph({ type: 'text', text: 'one' })],
          },
        ],
      },
      { type: 'blockquote', content: [paragraph({ type: 'text', text: 'q' })] },
    ]);
    expect(html).toContain('<h2>Parts</h2>');
    expect(html).toContain('<ul>');
    expect(html).toContain('<blockquote>');
  });
});

describe('PostBody: everything the editor can write', () => {
  const marked = (type: string, attrs?: object) =>
    draw([
      paragraph({
        type: 'text',
        text: 'word',
        marks: [attrs === undefined ? { type } : { type, attrs }],
      }),
    ]);

  it('draws underline, superscript, subscript and a plain highlight', () => {
    expect(marked('underline')).toContain('<u>word</u>');
    expect(marked('superscript')).toContain('<sup>word</sup>');
    expect(marked('subscript')).toContain('<sub>word</sub>');
    expect(marked('highlight')).toContain('<mark>word</mark>');
  });

  it('draws a highlight colour that is a plain colour and refuses one that could load an address', () => {
    expect(marked('highlight', { color: '#ffe066' })).toContain(
      'background-color:#ffe066',
    );
    expect(
      marked('highlight', { color: 'var(--tt-color-highlight-green)' }),
    ).toContain('background-color:var(--tt-color-highlight-green)');
    const bad = marked('highlight', {
      color: 'red;background:url(https://evil.example/x)',
    });
    expect(bad).not.toContain('evil.example');
    expect(bad).toContain('<mark>word</mark>');
  });

  it('draws every text alignment on paragraphs and headings', () => {
    for (const align of ['left', 'center', 'right', 'justify']) {
      const html = draw([
        {
          type: 'paragraph',
          attrs: { textAlign: align },
          content: [{ type: 'text', text: 'x' }],
        },
        {
          type: 'heading',
          attrs: { level: 3, textAlign: align },
          content: [{ type: 'text', text: 'h' }],
        },
      ]);
      expect(html).toContain(`text-align:${align}`);
    }
  });

  it('draws headings one to four', () => {
    for (const level of [1, 2, 3, 4]) {
      const html = draw([
        { type: 'paragraph' },
        {
          type: 'heading',
          attrs: { level },
          content: [{ type: 'text', text: 'h' }],
        },
      ]);
      expect(html).toContain(`<h${String(level)}`);
    }
  });

  it('draws a task list with read-only checkboxes and the horizontal rule', () => {
    const item = (checked: boolean, text: string) => ({
      type: 'taskItem',
      attrs: { checked },
      content: [paragraph({ type: 'text', text })],
    });
    const html = draw([
      {
        type: 'taskList',
        content: [item(true, 'flour'), item(false, 'yeast')],
      },
      { type: 'horizontalRule' },
    ]);
    expect(html).toContain('data-type="taskList"');
    expect(html).toContain('data-checked="true"');
    expect(html).toContain('data-checked="false"');
    expect(html.match(/<input[^>]*disabled/g)).toHaveLength(2);
    expect(html).toContain('Done: ');
    expect(html).toContain('<hr');
  });

  it('draws an http link as a link too', () => {
    const html = draw([
      paragraph({
        type: 'text',
        text: 'old',
        marks: [{ type: 'link', attrs: { href: 'http://example.com/a' } }],
      }),
    ]);
    expect(html).toContain('href="http://example.com/a"');
  });

  it('leaves out the title heading only when asked, and an empty first heading always', () => {
    const body = JSON.stringify({
      type: 'doc',
      content: [
        {
          type: 'heading',
          attrs: { level: 1 },
          content: [{ type: 'text', text: 'Refit' }],
        },
        paragraph({ type: 'text', text: 'text' }),
      ],
    });
    expect(renderToStaticMarkup(<PostBody body={body} media={[]} />)).toContain(
      '<h1',
    );
    expect(
      renderToStaticMarkup(<PostBody body={body} media={[]} skipTitle />),
    ).not.toContain('<h1');
    const empty = JSON.stringify({
      type: 'doc',
      content: [
        { type: 'heading', attrs: { level: 1 } },
        paragraph({ type: 'text', text: 'x' }),
      ],
    });
    expect(
      renderToStaticMarkup(<PostBody body={empty} media={[]} />),
    ).not.toContain('<h1');
  });

  it('leaves the photos out when asked to (the list card draws them as its thumbnail)', () => {
    const body = JSON.stringify({
      type: 'doc',
      content: [
        paragraph({ type: 'text', text: 'Hello' }),
        { type: 'image', attrs: { mediaId: 'M1' } },
      ],
    });
    const html = renderToStaticMarkup(
      <PostBody body={body} media={[PHOTO]} hidePhotos />,
    );
    expect(html).toContain('Hello');
    expect(html).not.toContain('<img');
  });
});

describe('PostBody file block', () => {
  const PDF: PostMediaResponse = {
    mediaId: 'PDF1',
    status: 'Ready',
    fileName: 'radio-card.pdf',
    contentType: 'application/pdf',
    sizeBytes: 5000,
    url: 'https://files.example/radio-card.pdf?sig=fresh',
  };
  const fileNode = {
    type: 'file',
    attrs: { mediaId: 'PDF1', name: 'Radio card' },
  };

  it('draws a download link from the media list, opening in a new tab', () => {
    const html = draw([fileNode], [PDF]);
    expect(html).toContain(
      'href="https://files.example/radio-card.pdf?sig=fresh"',
    );
    expect(html).toContain('class="post-file"');
    expect(html).toContain('target="_blank"');
    expect(html).toContain('rel="noopener noreferrer"');
    expect(html).toContain('Radio card');
    expect(html).toContain('PDF, opens in a new tab');
  });

  it('draws a plain disabled button, with no link, when the reader has no read link', () => {
    for (const media of [
      [],
      [{ ...PDF, url: null }],
      [{ ...PDF, status: 'Pending' as const }],
    ]) {
      const html = draw([fileNode], media);
      expect(html).not.toContain('href=');
      expect(html).toContain('aria-disabled="true"');
      expect(html).toContain('Radio card');
    }
  });

  it('never takes an address from the saved text', () => {
    const html = draw(
      [
        {
          type: 'file',
          attrs: { mediaId: 'PDF1', name: 'x', href: 'https://evil.example/' },
        },
      ],
      [{ ...PDF, url: null }],
    );
    expect(html).not.toContain('evil.example');
  });

  it('leaves the file out of a list card, as it does the photos', () => {
    const html = renderToStaticMarkup(
      <PostBody
        body={JSON.stringify({ type: 'doc', content: [fileNode] })}
        media={[PDF]}
        hidePhotos
      />,
    );
    expect(html).not.toContain('post-file');
  });
});
