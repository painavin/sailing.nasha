/*
 * Module Name
 *
 *      editor-model.test.ts
 *
 * Reference
 *
 *      docs/architecture/site/post-editor.md section 2
 *      docs/architecture/content/posts.md section 9
 *
 * Abstract
 *
 *      Tests: the editor's request (Create only on the first save, no title,
 *      summary, ETag or media list), autosave rules, the publish checks (a
 *      heading at the top, text) and the saved text without the photo read
 *      links.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  ADDRESS_TAKEN,
  autosaves,
  bodyOf,
  canDelete,
  checkAddressName,
  checkForm,
  doneText,
  formOf,
  hasContent,
  isGuideName,
  KINDS,
  LIMITS,
  listTitle,
  newForm,
  readyMedia,
  toRequest,
} from '@site/components/journal/editor/editor-model';
import { kindLabel } from '@site/components/journal/post-format';
import type { PostResponse } from '@site/components/journal/post-model';

function doc(...blocks: object[]): string {
  return JSON.stringify({ type: 'doc', content: blocks });
}

const heading = (text: string) => ({
  type: 'heading',
  attrs: { level: 1 },
  content: text === '' ? [] : [{ type: 'text', text }],
});
const blocksOf = (body: string): number =>
  (JSON.parse(body) as { content: unknown[] }).content.length;
const paragraph = (text: string) => ({
  type: 'paragraph',
  content: [{ type: 'text', text }],
});

describe('editor model', () => {
  it('starts a new post at Owner, never public', () => {
    expect(newForm('journal').audience).toBe('Owner');
  });

  it('sends Create only on the first save, and never a title, summary, media list or ETag', () => {
    const form = {
      ...newForm('blog'),
      body: doc(heading('T'), paragraph('B')),
    };
    const first = toRequest(form, 'Draft', true);
    expect(first.create).toBe(true);
    expect(toRequest(form, 'Draft', false)).not.toHaveProperty('create');
    for (const name of ['media', 'title', 'summary', 'slug']) {
      expect(Object.keys(first)).not.toContain(name);
    }
    expect(JSON.stringify(first).toLowerCase()).not.toContain('etag');
    expect(first).not.toHaveProperty('coverMediaId');
    expect(
      toRequest({ ...form, coverMediaId: 'M1' }, 'Published', false)
        .coverMediaId,
    ).toBe('M1');
  });

  it('makes a post only once it has something in it', () => {
    expect(hasContent(newForm('blog'))).toBe(false);
    expect(hasContent({ ...newForm('blog'), body: ' x ' })).toBe(true);
  });

  it('autosaves a new, Draft or Unpublished post but never a Published one', () => {
    expect(
      [null, 'Draft', 'Unpublished'].map((state) => autosaves(state as never)),
    ).toEqual([true, true, true]);
    expect(autosaves('Published')).toBe(false);
  });

  it('deletes only a Draft or Unpublished post', () => {
    expect(canDelete('Draft')).toBe(true);
    expect(canDelete('Unpublished')).toBe(true);
    expect(canDelete('Published')).toBe(false);
    expect(canDelete(null)).toBe(false);
  });

  it('lets a draft save with no heading, and refuses to publish a blog or recipe without one', () => {
    const noHeading = {
      ...newForm('blog'),
      body: doc(heading(''), paragraph('text')),
    };
    expect(checkForm(noHeading, false)).toEqual({});
    expect(checkForm(noHeading, true).title).toBe(
      'The post needs a heading at the top.',
    );
    expect(
      checkForm({ ...noHeading, kind: 'recipe' }, true).title,
    ).toBeDefined();
    // A journal note needs no title.
    expect(checkForm({ ...noHeading, kind: 'journal' }, true)).toEqual({});
  });

  it('refuses to publish with no text at all', () => {
    expect(checkForm(newForm('blog'), true)).toEqual({
      body: 'Write some text before publishing.',
    });
  });

  it('mirrors the server body limit of 200,000 characters', () => {
    expect(LIMITS.body).toBe(200_000);
    const form = { ...newForm('journal'), body: 'x'.repeat(LIMITS.body + 1) };
    expect(Object.keys(checkForm(form, false))).toEqual(['body']);
    expect(
      checkForm({ ...form, body: 'x'.repeat(LIMITS.body) }, false),
    ).toEqual({});
  });

  it('opens a post into the form without the media list, title or summary', () => {
    const post: PostResponse = {
      postId: 'P',
      kind: 'recipe',
      state: 'Draft',
      body: 'b',
      audience: 'Crew',
      media: [],
      createdAt: '2026-12-16T00:00:00Z',
      updatedAt: '2026-12-16T00:00:00Z',
      coverMediaId: 'C',
    };
    expect(formOf(post)).toEqual({
      kind: 'recipe',
      body: 'b',
      audience: 'Crew',
      coverMediaId: 'C',
    });
  });

  it('names a post in the editor list by its first heading, or by its kind', () => {
    const base: Omit<PostResponse, 'kind' | 'body'> = {
      postId: 'P',
      state: 'Draft',
      audience: 'Owner',
      media: [],
      createdAt: '2026-12-16T00:00:00Z',
      updatedAt: '2026-12-16T00:00:00Z',
    };
    expect(
      listTitle({
        ...base,
        kind: 'blog',
        body: doc(heading('Refit'), paragraph('x')),
      }),
    ).toBe('Refit');
    expect(
      listTitle({
        ...base,
        kind: 'journal',
        body: doc(heading(''), paragraph('x')),
      }),
    ).toBe('Untitled journal note');
    expect(listTitle({ ...base, kind: 'blog', body: '' })).toBe(
      'Untitled post',
    );
  });

  it('saves the document without the photo read links and as nothing when it is empty', () => {
    const json = {
      type: 'doc',
      content: [
        heading('T'),
        {
          type: 'image',
          attrs: { mediaId: 'A', alt: 'x', src: 'https://blob/expiring?sig=1' },
        },
      ],
    };
    const saved = bodyOf(json, false);
    expect(saved).not.toContain('src');
    expect(saved).not.toContain('sig=1');
    expect(saved).toContain('"mediaId":"A"');
    expect(bodyOf(json, true)).toBe('');
  });

  it('drops the empty paragraphs left at the end of the page, but keeps the title and any text', () => {
    const page = (...blocks: object[]) => ({ type: 'doc', content: blocks });
    const empty = { type: 'paragraph' };
    const text = { type: 'paragraph', content: [{ type: 'text', text: 'x' }] };
    const title = { type: 'heading', attrs: { level: 1 } };
    expect(blocksOf(bodyOf(page(title, text, empty, empty), false))).toBe(2);
    expect(blocksOf(bodyOf(page(title, empty, text), false))).toBe(3);
    expect(blocksOf(bodyOf(page(title, empty), false))).toBe(1);
  });

  it('publishes an opened post with every block of its stored text, edited or not', () => {
    const body = doc(heading('Title'), paragraph('One'), paragraph('Two'), {
      type: 'image',
      attrs: { mediaId: 'M1' },
    });
    const post: PostResponse = {
      postId: 'P',
      kind: 'blog',
      state: 'Published',
      body,
      audience: 'Public',
      media: [],
      createdAt: '2026-12-16T00:00:00Z',
      updatedAt: '2026-12-16T00:00:00Z',
    };
    const form = formOf(post);
    expect(checkForm(form, true)).toEqual({});
    expect(toRequest(form, 'Published', false).body).toBe(body);
    // What the editor saves after a change keeps all four blocks too.
    const edited = bodyOf(JSON.parse(body.replace('One', 'One edited')), false);
    expect(blocksOf(edited)).toBe(4);
    expect(edited).toContain('One edited');
  });

  it('words the confirmation after Publish, Publish changes and Unpublish by the audience', () => {
    expect(doneText('published', 'Public')).toBe(
      'Published. Anyone can read it now.',
    );
    expect(doneText('published', 'Crew')).toBe(
      'Published. The crew can read it now.',
    );
    expect(doneText('published', 'Editor')).toBe(
      'Published. Editors can read it now.',
    );
    expect(doneText('published', 'Owner')).toBe(
      'Published. Only the Owner can read it now.',
    );
    expect(doneText('changesPublished', 'Public')).toBe(
      'Changes published. Anyone can read the new version.',
    );
    expect(doneText('unpublished', 'Public')).toBe(
      'Unpublished. Only the people allowed to edit can see it.',
    );
  });
});

describe('guides in the editor', () => {
  it('offers Guide in the Kind dropdown and labels it', () => {
    expect(KINDS.find((kind) => kind.id === 'guide')?.label).toBe('Guide');
    expect(kindLabel('guide')).toBe('Guide');
  });

  it('needs a heading to publish a guide, as a blog does', () => {
    const noHeading = {
      ...newForm('guide'),
      body: doc(heading(''), paragraph('text')),
    };
    expect(checkForm(noHeading, false)).toEqual({});
    expect(checkForm(noHeading, true).title).toBeDefined();
  });

  it('keeps a PDF out of the photos shown for the cover and the Add menu', () => {
    const item = (mediaId: string, contentType: string) => ({
      mediaId,
      status: 'Ready' as const,
      fileName: mediaId,
      contentType,
      sizeBytes: 1,
      url: null,
    });
    expect(
      readyMedia([
        item('P1', 'image/jpeg'),
        item('F1', 'application/pdf'),
        { ...item('P2', 'image/jpeg'), status: 'Pending' as const },
      ]).map((entry) => entry.mediaId),
    ).toEqual(['P1']);
  });
});

describe('the address name of a new guide', () => {
  it('accepts lower-case words joined by single hyphens, 3 to 40 characters', () => {
    for (const name of [
      'sailing-with-us',
      'float-plan',
      'abc',
      'a1-b2',
      'a'.repeat(40),
    ]) {
      expect(isGuideName(name)).toBe(true);
      expect(checkAddressName(name)).toBeNull();
    }
  });

  it('treats an empty name as no name, so a generated id is used', () => {
    expect(checkAddressName('')).toBeNull();
  });

  it('says which rule a wrong name breaks', () => {
    for (const name of [
      'Float-plan',
      'a_b_c',
      '-abc',
      'abc-',
      'a--b',
      'a b c',
    ]) {
      expect(isGuideName(name)).toBe(false);
      expect(checkAddressName(name)).toMatch(/lower-case letters/);
    }
    expect(checkAddressName('ab')).toBe('The name needs 3 to 40 characters.');
    expect(checkAddressName('a'.repeat(41))).toMatch(/3 to 40/);
  });

  it('is never a generated id: those are upper case', () => {
    expect(isGuideName('01JF3K8Z4Q0000000000000001')).toBe(false);
    expect(ADDRESS_TAKEN).toMatch(/already taken/);
  });
});
