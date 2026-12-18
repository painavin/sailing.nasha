/*
 * Module Name
 *
 *      VisibilityButton.tsx
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      The eye in the corner of a Leg card, the Owner's only. A real button:
 *      the state and the action are in its name, and the picture is decorative.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Its own box, never inside the row button, so a click cannot pick or open the
// card.
import { visibilityLabel } from './passage-visibility';
import { CARD_BUTTON_BOX } from './StayKindButton';

interface Props {
  visible: boolean;
  pending: boolean;
  onToggle: () => void;
}

function Eye({ slashed }: { slashed: boolean }) {
  return (
    <svg
      viewBox="0 0 24 24"
      width="18"
      height="18"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      focusable="false"
    >
      <path d="M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12Z" />
      <circle cx="12" cy="12" r="3" />
      {slashed && <path d="M4 4l16 16" />}
    </svg>
  );
}

export function VisibilityButton({ visible, pending, onToggle }: Props) {
  const label = visibilityLabel(visible);
  return (
    <button
      type="button"
      aria-label={label}
      title={label}
      disabled={pending}
      aria-busy={pending ? 'true' : undefined}
      data-visibility={visible ? 'visible' : 'hidden'}
      onClick={(event) => {
        event.stopPropagation();
        onToggle();
      }}
      className={`absolute right-3 bottom-3 ${CARD_BUTTON_BOX}`}
    >
      <Eye slashed={!visible} />
    </button>
  );
}
