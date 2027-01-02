/*
 * Module Name
 *
 *      read-link.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      Short-lived read links for a note's files: asked for when a thumbnail or
 *      a PDF row is about to be seen, remembered until shortly before they run
 *      out, and never kept in storage. The files are private; a link is the
 *      only way in.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useRef, useState } from 'react';
import type { LogbookApi } from '../data/logbook-api';

export interface ReadTarget {
  projectId: string;
  noteId: string;
  attachmentId: string;
}

interface Cached {
  url: string;
  expiresAt: number;
}

// A link with less than this left is asked for again.
export const REFRESH_BEFORE_MS = 60_000;

const cache = new Map<string, Cached>();
const asking = new Map<string, Promise<string | null>>();

const keyOf = (target: ReadTarget) => `${target.noteId}/${target.attachmentId}`;

export function cachedLink(
  target: ReadTarget,
  now = Date.now(),
): string | null {
  const found = cache.get(keyOf(target));
  return found !== undefined && found.expiresAt - now > REFRESH_BEFORE_MS
    ? found.url
    : null;
}

export function forgetLinks(): void {
  cache.clear();
  asking.clear();
}

// The address to read the file from, or null when the API wouldn't give one
// (404 for a file still processing).
export function loadLink(
  api: Pick<LogbookApi, 'readLink'>,
  target: ReadTarget,
): Promise<string | null> {
  const known = cachedLink(target);
  if (known !== null) {
    return Promise.resolve(known);
  }
  const key = keyOf(target);
  const running = asking.get(key);
  if (running !== undefined) {
    return running;
  }
  const request = api
    .readLink(target.projectId, target.noteId, target.attachmentId)
    .then((result) => {
      if (!result.ok) {
        return null;
      }
      cache.set(key, {
        url: result.data.url,
        // A link's own address has no expiry.
        expiresAt:
          result.data.expiresAt === null
            ? Number.POSITIVE_INFINITY
            : Date.parse(result.data.expiresAt),
      });
      return result.data.url;
    })
    .finally(() => {
      asking.delete(key);
    });
  asking.set(key, request);
  return request;
}

// The file's read link once `wanted` is true (the row has scrolled into view),
// renewed before it runs out.
export function useReadLink(
  api: Pick<LogbookApi, 'readLink'>,
  target: ReadTarget,
  wanted: boolean,
): { url: string | null; failed: boolean } {
  const [state, setState] = useState<{ url: string | null; failed: boolean }>(
    () => ({
      url: cachedLink(target),
      failed: false,
    }),
  );
  const { projectId, noteId, attachmentId } = target;
  // The page may hand a new api object every render; the link doesn't depend on
  // which.
  const apiRef = useRef(api);
  useEffect(() => {
    apiRef.current = api;
  });
  useEffect(() => {
    if (!wanted) {
      return;
    }
    let live = true;
    let timer: ReturnType<typeof setTimeout> | undefined;
    const ask = () => {
      void loadLink(apiRef.current, { projectId, noteId, attachmentId }).then(
        (url) => {
          if (!live) {
            return;
          }
          setState((now) =>
            now.url === url && now.failed === (url === null)
              ? now
              : { url, failed: url === null },
          );
          const left = cache.get(`${noteId}/${attachmentId}`)?.expiresAt;
          if (url !== null && left !== undefined) {
            timer = setTimeout(
              ask,
              Math.max(5_000, left - Date.now() - REFRESH_BEFORE_MS),
            );
          }
        },
      );
    };
    ask();
    return () => {
      live = false;
      clearTimeout(timer);
    };
  }, [projectId, noteId, attachmentId, wanted]);
  return state;
}

// True once the element has been near the screen; thumbnails and PDF rows ask
// for their link only then.
export function useSeen(rootMargin = '300px') {
  const [seen, setSeen] = useState(false);
  const [element, setElement] = useState<Element | null>(null);
  // Without an observer (an old browser) everything counts as seen, so nothing
  // is left blank.
  const supported = typeof IntersectionObserver !== 'undefined';
  useEffect(() => {
    if (seen || element === null) {
      return;
    }
    if (!supported) {
      return;
    }
    const observer = new IntersectionObserver(
      (entries) => {
        if (entries.some((entry) => entry.isIntersecting)) {
          setSeen(true);
          observer.disconnect();
        }
      },
      { rootMargin },
    );
    observer.observe(element);
    return () => {
      observer.disconnect();
    };
  }, [element, seen, supported, rootMargin]);
  return { seen: seen || !supported, ref: setElement };
}
