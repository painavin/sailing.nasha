/*
 * Module Name
 *
 *      StayKindButton.tsx
 *
 * Abstract
 *
 *      The Owner's choice of what kind of stop a Stay was: a button the size of
 *      the eye's, to its left, showing the current kind's icon and opening a
 *      short menu of the kinds (the same PopupMenu as the logbook's Attach).
 *
 * Author
 *
 *      Navin Pai
 *
 */
// One pick saves at once; the parent restores the old kind if the save fails.
// Everyone else is shown the kind as plain text, not this.
import { PopupMenu } from '../ui/PopupMenu';
import { STAY_KIND_LABEL, STAY_KINDS } from '../map/stay-kind';
import { StayKindIcon } from '../map/stay-kind-icons';
import type { StayKind } from '../map/types';

// The eye's box, so the two buttons are one size (VisibilityButton uses the
// same classes).
export const CARD_BUTTON_BOX =
  'grid size-9 place-items-center rounded-xl border border-line bg-surface text-ink hover:border-ink hover:bg-page focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-accent disabled:cursor-wait disabled:opacity-60 aria-busy:cursor-wait aria-busy:opacity-60';

interface Props {
  stayId: string;
  kind: StayKind;
  // The kind being saved, when a save is in flight; the button shows it
  // meanwhile, says it is busy and ignores clicks (it stays focusable, so focus
  // is kept).
  pendingKind: StayKind | null;
  onChange: (kind: StayKind) => void;
}

export function StayKindButton({ stayId, kind, pendingKind, onChange }: Props) {
  const saving = pendingKind !== null;
  const shown = pendingKind ?? kind;
  const name = `Kind of stay: ${STAY_KIND_LABEL[shown]}. Change`;
  return (
    <>
      <p
        role="status"
        className="pointer-events-none absolute bottom-3 left-3 flex h-9 items-center text-xs text-ink-muted empty:hidden"
      >
        {saving ? 'Saving…' : ''}
      </p>
      <PopupMenu
        idPrefix={`stay-kind-${stayId}`}
        menuLabel="Kind of stay"
        wrapClassName="absolute right-14 bottom-3"
        wrapProps={{ 'data-stay-kind-menu': stayId }}
        buttonClassName={`${CARD_BUTTON_BOX} relative`}
        buttonLabel={name}
        buttonTitle={name}
        buttonBusy={saving}
        itemRole="menuitemradio"
        refocusOnPick
        menuClassName="absolute right-0 top-[calc(100%+0.3rem)] z-20 m-0 w-60 max-w-[calc(100vw-2rem)] list-none rounded-xl border border-line bg-surface p-1 shadow-lg"
        itemClassName="flex min-h-11 w-full items-center gap-3 rounded-lg border-0 bg-transparent px-2 text-left text-sm font-semibold text-ink hover:bg-page focus-visible:outline-3 focus-visible:-outline-offset-2 focus-visible:outline-accent aria-checked:bg-page"
        items={STAY_KINDS.map((option) => ({
          key: option,
          current: option === shown,
          content: (
            <>
              <StayKindIcon kind={option} />
              <span className="flex-1">{STAY_KIND_LABEL[option]}</span>
              {option === shown && <span aria-hidden="true">✓</span>}
            </>
          ),
        }))}
        onPick={(picked) => {
          if (!saving && picked !== kind) {
            onChange(picked as StayKind);
          }
        }}
        buttonChildren={
          <>
            <StayKindIcon kind={shown} />
            <svg
              viewBox="0 0 8 8"
              width="7"
              height="7"
              aria-hidden="true"
              focusable="false"
              className="absolute right-1 bottom-1 fill-none stroke-current"
              strokeWidth="1.5"
              strokeLinecap="round"
              strokeLinejoin="round"
            >
              <path d="M1 2.5 4 5.5 7 2.5" />
            </svg>
          </>
        }
      />
    </>
  );
}
