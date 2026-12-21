/*
 * Module Name
 *
 *      label.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-blocks.md sections 3 and 5
 *
 * Abstract
 *
 *      The inline mark "label": a small tag on text, with a tone (gold,
 *      owner, crew, plain). Written as <span class="post-label" data-tone>.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { Mark, mergeAttributes } from '@tiptap/core';

export const LABEL_TONES = ['gold', 'owner', 'crew', 'plain'] as const;
export type LabelTone = (typeof LABEL_TONES)[number];

export interface LabelOptions {
  tone?: LabelTone;
}

declare module '@tiptap/core' {
  interface Commands<ReturnType> {
    label: {
      setLabel: (options?: LabelOptions) => ReturnType;
      toggleLabel: (options?: LabelOptions) => ReturnType;
      unsetLabel: () => ReturnType;
    };
  }
}

// An unknown value falls back to the default (the first tone).
function toTone(value: unknown): LabelTone {
  return LABEL_TONES.find((tone) => tone === value) ?? LABEL_TONES[0];
}

export const Label = Mark.create({
  name: 'label',

  // A label never nests in another label; it may combine with other marks.
  excludes: 'label',

  addAttributes() {
    return {
      tone: {
        default: LABEL_TONES[0],
        parseHTML: (element: HTMLElement) =>
          toTone(element.getAttribute('data-tone')),
        renderHTML: (attributes: Record<string, unknown>) => ({
          'data-tone': toTone(attributes.tone),
        }),
      },
    };
  },

  parseHTML() {
    return [{ tag: 'span.post-label' }];
  },

  renderHTML({ HTMLAttributes }) {
    return [
      'span',
      mergeAttributes({ class: 'post-label' }, HTMLAttributes),
      0,
    ];
  },

  addCommands() {
    return {
      setLabel:
        (options) =>
        ({ commands }) =>
          commands.setMark(this.name, { tone: toTone(options?.tone) }),
      toggleLabel:
        (options) =>
        ({ commands, editor }) => {
          const tone: LabelTone = toTone(options?.tone);
          if (editor.isActive(this.name, { tone })) {
            return commands.unsetMark(this.name);
          }
          return commands.setMark(this.name, { tone });
        },
      unsetLabel:
        () =>
        ({ commands }) =>
          commands.unsetMark(this.name),
    };
  },
});
