/*
 * Module Name
 *
 *      LogbookSearch.tsx
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 7
 *
 * Abstract
 *
 *      The search box in the "All projects" card header, and the line under it
 *      that says what the search found.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useRef } from 'react';
import type { ProjectKind } from '../data/logbook-api';
import { wordsFor } from '../data/kind';
import { SEARCH_MAX_LENGTH, resultsLine } from '../data/search';
import type { LogbookSearch, SearchState } from './use-logbook-search';

export function SearchBox({
  search,
  kind = 'Project',
}: {
  search: LogbookSearch;
  kind?: ProjectKind;
}) {
  const label = wordsFor(kind).search;
  const active = search.state.kind !== 'idle';
  const input = useRef<HTMLInputElement>(null);
  // Clearing leaves the focus in the box, ready for the next words.
  const clear = () => {
    search.clear();
    input.current?.focus();
  };
  return (
    <form
      className="lb-search"
      role="search"
      onSubmit={(event) => {
        event.preventDefault();
        search.submit();
      }}
    >
      <label className="sr-only" htmlFor="lb-search-q">
        {label}
      </label>
      <input
        id="lb-search-q"
        ref={input}
        type="search"
        value={search.text}
        maxLength={SEARCH_MAX_LENGTH}
        placeholder={label}
        autoComplete="off"
        enterKeyHint="search"
        onChange={(event) => {
          search.setText(event.target.value);
        }}
        onKeyDown={(event) => {
          if (event.key === 'Escape' && (active || search.text !== '')) {
            event.preventDefault();
            clear();
          }
        }}
      />
      <button type="submit" className="lb-btn lb-small">
        Search
      </button>
      {active && (
        <button type="button" className="lb-linkbtn" onClick={clear}>
          Clear search
        </button>
      )}
    </form>
  );
}

// Searching, the result count (and the cut-off note), no result, or why the
// search failed. One live region.
export function SearchNote({
  state,
  kind = 'Project',
}: {
  state: SearchState;
  kind?: ProjectKind;
}) {
  const text =
    state.kind === 'loading'
      ? `Searching for “${state.query}”…`
      : state.kind === 'done'
        ? resultsLine(state.hits, state.query, state.scope, kind)
        : state.kind === 'failed'
          ? state.message
          : '';
  return (
    <p
      role="status"
      className={
        state.kind === 'failed'
          ? 'lb-filter-note lb-search-failed'
          : 'lb-filter-note'
      }
      data-search-state={state.kind}
    >
      {text}
    </p>
  );
}
