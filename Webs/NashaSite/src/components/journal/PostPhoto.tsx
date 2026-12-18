/*
 * Module Name
 *
 *      PostPhoto.tsx
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 3
 *      docs/architecture/site/journal-design.md section 6
 *
 * Abstract
 *
 *      A photo of a post, loaded lazily from its short-lived read link, with
 *      the width and height of the media item. A photo that cannot be shown
 *      keeps its alt text in a box; an expired link offers Reload photo.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useState } from 'react';
import type { PostMediaResponse } from './post-model';

export interface PostPhotoProps {
  media: PostMediaResponse | undefined;
  alt: string;
  caption?: string;
  // The size and alignment saved in the text, already held to a safe range.
  width?: number | undefined;
  height?: number | undefined;
  align?: 'left' | 'center' | 'right' | undefined;
  // Asks for the one post again, for a fresh read link.
  onReload?: () => void;
  // The cover is drawn by the card or the page, not a figure of the text.
  bare?: boolean;
  className?: string;
}

export function PostPhoto({
  media,
  alt,
  caption = '',
  width,
  height,
  align,
  onReload,
  bare = false,
  className,
}: PostPhotoProps) {
  const [failed, setFailed] = useState(false);
  const url = media?.url ?? null;
  if (media === undefined || url === null || failed) {
    return (
      <span className="post-photo-missing block">
        <span className="block">
          {alt === '' ? 'Photo not available.' : `Photo not available: ${alt}`}
        </span>
        {failed && onReload !== undefined ? (
          <button
            type="button"
            className="mt-2 rounded-md border border-ink-muted/60 bg-surface px-3 py-1.5 text-sm font-semibold text-ink"
            onClick={() => {
              setFailed(false);
              onReload();
            }}
          >
            Reload photo
          </button>
        ) : null}
      </span>
    );
  }
  const image = (
    <img
      src={url}
      alt={alt}
      width={width ?? media.width ?? undefined}
      height={width === undefined ? (media.height ?? undefined) : height}
      loading="lazy"
      decoding="async"
      className={className}
      onError={() => {
        setFailed(true);
      }}
    />
  );
  if (bare) {
    return image;
  }
  return (
    <figure data-align={align}>
      {image}
      {caption === '' ? null : <figcaption>{caption}</figcaption>}
    </figure>
  );
}
