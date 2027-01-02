/*
 * Module Name
 *
 *      MoreControl.tsx
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md
 *
 * Abstract
 *
 *      The end of a list that loads in parts: "n of total shown", a Load more
 *      button, and an unseen marker that loads the next part when scrolled
 *      into view. Shared by the logbook's panes and the inventory table.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useRef, type RefObject } from 'react';
import { FailureNote } from './Dialogs';
import type { FailureView } from '../data/forms';

// What "Load more" is doing: loading now, or why the last try failed.
export interface MoreStatus {
  loading: boolean;
  failure: FailureView | null;
}

interface MoreProps {
  // How many rows are loaded now, so the marker is watched again after each
  // part; `text` is the "n of total shown" line.
  loaded: number;
  text: string;
  label: string;
  noun: string;
  status: MoreStatus;
  // Load as the end of the list scrolls into view. Off while Tasks for narrows
  // the list, so a short filtered list doesn't keep loading page after page.
  auto: boolean;
  // The list's own scrolling box, when the list scrolls inside one; the
  // marker is then watched within the box instead of the page.
  root?: RefObject<Element | null>;
  onMore: (via: 'button' | 'scroll') => void;
}

// Neither trigger moves focus unless the person pressed the button.
export function MoreControl({
  loaded,
  text,
  label,
  noun,
  status,
  auto,
  root,
  onMore,
}: MoreProps) {
  const marker = useRef<HTMLDivElement>(null);
  const failed = status.failure !== null;
  useEffect(() => {
    const node = marker.current;
    if (
      !auto ||
      node === null ||
      status.loading ||
      failed ||
      typeof IntersectionObserver === 'undefined'
    ) {
      return;
    }
    const observer = new IntersectionObserver(
      (entries) => {
        if (entries.some((entry) => entry.isIntersecting)) {
          onMore('scroll');
        }
      },
      { root: root?.current ?? null, rootMargin: '0px 0px 240px 0px' },
    );
    observer.observe(node);
    return () => {
      observer.disconnect();
    };
  }, [auto, loaded, status.loading, failed, root, onMore]);

  return (
    <div className="lb-more">
      <p className="lb-muted">{text}</p>
      <button
        type="button"
        className="lb-btn lb-small"
        disabled={status.loading}
        aria-disabled={status.loading}
        onClick={() => {
          onMore('button');
        }}
      >
        {status.loading ? 'Loading…' : 'Load more'}
        <span className="sr-only">
          {' '}
          {noun} in {label}
        </span>
      </button>
      {status.failure !== null && (
        <FailureNote
          failure={status.failure}
          onReload={() => {
            onMore('button');
          }}
        />
      )}
      <div ref={marker} className="lb-sentinel" aria-hidden="true" />
    </div>
  );
}
