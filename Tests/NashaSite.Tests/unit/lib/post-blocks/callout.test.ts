/*
 * Module Name
 *
 *      callout.test.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-blocks.md sections 2 to 6
 *
 * Abstract
 *
 *      Tests: the callout node's schema, the HTML it writes, the variant
 *      fallback, the nesting rules and the three commands. The unit
 *      environment has no DOM, so HTML is written by the static renderer,
 *      the parse rule is called with a stand-in element, and the commands
 *      run against stand-in command props.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { getSchema } from '@tiptap/core';
import type { JSONContent } from '@tiptap/core';
import { renderToHTMLString } from '@tiptap/static-renderer/pm/html-string';
import { describe, expect, it, vi } from 'vitest';
import { POST_EXTENSIONS } from '@site/lib/post-extensions';
import { nodeType, present } from './support';
import {
  CALLOUT_VARIANTS,
  Callout,
  toCalloutVariant,
} from '@site/lib/post-blocks/callout';

const EXTENSIONS = POST_EXTENSIONS;
const schema = getSchema(EXTENSIONS);
const calloutType = nodeType(schema, 'callout');

function paragraph(value: string): JSONContent {
  return { type: 'paragraph', content: [{ type: 'text', text: value }] };
}

const title: JSONContent = {
  type: 'heading',
  attrs: { level: 1 },
  content: [{ type: 'text', text: 'Title' }],
};

function render(variant: string): string {
  return renderToHTMLString({
    extensions: EXTENSIONS,
    content: {
      type: 'doc',
      content: [
        title,
        {
          type: 'callout',
          attrs: { variant },
          content: [paragraph('Hello')],
        },
      ],
    },
  });
}

describe('callout node', () => {
  it('is in the schema as a block, boxed by default', () => {
    const node = calloutType;
    expect(node).toBeDefined();
    expect(node.spec.group).toBe('block');
    expect(present(node.spec.attrs?.variant, 'variant').default).toBe('boxed');
  });

  it.each(CALLOUT_VARIANTS)('writes variant %s', (variant) => {
    expect(render(variant)).toContain(
      `<div class="post-callout" data-variant="${variant}"><p>Hello</p></div>`,
    );
  });

  it('writes boxed for a variant outside the list', () => {
    expect(render('purple')).toContain('data-variant="boxed"');
    expect(render('purple')).not.toContain('purple');
  });

  it('has a parse rule for div.post-callout', () => {
    const rules = calloutType.spec.parseDOM ?? [];
    expect(rules.map((rule) => rule.tag)).toEqual(['div.post-callout']);
  });

  it('reads the variant from data-variant, boxed when unknown', () => {
    const rule = calloutType.spec.parseDOM?.[0];
    const read = (value: string | null): unknown => {
      const element = {
        getAttribute: (name: string) =>
          name === 'data-variant' ? value : null,
      } as unknown as HTMLElement;
      const attrs = (
        rule?.getAttrs as (node: HTMLElement) => Record<string, unknown>
      )(element);
      return attrs.variant;
    };
    expect(read('red')).toBe('red');
    expect(read('question')).toBe('question');
    expect(read('javascript:x')).toBe('boxed');
    expect(read(null)).toBe('boxed');
  });

  it('maps any value to a known variant', () => {
    expect(toCalloutVariant('gold')).toBe('gold');
    expect(toCalloutVariant('nope')).toBe('boxed');
    expect(toCalloutVariant(undefined)).toBe('boxed');
    expect(toCalloutVariant(7)).toBe('boxed');
  });
});

describe('callout nesting', () => {
  it('holds paragraphs, headings, lists, tables, task lists, quotes', () => {
    const content = calloutType.contentMatch;
    for (const name of [
      'paragraph',
      'heading',
      'bulletList',
      'orderedList',
      'taskList',
      'blockquote',
      'table',
    ]) {
      expect(content.matchType(nodeType(schema, name)), name).not.toBeNull();
    }
  });

  it('does not hold another callout', () => {
    expect(calloutType.contentMatch.matchType(calloutType)).toBeNull();
  });

  it('needs at least one block', () => {
    expect(calloutType.contentMatch.validEnd).toBe(false);
    expect(() => {
      schema
        .nodeFromJSON({ type: 'callout', attrs: { variant: 'dark' } })
        .check();
    }).toThrow();
  });

  it('cannot be the first node of a post', () => {
    expect(
      nodeType(schema, 'doc').contentMatch.matchType(calloutType),
    ).toBeNull();
    const doc = schema.nodeFromJSON({
      type: 'doc',
      content: [title, { type: 'callout', content: [paragraph('x')] }],
    });
    expect(() => {
      doc.check();
    }).not.toThrow();
  });
});

type CalloutCommand = (options?: {
  variant?: string;
}) => (props: unknown) => boolean;

interface CalloutCommands {
  setCallout: CalloutCommand;
  unsetCallout: CalloutCommand;
  toggleCallout: CalloutCommand;
}

describe('callout commands', () => {
  const commands = Callout.config.addCommands?.call({
    name: 'callout',
  } as never) as unknown as CalloutCommands;

  function props(active: boolean, activeVariant = 'boxed') {
    const stub = {
      wrapIn: vi.fn(() => true),
      lift: vi.fn(() => true),
      updateAttributes: vi.fn(() => true),
      setCallout: vi.fn(() => true),
    };
    const editor = {
      isActive: () => active,
      getAttributes: () => ({ variant: activeVariant }),
    };
    return { stub, props: { commands: stub, editor } };
  }

  it('setCallout wraps outside a callout with the variant', () => {
    const { stub, props: p } = props(false);
    expect(commands.setCallout({ variant: 'red' })(p)).toBe(true);
    expect(stub.wrapIn).toHaveBeenCalledWith('callout', { variant: 'red' });
  });

  it('setCallout uses boxed when the variant is missing or unknown', () => {
    const first = props(false);
    commands.setCallout()(first.props);
    expect(first.stub.wrapIn).toHaveBeenCalledWith('callout', {
      variant: 'boxed',
    });
    const second = props(false);
    commands.setCallout({ variant: 'x' })(second.props);
    expect(second.stub.wrapIn).toHaveBeenCalledWith('callout', {
      variant: 'boxed',
    });
  });

  it('setCallout inside a callout only changes the variant', () => {
    const { stub, props: p } = props(true, 'boxed');
    commands.setCallout({ variant: 'gold' })(p);
    expect(stub.updateAttributes).toHaveBeenCalledWith('callout', {
      variant: 'gold',
    });
    expect(stub.wrapIn).not.toHaveBeenCalled();
  });

  it('unsetCallout lifts the content out', () => {
    const { stub, props: p } = props(true);
    commands.unsetCallout()(p);
    expect(stub.lift).toHaveBeenCalledWith('callout');
  });

  it('toggleCallout lifts when the same variant is active', () => {
    const { stub, props: p } = props(true, 'red');
    commands.toggleCallout({ variant: 'red' })(p);
    expect(stub.lift).toHaveBeenCalledWith('callout');
    expect(stub.setCallout).not.toHaveBeenCalled();
  });

  it('toggleCallout switches when another variant is active', () => {
    const { stub, props: p } = props(true, 'dark');
    commands.toggleCallout({ variant: 'red' })(p);
    expect(stub.setCallout).toHaveBeenCalledWith({ variant: 'red' });
    expect(stub.lift).not.toHaveBeenCalled();
  });

  it('toggleCallout sets the variant when none is active', () => {
    const { stub, props: p } = props(false);
    commands.toggleCallout({ variant: 'dashed' })(p);
    expect(stub.setCallout).toHaveBeenCalledWith({ variant: 'dashed' });
  });
});
