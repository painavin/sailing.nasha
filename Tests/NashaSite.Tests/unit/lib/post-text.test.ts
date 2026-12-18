/*
 * Module Name
 *
 *      post-text.test.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 6
 *
 * Abstract
 *
 *      Tests: the plain text and the excerpt of a TipTap JSON body, and the
 *      shared extension list's one custom attribute, mediaId.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { getSchema } from '@tiptap/core';
import { describe, expect, it } from 'vitest';
import { POST_EXTENSIONS } from '@site/lib/post-extensions';
import { bodyExcerpt, bodyText } from '@site/lib/post-text';

const body = JSON.stringify({
  type: 'doc',
  content: [
    {
      type: 'paragraph',
      content: [{ type: 'text', text: 'Anchored at last' }],
    },
    { type: 'paragraph', content: [{ type: 'text', text: 'then ashore' }] },
  ],
});

describe('post text', () => {
  it('gives the plain text of the paragraphs', () => {
    expect(bodyText(body)).toBe('Anchored at last then ashore');
  });

  it('cuts an excerpt with an ellipsis and leaves a short text alone', () => {
    expect(bodyExcerpt(body, 8)).toBe('Anchored…');
    expect(bodyExcerpt(body, 100)).toBe('Anchored at last then ashore');
  });

  it('gives an empty text for a body that is not a document', () => {
    expect(bodyText('')).toBe('');
    expect(bodyText('# Markdown')).toBe('');
    expect(bodyText('"a string"')).toBe('');
  });
});

describe('post extensions', () => {
  it('has the image node with a mediaId attribute and the YouTube and link parts', () => {
    const schema = getSchema(POST_EXTENSIONS);
    expect(schema.nodes.image?.spec.attrs).toHaveProperty('mediaId');
    expect(schema.nodes.youtube).toBeDefined();
    expect(schema.marks.link).toBeDefined();
    expect(schema.nodes.table).toBeDefined();
  });

  it("keeps the image size and alignment as TipTap's own attributes", () => {
    const attrs = getSchema(POST_EXTENSIONS).nodes.image?.spec.attrs;
    expect(attrs).toHaveProperty('width');
    expect(attrs).toHaveProperty('height');
    expect(attrs).toHaveProperty('textAlign');
  });
});
