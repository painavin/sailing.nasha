/*
 * Module Name
 *
 *      block-menu-items.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-blocks.md section 5
 *
 * Abstract
 *
 *      The add menu's entries for the layout blocks: each names the command it
 *      calls and when it is available. No React; AddMenu draws them.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Editor } from '@tiptap/core';
import { BLANK_WIDTHS } from '../../../lib/post-blocks/blank';
import { CALLOUT_VARIANTS } from '../../../lib/post-blocks/callout';
import {
  CARD_TONES,
  MAX_CARDS,
  MIN_CARDS,
} from '../../../lib/post-blocks/columns';
import { LABEL_TONES } from '../../../lib/post-blocks/label';

// Asks for one line of text in the menu's small form; apply gets it.
export interface AskRequest {
  question: string;
  initial: string;
  apply: (text: string) => void;
}

export type AskFn = (request: AskRequest) => void;

export interface BlockMenuItem {
  label: string;
  run: (editor: Editor, ask: AskFn) => void;
  // True when the caret is somewhere the command applies.
  enabled?: (editor: Editor) => boolean;
}

export interface BlockMenuGroup {
  // A group with a title is a sub-menu; one without is a plain entry.
  title: string | null;
  items: readonly BlockMenuItem[];
}

function titleCase(word: string): string {
  return word.charAt(0).toUpperCase() + word.slice(1);
}

function range(from: number, to: number): number[] {
  return Array.from({ length: to - from + 1 }, (_, idx) => from + idx);
}

const CALLOUT_LABELS: Record<string, string> = {
  boxed: 'Boxed',
  dark: 'Dark band',
  red: 'Red warning',
  gold: 'Gold note',
  dashed: 'Dashed',
  question: 'Question',
};

export const PAGE_BREAK_ITEM: BlockMenuItem = {
  label: 'A page break',
  run: (editor: Editor) => editor.chain().focus().insertPageBreak().run(),
};

export const LAYOUT_MENU: readonly BlockMenuGroup[] = [
  {
    title: 'Callout',
    items: [
      ...CALLOUT_VARIANTS.map((variant) => ({
        label: CALLOUT_LABELS[variant] ?? titleCase(variant),
        run: (editor: Editor) =>
          editor.chain().focus().setCallout({ variant }).run(),
      })),
      {
        label: 'Remove the callout',
        run: (editor: Editor) => editor.chain().focus().unsetCallout().run(),
        enabled: (editor: Editor) => editor.isActive('callout'),
      },
    ],
  },
  {
    title: 'Columns of cards',
    items: range(MIN_CARDS, MAX_CARDS).map((count) => ({
      label: `${String(count)} columns`,
      run: (editor: Editor) =>
        editor.chain().focus().insertColumns(count).run(),
    })),
  },
  {
    title: 'Card tone',
    items: CARD_TONES.map((tone) => ({
      label: titleCase(tone),
      run: (editor: Editor) => editor.chain().focus().setCardTone(tone).run(),
      enabled: (editor: Editor) => editor.isActive('card'),
    })),
  },
  {
    title: null,
    items: [
      {
        label: 'Section label above this heading',
        run: (editor: Editor, ask: AskFn) => {
          const attrs = editor.getAttributes('heading') as {
            eyebrow?: string | null;
          };
          ask({
            question: 'Label above the heading (empty removes it)',
            initial: attrs.eyebrow ?? '',
            apply: (text) =>
              editor.chain().focus().setHeadingEyebrow(text).run(),
          });
        },
        enabled: (editor: Editor) => editor.isActive('heading'),
      },
    ],
  },
];

export const FILL_IN_MENU: readonly BlockMenuGroup[] = [
  {
    title: 'Blank to fill in',
    items: [
      ...BLANK_WIDTHS.map((width) => ({
        label: `${titleCase(width)} blank`,
        run: (editor: Editor) =>
          editor.chain().focus().insertBlank({ width }).run(),
      })),
      ...(['below', 'above'] as const).map((hintPosition) => ({
        label: `Blank with a hint ${hintPosition}`,
        run: (editor: Editor, ask: AskFn) => {
          ask({
            question: `Hint ${hintPosition} the blank`,
            initial: '',
            apply: (hint) =>
              editor.chain().focus().insertBlank({ hint, hintPosition }).run(),
          });
        },
      })),
    ],
  },
  {
    title: 'Label tag',
    items: LABEL_TONES.map((tone) => ({
      label: titleCase(tone),
      run: (editor: Editor) =>
        editor.chain().focus().toggleLabel({ tone }).run(),
    })),
  },
];
