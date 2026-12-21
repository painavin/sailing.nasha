/*
 * Module Name
 *
 *      search.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 7
 *
 * Abstract
 *
 *      The logbook search box's rules: what a query is, how a hit says where it
 *      matched, and what each failure says.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Schemas } from '../../../api/client';
import {
  summariesOf,
  toNumber,
  type ApiFailure,
  type ApiResult,
  type LogbookApi,
  type ProjectSummary,
  type ProjectKind,
  type ProjectView,
} from './logbook-api';
import { wordsFor } from './kind';
import { TILES, type TileId } from './model';

export type SearchSource = Schemas['LogbookSearchSource'];

// The server's own limit (LogbookSearch.MaxQueryLength); the box stops typing
// there.
export const SEARCH_MAX_LENGTH = 100;

// The words to send, or null when there is nothing to search for.
export function searchQueryOf(text: string): string | null {
  const trimmed = text.trim();
  return trimmed === '' ? null : trimmed.slice(0, SEARCH_MAX_LENGTH);
}

const SOURCE_TEXT: Record<SearchSource, string> = {
  Project: 'the project',
  Task: 'its tasks',
  Note: 'its notes',
};

// "the project, its tasks and its notes", in that order whatever order the
// server sent.
export function matchedText(
  sources: readonly SearchSource[],
  kind: ProjectKind = 'Project',
): string {
  const order: SearchSource[] = ['Project', 'Task', 'Note'];
  const parts = order
    .filter((source) => sources.includes(source))
    .map((s) =>
      s === 'Project' && kind === 'Maintenance' ? 'the job' : SOURCE_TEXT[s],
    );
  if (parts.length < 2) {
    return parts.join('');
  }
  return `${parts.slice(0, -1).join(', ')} and ${parts[parts.length - 1] ?? ''}`;
}

export interface SearchHits {
  items: ProjectSummary[];
  // Project id → where the words were found.
  matches: ReadonlyMap<string, string>;
  total: number;
  truncated: boolean;
  // How many projects the server sent, before a tile narrowed them (the 500
  // ceiling when truncated).
  fetched: number;
}

export function hitsOf(
  response: Schemas['LogbookSearchResponse'],
  kind: ProjectKind = 'Project',
): SearchHits {
  return {
    items: summariesOf(response.results.map((result) => result.item)),
    matches: new Map(
      response.results.map((result) => [
        result.item.project.id,
        matchedText(result.matchedIn, kind),
      ]),
    ),
    total: toNumber(response.total),
    truncated: response.truncated,
    fetched: response.results.length,
  };
}

// What the selected tile limits a search to; null with no tile (all projects).
export interface SearchScope {
  view: ProjectView;
  // "Active projects", as in "3 of the Active projects match".
  name: string;
}

export function scopeOf(
  tile: TileId | null,
  kind: ProjectKind = 'Project',
): SearchScope | null {
  const found = TILES.find((item) => item.id === tile);
  if (found === undefined) {
    return null;
  }
  const jobs = kind === 'Maintenance';
  const label = jobs && found.id === 'cancelled' ? 'Skipped' : found.label;
  return {
    view: found.view,
    name:
      found.id === 'overdue'
        ? jobs
          ? 'overdue jobs'
          : 'projects with overdue tasks'
        : `${label} ${wordsFor(kind).many}`,
  };
}

// Only the results inside the tile's set: the same set the tile's list shows,
// found by its own view.
export function narrow(
  hits: SearchHits,
  members: ReadonlySet<string>,
): SearchHits {
  const items = hits.items.filter((item) => members.has(item.project.id));
  return {
    ...hits,
    items,
    matches: new Map(
      items.map((item) => [
        item.project.id,
        hits.matches.get(item.project.id) ?? '',
      ]),
    ),
  };
}

// Every project id in a tile's view, following the list's cursors; the tile's
// own filter stays the server's.
export async function viewMemberIds(
  api: Pick<LogbookApi, 'loadPane'>,
  view: ProjectView,
  kind: ProjectKind = 'Project',
): Promise<ApiResult<Set<string>>> {
  const ids = new Set<string>();
  let cursor: string | null = null;
  do {
    const page = await api.loadPane({ view, kind, cursor, limit: MEMBER_PAGE });
    if (!page.ok) {
      return page;
    }
    page.data.items.forEach((item) => ids.add(item.project.id));
    cursor = page.data.nextCursor;
  } while (cursor !== null);
  return { ok: true, data: ids };
}

const MEMBER_PAGE = 100;

// 429 and 403 get their own words; null means the logbook's usual failure
// message fits.
export function searchFailureText(failure: ApiFailure): string | null {
  if (failure.status === 429) {
    return 'Too many searches. Wait a minute, then search again.';
  }
  if (failure.kind === 'forbidden') {
    return 'Your role can’t search the logbook.';
  }
  return null;
}

export function resultsLine(
  hits: SearchHits,
  query: string,
  scope: SearchScope | null = null,
  kind: ProjectKind = 'Project',
): string {
  const many = wordsFor(kind).many;
  const count = hits.items.length;
  const where = scope === null ? `all ${many}` : `the ${scope.name}`;
  const quoted = `“${query}”`;
  if (count === 0) {
    const none = scope === null ? `No ${many} match` : `No ${scope.name} match`;
    return hits.truncated
      ? `${none} ${quoted} in the first ${String(hits.fetched)} found. Add more words to narrow the search.`
      : `${none} ${quoted}.`;
  }
  if (hits.truncated) {
    return scope === null
      ? `Showing the first ${String(count)} of ${String(hits.total)} ${many} that match ${quoted}. Add more words to narrow them down.`
      : `Showing ${String(count)} of ${where} that match ${quoted}, from the first ${String(hits.fetched)} of ${String(hits.total)} matches in all ${many}. Add more words to narrow them down.`;
  }
  return `${String(count)} of ${where} match ${quoted}.`;
}
