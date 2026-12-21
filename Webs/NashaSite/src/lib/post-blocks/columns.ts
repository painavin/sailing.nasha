/*
 * Module Name
 *
 *      columns.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-blocks.md section 2
 *      docs/architecture/content/post-blocks.md section 3
 *      docs/architecture/content/post-blocks.md section 5
 *
 * Abstract
 *
 *      The `columns` block (2 to 4 cards side by side) and its `card` child
 *      (a toned, optionally numbered box), as plain TipTap nodes. The CSS in
 *      components/journal/blocks/columns.css draws them.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { mergeAttributes, Node } from '@tiptap/core';
import type { Editor } from '@tiptap/core';
import type { Node as ProseNode, NodeType } from '@tiptap/pm/model';
import { TextSelection } from '@tiptap/pm/state';

export const CARD_TONES = ['plain', 'red', 'green', 'gold'] as const;
export type CardTone = (typeof CARD_TONES)[number];

export const MIN_CARDS = 2;
export const MAX_CARDS = 4;
export const MAX_CARD_NUMBER = 3;

// A card holds blocks but never another `columns`. The integration step adds
// 'callout' with PostCard.configure({ blocks: [...DEFAULT_CARD_BLOCKS, ...] }).
export const DEFAULT_CARD_BLOCKS: string[] = [
  'paragraph',
  'heading',
  'bulletList',
  'orderedList',
  'taskList',
  'blockquote',
  'codeBlock',
  'horizontalRule',
  'table',
  'image',
  'youtube',
];

declare module '@tiptap/core' {
  interface Commands<ReturnType> {
    columns: {
      insertColumns: (count: number) => ReturnType;
      setCardTone: (tone: CardTone) => ReturnType;
      setCardNumber: (number: string | null) => ReturnType;
      addCard: () => ReturnType;
      removeCard: () => ReturnType;
    };
  }
}

export function cleanTone(value: unknown): CardTone {
  return CARD_TONES.includes(value as CardTone) ? (value as CardTone) : 'plain';
}

export function cleanNumber(value: unknown): string | null {
  if (typeof value !== 'string') return null;
  const text: string = value.trim().slice(0, MAX_CARD_NUMBER);
  return text === '' ? null : text;
}

interface CardPlace {
  columns: ProseNode;
  cardPos: number;
  cardIdx: number;
}

// The card holding the selection, with its columns, or null outside both.
function findCard(editor: Editor): CardPlace | null {
  const { $from } = editor.state.selection;
  for (let depth = $from.depth; depth > 0; depth--) {
    if ($from.node(depth).type.name !== 'card') continue;
    if ($from.node(depth - 1).type.name !== 'columns') return null;
    return {
      columns: $from.node(depth - 1),
      cardPos: $from.before(depth),
      cardIdx: $from.index(depth - 1),
    };
  }
  return null;
}

function emptyCard(cardType: NodeType): ProseNode | null {
  return cardType.createAndFill();
}

export const PostCard = Node.create<{ blocks: string[] }>({
  name: 'card',
  defining: true,
  isolating: true,

  addOptions() {
    return { blocks: DEFAULT_CARD_BLOCKS };
  },

  content() {
    return `(${this.options.blocks.join(' | ')})+`;
  },

  addAttributes() {
    return {
      tone: {
        default: 'plain',
        parseHTML: (el: HTMLElement) => cleanTone(el.getAttribute('data-tone')),
        renderHTML: (attrs: Record<string, unknown>) => ({
          'data-tone': cleanTone(attrs.tone),
        }),
      },
      number: {
        default: null,
        parseHTML: (el: HTMLElement) =>
          cleanNumber(el.getAttribute('data-number')),
        renderHTML: (attrs: Record<string, unknown>) => {
          const number: string | null = cleanNumber(attrs.number);
          return number === null ? {} : { 'data-number': number };
        },
      },
    };
  },

  parseHTML() {
    return [{ tag: 'div.post-card' }];
  },

  renderHTML({ HTMLAttributes }) {
    return ['div', mergeAttributes({ class: 'post-card' }, HTMLAttributes), 0];
  },

  addCommands() {
    return {
      setCardTone:
        (tone: CardTone) =>
        ({ commands }) =>
          commands.updateAttributes('card', { tone: cleanTone(tone) }),
      setCardNumber:
        (number: string | null) =>
        ({ commands }) =>
          commands.updateAttributes('card', { number: cleanNumber(number) }),
    };
  },
});

export const PostColumns = Node.create({
  name: 'columns',
  group: 'block',
  content: `card{${String(MIN_CARDS)},${String(MAX_CARDS)}}`,
  defining: true,
  isolating: true,

  parseHTML() {
    return [{ tag: 'div.post-columns' }];
  },

  renderHTML({ node, HTMLAttributes }) {
    return [
      'div',
      mergeAttributes({ class: 'post-columns' }, HTMLAttributes, {
        'data-count': String(node.childCount),
      }),
      0,
    ];
  },

  addCommands() {
    return {
      insertColumns:
        (count: number) =>
        ({ state, tr, dispatch }) => {
          if (!Number.isInteger(count)) return false;
          if (count < MIN_CARDS || count > MAX_CARDS) return false;
          const { columns, card } = state.schema.nodes;
          if (!columns || !card) return false;
          const { $from } = state.selection;
          // Not inside a card, and never before the title heading.
          for (let depth = $from.depth; depth > 0; depth--) {
            if ($from.node(depth).type === card) return false;
          }
          if ($from.depth === 0) return false;
          const cards: ProseNode[] = [];
          for (let cardIdx = 0; cardIdx < count; cardIdx++) {
            const made: ProseNode | null = emptyCard(card);
            if (made === null) return false;
            cards.push(made);
          }
          if (dispatch) {
            const at: number = $from.after(1);
            tr.insert(at, columns.create(null, cards));
            tr.setSelection(TextSelection.near(tr.doc.resolve(at + 2)));
            dispatch(tr.scrollIntoView());
          }
          return true;
        },

      addCard:
        () =>
        ({ editor, state, tr, dispatch }) => {
          const place: CardPlace | null = findCard(editor);
          if (place === null || place.columns.childCount >= MAX_CARDS) {
            return false;
          }
          const cardType: NodeType | undefined = state.schema.nodes.card;
          if (!cardType) return false;
          const made: ProseNode | null = emptyCard(cardType);
          if (made === null) return false;
          if (dispatch) {
            const at: number =
              place.cardPos + place.columns.child(place.cardIdx).nodeSize;
            tr.insert(at, made);
            tr.setSelection(TextSelection.near(tr.doc.resolve(at + 2)));
            dispatch(tr.scrollIntoView());
          }
          return true;
        },

      removeCard:
        () =>
        ({ editor, tr, dispatch }) => {
          const place: CardPlace | null = findCard(editor);
          if (place === null || place.columns.childCount <= MIN_CARDS) {
            return false;
          }
          if (dispatch) {
            const size: number = place.columns.child(place.cardIdx).nodeSize;
            tr.delete(place.cardPos, place.cardPos + size);
            const near: number = Math.min(place.cardPos, tr.doc.content.size);
            tr.setSelection(TextSelection.near(tr.doc.resolve(near), -1));
            dispatch(tr.scrollIntoView());
          }
          return true;
        },
    };
  },
});
