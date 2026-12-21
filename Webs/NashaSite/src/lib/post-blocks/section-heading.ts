/*
 * Module Name
 *
 *      section-heading.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-blocks.md sections 2, 3 and 5
 *
 * Abstract
 *
 *      TipTap's own heading with one more attribute, eyebrow: a short label
 *      the CSS draws above the heading. It replaces StarterKit's heading.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import Heading from '@tiptap/extension-heading';

export const EYEBROW_MAX_LENGTH = 60;

// The levels that may carry an eyebrow; level 1 and the title do not.
const EYEBROW_LEVELS: readonly number[] = [2, 3];

declare module '@tiptap/core' {
  interface Commands<ReturnType> {
    sectionHeading: {
      // Empty text clears the eyebrow.
      setHeadingEyebrow: (text: string) => ReturnType;
    };
  }
}

export function normaliseEyebrow(value: unknown): string | null {
  if (typeof value !== 'string') {
    return null;
  }
  const text: string = value.trim().slice(0, EYEBROW_MAX_LENGTH).trim();
  return text === '' ? null : text;
}

export const SectionHeading = Heading.extend({
  addAttributes() {
    return {
      ...this.parent?.(),
      eyebrow: {
        default: null,
        parseHTML: (element: HTMLElement) =>
          normaliseEyebrow(element.getAttribute('data-eyebrow')),
        renderHTML: (attributes: Record<string, unknown>) => {
          const eyebrow: string | null = normaliseEyebrow(attributes.eyebrow);
          return eyebrow === null ? {} : { 'data-eyebrow': eyebrow };
        },
      },
    };
  },

  addCommands() {
    return {
      ...this.parent?.(),
      setHeadingEyebrow:
        (text: string) =>
        ({ state, commands }) => {
          const { $from } = state.selection;
          const heading = $from.parent;
          // The post's first block is its title and never has an eyebrow.
          const isTitle: boolean = $from.depth === 1 && $from.index(0) === 0;
          if (
            heading.type.name !== this.name ||
            isTitle ||
            !EYEBROW_LEVELS.includes(heading.attrs.level as number)
          ) {
            return false;
          }
          return commands.updateAttributes(this.name, {
            eyebrow: normaliseEyebrow(text),
          });
        },
    };
  },
});
