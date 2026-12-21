/*
 * Module Name
 *
 *      PostBody.tsx
 *
 * Reference
 *
 *      docs/architecture/site/post-editor.md section 8
 *      docs/architecture/content/posts.md section 7
 *
 * Abstract
 *
 *      The reader: the body text is TipTap's JSON document, drawn to React
 *      elements by TipTap's static renderer (no HTML string is ever set).
 *      Photos come from the media list by mediaId; every mark and node the
 *      editor can produce is drawn, with links limited to https, http and
 *      mailto and highlight colours to plain colour values.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToReactElement } from '@tiptap/static-renderer/pm/react';
import type { JSONContent } from '@tiptap/core';
import type { ReactNode } from 'react';
import { cleanFileName } from '../../lib/post-blocks/file';
import { POST_EXTENSIONS } from '../../lib/post-extensions';
import { youTubeId } from '../logbook/notes/links';
import { parseBody } from './post-fields';
import type { PostMediaResponse } from './post-model';
import { PostPhoto } from './PostPhoto';

export interface PostBodyProps {
  body: string;
  media: readonly PostMediaResponse[];
  onReloadPhoto?: () => void;
  // The article's header draws the title, so the body's first heading (the
  // title) is left out.
  skipTitle?: boolean;
  // The list card draws the text only; its photos are the thumbnail.
  hidePhotos?: boolean;
}

interface ImageAttrs {
  mediaId?: string | null;
  alt?: string | null;
  title?: string | null;
  width?: number | null;
  height?: number | null;
  textAlign?: string | null;
}

interface FileAttrs {
  mediaId?: string | null;
  name?: string | null;
}

// A stored size is only a hint: it is held to a sane range, and the page's
// width still caps it.
const MIN_PHOTO_PX = 40;
const MAX_PHOTO_PX = 2400;

function photoPx(value: number | null | undefined): number | undefined {
  return typeof value === 'number' && Number.isFinite(value)
    ? Math.min(MAX_PHOTO_PX, Math.max(MIN_PHOTO_PX, Math.round(value)))
    : undefined;
}

function photoAlign(
  value: string | null | undefined,
): 'left' | 'center' | 'right' | undefined {
  return value === 'left' || value === 'center' || value === 'right'
    ? value
    : undefined;
}

// Only these schemes are drawn as links; anything else (javascript:, data:) is
// plain text.
const SAFE_LINK = /^(?:https?:|mailto:)/i;

// A colour is a plain value: a hex colour, rgb(), hsl() or a site variable.
// Nothing that could load an address.
const SAFE_COLOR =
  /^(?:#[0-9a-f]{3,8}|(?:rgb|hsl)a?\([0-9.,%\s/]+\)|var\(--[a-z0-9-]+\))$/i;

function headingText(node: JSONContent | undefined): string {
  return (node?.content ?? [])
    .map((child) => child.text ?? '')
    .join('')
    .trim();
}

// The body without its first heading when that is the title (or an empty
// heading nobody can read).
function withoutTitle(content: JSONContent, skipTitle: boolean): JSONContent {
  const first = content.content?.[0];
  if (first?.type !== 'heading') {
    return content;
  }
  const level = (first.attrs as { level?: number } | undefined)?.level;
  if (headingText(first) === '' || (skipTitle && level === 1)) {
    return { ...content, content: content.content?.slice(1) ?? [] };
  }
  return content;
}

export function PostBody({
  body,
  media,
  onReloadPhoto,
  skipTitle = false,
  hidePhotos = false,
}: PostBodyProps) {
  const parsed = parseBody(body);
  if (parsed === null) {
    return <div className="post-prose" />;
  }
  const content = withoutTitle(parsed, skipTitle);
  let element: ReactNode;
  try {
    element = renderToReactElement({
      extensions: POST_EXTENSIONS,
      content,
      options: {
        nodeMapping: {
          image: ({ node }) => {
            if (hidePhotos) {
              return null;
            }
            const attrs = node.attrs as ImageAttrs;
            const photo = media.find(
              (item) =>
                item.mediaId === attrs.mediaId && item.status === 'Ready',
            );
            return (
              <PostPhoto
                media={photo}
                alt={attrs.alt ?? ''}
                caption={attrs.title ?? ''}
                width={photoPx(attrs.width)}
                height={photoPx(attrs.height)}
                align={photoAlign(attrs.textAlign)}
                {...(onReloadPhoto === undefined
                  ? {}
                  : { onReload: onReloadPhoto })}
              />
            );
          },
          file: ({ node }) => {
            if (hidePhotos) {
              return null;
            }
            const attrs = node.attrs as FileAttrs;
            const item = media.find(
              (entry) =>
                entry.mediaId === attrs.mediaId && entry.status === 'Ready',
            );
            const name: string = cleanFileName(attrs.name) || 'PDF';
            // No link (a Pending file, or none for this reader): a button that
            // does nothing is not drawn as a link.
            return item === undefined || item.url === null ? (
              <div className="post-file" aria-disabled="true">
                {name}
              </div>
            ) : (
              <a
                className="post-file"
                href={item.url}
                target="_blank"
                rel="noopener noreferrer"
              >
                {name}
                <span className="sr-only"> (PDF, opens in a new tab)</span>
              </a>
            );
          },
          youtube: ({ node }) => {
            const id = youTubeId(
              (node.attrs as { src?: string | null }).src ?? '',
            );
            return id === null ? null : (
              <div className="post-video aspect-video w-full overflow-hidden rounded-lg">
                <iframe
                  className="size-full"
                  src={`https://www.youtube-nocookie.com/embed/${id}`}
                  title="Video from YouTube"
                  sandbox="allow-scripts allow-same-origin allow-presentation"
                  allow="encrypted-media; picture-in-picture; fullscreen"
                  loading="lazy"
                  referrerPolicy="strict-origin-when-cross-origin"
                />
              </div>
            );
          },
          taskItem: ({ node, children }) => {
            const checked =
              (node.attrs as { checked?: boolean }).checked === true;
            return (
              <li
                data-type="taskItem"
                data-checked={checked ? 'true' : 'false'}
              >
                <input type="checkbox" checked={checked} disabled readOnly />
                <span className="sr-only">
                  {checked ? 'Done: ' : 'To do: '}
                </span>
                <div>{children}</div>
              </li>
            );
          },
        },
        markMapping: {
          link: ({ mark, children }) => {
            const href = (mark.attrs as { href?: string | null }).href ?? '';
            return SAFE_LINK.test(href) ? (
              <a href={href} target="_blank" rel="noopener noreferrer nofollow">
                {children}
                <span className="sr-only"> (opens in a new tab)</span>
              </a>
            ) : (
              <>{children}</>
            );
          },
          highlight: ({ mark, children }) => {
            const color = (mark.attrs as { color?: string | null }).color ?? '';
            return SAFE_COLOR.test(color) ? (
              <mark style={{ backgroundColor: color, color: '#10151c' }}>
                {children}
              </mark>
            ) : (
              <mark>{children}</mark>
            );
          },
        },
      },
    });
  } catch {
    return <p className="post-prose">This post could not be shown.</p>;
  }
  return <div className="post-prose">{element}</div>;
}
