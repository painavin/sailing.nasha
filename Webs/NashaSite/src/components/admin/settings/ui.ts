/*
 * Module Name
 *
 *      ui.ts
 *
 * Abstract
 *
 *      Shared class strings and ids for the settings controls.
 *
 * Author
 *
 *      Navin Pai
 *
 */
export const idOf = (key: string, part: string) =>
  `${key.replace(/[^A-Za-z0-9]/g, '-')}-${part}`;

export const field =
  'rounded-md border border-ink-muted/60 bg-surface px-3 py-1.5 text-sm text-ink placeholder:text-ink-muted disabled:cursor-not-allowed disabled:opacity-60 aria-[invalid=true]:border-2 aria-[invalid=true]:border-red-700 dark:aria-[invalid=true]:border-red-300';

export const button =
  'inline-flex items-center gap-1.5 rounded-md border border-ink-muted/60 bg-surface px-3 py-1.5 text-sm font-semibold text-ink hover:bg-page disabled:cursor-not-allowed disabled:opacity-60';
