/*
 * Module Name
 *
 *      use-post-list.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 3
 *
 * Abstract
 *
 *      One hook for a list of posts read page by page with the cursor: the
 *      Journal index and the editor's list. Only the latest answer is applied,
 *      and a load never repeats while one is on its way.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { ApiFailure } from '../logbook/data/logbook-api';
import { createRequestScope } from '../../api/resilient-fetch';
import type { PostResponse } from './post-model';
import {
  createJournalApi,
  PAGE_SIZE,
  type JournalApi,
  type ListQuery,
} from './journal-api';
import { loadedText, mergePosts } from './journal-list-model';

export type ListPhase = 'loading' | 'ready' | 'failed';

export interface PostList {
  posts: PostResponse[];
  phase: ListPhase;
  failure: ApiFailure | null;
  hasMore: boolean;
  loadingMore: boolean;
  moreFailure: ApiFailure | null;
  // The polite line: what the last load added.
  announcement: string;
  loadMore: (via: 'button' | 'scroll') => void;
  reload: () => void;
}

export interface UsePostListOptions {
  api?: JournalApi;
  limit?: number;
}

// What the list holds for one query. `key` names the query and reload it was
// read for; a state for another key is stale and shown as loading, so a change
// of filter never needs a reset inside an effect.
interface ListState {
  key: string;
  posts: PostResponse[];
  phase: ListPhase;
  failure: ApiFailure | null;
  cursor: string | null;
  loadingMore: boolean;
  moreFailure: ApiFailure | null;
  announcement: string;
}

function loadingState(key: string): ListState {
  return {
    key,
    posts: [],
    phase: 'loading',
    failure: null,
    cursor: null,
    loadingMore: false,
    moreFailure: null,
    announcement: '',
  };
}

export function usePostList(
  base: Omit<ListQuery, 'cursor' | 'limit'>,
  options: UsePostListOptions = {},
): PostList {
  const { limit = PAGE_SIZE } = options;
  const scope = useMemo(() => createRequestScope(), []);
  const api = useMemo(
    () => options.api ?? createJournalApi(scope),
    [options.api, scope],
  );
  const [reloads, setReloads] = useState(0);
  const baseKey = JSON.stringify(base);
  const key = `${baseKey}#${String(reloads)}`;
  const [state, setState] = useState<ListState>(() => loadingState(key));
  // The key whose answer is wanted; an answer for any other key is dropped.
  const wanted = useRef(key);
  const busy = useRef(false);
  const current = state.key === key ? state : loadingState(key);

  useEffect(() => {
    wanted.current = key;
    busy.current = false;
    void api
      .list({ ...(JSON.parse(baseKey) as typeof base), limit })
      .then((result) => {
        if (wanted.current !== key) {
          return;
        }
        if (!result.ok) {
          if (result.aborted !== true) {
            setState({
              ...loadingState(key),
              phase: 'failed',
              failure: result,
            });
          }
          return;
        }
        setState({
          ...loadingState(key),
          phase: 'ready',
          posts: result.data.posts,
          cursor: result.data.nextCursor ?? null,
        });
      });
    return () => {
      scope.abortAll();
    };
  }, [api, baseKey, key, limit, scope]);

  const { cursor } = current;
  const loadMore = useCallback(() => {
    if (cursor === null || busy.current) {
      return;
    }
    busy.current = true;
    const mine = key;
    setState((prev) =>
      prev.key === mine
        ? { ...prev, loadingMore: true, moreFailure: null }
        : prev,
    );
    void api
      .list({ ...(JSON.parse(baseKey) as typeof base), cursor, limit })
      .then((result) => {
        if (wanted.current !== mine) {
          return;
        }
        busy.current = false;
        if (!result.ok) {
          if (result.aborted !== true) {
            setState((prev) =>
              prev.key === mine
                ? { ...prev, loadingMore: false, moreFailure: result }
                : prev,
            );
          }
          return;
        }
        setState((prev) => {
          if (prev.key !== mine) {
            return prev;
          }
          const posts = mergePosts(prev.posts, result.data.posts);
          return {
            ...prev,
            posts,
            loadingMore: false,
            cursor: result.data.nextCursor ?? null,
            announcement: loadedText(posts.length - prev.posts.length),
          };
        });
      });
  }, [api, baseKey, cursor, key, limit]);

  return {
    posts: current.posts,
    phase: current.phase,
    failure: current.failure,
    hasMore: current.cursor !== null,
    loadingMore: current.loadingMore,
    moreFailure: current.moreFailure,
    announcement: current.announcement,
    loadMore,
    reload: () => {
      setReloads((count) => count + 1);
    },
  };
}
