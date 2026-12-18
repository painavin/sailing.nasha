/*
 * Module Name
 *
 *      autolink.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 2
 *
 * Abstract
 *
 *      Web addresses typed or pasted in a note's text become links when it is
 *      shown. Only https; the result is parts for React to draw as text and
 *      anchors, never HTML, so nothing in a note can inject markup.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { checkLinkUrl } from './links';

export type TextPart =
  { kind: 'text'; text: string } | { kind: 'link'; url: string; label: string };

const CANDIDATE = /(?<![A-Za-z0-9])https:\/\/[^\s<>"]+/g;
// Punctuation that ends a sentence or closes a quote, not the address.
const TRAILING = /[.,;:!?'’”"»>\]}*]+$/;
const PATH_SHOWN = 24;

const count = (text: string, char: string) => text.split(char).length - 1;

// The address part of a candidate and what trails it; a closing bracket stays
// in the address when it has its opener.
export function trimAddress(candidate: string): {
  address: string;
  trailing: string;
} {
  let address = candidate;
  for (;;) {
    const stripped = address.replace(TRAILING, '');
    if (stripped !== address) {
      address = stripped;
      continue;
    }
    if (address.endsWith(')') && count(address, ')') > count(address, '(')) {
      address = address.slice(0, -1);
      continue;
    }
    break;
  }
  return { address, trailing: candidate.slice(address.length) };
}

// The host without www., then as much of the path as fits.
export function shortAddress(address: string): string {
  const url = new URL(address);
  const host = url.hostname.replace(/^www\./, '');
  const path = url.pathname === '/' ? '' : url.pathname + url.search;
  return path.length > PATH_SHOWN
    ? `${host}${path.slice(0, PATH_SHOWN - 1)}…`
    : `${host}${path}`;
}

export function splitLinks(text: string): TextPart[] {
  const parts: TextPart[] = [];
  let cursor = 0;
  const push = (end: number) => {
    if (end > cursor) {
      const last = parts.at(-1);
      const piece = text.slice(cursor, end);
      if (last?.kind === 'text') {
        last.text += piece;
      } else {
        parts.push({ kind: 'text', text: piece });
      }
    }
  };
  for (const match of text.matchAll(CANDIDATE)) {
    const { address } = trimAddress(match[0]);
    // The same checks as a link added with Attach: a bad address stays as
    // written.
    if (checkLinkUrl(address) !== null) {
      continue;
    }
    push(match.index);
    parts.push({ kind: 'link', url: address, label: shortAddress(address) });
    cursor = match.index + address.length;
  }
  push(text.length);
  return parts;
}
