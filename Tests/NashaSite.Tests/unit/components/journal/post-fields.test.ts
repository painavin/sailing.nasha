/*
 * Module Name
 *
 *      post-fields.test.ts
 *
 * Reference
 *
 *      docs/architecture/site/post-editor.md section 2
 *
 * Abstract
 *
 *      Tests: the title is the first heading, the summary the first paragraph
 *      with text cut to 400 characters at a word, nothing from a list, a quote
 *      or a photo, and an unreadable body gives nothing.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  cutSummary,
  deriveFields,
  firstPhotoId,
  photoIds,
  startsWithTitle,
  SUMMARY_MAX_CHARS,
  untitledName,
} from '@site/components/journal/post-fields';

const text = (value: string, marks?: object[]) => ({
  type: 'text',
  text: value,
  ...(marks === undefined ? {} : { marks }),
});
const doc = (...blocks: object[]) =>
  JSON.stringify({ type: 'doc', content: blocks });
const heading = (level: number, ...inline: object[]) => ({
  type: 'heading',
  attrs: { level },
  content: inline,
});
const paragraph = (...inline: object[]) => ({
  type: 'paragraph',
  content: inline,
});

describe('post fields', () => {
  it('takes the title from the first heading with its marks dropped and its spaces tidied', () => {
    const body = doc(
      heading(1, text('  Refit,  '), text('part I', [{ type: 'bold' }])),
      paragraph(),
    );
    expect(deriveFields(body).title).toBe('Refit, part I');
  });

  it('has no title when the first block is not a heading or the heading is empty', () => {
    expect(deriveFields(doc(paragraph(text('Hello')))).title).toBe('');
    expect(deriveFields(doc(heading(1), paragraph(text('Hello')))).title).toBe(
      '',
    );
  });

  it('takes the summary from the first paragraph that has text', () => {
    const body = doc(
      heading(1, text('T')),
      paragraph(),
      paragraph(text('First  words'), text(' here', [{ type: 'italic' }])),
      paragraph(text('Second')),
    );
    expect(deriveFields(body).summary).toBe('First words here');
  });

  it('skips paragraphs inside lists and quotes, photos and videos', () => {
    const body = doc(
      heading(1, text('T')),
      {
        type: 'bulletList',
        content: [
          { type: 'listItem', content: [paragraph(text('in a list'))] },
        ],
      },
      { type: 'blockquote', content: [paragraph(text('quoted'))] },
      { type: 'image', attrs: { mediaId: 'A', alt: 'x' } },
      { type: 'youtube', attrs: { src: 'https://youtu.be/dQw4w9WgXcQ' } },
      paragraph(text('Real text')),
    );
    expect(deriveFields(body).summary).toBe('Real text');
  });

  it('keeps a summary of exactly 400 characters and cuts 401 at a word with an ellipsis', () => {
    const exact = 'a'.repeat(SUMMARY_MAX_CHARS);
    expect(cutSummary(exact)).toBe(exact);
    const words = `${'word '.repeat(80)}tail`;
    expect(words.length).toBeGreaterThan(SUMMARY_MAX_CHARS);
    const cut = cutSummary(words);
    expect(cut.length).toBeLessThanOrEqual(SUMMARY_MAX_CHARS);
    expect(cut.endsWith('…')).toBe(true);
    expect(cut).not.toContain('tail');
    expect(cut.slice(0, -1).endsWith(' ')).toBe(false);
  });

  it('cuts a single very long word where it must', () => {
    const cut = cutSummary('x'.repeat(500));
    expect(cut).toHaveLength(SUMMARY_MAX_CHARS);
    expect(cut.endsWith('…')).toBe(true);
  });

  it('gives nothing for an empty or unreadable body', () => {
    expect(deriveFields('')).toEqual({ title: '', summary: '' });
    expect(deriveFields('# not json')).toEqual({ title: '', summary: '' });
    expect(deriveFields('42')).toEqual({ title: '', summary: '' });
  });

  it('knows whether the body starts with a level 1 title and names an untitled post by its kind', () => {
    expect(startsWithTitle(doc(heading(1, text('T'))))).toBe(true);
    expect(startsWithTitle(doc(heading(2, text('T'))))).toBe(false);
    expect(startsWithTitle(doc(paragraph(text('T'))))).toBe(false);
    expect(untitledName('journal')).toBe('Untitled journal note');
    expect(untitledName('recipe')).toBe('Untitled post');
  });
});

describe('firstPhotoId', () => {
  it('finds the first photo of the text, also inside a list, and nothing when there is none', () => {
    const image = (mediaId: string) => ({ type: 'image', attrs: { mediaId } });
    expect(
      firstPhotoId(
        doc(
          heading(1, text('T')),
          paragraph(text('x')),
          image('A'),
          image('B'),
        ),
      ),
    ).toBe('A');
    expect(
      firstPhotoId(
        doc(heading(1, text('T')), {
          type: 'bulletList',
          content: [{ type: 'listItem', content: [image('L')] }],
        }),
      ),
    ).toBe('L');
    expect(
      firstPhotoId(doc(heading(1, text('T')), paragraph(text('x')))),
    ).toBeNull();
    expect(firstPhotoId('not json')).toBeNull();
  });

  it('lists every photo of the text in order, repeats included', () => {
    const image = (mediaId: string) => ({ type: 'image', attrs: { mediaId } });
    expect(
      photoIds(
        doc(
          heading(1, text('T')),
          image('A'),
          paragraph(text('x')),
          image('A'),
          image('B'),
        ),
      ),
    ).toEqual(['A', 'A', 'B']);
  });
});
