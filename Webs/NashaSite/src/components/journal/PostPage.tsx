/*
 * Module Name
 *
 *      PostPage.tsx
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 2.2
 *
 * Abstract
 *
 *      The island of the post view: reads ?id= from the address, asks the API
 *      for that one post and draws it. A post that is missing or above the
 *      reader's role is "not found" (the API answers 404 for both).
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
import { browserStorage, readRolesCache } from '../../lib/roles-cache';
import { hasRoleAtLeast } from '../../lib/site-tabs';
import type { PostResponse } from './post-model';
import { createJournalApi, type JournalApi } from './journal-api';
import { PostArticle } from './PostArticle';
import './journal.css';

type Phase =
  | { name: 'loading' }
  | { name: 'ready'; post: PostResponse }
  | { name: 'notFound' }
  | { name: 'failed' };

export function idFromSearch(search: string): string | null {
  const id = new URLSearchParams(search).get('id');
  return id === null || id.trim() === '' ? null : id;
}

export interface PostPageProps {
  api?: JournalApi;
}

function noopSubscribe(): () => void {
  return () => undefined;
}

// True once the page runs in the browser: the shell is built with no address to
// read.
export function useMounted(): boolean {
  return useSyncExternalStore(
    noopSubscribe,
    () => true,
    () => false,
  );
}

function rememberedEditRight(): boolean {
  const roles = readRolesCache(browserStorage(), Date.now()) ?? [];
  return hasRoleAtLeast(roles, 'editor');
}

function readSearch(): string {
  return window.location.search;
}

export default function PostPage({ api: given }: PostPageProps) {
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
      const post = result.data.posts[0];
      setAnswer({
        id,
        phase:
          post === undefined ? { name: 'notFound' } : { name: 'ready', post },
      });
    });
    return () => {
      scope.abortAll();
    };
  }, [api, scope, id, tries]);

  const load = useCallback(() => {
    setAnswer(null);
    setTries((count) => count + 1);
  }, []);

  // Cosmetic: the Edit link; the editor page and the API check the role
  // themselves.
  const canEdit = useSyncExternalStore(
    noopSubscribe,
    rememberedEditRight,
    () => false,
  );
  const phase: Phase = !mounted
    ? { name: 'loading' }
    : id === null
      ? { name: 'notFound' }
      : answer?.id === id
        ? answer.phase
        : { name: 'loading' };

  if (phase.name === 'loading') {
    return (
      <h1 className="display text-3xl text-ink-muted" role="status">
        Loading the post…
      </h1>
    );
  }
  if (phase.name === 'ready') {
    return (
      <PostArticle post={phase.post} canEdit={canEdit} onReloadPhoto={load} />
    );
  }
  return (
    <div
      className="rounded-2xl border border-line bg-surface p-8"
      role={phase.name === 'failed' ? 'alert' : 'status'}
    >
      <h1 className="display text-3xl">
        {phase.name === 'notFound'
          ? 'We can’t find that post'
          : 'The post could not be loaded'}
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
            className="rounded-md border border-ink-muted/60 bg-surface px-3 py-1.5 text-sm font-semibold text-ink"
            onClick={load}
          >
            Try again
          </button>
        ) : null}
        <a
          className="font-semibold text-accent underline underline-offset-4"
          href="/journal/"
        >
          Back to the journal
        </a>
      </p>
    </div>
  );
}
