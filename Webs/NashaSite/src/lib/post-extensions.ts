/*
 * Module Name
 *
 *      post-extensions.ts
 *
 * Reference
 *
 *      docs/architecture/site/post-editor.md section 7
 *      docs/architecture/site/journal-design.md section 6
 *
 * Abstract
 *
 *      The one TipTap extension list the editor and the reader share:
 *      everything that decides what a post's document can hold (the page starts
 *      with a heading, marks, lists, task lists, rule, alignment, the photo
 *      node with its mediaId and resize handles, YouTube, and the layout
 *      blocks: callout, columns and card, section heading, blank, label,
 *      page break and the PDF file block). Editor-only helpers
 *      (placeholder, search, typography, file drop) are added by the editor.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import Document from '@tiptap/extension-document';
import Highlight from '@tiptap/extension-highlight';
import Image from '@tiptap/extension-image';
import Link from '@tiptap/extension-link';
import { TaskItem, TaskList } from '@tiptap/extension-list';
import Subscript from '@tiptap/extension-subscript';
import Superscript from '@tiptap/extension-superscript';
import TextAlign from '@tiptap/extension-text-align';
import { TableKit } from '@tiptap/extension-table';
import Youtube from '@tiptap/extension-youtube';
import StarterKit from '@tiptap/starter-kit';
import type { Extensions } from '@tiptap/core';
import { Blank } from './post-blocks/blank';
import { Callout } from './post-blocks/callout';
import {
  DEFAULT_CARD_BLOCKS,
  PostCard,
  PostColumns,
} from './post-blocks/columns';
import { FileBlock } from './post-blocks/file';
import { Label } from './post-blocks/label';
import { PageBreak } from './post-blocks/page-break';
import { SectionHeading } from './post-blocks/section-heading';

// The photo's id in the post's media list; the reader swaps the read link into
// src. Its alt, title, width, height and textAlign are TipTap's own.
export const PostImage = Image.extend({
  addAttributes() {
    return {
      ...this.parent?.(),
      mediaId: { default: null },
    };
  },
});

// The first block of a post is its title: a heading.
export const PostDocument = Document.extend({ content: 'heading block*' });

const LINK_SCHEMES = /^(?:https?|mailto):/i;

export const POST_EXTENSIONS: Extensions = [
  StarterKit.configure({
    document: false,
    // SectionHeading below is the heading, with the eyebrow added.
    heading: false,
    link: false,
    // The trailing node would be a heading here, because the first block of a
    // post must be one.
    trailingNode: false,
  }),
  PostDocument,
  SectionHeading,
  Link.configure({
    openOnClick: false,
    enableClickSelection: true,
    protocols: ['mailto'],
    isAllowedUri: (url, context) =>
      LINK_SCHEMES.test(url) && context.defaultValidate(url),
    HTMLAttributes: { rel: 'noopener noreferrer nofollow', target: '_blank' },
  }),
  TextAlign.configure({ types: ['heading', 'paragraph', 'image'] }),
  TableKit.configure({ table: { resizable: false } }),
  TaskList,
  TaskItem.configure({ nested: true }),
  Highlight.configure({ multicolor: true }),
  Superscript,
  Subscript,
  Youtube.configure({ nocookie: true, controls: true }),
  // The layout blocks, then the PDF file block.
  Callout,
  PostColumns,
  // A card may hold a callout; a callout may not hold columns.
  PostCard.configure({ blocks: [...DEFAULT_CARD_BLOCKS, 'callout'] }),
  Blank,
  Label,
  PageBreak,
  FileBlock,
  // Dragging a corner changes the width and height attributes (display only;
  // the file is not changed).
  PostImage.configure({
    inline: false,
    resize: {
      enabled: true,
      directions: ['top-left', 'top-right', 'bottom-left', 'bottom-right'],
      minWidth: 80,
      minHeight: 60,
      alwaysPreserveAspectRatio: true,
    },
  }),
];
