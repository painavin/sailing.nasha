/*
 * Module Name
 *
 *      callout.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-blocks.md sections 2 to 5
 *
 * Abstract
 *
 *      The callout block: a coloured panel of one or more blocks, drawn by
 *      blocks/callout.css from data-variant. No callout inside a callout.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { Node, mergeAttributes } from '@tiptap/core';

export const CALLOUT_VARIANTS = [
  'boxed',
  'dark',
  'red',
  'gold',
  'dashed',
  'question',
] as const;

export type CalloutVariant = (typeof CALLOUT_VARIANTS)[number];

export function toCalloutVariant(value: unknown): CalloutVariant {
  return CALLOUT_VARIANTS.find((variant) => variant === value) ?? 'boxed';
}

declare module '@tiptap/core' {
  interface Commands<ReturnType> {
    callout: {
      setCallout: (options?: { variant?: CalloutVariant }) => ReturnType;
      unsetCallout: () => ReturnType;
      toggleCallout: (options?: { variant?: CalloutVariant }) => ReturnType;
    };
  }
}

// An explicit list, not the block group: that would allow a callout in a
// callout.
const CALLOUT_CONTENT =
  '(paragraph | heading | bulletList | orderedList | taskList | blockquote' +
  ' | table | codeBlock | horizontalRule | image | youtube)+';

export const Callout = Node.create({
  name: 'callout',
  group: 'block',
  content: CALLOUT_CONTENT,
  defining: true,

  addAttributes() {
    return {
      variant: {
        default: 'boxed',
        parseHTML: (element) =>
          toCalloutVariant(element.getAttribute('data-variant')),
        renderHTML: (attributes) => ({
          'data-variant': toCalloutVariant(attributes.variant),
        }),
      },
    };
  },

  parseHTML() {
    return [{ tag: 'div.post-callout' }];
  },

  renderHTML({ HTMLAttributes }) {
    return [
      'div',
      mergeAttributes({ class: 'post-callout' }, HTMLAttributes),
      0,
    ];
  },

  addCommands() {
    return {
      setCallout:
        (options) =>
        ({ commands, editor }) => {
          const variant = toCalloutVariant(options?.variant);
          if (editor.isActive(this.name)) {
            return commands.updateAttributes(this.name, { variant });
          }
          return commands.wrapIn(this.name, { variant });
        },
      unsetCallout:
        () =>
        ({ commands }) =>
          commands.lift(this.name),
      toggleCallout:
        (options) =>
        ({ commands, editor }) => {
          const variant = toCalloutVariant(options?.variant);
          if (
            editor.isActive(this.name) &&
            editor.getAttributes(this.name).variant === variant
          ) {
            return commands.lift(this.name);
          }
          return commands.setCallout({ variant });
        },
    };
  },
});
