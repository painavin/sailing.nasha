/*
 * Module Name
 *
 *      JournalIndex.tsx
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 3
 *      docs/architecture/site/journal-design.md section 8
 *
 * Abstract
 *
 *      The island of the Journal index: a kind filter, the posts newest first,
 *      and more posts as the reader nears the end of the list (an observer,
 *      with a visible Load more button as the keyboard path). One call draws a
 *      page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useRef, useState, type ReactNode } from 'react';
import {
  emptyText,
  filterLabel,
  kindOf,
  KIND_FILTERS,
  type KindFilterId,
} from './journal-list-model';
import { PostCard } from './PostCard';
import { PostListStatus } from './PostListStatus';
import { usePostList, type PostList } from './use-post-list';
import './journal.css';

// The children are the role-gated Write a post link, built by the page.
export default function JournalIndex({ children }: { children?: ReactNode }) {
  const [filter, setFilter] = useState<KindFilterId>('all');
  const kind = kindOf(filter);
  const list = usePostList(kind === undefined ? {} : { kind });

  return (
    <div>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div role="group" aria-label="Show" className="flex flex-wrap gap-2">
          {KIND_FILTERS.map((entry) => (
            <button
              key={entry.id}
              type="button"
              aria-pressed={filter === entry.id}
              className="min-h-11 rounded-full border border-ink-muted/60 bg-surface px-4 py-1.5 text-sm font-semibold text-ink aria-pressed:border-transparent aria-pressed:bg-nasha-navy aria-pressed:text-white dark:aria-pressed:bg-nasha-mist dark:aria-pressed:text-nasha-night"
              onClick={() => {
                setFilter(entry.id);
              }}
            >
              {entry.label}
            </button>
          ))}
        </div>
        {children}
      </div>
      <PostListStatus announcement={list.announcement} />
      <Posts list={list} filter={filter} />
    </div>
  );
}

function Posts({ list, filter }: { list: PostList; filter: KindFilterId }) {
  if (list.phase === 'loading') {
    return (
      <p className="mt-8 text-ink-muted" role="status">
        Loading posts…
      </p>
    );
  }
  if (list.phase === 'failed') {
    return (
      <div
        className="mt-8 rounded-2xl border border-line bg-surface p-6"
        role="alert"
      >
        <p className="font-semibold">The posts could not be loaded.</p>
        <p className="mt-1 text-ink-muted">
          Check your connection, then try again.
        </p>
        <button
          type="button"
          className="mt-3 rounded-md border border-ink-muted/60 bg-surface px-3 py-1.5 text-sm font-semibold text-ink"
          onClick={list.reload}
        >
          Try again
        </button>
      </div>
    );
  }
  if (list.posts.length === 0) {
    return (
      <div className="mt-8 rounded-2xl border border-line bg-surface p-8">
        <p className="display text-2xl">
          {filter === 'all'
            ? 'The first entries are on their way'
            : emptyText(filter)}
        </p>
        <p className="mt-2 text-ink-muted">
          {filter === 'all'
            ? 'Posts from passages, life aboard and boat projects will appear here.'
            : `Try All to see every kind of post, or come back after we publish a ${filterLabel(filter)} post.`}
        </p>
      </div>
    );
  }
  return (
    <>
      <ol className="mt-8 flex flex-col gap-6">
        {list.posts.map((post) => (
          <li key={post.postId}>
            <PostCard post={post} onReloadPhoto={list.reload} />
          </li>
        ))}
      </ol>
      <MoreControl list={list} />
    </>
  );
}

// A visible button for keyboards and screen readers, plus an unseen marker that
// loads the next page when it nears the screen.
function MoreControl({ list }: { list: PostList }) {
  const marker = useRef<HTMLDivElement>(null);
  const { hasMore, loadingMore, moreFailure, loadMore, posts } = list;
  const failed = moreFailure !== null;
  useEffect(() => {
    const node = marker.current;
    if (
      !hasMore ||
      loadingMore ||
      failed ||
      node === null ||
      typeof IntersectionObserver === 'undefined'
    ) {
      return;
    }
    const observer = new IntersectionObserver(
      (entries) => {
        if (entries.some((entry) => entry.isIntersecting)) {
          loadMore('scroll');
        }
      },
      { rootMargin: '0px 0px 240px 0px' },
    );
    observer.observe(node);
    return () => {
      observer.disconnect();
    };
  }, [hasMore, loadingMore, failed, loadMore, posts.length]);

  if (!hasMore && !failed) {
    return null;
  }
  return (
    <div className="mt-8 flex flex-col items-center gap-3">
      <div ref={marker} aria-hidden="true" />
      {failed ? (
        <p className="font-semibold" role="alert">
          More posts could not be loaded.
        </p>
      ) : null}
      <button
        type="button"
        className="min-h-11 rounded-md border border-ink-muted/60 bg-surface px-5 py-2 font-semibold text-ink disabled:opacity-60"
        disabled={loadingMore}
        onClick={() => {
          loadMore('button');
        }}
      >
        {loadingMore ? 'Loading…' : failed ? 'Try again' : 'Load more posts'}
      </button>
    </div>
  );
}
