/*
 * Module Name
 *
 *      file.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-blocks.md sections 3 and 5
 *      docs/architecture/site/locker.md section 5
 *
 * Abstract
 *
 *      The block `file`: an atom with the id of a PDF in the post's media
 *      list and its name, drawn as a download button. The reader swaps in the
 *      read link; the document never holds an address.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { Node, mergeAttributes } from '@tiptap/core';

export const FILE_NAME_MAX = 120;

export interface FileOptions {
  mediaId: string;
  name: string;
}

declare module '@tiptap/core' {
  interface Commands<ReturnType> {
    file: {
      insertFile: (options: FileOptions) => ReturnType;
    };
  }
}

// A name is one trimmed line of at most FILE_NAME_MAX characters.
export function cleanFileName(value: unknown): string {
  return typeof value === 'string'
    ? value.replace(/\s+/g, ' ').trim().slice(0, FILE_NAME_MAX)
    : '';
}

function cleanId(value: unknown): string | null {
  return typeof value === 'string' && value !== '' ? value : null;
}

export const FileBlock = Node.create({
  name: 'file',
  group: 'block',
  atom: true,
  selectable: true,
  draggable: true,

  addAttributes() {
    return {
      mediaId: {
        default: null,
        parseHTML: (el: HTMLElement) => cleanId(el.getAttribute('data-media')),
        renderHTML: (attrs: Record<string, unknown>) => {
          const mediaId: string | null = cleanId(attrs.mediaId);
          return mediaId === null ? {} : { 'data-media': mediaId };
        },
      },
      name: {
        default: '',
        parseHTML: (el: HTMLElement) =>
          cleanFileName(el.getAttribute('data-name')),
        renderHTML: (attrs: Record<string, unknown>) => ({
          'data-name': cleanFileName(attrs.name),
        }),
      },
    };
  },

  parseHTML() {
    return [{ tag: 'div.post-file' }];
  },

  renderHTML({ node, HTMLAttributes }) {
    return [
      'div',
      mergeAttributes({ class: 'post-file' }, HTMLAttributes),
      cleanFileName(node.attrs.name) || 'PDF',
    ];
  },

  addCommands() {
    return {
      insertFile:
        (options: FileOptions) =>
        ({ commands }) =>
          commands.insertContent({
            type: this.name,
            attrs: {
              mediaId: cleanId(options.mediaId),
              name: cleanFileName(options.name),
            },
          }),
    };
  },
});
