/*
 * Module Name
 *
 *      SheetPage.tsx
 *
 * Reference
 *
 *      docs/architecture/site/locker.md section 3
 *
 * Abstract
 *
 *      The island of /locker/guide/: reads ?id=, asks the posts route for that
 *      post (the Journal post page's call) and draws it inside the sheet
 *      template with a Print button. A post that is not a guide, or that the
 *      caller may not read, is the same "not found" page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import {
  useCallback,
  useEffect,
  useMemo,
  useState,
  useSyncExternalStore,
} from 'react';
import { createRequestScope } from '../../api/resilient-fetch';
import { createJournalApi, type JournalApi } from '../journal/journal-api';
import type { PostResponse } from '../journal/post-model';
import { PostBody } from '../journal/PostBody';
import { postTitle } from '../journal/post-format';
import { idFromSearch, useMounted } from '../journal/PostPage';
import { guideFrom } from './locker-model';
import '../journal/journal.css';
import './sheet.css';

type Phase =
  | { name: 'loading' }
  | { name: 'ready'; post: PostResponse }
  | { name: 'notFound' }
  | { name: 'failed' };

export interface SheetPageProps {
  api?: JournalApi;
}

function noopSubscribe(): () => void {
  return () => undefined;
}

function readSearch(): string {
  return window.location.search;
}

export const SHEET_FOOTER = 'sailingnasha.com · Keep this sheet aboard';

export default function SheetPage({ api: given }: SheetPageProps) {
  const scope = useMemo(() => createRequestScope(), []);
  const api = useMemo(() => given ?? createJournalApi(scope), [given, scope]);
  const mounted = useMounted();
  const search = useSyncExternalStore(noopSubscribe, readSearch, () => '');
  const id = idFromSearch(search);
  const [answer, setAnswer] = useState<{ id: string; phase: Phase } | null>(
    null,
  );
  const [tries, setTries] = useState(0);

  useEffect(() => {
    if (id === null) {
      return;
    }
    void api.list({ postId: id }).then((result) => {
      if (!result.ok) {
        if (result.aborted !== true) {
          setAnswer({
            id,
            phase:
              result.kind === 'notFound'
                ? { name: 'notFound' }
                : { name: 'failed' },
          });
        }
        return;
      }
      const post: PostResponse | null = guideFrom(result.data);
      setAnswer({
        id,
        phase: post === null ? { name: 'notFound' } : { name: 'ready', post },
      });
    });
    return () => {
      scope.abortAll();
    };
  }, [api, scope, id, tries]);

  // A read link expires: the same call again brings new ones.
  const load = useCallback(() => {
    setAnswer(null);
    setTries((count) => count + 1);
  }, []);

  const phase: Phase = !mounted
    ? { name: 'loading' }
    : id === null
      ? { name: 'notFound' }
      : answer?.id === id
        ? answer.phase
        : { name: 'loading' };

  if (phase.name === 'ready') {
    return <Sheet post={phase.post} onReload={load} />;
  }
  if (phase.name === 'loading') {
    return (
      <h1 className="display text-3xl text-ink-muted" role="status">
        Loading the guide…
      </h1>
    );
  }
  return (
    <div
      className="rounded-2xl border border-line bg-surface p-8"
      role={phase.name === 'failed' ? 'alert' : 'status'}
    >
      <h1 className="display text-3xl">
        {phase.name === 'notFound'
          ? 'We can’t find that guide'
          : 'The guide could not be loaded'}
      </h1>
      <p className="mt-2 text-ink-muted">
        {phase.name === 'notFound'
          ? 'It may have been taken down, or you may need to sign in to read it.'
          : 'Check your connection, then try again.'}
      </p>
      <p className="mt-4 flex flex-wrap gap-3">
        {phase.name === 'failed' ? (
          <button
            type="button"
            className="min-h-11 rounded-md border border-ink-muted/60 bg-surface px-3 py-1.5 text-sm font-semibold text-ink"
            onClick={load}
          >
            Try again
          </button>
        ) : null}
        <a
          className="font-semibold text-accent underline underline-offset-4"
          href="/locker/"
        >
          Back to the Captain’s Locker
        </a>
      </p>
    </div>
  );
}

export function Sheet({
  post,
  onReload,
}: {
  post: PostResponse;
  onReload: () => void;
}) {
  const title: string = postTitle(post) || 'Guide';
  return (
    <div>
      <p className="sheet-actions flex flex-wrap items-center gap-4">
        <a
          className="font-semibold text-accent underline underline-offset-4"
          href="/locker/"
        >
          <span aria-hidden="true">← </span>Captain’s Locker
        </a>
        <button
          type="button"
          className="min-h-11 rounded-md border border-ink-muted/60 bg-surface px-4 py-1.5 text-sm font-semibold text-ink"
          onClick={() => {
            window.print();
          }}
        >
          Print this sheet
        </button>
      </p>
      <article className="locker-sheet print-light mt-6">
        <header className="sheet-banner">
          <h1 className="display">{title}</h1>
        </header>
        <div className="sheet-paper">
          <PostBody
            body={post.body}
            media={post.media}
            skipTitle
            onReloadPhoto={onReload}
          />
          <p className="sheet-footer">{SHEET_FOOTER}</p>
        </div>
      </article>
    </div>
  );
}
