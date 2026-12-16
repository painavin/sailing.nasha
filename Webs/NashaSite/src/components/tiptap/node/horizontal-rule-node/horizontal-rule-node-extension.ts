/*
 * Module Name
 *
 *      horizontal-rule-node-extension.ts
 *
 * Reference
 *
 *      docs/architecture/site/post-editor.md section 5
 *
 * Abstract
 *
 *      Copied from TipTap's Simple Editor template (MIT licence) and adapted as the reference describes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { mergeAttributes } from '@tiptap/react';
import TiptapHorizontalRule from '@tiptap/extension-horizontal-rule';

export const HorizontalRule = TiptapHorizontalRule.extend({
  renderHTML({ HTMLAttributes }) {
    return [
      'div',
      mergeAttributes(this.options.HTMLAttributes, { 'data-type': this.name }),
      ['hr', HTMLAttributes],
    ];
  },
});

export default HorizontalRule;
