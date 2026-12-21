/*
 * Module Name
 *
 *      blank.test.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-blocks.md sections 2, 3, 5 and 6
 *
 * Abstract
 *
 *      Tests: the blank node's schema entry, the HTML the reader writes,
 *      the reading of attributes back from HTML (the unit environment has
 *      no DOM, so a stub element stands in), and its command.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { getSchema } from '@tiptap/core';
import type { JSONContent } from '@tiptap/core';
import { renderToHTMLString } from '@tiptap/static-renderer/pm/html-string';
import { describe, expect, it, vi } from 'vitest';
import { POST_EXTENSIONS } from '@site/lib/post-extensions';
import { nodeType } from './support';
import { Blank } from '@site/lib/post-blocks/blank';

const extensions = POST_EXTENSIONS;

interface AttrSpec {
  parseHTML: (el: unknown) => unknown;
  renderHTML: (attrs: Record<string, unknown>) => Record<string, unknown>;
}

interface AttrSpecs {
  width: AttrSpec;
  hint: AttrSpec;
  hintPosition: AttrSpec;
}

function attrSpecs(): AttrSpecs {
  const add = Blank.config.addAttributes as () => AttrSpecs;
  return add.call({} as never);
}

function el(data: Record<string, string>): unknown {
  return { getAttribute: (name: string) => data[name] ?? null };
}

function html(attrs?: Record<string, unknown>): string {
  const content: JSONContent = {
    type: 'doc',
    content: [
      {
        type: 'heading',
        attrs: { level: 1 },
        content: [{ type: 'text', text: 'T' }],
      },
      {
        type: 'paragraph',
        content: [
          { type: 'text', text: 'This is ' },
          { type: 'blank', ...(attrs ? { attrs } : {}) },
        ],
      },
    ],
  };
  return renderToHTMLString({ content, extensions });
}

describe('blank', () => {
  it('is an inline atom in the schema', () => {
    const spec = nodeType(getSchema(extensions), 'blank');
    expect(spec.isInline).toBe(true);
    expect(spec.isAtom).toBe(true);
    expect(spec.isLeaf).toBe(true);
  });

  it('writes the HTML of the contract', () => {
    const out: string = html({
      width: 'long',
      hint: 'vessel name',
      hintPosition: 'above',
    });
    expect(out).toContain('<span class="post-blank"');
    expect(out).toContain('data-width="long"');
    expect(out).toContain('data-hint="vessel name"');
    expect(out).toContain('data-hint-position="above"');
  });

  it('writes the defaults: medium, no hint, hint below', () => {
    const out: string = html();
    expect(out).toContain('data-width="medium"');
    expect(out).toContain('data-hint-position="below"');
    expect(out).not.toContain('data-hint=');
  });

  it('writes an unknown saved value as the default', () => {
    const out: string = html({ width: 'huge', hintPosition: 'left' });
    expect(out).toContain('data-width="medium"');
    expect(out).toContain('data-hint-position="below"');
  });

  it('reads attributes back from the HTML', () => {
    const specs = attrSpecs();
    const read = el({
      'data-width': 'short',
      'data-hint': 'date',
      'data-hint-position': 'above',
    });
    expect(specs.width.parseHTML(read)).toBe('short');
    expect(specs.hint.parseHTML(read)).toBe('date');
    expect(specs.hintPosition.parseHTML(read)).toBe('above');
  });

  it('reads a missing or unknown value as the default', () => {
    const specs = attrSpecs();
    const read = el({ 'data-width': 'huge', 'data-hint-position': 'left' });
    expect(specs.width.parseHTML(read)).toBe('medium');
    expect(specs.hintPosition.parseHTML(read)).toBe('below');
    expect(specs.hint.parseHTML(read)).toBeNull();
    expect(specs.width.parseHTML(el({}))).toBe('medium');
  });

  it('caps the hint at 60 characters, on write and on read', () => {
    const long: string = 'x'.repeat(100);
    expect(html({ hint: long })).toContain(`data-hint="${'x'.repeat(60)}"`);
    expect(attrSpecs().hint.parseHTML(el({ 'data-hint': long }))).toBe(
      'x'.repeat(60),
    );
  });

  it('treats an empty hint as none', () => {
    expect(attrSpecs().hint.parseHTML(el({ 'data-hint': '  ' }))).toBeNull();
    expect(html({ hint: '' })).not.toContain('data-hint=');
  });

  it('escapes hint markup in the HTML', () => {
    const out: string = html({ hint: '"><img src=x onerror=1>' });
    expect(out).not.toContain('<img');
  });

  it('insertBlank inserts a blank node with the options', () => {
    const insertContent = vi.fn().mockReturnValue(true);
    const add = Blank.config.addCommands as () => {
      insertBlank: (o?: unknown) => (p: unknown) => boolean;
    };
    const { insertBlank } = add.call({ name: 'blank' } as never);
    insertBlank({ width: 'full', hint: 'signature' })({
      commands: { insertContent },
    });
    expect(insertContent).toHaveBeenCalledWith({
      type: 'blank',
      attrs: { width: 'full', hint: 'signature', hintPosition: 'below' },
    });
  });

  it('insertBlank with no options uses the defaults', () => {
    const insertContent = vi.fn().mockReturnValue(true);
    const add = Blank.config.addCommands as () => {
      insertBlank: (o?: unknown) => (p: unknown) => boolean;
    };
    add.call({ name: 'blank' } as never).insertBlank()({
      commands: { insertContent },
    });
    expect(insertContent).toHaveBeenCalledWith({
      type: 'blank',
      attrs: { width: 'medium', hint: null, hintPosition: 'below' },
    });
  });
});
