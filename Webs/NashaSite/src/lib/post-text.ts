/*
 * Module Name
 *
 *      post-text.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 6
 *
 * Abstract
 *
 *      The plain text of a post body (TipTap's own generateText over the shared
 *      extension list), for the long-note excerpt and the editor's list. A body
 *      that is not a document gives an empty string.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { generateText } from '@tiptap/core';
import { POST_EXTENSIONS } from './post-extensions';

export function bodyText(body: string): string {
  try {
    const value: unknown = JSON.parse(body);
    if (typeof value !== 'object' || value === null) {
      return '';
    }
    return generateText(value, POST_EXTENSIONS, { blockSeparator: ' ' }).trim();
  } catch {
    return '';
  }
}

export function bodyExcerpt(body: string, max: number): string {
  const text = bodyText(body);
  return text.length <= max ? text : `${text.slice(0, max).trimEnd()}…`;
}
