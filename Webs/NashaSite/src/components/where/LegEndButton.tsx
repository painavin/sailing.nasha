/*
 * Module Name
 *
 *      LegEndButton.tsx
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *
 * Abstract
 *
 *      The Owner's button on the newest Leg's card: end the Leg where it is
 *      (one press, no dialog), or reopen it. A real button: the action is in
 *      its name and the picture is decorative.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The size and place of the Stay kind button, to the left of the eye.
import { CARD_BUTTON_BOX } from './StayKindButton';
import { legEndLabel } from './leg-end-api';

interface Props {
  ended: boolean;
  pending: boolean;
  onToggle: () => void;
}

function Icon({ ended }: { ended: boolean }) {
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
      {ended ? (
        <>
          <path d="M3 12a9 9 0 1 0 3-6.7" />
          <path d="M3 4v5h5" />
        </>
      ) : (
        <>
          <path d="M5 21V4" />
          <path d="M5 4h12l-2 4 2 4H5" />
        </>
      )}
    </svg>
  );
}

export function LegEndButton({ ended, pending, onToggle }: Props) {
  const label = legEndLabel(ended);
  return (
    <button
      type="button"
      aria-label={label}
      title={label}
      disabled={pending}
      aria-busy={pending ? 'true' : undefined}
      data-leg-end={ended ? 'ended' : 'open'}
      onClick={(event) => {
        event.stopPropagation();
        onToggle();
      }}
      className={`absolute right-14 bottom-3 ${CARD_BUTTON_BOX}`}
    >
      <Icon ended={ended} />
    </button>
  );
}
