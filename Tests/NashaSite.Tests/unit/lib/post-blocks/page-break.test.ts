/*
 * Module Name
 *
 *      page-break.test.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-blocks.md section 6
 *
 * Abstract
 *
 *      Tests: the pageBreak node is in the schema, writes its HTML, reads
 *      only the page-break hr ahead of the horizontal rule, and
 *      insertPageBreak inserts it. The unit environment has no DOM, so the
 *      parse rule and the command are checked on the extension itself.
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
import { nodeType, present } from './support';
import { PageBreak } from '@site/lib/post-blocks/page-break';

const extensions = POST_EXTENSIONS;

const heading = {
  type: 'heading',
  attrs: { level: 1 },
  content: [{ type: 'text', text: 'Title' }],
};

function render(...blocks: object[]): string {
  return renderToHTMLString({
    extensions,
    content: { type: 'doc', content: [heading, ...blocks] },
  });
}

describe('pageBreak', () => {
  it('is an atom block in the schema, after the title', () => {
    const schema = getSchema(extensions);
    const type = nodeType(schema, 'pageBreak');
    expect(type.isAtom).toBe(true);
    expect(type.isBlock).toBe(true);
    expect(type.isLeaf).toBe(true);
    expect(type.spec.selectable).not.toBe(false);
    const doc = schema.nodeFromJSON({
      type: 'doc',
      content: [heading, { type: 'pageBreak' }],
    });
    expect(() => {
      doc.check();
    }).not.toThrow();
  });

  it('has no attributes', () => {
    expect(
      nodeType(getSchema(extensions), 'pageBreak').spec.attrs,
    ).toBeUndefined();
  });

  it('writes the contract HTML', () => {
    const html = render({ type: 'pageBreak' });
    expect(html).toContain('<hr class="post-page-break" data-page-break');
    expect(html).toContain('role="separator"');
  });

  it('ignores attributes put on the node', () => {
    const html = render({ type: 'pageBreak', attrs: { x: '"><b>' } });
    expect(html).not.toContain('<b>');
    expect(html).not.toContain('data-x');
  });

  it('reads only the page-break hr, ahead of the horizontal rule', () => {
    const schema = getSchema(extensions);
    const rules = nodeType(schema, 'pageBreak').spec.parseDOM ?? [];
    expect(rules).toHaveLength(1);
    const pageBreakRule = present(rules[0], 'page break parse rule');
    expect(pageBreakRule.tag).toBe('hr.post-page-break');
    const ruleSpec = nodeType(schema, 'horizontalRule').spec.parseDOM ?? [];
    for (const rule of ruleSpec) {
      expect(pageBreakRule.priority ?? 50).toBeGreaterThan(rule.priority ?? 50);
    }
  });

  it('insertPageBreak inserts a pageBreak node', () => {
    const commands = { insertContent: vi.fn().mockReturnValue(true) };
    const config = PageBreak.config.addCommands as () => {
      insertPageBreak: () => (props: object) => boolean;
    };
    const created = config.call({ name: 'pageBreak' });
    expect(created.insertPageBreak()({ commands })).toBe(true);
    expect(commands.insertContent).toHaveBeenCalledWith({
      type: 'pageBreak',
    });
  });
});
