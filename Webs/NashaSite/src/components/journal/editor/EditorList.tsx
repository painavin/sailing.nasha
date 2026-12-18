/*
 * Module Name
 *
 *      EditorList.tsx
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 4.1
 *
 * Abstract
 *
 *      The editor's list of posts with their state (read with state=All, newest
 *      first), a filter by state, and the buttons that start a new post of each
 *      kind.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useState } from 'react';
import { button } from '../../admin/settings/ui';
import type { PostState } from '../post-model';
import { PostListStatus } from '../PostListStatus';
import { AudienceWord, KindChip, StateChip } from '../PostMeta';
import { editHref, postDateTime, idHref } from '../post-format';
import { usePostList } from '../use-post-list';
import { KINDS, listTitle } from './editor-model';

const STATES: readonly ('All' | PostState)[] = [
  'All',
  'Draft',
  'Published',
  'Unpublished',
];

export default function EditorList() {
  const list = usePostList({ state: 'All' }, { limit: 20 });
  const [show, setShow] = useState<'All' | PostState>('All');
  const shown = list.posts.filter(
    (post) => show === 'All' || post.state === show,
  );

  return (
    <div>
      <h1 className="display text-3xl">Write a post</h1>
      <p className="mt-4 flex flex-wrap gap-2" aria-label="Start a new post">
        {KINDS.map((kind) => (
          <a
            key={kind.id}
            className={`${button} min-h-11`}
            href={`/journal/edit/?new=${kind.id}`}
          >
            New {kind.label.toLowerCase()}
          </a>
        ))}
      </p>
      <div role="group" aria-label="Show" className="mt-6 flex flex-wrap gap-2">
        {STATES.map((name) => (
          <button
            key={name}
            type="button"
            className={`${button} min-h-11`}
            aria-pressed={show === name}
            onClick={() => {
              setShow(name);
            }}
          >
            {name}
          </button>
        ))}
      </div>
      <PostListStatus announcement={list.announcement} />
      {list.phase === 'loading' ? (
        <p className="mt-6 text-ink-muted" role="status">
          Loading your posts…
        </p>
      ) : list.phase === 'failed' ? (
        <div className="mt-6" role="alert">
          <p className="font-semibold">The posts could not be loaded.</p>
          <button
            type="button"
            className={`${button} mt-2`}
            onClick={list.reload}
          >
            Try again
          </button>
        </div>
      ) : shown.length === 0 ? (
        <p className="mt-6 text-ink-muted">No posts here yet.</p>
      ) : (
        <ul className="mt-6 divide-y divide-line rounded-2xl border border-line bg-surface">
          {shown.map((post) => (
            <li
              key={post.postId}
              className="flex flex-wrap items-center gap-x-4 gap-y-2 p-4"
            >
              <span className="min-w-0 grow">
                <span className="block font-semibold">{listTitle(post)}</span>
                <span className="mt-1 flex flex-wrap items-center gap-2">
                  <KindChip kind={post.kind} />
                  <StateChip state={post.state} />
                  <AudienceWord audience={post.audience} />
                  <span className="text-sm text-ink-muted">
                    Updated{' '}
                    <time dateTime={post.updatedAt}>
                      {postDateTime(post.updatedAt)}
                    </time>
                  </span>
                </span>
              </span>
              <span className="flex gap-3">
                <a
                  className="font-semibold text-accent underline underline-offset-4"
                  href={editHref(post.postId)}
                >
                  Edit<span className="sr-only"> {listTitle(post)}</span>
                </a>
                {post.state === 'Published' ? (
                  <a
                    className="font-semibold text-accent underline underline-offset-4"
                    href={idHref(post.postId)}
                  >
                    View<span className="sr-only"> {listTitle(post)}</span>
                  </a>
                ) : null}
              </span>
            </li>
          ))}
        </ul>
      )}
      {list.hasMore ? (
        <p className="mt-6">
          <button
            type="button"
            className={`${button} min-h-11`}
            disabled={list.loadingMore}
            onClick={() => {
              list.loadMore('button');
            }}
          >
            {list.loadingMore ? 'Loading…' : 'Load more posts'}
          </button>
        </p>
      ) : null}
      {list.moreFailure === null ? null : (
        <p className="mt-2 font-semibold" role="alert">
          More posts could not be loaded.
        </p>
      )}
    </div>
  );
}
