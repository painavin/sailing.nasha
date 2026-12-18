/*
 * Module Name
 *
 *      EditorApp.tsx
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 1
 *      docs/architecture/site/journal-design.md section 5.1
 *
 * Abstract
 *
 *      The island of /journal/edit/: the list of posts, a new post (?new=kind)
 *      or one post opened by its id (?post=). A Draft is opened through the
 *      postId read, whatever its state.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useMemo, useState, useSyncExternalStore } from 'react';
import { createRequestScope } from '../../../api/resilient-fetch';
import { ulid } from '../../../lib/ulid';
import type { PostResponse } from '../post-model';
import { createJournalApi } from '../journal-api';
import '../journal.css';
import { useMounted } from '../PostPage';
import EditorList from './EditorList';
import { kindFromSearch } from './editor-model';
import { PostEditor } from './PostEditor';

type Target =
  | { name: 'list' }
  | { name: 'new'; kind: string; postId: string }
  | { name: 'open'; postId: string };

export function targetFromSearch(
  search: string,
  makeId: () => string = ulid,
): Target {
  const params = new URLSearchParams(search);
  const postId = params.get('post');
  if (postId !== null && postId.trim() !== '') {
    return { name: 'open', postId };
  }
  const kind = kindFromSearch(params.get('new'));
  return kind === null
    ? { name: 'list' }
    : { name: 'new', kind, postId: makeId() };
}

export default function EditorApp() {
  const scope = useMemo(() => createRequestScope(), []);
  const api = useMemo(() => createJournalApi(scope), [scope]);
  const mounted = useMounted();
  const search = useSyncExternalStore(
    () => () => undefined,
    () => window.location.search,
    () => '',
  );
  // One id for a new post, made once for this page.
  const [newId] = useState(() => ulid());
  // The address is read once: the first save of a new post rewrites it to
  // ?post=, which must not reopen the page.
  const [first, setFirst] = useState<Target | null>(null);
  const read = mounted ? targetFromSearch(search, () => newId) : null;
  if (first === null && read !== null) {
    setFirst(read);
  }
  const target = first ?? read;
  const [post, setPost] = useState<PostResponse | 'missing' | 'failed' | null>(
    null,
  );

  const openId = target?.name === 'open' ? target.postId : null;
  useEffect(() => {
    if (openId === null) {
      return;
    }
    void api.list({ postId: openId }).then((result) => {
      if (!result.ok) {
        if (result.aborted !== true) {
          setPost(result.kind === 'notFound' ? 'missing' : 'failed');
        }
        return;
      }
      setPost(result.data.posts[0] ?? 'missing');
    });
    return () => {
      scope.abortAll();
    };
  }, [api, scope, openId]);

  if (target === null) {
    return (
      <h1 className="display text-3xl text-ink-muted" role="status">
        Loading…
      </h1>
    );
  }
  if (target.name === 'list') {
    return <EditorList />;
  }
  if (target.name === 'new') {
    return (
      <PostEditor
        api={api}
        start={{ mode: 'new', postId: target.postId, kind: target.kind }}
      />
    );
  }
  if (post === null) {
    return (
      <h1 className="display text-3xl text-ink-muted" role="status">
        Loading the post…
      </h1>
    );
  }
  if (post === 'missing' || post === 'failed') {
    return (
      <div role="alert">
        <h1 className="display text-3xl">
          {post === 'missing'
            ? 'We can’t find that post'
            : 'The post could not be loaded'}
        </h1>
        <p className="mt-3">
          <a
            className="font-semibold text-accent underline underline-offset-4"
            href="/journal/edit/"
          >
            Back to all posts
          </a>
        </p>
      </div>
    );
  }
  return <PostEditor api={api} start={{ mode: 'open', post }} />;
}
