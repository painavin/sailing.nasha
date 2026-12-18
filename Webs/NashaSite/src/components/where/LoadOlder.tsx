/*
 * Module Name
 *
 *      LoadOlder.tsx
 *
 * Abstract
 *
 *      The end of the crew Passages list: the log comes a page at a time,
 *      newest first, so this asks for the next older page, or says plainly that
 *      the page has reached the most it loads.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// A real button, so the keyboard and screen readers reach it.
import type { WhereData } from './where-data';
import { OLDER_FAILED } from './where-data';

export const LOAD_OLDER = 'Load older passages';
export const OLDER_NOT_SHOWN = 'Older passages are not shown.';

export function LoadOlder({ older }: { older: WhereData['older'] }) {
  if (older === undefined) {
    return null;
  }
  if (older.phase === 'capped') {
    return (
      <p role="status" className="mt-2 px-1 text-sm text-ink-muted">
        {OLDER_NOT_SHOWN}
      </p>
    );
  }
  const loading = older.phase === 'loading';
  return (
    <div className="mt-2 px-1">
      {older.phase === 'failed' && (
        <p role="alert" className="mb-2 text-sm text-ink">
          {OLDER_FAILED}
        </p>
      )}
      <button
        type="button"
        onClick={older.onLoad}
        aria-disabled={loading}
        className="min-h-11 w-full rounded-xl border border-line bg-surface px-4 text-sm font-semibold text-ink hover:border-ink hover:bg-page focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-accent aria-disabled:cursor-wait aria-disabled:opacity-60"
      >
        {loading ? 'Loading older passages…' : LOAD_OLDER}
      </button>
      <p role="status" className="sr-only">
        {loading ? 'Loading older passages' : ''}
      </p>
    </div>
  );
}
