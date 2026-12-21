/*
 * Module Name
 *
 *      blank.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-blocks.md sections 2, 3 and 5
 *
 * Abstract
 *
 *      The inline `blank` atom: a line to write on inside a sentence, with
 *      an optional hint the CSS draws from data-hint.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { Node, mergeAttributes } from '@tiptap/core';

export const BLANK_WIDTHS = ['medium', 'short', 'long', 'full'] as const;
export const BLANK_HINT_POSITIONS = ['below', 'above'] as const;
export const BLANK_HINT_MAX = 60;

export type BlankWidth = (typeof BLANK_WIDTHS)[number];
export type BlankHintPosition = (typeof BLANK_HINT_POSITIONS)[number];

export interface BlankOptions {
  width?: BlankWidth;
  hint?: string | null;
  hintPosition?: BlankHintPosition;
}

declare module '@tiptap/core' {
  interface Commands<ReturnType> {
    blank: {
      insertBlank: (options?: BlankOptions) => ReturnType;
    };
  }
}

// An unknown value reads as the first (default) entry of the list.
function oneOf<T extends string>(
  list: readonly [T, ...T[]],
  value: unknown,
): T {
  const [first] = list;
  return list.find((entry) => entry === value) ?? first;
}

function cleanHint(value: unknown): string | null {
  if (typeof value !== 'string') return null;
  const hint: string = value.trim().slice(0, BLANK_HINT_MAX);
  return hint === '' ? null : hint;
}

export const Blank = Node.create({
  name: 'blank',
  group: 'inline',
  inline: true,
  atom: true,
  selectable: true,

  addAttributes() {
    return {
      width: {
        default: 'medium',
        parseHTML: (el: HTMLElement) =>
          oneOf(BLANK_WIDTHS, el.getAttribute('data-width')),
        renderHTML: (attrs: Record<string, unknown>) => ({
          'data-width': oneOf(BLANK_WIDTHS, attrs.width),
        }),
      },
      hint: {
        default: null,
        parseHTML: (el: HTMLElement) => cleanHint(el.getAttribute('data-hint')),
        renderHTML: (attrs: Record<string, unknown>) => {
          const hint: string | null = cleanHint(attrs.hint);
          return hint === null ? {} : { 'data-hint': hint };
        },
      },
      hintPosition: {
        default: 'below',
        parseHTML: (el: HTMLElement) =>
          oneOf(BLANK_HINT_POSITIONS, el.getAttribute('data-hint-position')),
        renderHTML: (attrs: Record<string, unknown>) => ({
          'data-hint-position': oneOf(BLANK_HINT_POSITIONS, attrs.hintPosition),
        }),
      },
    };
  },

  parseHTML() {
    return [{ tag: 'span.post-blank' }];
  },

  renderHTML({ HTMLAttributes }) {
    return ['span', mergeAttributes({ class: 'post-blank' }, HTMLAttributes)];
  },

  addCommands() {
    return {
      insertBlank:
        (options: BlankOptions = {}) =>
        ({ commands }) =>
          commands.insertContent({
            type: this.name,
            attrs: {
              width: oneOf(BLANK_WIDTHS, options.width),
              hint: cleanHint(options.hint),
              hintPosition: oneOf(BLANK_HINT_POSITIONS, options.hintPosition),
            },
          }),
    };
  },
});
