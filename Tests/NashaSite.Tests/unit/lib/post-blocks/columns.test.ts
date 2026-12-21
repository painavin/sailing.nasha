/*
 * Module Name
 *
 *      columns.test.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-blocks.md section 2
 *      docs/architecture/content/post-blocks.md section 3
 *      docs/architecture/content/post-blocks.md section 5
 *      docs/architecture/content/post-blocks.md section 6
 *
 * Abstract
 *
 *      Tests: the columns and card nodes are in the schema, write the HTML
 *      of section 3, fall back to the default for unknown values, obey the
 *      nesting rules and run their commands. The unit environment has no DOM,
 *      so HTML is written by the static renderer and read through the
 *      attribute parsers.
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
import { block, blockChildren, nodeType } from './support';
import { cleanNumber, cleanTone } from '@site/lib/post-blocks/columns';

const EXTENSIONS: Extensions = POST_EXTENSIONS;

function paragraph(text: string): JSONContent {
  return { type: 'paragraph', content: [{ type: 'text', text }] };
}

function card(text: string, attrs?: Record<string, unknown>): JSONContent {
  return { type: 'card', attrs, content: [paragraph(text)] };
}

const title: JSONContent = {
  type: 'heading',
  attrs: { level: 1 },
  content: [{ type: 'text', text: 'Title' }],
};

function doc(...blocks: JSONContent[]): JSONContent {
  return { type: 'doc', content: [title, ...blocks] };
}

function html(content: JSONContent): string {
  return renderToHTMLString({ extensions: EXTENSIONS, content });
}

function makeEditor(content: JSONContent): Editor {
  return new Editor({ extensions: EXTENSIONS, content, element: null });
}

// Puts the cursor inside the text of the nth card of the first columns.
function cursorInCard(editor: Editor, cardIdx: number): void {
  let found = 0;
  let target = -1;
  editor.state.doc.descendants((node, pos) => {
    if (node.type.name !== 'card') return true;
    if (found === cardIdx) target = pos + 2;
    found++;
    return false;
  });
  editor.commands.setTextSelection(target);
}

function cardCount(editor: Editor): number {
  const json: JSONContent = editor.getJSON();
  const columns = json.content?.find((node) => node.type === 'columns');
  return columns?.content?.length ?? 0;
}

describe('columns and card schema', () => {
  it('are in the schema', () => {
    const nodes = getSchema(EXTENSIONS).nodes;
    expect(nodes.columns).toBeDefined();
    expect(nodes.card).toBeDefined();
  });

  it('write the HTML of the contract', () => {
    const out: string = html(
      doc({
        type: 'columns',
        content: [
          card('Power on', { number: '1', tone: 'red' }),
          card('Call out'),
        ],
      }),
    );
    expect(out).toContain('<div class="post-columns" data-count="2">');
    expect(out).toContain(
      '<div class="post-card" data-tone="red" data-number="1">',
    );
    expect(out).toContain('<div class="post-card" data-tone="plain">');
  });

  it('follow the card count in data-count', () => {
    const out: string = html(
      doc({
        type: 'columns',
        content: [card('a'), card('b'), card('c'), card('d')],
      }),
    );
    expect(out).toContain('data-count="4"');
  });

  it('keep the JSON through the editor', () => {
    const editor: Editor = makeEditor(
      doc({
        type: 'columns',
        content: [card('a', { number: '2', tone: 'green' }), card('b')],
      }),
    );
    const cards: JSONContent[] = blockChildren(editor, 1);
    expect(cards[0]?.attrs).toEqual({ tone: 'green', number: '2' });
    expect(cards[1]?.attrs).toEqual({ tone: 'plain', number: null });
    editor.destroy();
  });
});

describe('attribute values', () => {
  it('read an unknown tone as plain', () => {
    expect(cleanTone('purple')).toBe('plain');
    expect(cleanTone(null)).toBe('plain');
    expect(cleanTone('gold')).toBe('gold');
  });

  it('cap the number at 3 characters and null the empty one', () => {
    expect(cleanNumber('1234')).toBe('123');
    expect(cleanNumber('  ')).toBeNull();
    expect(cleanNumber(7)).toBeNull();
    expect(cleanNumber('A')).toBe('A');
  });

  it('write an unknown tone and a long number from JSON safely', () => {
    const out: string = html(
      doc({
        type: 'columns',
        content: [card('a', { tone: 'x', number: '12345' }), card('b')],
      }),
    );
    expect(out).toContain('data-tone="plain" data-number="123"');
  });
});

describe('nesting', () => {
  it('allows 2 to 4 cards only', () => {
    const schema = getSchema(EXTENSIONS);
    const make = (count: number): void => {
      const cards = Array.from({ length: count }, () =>
        schema.nodeFromJSON(card('x')),
      );
      nodeType(schema, 'columns').create(null, cards).check();
    };
    expect(() => {
      make(2);
    }).not.toThrow();
    expect(() => {
      make(4);
    }).not.toThrow();
    expect(() => {
      make(1);
    }).toThrow();
    expect(() => {
      make(5);
    }).toThrow();
  });

  it('keeps columns out of a card', () => {
    const schema = getSchema(EXTENSIONS);
    const inner = schema.nodeFromJSON({
      type: 'columns',
      content: [card('a'), card('b')],
    });
    expect(() => {
      nodeType(schema, 'card').create(null, inner).check();
    }).toThrow();
  });

  it('allows a list and a heading inside a card', () => {
    const schema = getSchema(EXTENSIONS);
    const list = schema.nodeFromJSON({
      type: 'bulletList',
      content: [{ type: 'listItem', content: [paragraph('x')] }],
    });
    const heading = schema.nodeFromJSON({
      type: 'heading',
      attrs: { level: 3 },
      content: [{ type: 'text', text: 'h' }],
    });
    expect(() => {
      nodeType(schema, 'card').create(null, list).check();
    }).not.toThrow();
    expect(() => {
      nodeType(schema, 'card').create(null, heading).check();
    }).not.toThrow();
  });
});

describe('commands', () => {
  it('insertColumns adds the cards after the current block', () => {
    const editor: Editor = makeEditor(doc(paragraph('after')));
    editor.commands.setTextSelection(editor.state.doc.content.size - 2);
    expect(editor.commands.insertColumns(3)).toBe(true);
    expect(cardCount(editor)).toBe(3);
    const columns: JSONContent = block(editor, 2);
    expect(columns).toMatchObject({
      type: 'columns',
      content: Array.from({ length: 3 }, () => ({
        content: [{ type: 'paragraph' }],
      })),
    });
    editor.destroy();
  });

  it('insertColumns refuses a count outside 2 to 4', () => {
    const editor: Editor = makeEditor(doc(paragraph('x')));
    editor.commands.setTextSelection(editor.state.doc.content.size - 2);
    expect(editor.commands.insertColumns(1)).toBe(false);
    expect(editor.commands.insertColumns(5)).toBe(false);
    expect(editor.commands.insertColumns(2.5)).toBe(false);
    expect(cardCount(editor)).toBe(0);
    editor.destroy();
  });

  it('insertColumns refuses inside a card', () => {
    const editor: Editor = makeEditor(
      doc({ type: 'columns', content: [card('a'), card('b')] }),
    );
    cursorInCard(editor, 0);
    expect(editor.commands.insertColumns(2)).toBe(false);
    editor.destroy();
  });

  it('setCardTone and setCardNumber change the current card', () => {
    const editor: Editor = makeEditor(
      doc({ type: 'columns', content: [card('a'), card('b')] }),
    );
    cursorInCard(editor, 1);
    editor.commands.setCardTone('green');
    editor.commands.setCardNumber('12345');
    const cards: JSONContent[] = blockChildren(editor, 1);
    expect(cards[0]?.attrs).toEqual({ tone: 'plain', number: null });
    expect(cards[1]?.attrs).toEqual({ tone: 'green', number: '123' });
    editor.commands.setCardNumber(null);
    const again: JSONContent[] = blockChildren(editor, 1);
    expect(again[1]?.attrs).toMatchObject({ number: null });
    editor.destroy();
  });

  it('addCard stops at 4 and removeCard stops at 2', () => {
    const editor: Editor = makeEditor(
      doc({ type: 'columns', content: [card('a'), card('b')] }),
    );
    cursorInCard(editor, 0);
    expect(editor.commands.removeCard()).toBe(false);
    expect(editor.commands.addCard()).toBe(true);
    cursorInCard(editor, 0);
    expect(editor.commands.addCard()).toBe(true);
    cursorInCard(editor, 0);
    expect(cardCount(editor)).toBe(4);
    expect(editor.commands.addCard()).toBe(false);
    expect(editor.commands.removeCard()).toBe(true);
    expect(cardCount(editor)).toBe(3);
    editor.destroy();
  });

  it('addCard and removeCard do nothing outside columns', () => {
    const editor: Editor = makeEditor(doc(paragraph('x')));
    editor.commands.setTextSelection(editor.state.doc.content.size - 2);
    expect(editor.commands.addCard()).toBe(false);
    expect(editor.commands.removeCard()).toBe(false);
    editor.destroy();
  });
});
