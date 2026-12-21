/*
 * Module Name
 *
 *      use-logbook-search.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 7
 *
 * Abstract
 *
 *      The logbook search: the words typed, and what the last search found,
 *      limited to the selected tile's set.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// A search runs when the form is submitted (Enter or the Search button), not as
// the person types, so a slow typist never meets the limit of 20 searches a
// minute; choosing another tile re-applies the same words.
import { useCallback, useEffect, useRef, useState } from 'react';
import type { ApiFailure, LogbookApi, ProjectKind } from '../data/logbook-api';
import { createRequestSequence, type TileId } from '../data/model';
import { readFailure } from '../data/session';
import {
  hitsOf,
  narrow,
  scopeOf,
  searchFailureText,
  searchQueryOf,
  viewMemberIds,
  type SearchHits,
  type SearchScope,
} from '../data/search';

export type SearchState =
  | { kind: 'idle' }
  | { kind: 'loading'; query: string }
  | { kind: 'done'; query: string; hits: SearchHits; scope: SearchScope | null }
  | { kind: 'failed'; query: string; message: string };

const IDLE: SearchState = { kind: 'idle' };

export interface LogbookSearch {
  text: string;
  state: SearchState;
  setText: (text: string) => void;
  submit: () => void;
  clear: () => void;
}

type SearchApi = Pick<LogbookApi, 'search' | 'loadPane'>;

async function failedState(
  query: string,
  failure: ApiFailure,
): Promise<SearchState> {
  const message =
    searchFailureText(failure) ?? (await readFailure(failure)).message;
  return { kind: 'failed', query, message };
}

export function useLogbookSearch(
  api: SearchApi | undefined,
  tile: TileId | null,
  kind: ProjectKind = 'Project',
): LogbookSearch {
  const [text, setText] = useState('');
  const [state, setState] = useState<SearchState>(IDLE);
  const [requests] = useState(createRequestSequence);
  // The server's answer for the words last searched, before any tile narrows
  // it.
  const raw = useRef<{ query: string; hits: SearchHits } | null>(null);
  // Tile → project ids, so changing the tile back and forth asks once; dropped
  // by every new search.
  const members = useRef(new Map<TileId, Set<string>>());
  // The tile now, for a search that was already on its way when the tile
  // changed.
  const currentTile = useRef(tile);
  useEffect(() => {
    currentTile.current = tile;
  }, [tile]);

  const clear = useCallback(() => {
    // Starting a request that is never used drops any search still on its way.
    requests.start();
    raw.current = null;
    setText('');
    setState(IDLE);
  }, [requests]);

  // Shows the words last searched inside the tile's set (all projects with no
  // tile).
  const apply = useCallback(
    async (isLatest: () => boolean) => {
      const found = raw.current;
      if (found === null || api === undefined) {
        return;
      }
      const chosen = currentTile.current;
      const scope = scopeOf(chosen, kind);
      if (scope === null || chosen === null) {
        setState({
          kind: 'done',
          query: found.query,
          hits: found.hits,
          scope: null,
        });
        return;
      }
      let ids = members.current.get(chosen);
      if (ids === undefined) {
        setState({ kind: 'loading', query: found.query });
        const loaded = await viewMemberIds(api, scope.view, kind);
        if (!isLatest() || (!loaded.ok && loaded.aborted === true)) {
          return;
        }
        if (!loaded.ok) {
          const failed = await failedState(found.query, loaded);
          if (isLatest()) {
            setState(failed);
          }
          return;
        }
        ids = loaded.data;
        members.current.set(chosen, ids);
      }
      setState({
        kind: 'done',
        query: found.query,
        hits: narrow(found.hits, ids),
        scope,
      });
    },
    [api, kind],
  );

  const submit = useCallback(() => {
    const isLatest = requests.start();
    const query = searchQueryOf(text);
    if (query === null || api === undefined) {
      raw.current = null;
      setState(IDLE);
      return;
    }
    setState({ kind: 'loading', query });
    void (async () => {
      const result = await api.search(query, kind);
      if (!isLatest() || (!result.ok && result.aborted === true)) {
        return;
      }
      if (!result.ok) {
        raw.current = null;
        const failed = await failedState(query, result);
        if (isLatest()) {
          setState(failed);
        }
        return;
      }
      raw.current = { query, hits: hitsOf(result.data, kind) };
      members.current = new Map();
      await apply(isLatest);
    })();
  }, [api, apply, kind, requests, text]);

  // Another tile (or none): the same words, a new scope.
  const previous = useRef(tile);
  useEffect(() => {
    if (previous.current === tile) {
      return;
    }
    previous.current = tile;
    if (raw.current !== null) {
      void apply(requests.start());
    }
  }, [tile, apply, requests]);

  return { text, state, setText, submit, clear };
}
