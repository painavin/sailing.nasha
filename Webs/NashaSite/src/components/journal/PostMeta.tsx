/*
 * Module Name
 *
 *      PostMeta.tsx
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 4
 *      docs/architecture/site/journal-design.md section 9
 *
 * Abstract
 *
 *      The small labels of a post: its kind, its audience (a lock and a word,
 *      never colour alone) and its state.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { PostAudience, PostState } from './post-model';
import { AUDIENCE_LABELS, kindLabel, stateLabel } from './post-format';

const CHIP =
  'inline-flex items-center gap-1 rounded-full border px-2.5 py-0.5 text-xs font-semibold tracking-wider uppercase';

export function KindChip({ kind }: { kind: string }) {
  return (
    <span className={`${CHIP} border-current text-accent`}>
      {kindLabel(kind)}
    </span>
  );
}

function LockIcon() {
  return (
    <svg
      viewBox="0 0 16 16"
      width="12"
      height="12"
      aria-hidden="true"
      focusable="false"
      fill="none"
      stroke="currentColor"
      strokeWidth="1.6"
    >
      <rect x="3" y="7" width="10" height="7" rx="1.5" />
      <path d="M5.5 7V5a2.5 2.5 0 0 1 5 0v2" />
    </svg>
  );
}

// Public posts need no label; every other audience says who may read it.
export function AudienceBadge({ audience }: { audience: PostAudience }) {
  if (audience === 'Public') {
    return null;
  }
  return (
    <span className={`${CHIP} border-ink-muted text-ink-muted`}>
      <LockIcon />
      {AUDIENCE_LABELS[audience]}
    </span>
  );
}

// Used by the editor's list, where a public post also says so.
export function AudienceWord({ audience }: { audience: PostAudience }) {
  return (
    <span className="text-sm text-ink-muted">{AUDIENCE_LABELS[audience]}</span>
  );
}

export function StateChip({ state }: { state: PostState }) {
  const look =
    state === 'Published'
      ? 'border-nasha-teal-ink bg-nasha-teal-ink text-white dark:border-nasha-teal dark:bg-nasha-teal dark:text-nasha-night'
      : 'border-ink-muted text-ink-muted';
  return <span className={`${CHIP} ${look}`}>{stateLabel(state)}</span>;
}
