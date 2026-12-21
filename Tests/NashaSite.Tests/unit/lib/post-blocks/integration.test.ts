/*
 * Module Name
 *
 *      integration.test.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-blocks.md sections 2, 3 and 6
 *
 * Abstract
 *
 *      Tests: the six blocks together in the shared extension list (one
 *      heading, one schema), the reader drawing a post that holds all six,
 *      and an old post with none of them. The unit environment has no DOM
 *      (no jsdom, no @tiptap/html), so parseHTML round trips and the editor's
 *      toolbar are not run here.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { getSchema } from '@tiptap/core';
import type { JSONContent } from '@tiptap/core';
import { Fragment } from '@tiptap/pm/model';
import { createElement } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { PostBody } from '@site/components/journal/PostBody';
import { POST_EXTENSIONS } from '@site/lib/post-extensions';

function text(value: string): JSONContent {
  return { type: 'text', text: value };
}

function paragraph(...content: JSONContent[]): JSONContent {
  return { type: 'paragraph', content };
}

const ALL_SIX: JSONContent = {
  type: 'doc',
  content: [
    { type: 'heading', attrs: { level: 1 }, content: [text('Title')] },
    {
      type: 'heading',
      attrs: { level: 2, eyebrow: 'Getting there' },
      content: [text('Logistics')],
    },
    {
      type: 'callout',
      attrs: { variant: 'red' },
      content: [paragraph(text('Lift the red cover.'))],
    },
    {
      type: 'columns',
      content: [
        {
          type: 'card',
          attrs: { number: '1', tone: 'green' },
          content: [paragraph(text('Power on'))],
        },
        {
          type: 'card',
          content: [
            {
              type: 'callout',
              attrs: { variant: 'gold' },
              content: [paragraph(text('A callout in a card'))],
            },
          ],
        },
      ],
    },
    paragraph(
      text('Vessel '),
      { type: 'blank', attrs: { width: 'long', hint: 'vessel name' } },
      text(' '),
      {
        ...text('OWNER'),
        marks: [{ type: 'label', attrs: { tone: 'owner' } }],
      },
    ),
    { type: 'pageBreak' },
    paragraph(text('After the break')),
  ],
};

const OLD_POST: JSONContent = {
  type: 'doc',
  content: [
    { type: 'heading', attrs: { level: 1 }, content: [text('Old post')] },
    paragraph(text('Plain '), { ...text('bold'), marks: [{ type: 'bold' }] }),
    {
      type: 'bulletList',
      content: [{ type: 'listItem', content: [paragraph(text('one'))] }],
    },
  ],
};

function read(doc: JSONContent, skipTitle = false): string {
  return renderToStaticMarkup(
    createElement(PostBody, {
      body: JSON.stringify(doc),
      media: [],
      skipTitle,
    }),
  );
}

describe('the shared extension list', () => {
  it('builds one schema that holds all six blocks', () => {
    const schema = getSchema(POST_EXTENSIONS);
    for (const name of ['callout', 'columns', 'card', 'blank', 'pageBreak']) {
      expect(schema.nodes[name], name).toBeDefined();
    }
    expect(schema.marks.label).toBeDefined();
    expect(schema.nodes.heading?.spec.attrs).toHaveProperty('eyebrow');
  });

  it('has one heading: StarterKit gives its own up', () => {
    const names: string[] = POST_EXTENSIONS.map((extension) => extension.name);
    expect(names.filter((name) => name === 'heading')).toHaveLength(1);
    const kit = POST_EXTENSIONS.find((extension) => {
      return extension.name === 'starterKit';
    });
    expect((kit?.options as { heading: unknown }).heading).toBe(false);
  });

  it('keeps the title first: a callout cannot open a post', () => {
    const schema = getSchema(POST_EXTENSIONS);
    const bad: JSONContent = {
      type: 'doc',
      content: [
        {
          type: 'callout',
          content: [paragraph(text('first'))],
        },
      ],
    };
    expect(() => {
      schema.nodeFromJSON(bad).check();
    }).toThrow();
    expect(() => {
      schema.nodeFromJSON(ALL_SIX).check();
    }).not.toThrow();
  });

  it('lets a card start with a heading (the title rule is for the top level)', () => {
    const schema = getSchema(POST_EXTENSIONS);
    const heading: JSONContent = {
      type: 'heading',
      attrs: { level: 3 },
      content: [text('Power on')],
    };
    const card: JSONContent = { type: 'card', content: [heading] };
    const doc: JSONContent = {
      type: 'doc',
      content: [
        { type: 'heading', attrs: { level: 1 }, content: [text('T')] },
        { type: 'columns', content: [card, card] },
      ],
    };
    expect(() => {
      schema.nodeFromJSON(doc).check();
    }).not.toThrow();
  });

  it('lets a card hold a callout but a callout not hold columns', () => {
    const schema = getSchema(POST_EXTENSIONS);
    const { card, callout, columns } = schema.nodes;
    expect(card?.validContent(Fragment.from(callout?.createAndFill()))).toBe(
      true,
    );
    expect(callout?.validContent(Fragment.from(columns?.createAndFill()))).toBe(
      false,
    );
  });
});

describe('the reader', () => {
  it('draws a post with all six blocks with the contract classes', () => {
    const html: string = read(ALL_SIX);
    expect(html).toContain('<h2 data-eyebrow="Getting there"');
    expect(html).toContain('class="post-callout" data-variant="red"');
    expect(html).toContain('class="post-columns" data-count="2"');
    expect(html).toContain('class="post-card" data-tone="green"');
    expect(html).toContain('data-number="1"');
    expect(html).toContain('class="post-callout" data-variant="gold"');
    expect(html).toContain('class="post-blank"');
    expect(html).toContain('data-hint="vessel name"');
    expect(html).toContain('class="post-label" data-tone="owner"');
    expect(html).toContain('class="post-page-break"');
    expect(html).not.toContain('could not be shown');
  });

  it('leaves the title out when the article draws it', () => {
    expect(read(ALL_SIX, true)).not.toContain('>Title<');
    expect(read(ALL_SIX)).toContain('>Title<');
  });

  it('reads an unknown attribute value as the default', () => {
    const odd: JSONContent = {
      type: 'doc',
      content: [
        { type: 'heading', attrs: { level: 1 }, content: [text('T')] },
        {
          type: 'callout',
          attrs: { variant: 'javascript:alert(1)' },
          content: [paragraph(text('x'))],
        },
      ],
    };
    const html: string = read(odd);
    expect(html).toContain('data-variant="boxed"');
    expect(html).not.toContain('javascript');
  });

  it('still draws an old post with none of the blocks', () => {
    const html: string = read(OLD_POST);
    expect(html).toContain('Old post');
    expect(html).toContain('<strong>bold</strong>');
    expect(html).toContain('<li>');
    expect(html).not.toContain('post-callout');
    expect(html).not.toContain('could not be shown');
  });
});
