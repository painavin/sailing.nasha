/*
 * Module Name
 *
 *      page-break.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-blocks.md section 3
 *      docs/architecture/content/post-blocks.md section 5
 *
 * Abstract
 *
 *      The pageBreak block: an atom with no attributes and no content,
 *      written as <hr class="post-page-break" data-page-break>. The look is
 *      in components/journal/blocks/page-break.css.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { Node, mergeAttributes } from '@tiptap/core';

declare module '@tiptap/core' {
  interface Commands<ReturnType> {
    pageBreak: {
      insertPageBreak: () => ReturnType;
    };
  }
}

export const PageBreak = Node.create({
  name: 'pageBreak',
  group: 'block',
  atom: true,
  selectable: true,
  draggable: true,

  // Wins over the horizontal rule, which also reads every <hr>.
  parseHTML() {
    return [{ tag: 'hr.post-page-break', priority: 1000 }];
  },

  renderHTML({ HTMLAttributes }) {
    return [
      'hr',
      mergeAttributes(HTMLAttributes, {
        class: 'post-page-break',
        'data-page-break': '',
        role: 'separator',
      }),
    ];
  },

  addCommands() {
    return {
      insertPageBreak:
        () =>
        ({ commands }) =>
          commands.insertContent({ type: this.name }),
    };
  },
});
