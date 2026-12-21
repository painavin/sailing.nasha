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
 *      One post in the Journal index. A blog post or recipe is a card with a
 *      small thumbnail on the left (the cover, else the first photo of the
 *      text), kind, title and summary; a journal note with no title is drawn as
 *      its text. Cards never draw the full-size photos. One link covers the
 *      card.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { PostMediaResponse, PostResponse } from './post-model';
import { bodyExcerpt, bodyText } from '../../lib/post-text';
import { PostBody } from './PostBody';
import { AudienceBadge, KindChip } from './PostMeta';
import { firstPhotoId } from './post-fields';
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
  // Where the card opens; the Journal's post page unless a page says otherwise
  // (the Locker opens a guide on its sheet page).
  href?: string;
}

export function PostCard({ post, onReloadPhoto, href }: PostCardProps) {
  return isUntitled(post) && post.kind === 'journal' ? (
    <JournalNote
      post={post}
      {...(onReloadPhoto === undefined ? {} : { onReloadPhoto })}
    />
  ) : (
    <TitledCard
      post={post}
      {...(onReloadPhoto === undefined ? {} : { onReloadPhoto })}
      {...(href === undefined ? {} : { href })}
    />
  );
}

// The cover, else the first photo of the text; a photo still being processed is
// not shown.
export function thumbnailOf(post: PostResponse): PostMediaResponse | undefined {
  const cover = post.media.find((item) => item.mediaId === post.coverMediaId);
  if (cover !== undefined && cover.url !== null) {
    return cover;
  }
  const firstId = firstPhotoId(post.body);
  return post.media.find(
    (item) =>
      item.mediaId === firstId && item.status === 'Ready' && item.url !== null,
  );
}

function Thumbnail({ post, onReloadPhoto }: PostCardProps) {
  const media = thumbnailOf(post);
  return media === undefined ? null : (
    <div className="post-thumb size-28 shrink-0 overflow-hidden rounded-xl bg-line sm:size-40">
      <PostPhoto
        bare
        media={media}
        alt=""
        className="size-full object-cover"
        {...(onReloadPhoto === undefined ? {} : { onReload: onReloadPhoto })}
      />
    </div>
  );
}

function TitledCard({ post, onReloadPhoto, href }: PostCardProps) {
  return (
    <article className="post-card flex gap-4 rounded-2xl border border-line bg-surface p-4">
      <Thumbnail
        post={post}
        {...(onReloadPhoto === undefined ? {} : { onReloadPhoto })}
      />
      <div className="flex min-w-0 grow flex-col gap-2">
        <p className="flex flex-wrap items-center gap-2 text-sm text-ink-muted">
          <KindChip kind={post.kind} />
          <AudienceBadge audience={post.audience} />
          <time dateTime={shownDate(post)}>{postDate(shownDate(post))}</time>
        </p>
        <h2 className="display text-2xl">
          <a className="post-card-link" href={href ?? postHref(post)}>
            {postHeading(post)}
          </a>
        </h2>
        {postSummary(post) === '' ? null : (
          <p className="text-ink-muted">{postSummary(post)}</p>
        )}
      </div>
    </article>
  );
}

function JournalNote({ post, onReloadPhoto }: PostCardProps) {
  const long = bodyText(post.body).length > JOURNAL_INLINE_MAX_CHARS;
  const dateId = `note-date-${post.postId}`;
  return (
    <article
      className="post-card flex gap-4 rounded-2xl border border-line bg-surface p-4"
      aria-labelledby={dateId}
    >
      <Thumbnail
        post={post}
        {...(onReloadPhoto === undefined ? {} : { onReloadPhoto })}
      />
      <div className="min-w-0 grow">
        <p className="flex flex-wrap items-center gap-2 text-sm text-ink-muted">
          <KindChip kind={post.kind} />
          <AudienceBadge audience={post.audience} />
          <a
            id={dateId}
            className="post-card-link font-semibold text-ink"
            href={postHref(post)}
          >
            <time dateTime={shownDate(post)}>{postDate(shownDate(post))}</time>
            <span className="sr-only">, journal entry</span>
          </a>
        </p>
        <div className="mt-3">
          {long ? (
            <>
              <p className="post-prose">
                {bodyExcerpt(post.body, JOURNAL_INLINE_MAX_CHARS)}
              </p>
              <p className="mt-2 font-semibold text-accent">Read more</p>
            </>
          ) : (
            <PostBody body={post.body} media={post.media} hidePhotos />
          )}
        </div>
      </div>
    </article>
  );
}
