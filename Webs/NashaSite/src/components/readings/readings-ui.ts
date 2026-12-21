/*
 * Module Name
 *
 *      readings-ui.ts
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 7
 *
 * Abstract
 *
 *      The class lists the Readings card and its dialogs share, so a field, a
 *      button and a note look alike in both themes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
export const FIELD =
  'w-full rounded-md border border-ink-muted/60 bg-surface px-3 py-2 text-base text-ink placeholder:text-ink-muted disabled:cursor-not-allowed disabled:opacity-60 aria-[invalid=true]:border-2 aria-[invalid=true]:border-red-700 dark:aria-[invalid=true]:border-red-300 focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-accent';

export const BUTTON =
  'inline-flex min-h-11 items-center justify-center gap-1.5 rounded-md border border-ink-muted/60 bg-surface px-4 py-2 text-sm font-semibold text-ink hover:bg-page focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-accent disabled:cursor-not-allowed disabled:opacity-60';

export const PRIMARY =
  'inline-flex min-h-11 items-center justify-center gap-1.5 rounded-md border border-ink bg-ink px-4 py-2 text-sm font-semibold text-page hover:opacity-90 focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-accent disabled:cursor-not-allowed disabled:opacity-60';

export const ERROR_NOTE =
  'rounded-md border border-red-700 bg-red-50 p-2 text-sm text-red-950 dark:border-red-300 dark:bg-red-950/40 dark:text-red-100';

export const WARNING_NOTE =
  'rounded-md border border-amber-700 bg-amber-50 p-2 text-sm text-amber-950 dark:border-amber-300 dark:bg-amber-950/40 dark:text-amber-100';

export const LABEL = 'mb-1 block text-sm font-semibold text-ink';

export const HELP = 'mt-1 text-sm text-ink-muted';

export const FIELD_ERROR =
  'mt-1 text-sm font-semibold text-red-800 dark:text-red-200';
