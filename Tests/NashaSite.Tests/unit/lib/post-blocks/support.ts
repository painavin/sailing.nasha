/*
 * Module Name
 *
 *      support.ts
 *
 * Abstract
 *
 *      Typed lookups for the post-block tests: each throws a clear error
 *      when the thing is missing, so a test never reads through undefined.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Editor, JSONContent } from '@tiptap/core';
import type { NodeType, Schema } from '@tiptap/pm/model';

export function present<T>(value: T | null | undefined, what: string): T {
  if (value === null || value === undefined) {
    throw new Error(`Expected ${what} to exist`);
  }
  return value;
}

export function nodeType(schema: Schema, name: string): NodeType {
  return present(schema.nodes[name], `node type ${name}`);
}

export function child(json: JSONContent, index: number): JSONContent {
  return present(json.content?.[index], `content item ${String(index)}`);
}

// The nth top-level block of the editor's document.
export function block(editor: Editor, index: number): JSONContent {
  return child(editor.getJSON(), index);
}

// The children of the nth top-level block of the editor's document.
export function blockChildren(editor: Editor, index: number): JSONContent[] {
  return block(editor, index).content ?? [];
}
