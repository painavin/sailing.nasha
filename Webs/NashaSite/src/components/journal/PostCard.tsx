/*
 * Module Name
 *
 *      PostCard.tsx
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 4
 *
 * Abstract
 *
 *      One post in the Journal index. A blog post or recipe is a card with its cover, kind, title and summary; a
 *      journal note with no title is drawn as the note itself, with its photos. One link covers the card.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { PostResponse } from './post-model';
import { bodyExcerpt, bodyText } from '../../lib/post-text';
import { PostBody } from './PostBody';
import { AudienceBadge, KindChip } from './PostMeta';
import { PostPhoto } from './PostPhoto';
import {
  isUntitled,
  postSummary,
  JOURNAL_INLINE_MAX_CHARS,
  postDate,
  postHref,
  postHeading,
  shownDate,
} from './post-format';

export interface PostCardProps {
  post: PostResponse;
  // Asks for a fresh read link for the photos (an expired one).
  onReloadPhoto?: () => void;
}

export function PostCard({ post, onReloadPhoto }: PostCardProps) {
  return isUntitled(post) && post.kind === 'journal' ? (
    <JournalNote post={post} {...(onReloadPhoto === undefined ? {} : { onReloadPhoto })} />
  ) : (
    <TitledCard post={post} />
  );
}

function TitledCard({ post }: { post: PostResponse }) {
  const cover = post.media.find((item) => item.mediaId === post.coverMediaId);
  return (
    <article className="post-card flex flex-col overflow-hidden rounded-2xl border border-line bg-surface sm:flex-row">
      {cover === undefined || cover.url === null ? null : (
        <div className="sm:w-2/5 sm:shrink-0">
          <PostPhoto
            bare
            media={cover}
            alt=""
            className="aspect-video size-full object-cover sm:aspect-auto"
          />
        </div>
      )}
      <div className="flex grow flex-col gap-2 p-5">
        <p className="flex flex-wrap items-center gap-2 text-sm text-ink-muted">
          <KindChip kind={post.kind} />
          <AudienceBadge audience={post.audience} />
          <time dateTime={shownDate(post)}>{postDate(shownDate(post))}</time>
        </p>
        <h2 className="display text-2xl">
          <a className="post-card-link" href={postHref(post)}>
            {postHeading(post)}
          </a>
        </h2>
        {postSummary(post) === '' ? null : <p className="text-ink-muted">{postSummary(post)}</p>}
      </div>
    </article>
  );
}

function JournalNote({ post, onReloadPhoto }: PostCardProps) {
  const long = bodyText(post.body).length > JOURNAL_INLINE_MAX_CHARS;
  const dateId = `note-date-${post.postId}`;
  return (
    <article
      className="post-card rounded-2xl border border-line bg-surface p-5"
      aria-labelledby={dateId}
    >
      <p className="flex flex-wrap items-center gap-2 text-sm text-ink-muted">
        <KindChip kind={post.kind} />
        <AudienceBadge audience={post.audience} />
        <a id={dateId} className="post-card-link font-semibold text-ink" href={postHref(post)}>
          <time dateTime={shownDate(post)}>{postDate(shownDate(post))}</time>
          <span className="sr-only">, journal entry</span>
        </a>
      </p>
      <div className="mt-3">
        {long ? (
          <>
            <p className="post-prose">{bodyExcerpt(post.body, JOURNAL_INLINE_MAX_CHARS)}</p>
            <p className="mt-2 font-semibold text-accent">Read more</p>
          </>
        ) : (
          <PostBody
            body={post.body}
            media={post.media}
            {...(onReloadPhoto === undefined ? {} : { onReloadPhoto })}
          />
        )}
      </div>
    </article>
  );
}
