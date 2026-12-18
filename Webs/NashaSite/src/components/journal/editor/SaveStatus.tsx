/*
 * Module Name
 *
 *      SaveStatus.tsx
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 8
 *
 * Abstract
 *
 *      The editor's save line (visible, always current) and a separate
 *      screen-reader line that speaks only events, so an autosave every two
 *      seconds is never read out.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { PostState } from '../post-model';
import type { Status } from './use-editor';

export function statusText(
  status: Status,
  state: PostState | null,
  exists: boolean,
): string {
  switch (status.kind) {
    case 'saving':
      return 'Saving…';
    case 'saved':
      return state === 'Published'
        ? `Published. Saved at ${status.at}.`
        : `Saved at ${status.at}.`;
    case 'dirty':
      return state === 'Published'
        ? 'Changes not published.'
        : 'Unsaved changes…';
    case 'failed':
    case 'invalid':
    case 'gone':
      return status.message;
    case 'clean':
      return exists
        ? 'All changes saved.'
        : 'Not saved yet. A post is made once it has some text.';
  }
}

export interface SaveStatusProps {
  status: Status;
  state: PostState | null;
  exists: boolean;
  announcement: string;
  onRetry: () => void;
}

export function SaveStatus({
  status,
  state,
  exists,
  announcement,
  onRetry,
}: SaveStatusProps) {
  const bad =
    status.kind === 'failed' ||
    status.kind === 'invalid' ||
    status.kind === 'gone';
  return (
    <div>
      <p
        className={
          bad
            ? 'font-semibold text-red-800 dark:text-red-300'
            : 'text-ink-muted'
        }
      >
        {statusText(status, state, exists)}
        {status.kind === 'failed' ? (
          <>
            {' '}
            <button
              type="button"
              className="underline underline-offset-2"
              onClick={onRetry}
            >
              Try again
            </button>
          </>
        ) : null}
      </p>
      <p className="sr-only" role="status" aria-live="polite">
        {announcement}
      </p>
    </div>
  );
}
