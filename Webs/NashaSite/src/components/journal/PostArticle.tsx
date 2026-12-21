/*
 * Module Name
 *
 *      PostArticle.tsx
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 2.2
 *
 * Abstract
 *
 *      One post as a page: back link, kind and audience, the h1, the lead,
 *      author and date, the cover and the text, and a Print button; the
 *      printed page is the post alone (journal.css).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { PostResponse } from './post-model';
import { PostBody } from './PostBody';
import { photoIds } from './post-fields';
import { AudienceBadge, KindChip } from './PostMeta';
import { PostPhoto } from './PostPhoto';
import {
  editHref,
  isUntitled,
  postDate,
  postHeading,
  postTitle,
  shownDate,
} from './post-format';

export interface PostArticleProps {
  post: PostResponse;
  canEdit: boolean;
  onReloadPhoto?: () => void;
}

export function PostArticle({
  post,
  canEdit,
  onReloadPhoto,
}: PostArticleProps) {
  // A cover that is also in the text is not drawn twice.
  const cover = photoIds(post.body).includes(post.coverMediaId ?? '')
    ? undefined
    : post.media.find((item) => item.mediaId === post.coverMediaId);
  const reload = onReloadPhoto === undefined ? {} : { onReload: onReloadPhoto };
  return (
    <article className="journal-post print-light">
      <p className="post-actions">
        <a
          className="font-semibold text-accent underline underline-offset-4"
          href="/journal/"
        >
          <span aria-hidden="true">← </span>Journal
        </a>
      </p>
      <header className="mt-6">
        <p className="flex flex-wrap items-center gap-2">
          <KindChip kind={post.kind} />
          <AudienceBadge audience={post.audience} />
        </p>
        <h1 className="mt-3 display text-4xl sm:text-5xl">
          {postHeading(post)}
        </h1>
        <p className="mt-4 text-sm text-ink-muted">
          {post.authorName === null || post.authorName === undefined ? null : (
            <>{post.authorName} · </>
          )}
          <time dateTime={shownDate(post)}>{postDate(shownDate(post))}</time>
        </p>
      </header>
      {cover === undefined ? null : (
        <div className="post-prose mt-8">
          <PostPhoto
            media={cover}
            alt={isUntitled(post) ? 'Cover photo' : postTitle(post)}
            {...reload}
          />
        </div>
      )}
      <div className="mt-8">
        <PostBody body={post.body} media={post.media} skipTitle {...reload} />
      </div>
      <footer className="post-actions mt-12 flex flex-wrap items-center gap-4 border-t border-line pt-6">
        <a
          className="font-semibold text-accent underline underline-offset-4"
          href="/journal/"
        >
          <span aria-hidden="true">← </span>Back to the journal
        </a>
        <button
          type="button"
          className="min-h-11 rounded-md border border-ink-muted/60 bg-surface px-3 py-1.5 text-sm font-semibold text-ink"
          onClick={() => {
            window.print();
          }}
        >
          Print this post
        </button>
        {canEdit ? (
          <a
            className="rounded-md border border-ink-muted/60 bg-surface px-3 py-1.5 text-sm font-semibold text-ink"
            href={editHref(post.postId)}
          >
            Edit this post
          </a>
        ) : null}
      </footer>
    </article>
  );
}
