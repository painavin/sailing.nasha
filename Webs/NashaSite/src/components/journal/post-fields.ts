/*
 * Module Name
 *
 *      post-fields.ts
 *
 * Reference
 *
 *      docs/architecture/site/post-editor.md section 2
 *
 * Abstract
 *
 *      The title and the summary of a post, worked out of its text: the title
 *      is the text of the first block (a heading), the summary the first
 *      top-level paragraph that has text, cut to its limit. The server stores
 *      neither.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { generateText, type JSONContent } from '@tiptap/core';
import { POST_EXTENSIONS } from '../../lib/post-extensions';

export const SUMMARY_MAX_CHARS = 400;

export interface PostFields {
  title: string;
  summary: string;
}

export function parseBody(body: string): JSONContent | null {
  try {
    const value: unknown = JSON.parse(body);
    return typeof value === 'object' && value !== null ? value : null;
  } catch {
    return null;
  }
}

function textOf(node: JSONContent): string {
  const text = generateText({ type: 'doc', content: [node] }, POST_EXTENSIONS, {
    blockSeparator: ' ',
  });
  return text.replace(/\s+/g, ' ').trim();
}

// Cut at the last word that fits, ending with an ellipsis; 400 characters at
// most in all.
export function cutSummary(
  text: string,
  max: number = SUMMARY_MAX_CHARS,
): string {
  if (text.length <= max) {
    return text;
  }
  const room = text.slice(0, max - 1);
  const lastSpace = room.lastIndexOf(' ');
  const cut = lastSpace > 0 ? room.slice(0, lastSpace) : room;
  return `${cut.trimEnd()}…`;
}

const cache = new Map<string, PostFields>();

export function deriveFields(body: string): PostFields {
  const known = cache.get(body);
  if (known !== undefined) {
    return known;
  }
  const doc = parseBody(body);
  const blocks = doc?.content ?? [];
  const first = blocks[0];
  const title = first?.type === 'heading' ? textOf(first) : '';
  let summary = '';
  for (const block of blocks) {
    if (block.type !== 'paragraph') {
      continue;
    }
    const text = textOf(block);
    if (text !== '') {
      summary = cutSummary(text);
      break;
    }
  }
  const fields = { title, summary };
  if (cache.size > 200) {
    cache.clear();
  }
  cache.set(body, fields);
  return fields;
}

// The first level 1 heading is the title of the page; a reader draws the title
// in the page header instead.
export function startsWithTitle(body: string): boolean {
  const first = parseBody(body)?.content?.[0];
  return (
    first?.type === 'heading' &&
    (first.attrs as { level?: number } | undefined)?.level === 1
  );
}

// The media ids of the photos in the text, in order.
export function photoIds(body: string): string[] {
  const found: string[] = [];
  const walk = (nodes: JSONContent[] | undefined): void => {
    for (const node of nodes ?? []) {
      const mediaId = (node.attrs as { mediaId?: unknown } | undefined)
        ?.mediaId;
      if (
        node.type === 'image' &&
        typeof mediaId === 'string' &&
        mediaId !== ''
      ) {
        found.push(mediaId);
      }
      walk(node.content);
    }
  };
  walk(parseBody(body)?.content);
  return found;
}

export function firstPhotoId(body: string): string | null {
  return photoIds(body)[0] ?? null;
}

// The Journal list and the editor's list call a post with no title by its kind.
export function untitledName(kind: string): string {
  return kind === 'journal' ? 'Untitled journal note' : 'Untitled post';
}
