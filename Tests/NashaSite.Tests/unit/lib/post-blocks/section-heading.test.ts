/*
 * Module Name
 *
 *      section-heading.test.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-blocks.md sections 2, 3, 5 and 6
 *
 * Abstract
 *
 *      Tests: the heading with an eyebrow in the schema, its HTML, reading
 *      data-eyebrow back, the length cap, and setHeadingEyebrow.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { Editor, getSchema } from '@tiptap/core';
import type { Extensions, JSONContent } from '@tiptap/core';
import { renderToHTMLString } from '@tiptap/static-renderer/pm/html-string';
import { describe, expect, it } from 'vitest';
import { POST_EXTENSIONS } from '@site/lib/post-extensions';
import { block, nodeType, present } from './support';
import {
  EYEBROW_MAX_LENGTH,
  normaliseEyebrow,
} from '@site/lib/post-blocks/section-heading';

const EXTENSIONS: Extensions = POST_EXTENSIONS;

function text(value: string): JSONContent {
  return { type: 'text', text: value };
}

function heading(
  level: number,
  value: string,
  eyebrow?: string | null,
): JSONContent {
  return {
    type: 'heading',
    attrs: eyebrow === undefined ? { level } : { level, eyebrow },
    content: [text(value)],
  };
}

function docOf(...blocks: JSONContent[]): JSONContent {
  return { type: 'doc', content: [heading(1, 'Title'), ...blocks] };
}

function html(content: JSONContent): string {
  return renderToHTMLString({ extensions: EXTENSIONS, content });
}

function makeEditor(content: JSONContent): Editor {
  return new Editor({ extensions: EXTENSIONS, content });
}

// The position inside the n-th top-level block (0 is the title).
function insideBlock(editor: Editor, blockIdx: number): number {
  let pos = 0;
  for (let idx = 0; idx < blockIdx; idx++) {
    pos += editor.state.doc.child(idx).nodeSize;
  }
  return pos + 1;
}

describe('schema', () => {
  it('keeps one heading node with the eyebrow attribute and its levels', () => {
    const schema = getSchema(EXTENSIONS);
    const spec = nodeType(schema, 'heading');
    expect(spec).toBeDefined();
    expect(Object.keys(spec.spec.attrs ?? {})).toEqual(
      expect.arrayContaining(['level', 'eyebrow', 'textAlign']),
    );
    expect(present(spec.spec.attrs?.eyebrow, 'eyebrow').default).toBeNull();
    for (const level of [1, 2, 3, 4, 5, 6]) {
      expect(() => {
        schema.nodeFromJSON(heading(level, 'x')).check();
      }).not.toThrow();
    }
  });
});

describe('html', () => {
  it('writes data-eyebrow on the heading tag when set', () => {
    const out = html(docOf(heading(2, 'Logistics', 'Getting to the boat')));
    expect(out).toContain(
      '<h2 data-eyebrow="Getting to the boat">Logistics</h2>',
    );
  });

  it('writes no data-eyebrow when null or absent', () => {
    const out = html(docOf(heading(2, 'A'), heading(3, 'B', null)));
    expect(out).toContain('<h2>A</h2>');
    expect(out).toContain('<h3>B</h3>');
    expect(out).not.toContain('data-eyebrow');
  });

  it('still writes text alignment next to the eyebrow', () => {
    const content = docOf({
      type: 'heading',
      attrs: { level: 2, eyebrow: 'Hi', textAlign: 'center' },
      content: [text('A')],
    });
    const out = html(content);
    expect(out).toContain('data-eyebrow="Hi"');
    expect(out).toContain('text-align: center');
  });
});

describe('reading the html', () => {
  // No DOM in the unit environment: call the parse rule with a stub element.
  function parse(value: string | null): unknown {
    const rule = nodeType(getSchema(EXTENSIONS), 'heading').spec.parseDOM?.find(
      (candidate) => candidate.tag === 'h2',
    );
    const stub = {
      getAttribute: (name: string) => (name === 'data-eyebrow' ? value : null),
      style: {},
    } as unknown as HTMLElement;
    // A null result is left out, so the attribute default (null) applies.
    return (
      (rule?.getAttrs as (node: HTMLElement) => Record<string, unknown>)(stub)
        .eyebrow ?? null
    );
  }

  it('reads data-eyebrow back', () => {
    expect(parse('Getting to the boat')).toBe('Getting to the boat');
  });

  it('reads a missing or blank data-eyebrow as null', () => {
    expect(parse(null)).toBeNull();
    expect(parse('   ')).toBeNull();
  });

  it('caps a long value at the contract length', () => {
    expect(parse('x'.repeat(200))).toBe('x'.repeat(EYEBROW_MAX_LENGTH));
  });
});

describe('normaliseEyebrow', () => {
  it('trims, caps and turns empty or non-text into null', () => {
    expect(normaliseEyebrow('  Hello ')).toBe('Hello');
    expect(normaliseEyebrow('')).toBeNull();
    expect(normaliseEyebrow(42)).toBeNull();
    expect(normaliseEyebrow(undefined)).toBeNull();
    expect(normaliseEyebrow('y'.repeat(61))).toHaveLength(60);
    expect(normaliseEyebrow('y'.repeat(60))).toHaveLength(60);
  });

  it('is applied on output, so a long saved value is written capped', () => {
    const out = html(docOf(heading(2, 'A', 'z'.repeat(80))));
    expect(out).toContain(`data-eyebrow="${'z'.repeat(60)}"`);
    expect(out).not.toContain('z'.repeat(61));
  });
});

describe('setHeadingEyebrow', () => {
  it('sets a trimmed eyebrow on a level 2 heading', () => {
    const editor = makeEditor(docOf(heading(2, 'Logistics')));
    editor.commands.setTextSelection(insideBlock(editor, 1));
    expect(editor.commands.setHeadingEyebrow('  Getting there ')).toBe(true);
    expect(block(editor, 1).attrs?.eyebrow).toBe('Getting there');
  });

  it('works on a level 3 heading', () => {
    const editor = makeEditor(docOf(heading(3, 'Sub')));
    editor.commands.setTextSelection(insideBlock(editor, 1));
    expect(editor.commands.setHeadingEyebrow('Part')).toBe(true);
    expect(block(editor, 1).attrs?.eyebrow).toBe('Part');
  });

  it('caps the text at 60 characters', () => {
    const editor = makeEditor(docOf(heading(2, 'A')));
    editor.commands.setTextSelection(insideBlock(editor, 1));
    editor.commands.setHeadingEyebrow('q'.repeat(100));
    expect(block(editor, 1).attrs?.eyebrow).toBe('q'.repeat(60));
  });

  it('clears the eyebrow with empty text', () => {
    const editor = makeEditor(docOf(heading(2, 'A', 'Old')));
    editor.commands.setTextSelection(insideBlock(editor, 1));
    expect(editor.commands.setHeadingEyebrow('')).toBe(true);
    expect(block(editor, 1).attrs?.eyebrow).toBeNull();
  });

  it('refuses the title, a level 4 heading and a paragraph', () => {
    const editor = makeEditor(
      docOf(heading(4, 'Deep'), {
        type: 'paragraph',
        content: [text('body')],
      }),
    );
    editor.commands.setTextSelection(insideBlock(editor, 0));
    expect(editor.commands.setHeadingEyebrow('Nope')).toBe(false);
    editor.commands.setTextSelection(insideBlock(editor, 1));
    expect(editor.commands.setHeadingEyebrow('Nope')).toBe(false);
    editor.commands.setTextSelection(insideBlock(editor, 2));
    expect(editor.commands.setHeadingEyebrow('Nope')).toBe(false);
    expect(JSON.stringify(editor.getJSON())).not.toContain('Nope');
  });

  it('keeps the level and text alignment when it sets the eyebrow', () => {
    const editor = makeEditor(
      docOf({
        type: 'heading',
        attrs: { level: 3, textAlign: 'center' },
        content: [text('A')],
      }),
    );
    editor.commands.setTextSelection(insideBlock(editor, 1));
    editor.commands.setHeadingEyebrow('Tag');
    expect(block(editor, 1).attrs).toMatchObject({
      level: 3,
      textAlign: 'center',
      eyebrow: 'Tag',
    });
  });
});
