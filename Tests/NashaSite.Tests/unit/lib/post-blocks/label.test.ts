/*
 * Module Name
 *
 *      label.test.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-blocks.md sections 3, 5 and 6
 *
 * Abstract
 *
 *      Tests: the label mark's schema, its HTML and JSON round trip, the
 *      fallback tone, no label inside a label, and its commands.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { Editor, getSchema } from '@tiptap/core';
import type { JSONContent } from '@tiptap/core';
import { renderToHTMLString } from '@tiptap/static-renderer/pm/html-string';
import { describe, expect, it } from 'vitest';
import type { MarkType } from '@tiptap/pm/model';
import { POST_EXTENSIONS } from '@site/lib/post-extensions';
import { block, child, present } from './support';

const extensions = POST_EXTENSIONS;

interface MarkJson {
  type: string;
  attrs?: Record<string, unknown>;
}

function doc(marks: MarkJson[]): JSONContent {
  return {
    type: 'doc',
    content: [
      {
        type: 'heading',
        attrs: { level: 1 },
        content: [{ type: 'text', text: 'Title' }],
      },
      {
        type: 'paragraph',
        content: [{ type: 'text', text: 'OWNER', marks }],
      },
    ],
  };
}

function labelMark(): MarkType {
  return present(getSchema(extensions).marks.label, 'label mark');
}

function html(json: JSONContent): string {
  return renderToHTMLString({ extensions, content: json });
}

// Runs the mark's own parse rule on a stand-in element (the tests have no DOM).
function parseTone(value: string | null): unknown {
  const rule = labelMark().spec.parseDOM?.[0];
  const element = { getAttribute: () => value } as unknown as HTMLElement;
  const attrs = (rule?.getAttrs as (node: HTMLElement) => { tone: unknown })(
    element,
  );
  return attrs.tone;
}

function makeEditor(): Editor {
  return new Editor({ extensions, content: doc([]) });
}

// The word is the last five characters of the document's text.
function selectWord(editor: Editor): void {
  const to: number = editor.state.doc.content.size - 1;
  editor.commands.setTextSelection({ from: to - 5, to });
}

describe('label mark', () => {
  it('is in the schema', () => {
    expect(getSchema(extensions).marks.label).toBeDefined();
  });

  it('writes the HTML of the contract', () => {
    const json: JSONContent = doc([
      { type: 'label', attrs: { tone: 'owner' } },
    ]);
    expect(html(json)).toContain(
      '<span class="post-label" data-tone="owner">OWNER</span>',
    );
  });

  it('writes every tone and reads it back from the HTML', () => {
    for (const tone of ['gold', 'owner', 'crew', 'plain']) {
      const json: JSONContent = doc([{ type: 'label', attrs: { tone } }]);
      expect(html(json)).toContain(`data-tone="${tone}"`);
      expect(parseTone(tone)).toBe(tone);
    }
  });

  it('falls back to gold for an unknown or missing tone', () => {
    expect(parseTone('loud')).toBe('gold');
    expect(parseTone(null)).toBe('gold');
  });

  it('reads only span.post-label', () => {
    const rules = labelMark().spec.parseDOM;
    expect(rules?.map((rule) => rule.tag)).toEqual(['span.post-label']);
  });

  it('combines with bold and italic', () => {
    const json: JSONContent = doc([
      { type: 'bold' },
      { type: 'italic' },
      { type: 'label', attrs: { tone: 'crew' } },
    ]);
    const out: string = html(json);
    expect(out).toContain('data-tone="crew"');
    expect(out).toContain('<strong>');
    expect(out).toContain('<em>');
  });

  it('never holds two labels on the same text', () => {
    const editor: Editor = makeEditor();
    selectWord(editor);
    editor.commands.setLabel({ tone: 'owner' });
    editor.commands.setLabel({ tone: 'crew' });
    const marks = child(block(editor, 1), 0).marks ?? [];
    expect(marks).toEqual([{ type: 'label', attrs: { tone: 'crew' } }]);
    editor.destroy();
  });

  it('toggleLabel sets, switches tone, then unsets', () => {
    const editor: Editor = makeEditor();
    selectWord(editor);
    editor.commands.toggleLabel({ tone: 'plain' });
    expect(editor.isActive('label', { tone: 'plain' })).toBe(true);
    editor.commands.toggleLabel({ tone: 'owner' });
    expect(editor.isActive('label', { tone: 'owner' })).toBe(true);
    expect(editor.isActive('label', { tone: 'plain' })).toBe(false);
    editor.commands.toggleLabel({ tone: 'owner' });
    expect(editor.isActive('label')).toBe(false);
    editor.destroy();
  });

  it('setLabel without a tone is gold; unsetLabel removes it', () => {
    const editor: Editor = makeEditor();
    selectWord(editor);
    editor.commands.setLabel();
    expect(editor.isActive('label', { tone: 'gold' })).toBe(true);
    editor.commands.unsetLabel();
    expect(editor.isActive('label')).toBe(false);
    editor.destroy();
  });
});
