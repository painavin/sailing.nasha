/*
 * Module Name
 *
 *      file.test.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-blocks.md section 6
 *
 * Abstract
 *
 *      Tests: the file block is an atom in the schema, writes its HTML with
 *      the media id and a clean name, never holds an address, and reads its
 *      own div back. The unit environment has no DOM, so the parse rule and
 *      the command are checked on the extension itself.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { getSchema } from '@tiptap/core';
import { renderToHTMLString } from '@tiptap/static-renderer/pm/html-string';
import { describe, expect, it, vi } from 'vitest';
import { POST_EXTENSIONS } from '@site/lib/post-extensions';
import {
  cleanFileName,
  FILE_NAME_MAX,
  FileBlock,
} from '@site/lib/post-blocks/file';

const heading = {
  type: 'heading',
  attrs: { level: 1 },
  content: [{ type: 'text', text: 'Title' }],
};

function render(...blocks: object[]): string {
  return renderToHTMLString({
    extensions: POST_EXTENSIONS,
    content: { type: 'doc', content: [heading, ...blocks] },
  });
}

describe('file block', () => {
  it('is an atom block in the schema, after the title', () => {
    const schema = getSchema(POST_EXTENSIONS);
    const type = schema.nodes.file;
    if (type === undefined) {
      throw new Error('no file node');
    }
    expect(type.isAtom).toBe(true);
    expect(type.isBlock).toBe(true);
    const doc = schema.nodeFromJSON({
      type: 'doc',
      content: [heading, { type: 'file', attrs: { mediaId: 'M1', name: 'a' } }],
    });
    expect(() => {
      doc.check();
    }).not.toThrow();
  });

  it('writes the media id and the name, and no address', () => {
    const html = render({
      type: 'file',
      attrs: { mediaId: 'M1', name: 'Manual.pdf' },
    });
    expect(html).toContain('class="post-file"');
    expect(html).toContain('data-media="M1"');
    expect(html).toContain('data-name="Manual.pdf"');
    expect(html).toContain('>Manual.pdf</div>');
    expect(html).not.toContain('href');
    expect(html).not.toContain('http');
  });

  it('escapes a name that tries to close the tag', () => {
    const html = render({
      type: 'file',
      attrs: { mediaId: 'M1', name: '"><b>x</b>' },
    });
    expect(html).not.toContain('<b>');
  });

  it('keeps a name to one line of at most the limit', () => {
    expect(cleanFileName('  a\n\tb   c ')).toBe('a b c');
    expect(cleanFileName('x'.repeat(FILE_NAME_MAX + 50))).toHaveLength(
      FILE_NAME_MAX,
    );
    expect(cleanFileName(42)).toBe('');
    expect(cleanFileName(null)).toBe('');
  });

  it('draws a stand-in name when the file has none', () => {
    const html = render({ type: 'file', attrs: { mediaId: 'M1', name: '' } });
    expect(html).toContain('>PDF</div>');
  });

  it('reads only its own div', () => {
    const rules = (getSchema(POST_EXTENSIONS).nodes.file?.spec.parseDOM ??
      []) as { tag: string }[];
    expect(rules.map((rule) => rule.tag)).toEqual(['div.post-file']);
  });

  it('inserts a node with the id and the clean name', () => {
    const insertContent = vi.fn(() => true);
    const command = (
      FileBlock.config.addCommands as unknown as () => {
        insertFile: (options: {
          mediaId: string;
          name: string;
        }) => (props: {
          commands: { insertContent: typeof insertContent };
        }) => boolean;
      }
    ).call({ name: 'file' });
    command.insertFile({ mediaId: 'M1', name: '  Radio  card.pdf ' })({
      commands: { insertContent },
    });
    expect(insertContent).toHaveBeenCalledWith({
      type: 'file',
      attrs: { mediaId: 'M1', name: 'Radio card.pdf' },
    });
  });
});
