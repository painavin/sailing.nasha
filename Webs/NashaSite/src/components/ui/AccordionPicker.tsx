/*
 * Module Name
 *
 *      AccordionPicker.tsx
 *
 * Abstract
 *
 *      A one-row picker that opens inline into a bounded, scrolling list: for
 *      choosing one of many (30, 50) where a native drop-down would fill the
 *      screen.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The row is a button (aria-expanded, aria-controls); the list is a labelled
// region of buttons, the chosen one aria-current, with a roving tab stop.
// Styled with the site's tokens; Where we are uses it first.
import {
  useEffect,
  useId,
  useRef,
  useState,
  type KeyboardEvent,
  type ReactNode,
} from 'react';
import {
  chosenValue,
  LIST_KEYS,
  nextIndex,
  rowSpeech,
  type ListKey,
} from './accordion-picker-nav';

export interface AccordionItem {
  id: string;
  label: string;
  // One quiet line under the label.
  meta?: string;
  icon?: ReactNode;
  // Spoken before the label ("Leg", "Stay at anchor").
  kind?: string;
}

interface Props {
  items: readonly AccordionItem[];
  selectedId: string | null;
  // null: the chosen item was chosen again and allowDeselect is on.
  onSelect: (id: string | null) => void;
  // Choosing the chosen item again puts it away (onSelect(null)); off by
  // default.
  allowDeselect?: boolean;
  // Names the row for screen readers: "Passage".
  label: string;
  // Names the open list's region: "Passages".
  listLabel: string;
  // Shown in the row while nothing is chosen.
  placeholder?: string;
  // Shown instead of the row when there are no items.
  emptyText?: ReactNode;
  // The end of the open list, for example a "Load older" button.
  footer?: ReactNode;
  // Classes for the wrapper: its margin and width.
  className?: string;
}

// Spoken on the chosen item when choosing it again puts it away.
export const DESELECT_HINT = 'Selected, choose again to put it away. ';

const FOCUS =
  'focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-accent';

function Chevron({ open }: { open: boolean }) {
  return (
    <svg
      viewBox="0 0 24 24"
      width="20"
      height="20"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      className={`shrink-0 transition-transform motion-reduce:transition-none ${open ? 'rotate-180' : ''}`}
    >
      <path d="M6 9l6 6 6-6" />
    </svg>
  );
}

export function AccordionPicker({
  items,
  selectedId,
  onSelect,
  allowDeselect = false,
  label,
  listLabel,
  placeholder = 'Pick one',
  emptyText = null,
  footer = null,
  className = 'mt-3',
}: Props) {
  const [open, setOpen] = useState(false);
  const rowRef = useRef<HTMLButtonElement>(null);
  const itemRefs = useRef<(HTMLButtonElement | null)[]>([]);
  const listId = useId();
  const selectedIdx = items.findIndex((item) => item.id === selectedId);
  const selected = selectedIdx < 0 ? undefined : items[selectedIdx];

  // On opening, the chosen item is scrolled into view and takes focus (the
  // first, when none is chosen).
  useEffect(() => {
    if (open) {
      const target = itemRefs.current[Math.max(0, selectedIdx)];
      target?.focus({ preventScroll: true });
      target?.scrollIntoView({ block: 'nearest' });
    }
    // Only the opening matters; a later change of the chosen item must not move
    // focus.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open]);

  if (items.length === 0) {
    return emptyText;
  }

  const close = () => {
    setOpen(false);
    rowRef.current?.focus();
  };
  const onListKey = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key === 'Escape') {
      event.preventDefault();
      close();
      return;
    }
    if (!LIST_KEYS.includes(event.key)) {
      return;
    }
    const current = itemRefs.current.findIndex(
      (node) => node === document.activeElement,
    );
    if (current < 0 && event.key !== 'Home' && event.key !== 'End') {
      return;
    }
    event.preventDefault();
    itemRefs.current[
      nextIndex(current, items.length, event.key as ListKey)
    ]?.focus();
  };

  const speech =
    selected === undefined
      ? null
      : rowSpeech(label, selected.kind, selectedIdx + 1, items.length);
  return (
    <div className={className}>
      <button
        ref={rowRef}
        type="button"
        aria-expanded={open}
        aria-controls={listId}
        onClick={() => {
          setOpen(!open);
        }}
        className={`flex min-h-11 w-full items-center gap-3 rounded-xl border border-line bg-page px-3 py-2 text-left hover:border-ink-muted ${FOCUS}`}
      >
        {selected?.icon !== undefined && (
          <span className="shrink-0 text-ink-muted" aria-hidden="true">
            {selected.icon}
          </span>
        )}
        <span className="min-w-0 flex-1">
          {speech === null || selected === undefined ? (
            <>
              <span className="sr-only">{label}, </span>
              <span className="font-semibold">{placeholder}</span>
            </>
          ) : (
            <>
              <span className="sr-only">{speech.before}</span>
              <span className="block truncate font-semibold">
                {selected.label}
              </span>
              {selected.meta !== undefined && (
                <span className="block truncate text-sm text-ink-muted tabular-nums">
                  {selected.meta}
                </span>
              )}
              <span className="sr-only">{speech.after}</span>
            </>
          )}
        </span>
        <Chevron open={open} />
      </button>
      {open && (
        <div
          id={listId}
          role="region"
          aria-label={listLabel}
          onKeyDown={onListKey}
          className="mt-2 max-h-[58dvh] overflow-y-auto overscroll-contain rounded-xl border border-line bg-surface p-2 motion-safe:animate-accordion-open"
        >
          <ul className="space-y-1">
            {items.map((item, itemIdx) => {
              const chosen = item.id === selectedId;
              return (
                <li key={item.id}>
                  <button
                    ref={(node) => {
                      itemRefs.current[itemIdx] = node;
                    }}
                    type="button"
                    aria-current={chosen ? 'true' : undefined}
                    tabIndex={itemIdx === Math.max(0, selectedIdx) ? 0 : -1}
                    onClick={() => {
                      // Choosing the chosen one again changes nothing, unless
                      // it may be put away.
                      close();
                      const result = chosenValue(
                        item.id,
                        selectedId,
                        allowDeselect,
                      );
                      if (result.call) {
                        onSelect(result.value);
                      }
                    }}
                    className={`flex min-h-11 w-full items-center gap-3 rounded-lg border px-3 py-2 text-left ${FOCUS} ${chosen ? 'border-ink bg-page' : 'border-transparent hover:border-line hover:bg-page'}`}
                  >
                    {item.icon !== undefined && (
                      <span
                        className="shrink-0 text-ink-muted"
                        aria-hidden="true"
                      >
                        {item.icon}
                      </span>
                    )}
                    <span className="min-w-0 flex-1">
                      {item.kind !== undefined && (
                        <span className="sr-only">{item.kind}, </span>
                      )}
                      {chosen && allowDeselect && (
                        <span className="sr-only">{DESELECT_HINT}</span>
                      )}
                      <span className="block font-semibold">{item.label}</span>
                      {item.meta !== undefined && (
                        <span className="block text-sm text-ink-muted tabular-nums">
                          {item.meta}
                        </span>
                      )}
                    </span>
                  </button>
                </li>
              );
            })}
          </ul>
          {footer}
        </div>
      )}
    </div>
  );
}
