/*
 * Module Name
 *
 *      links.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 3
 *      docs/architecture/logbook/logbook.md section 9
 *
 * Abstract
 *
 *      Links on a note: the same checks as the server's NoteLinks, so a bad
 *      address is caught before sending. The server checks again; nothing here
 *      fetches an address.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Attachment } from '../data/logbook-api';

// The values are owned by logbook section 9 (LogbookLimits).
export const LINK_LIMITS = { url: 2048, title: 120, perNote: 1000 } as const;

const YOUTUBE_HOSTS = new Set([
  'youtube.com',
  'www.youtube.com',
  'm.youtube.com',
  'youtu.be',
]);
const YOUTUBE_ID = /^[A-Za-z0-9_-]{11}$/;
const YOUTUBE_PATHS = ['/embed/', '/shorts/', '/live/'];

export interface LinkRowErrors {
  url?: string;
  title?: string;
}

// A problem in words, or null when the address is acceptable.
export function checkLinkUrl(raw: string): string | null {
  const text = raw.trim();
  if (text === '') {
    return 'Enter a web address.';
  }
  if (text.length > LINK_LIMITS.url) {
    return `Keep the address to ${String(LINK_LIMITS.url)} characters.`;
  }
  if (!/^https:\/\//i.test(text)) {
    return 'A link must start with https://.';
  }
  // eslint-disable-next-line no-control-regex -- control characters are exactly what is refused
  if (/[\s\\\u0000-\u001f\u007f]/.test(text)) {
    return 'A web address can’t contain spaces or backslashes.';
  }
  let url: URL;
  try {
    url = new URL(text);
  } catch {
    return 'That isn’t a valid web address.';
  }
  if (url.protocol !== 'https:' || url.hostname === '') {
    return 'That isn’t a valid web address.';
  }
  if (url.username !== '' || url.password !== '') {
    return 'A web address can’t contain a user name or password.';
  }
  return null;
}

// The video id of a YouTube address, or null; the server sets the same id and
// the player uses only that.
export function youTubeId(address: string): string | null {
  let url: URL;
  try {
    url = new URL(address);
  } catch {
    return null;
  }
  if (url.protocol !== 'https:' || !YOUTUBE_HOSTS.has(url.hostname)) {
    return null;
  }
  let candidate: string | null | undefined;
  if (url.hostname === 'youtu.be') {
    candidate = url.pathname.split('/')[1];
  } else if (url.pathname === '/watch') {
    candidate = url.searchParams.get('v');
  } else {
    const prefix = YOUTUBE_PATHS.find((known) =>
      url.pathname.startsWith(known),
    );
    candidate =
      prefix === undefined
        ? null
        : url.pathname.slice(prefix.length).split('/')[0];
  }
  return candidate !== null &&
    candidate !== undefined &&
    YOUTUBE_ID.test(candidate)
    ? candidate
    : null;
}

export const isLinkAttachment = (item: Attachment) =>
  item.kind === 'Link' || item.kind === 'YouTube';

// What the link says on the page: the title, else the host.
export function linkLabel(item: Attachment): string {
  const title = item.title?.trim();
  if (title !== undefined && title !== '') {
    return title;
  }
  try {
    return new URL(item.url ?? '').hostname;
  } catch {
    return item.url ?? '';
  }
}

// The player's address: only an id that passed the check, on the
// privacy-enhanced host.
export function embedUrl(videoId: string): string | null {
  return YOUTUBE_ID.test(videoId)
    ? `https://www.youtube-nocookie.com/embed/${videoId}?autoplay=1&rel=0`
    : null;
}
