/*
 * Module Name
 *
 *      LockerIndex.tsx
 *
 * Reference
 *
 *      docs/architecture/site/locker.md section 3
 *
 * Abstract
 *
 *      The island of /locker/: one card per guide the caller may read, A to
 *      Z by title, with loading, empty and error states. It asks the posts
 *      route for the kind guide and follows the cursor until every guide is
 *      in, so the order is the whole list's.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect } from 'react';
import { PostCard } from '../journal/PostCard';
import { PostListStatus } from '../journal/PostListStatus';
import { usePostList, type PostList } from '../journal/use-post-list';
import type { JournalApi } from '../journal/journal-api';
import { guideHref, sortGuides } from './locker-model';
import '../journal/journal.css';

// The route's largest page, so a few guides are one call.
const GUIDE_PAGE_SIZE = 20;

export interface LockerIndexProps {
  api?: JournalApi;
}

export default function LockerIndex({ api }: LockerIndexProps) {
  const list = usePostList(
    { kind: 'guide' },
    api === undefined
      ? { limit: GUIDE_PAGE_SIZE }
      : { limit: GUIDE_PAGE_SIZE, api },
  );
  const { hasMore, loadingMore, moreFailure, loadMore, phase } = list;
  // The rest of the guides load by themselves; a failure stops it and says so.
  useEffect(() => {
    if (phase === 'ready' && hasMore && !loadingMore && moreFailure === null) {
      loadMore('scroll');
    }
  }, [phase, hasMore, loadingMore, moreFailure, loadMore]);

  return (
    <div>
      <PostListStatus announcement={list.announcement} />
      <Guides list={list} />
    </div>
  );
}

export function Guides({ list }: { list: PostList }) {
  if (list.phase === 'loading') {
    return (
      <p className="mt-8 text-ink-muted" role="status">
        Loading the guides…
      </p>
    );
  }
  if (list.phase === 'failed') {
    return (
      <div
        className="mt-8 rounded-2xl border border-line bg-surface p-6"
        role="alert"
      >
        <p className="font-semibold">The guides could not be loaded.</p>
        <p className="mt-1 text-ink-muted">
          Check your connection, then try again.
        </p>
        <button
          type="button"
          className="mt-3 min-h-11 rounded-md border border-ink-muted/60 bg-surface px-3 py-1.5 text-sm font-semibold text-ink"
          onClick={list.reload}
        >
          Try again
        </button>
      </div>
    );
  }
  const guides = sortGuides(list.posts);
  if (guides.length === 0) {
    return (
      <div className="mt-8 rounded-2xl border border-line bg-surface p-8">
        <p className="display text-2xl">No guides yet</p>
        <p className="mt-2 text-ink-muted">
          Sheets and guides for the boat will appear here once they are
          published.
        </p>
      </div>
    );
  }
  return (
    <>
      <ol className="mt-8 grid gap-6 md:grid-cols-2" data-testid="guide-list">
        {guides.map((post) => (
          <li key={post.postId}>
            <PostCard
              post={post}
              href={guideHref(post)}
              onReloadPhoto={list.reload}
            />
          </li>
        ))}
      </ol>
      {list.moreFailure === null ? null : (
        <p className="mt-6 text-ink-muted" role="alert">
          Some guides could not be loaded.{' '}
          <button
            type="button"
            className="min-h-11 font-semibold text-accent underline underline-offset-4"
            onClick={() => {
              list.loadMore('button');
            }}
          >
            Try again
          </button>
        </p>
      )}
    </>
  );
}
