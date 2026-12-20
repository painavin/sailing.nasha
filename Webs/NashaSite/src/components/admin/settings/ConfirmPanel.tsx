/*
 * Module Name
 *
 *      ConfirmPanel.tsx
 *
 * Abstract
 *
 *      The amber "are you sure" panel shared by a setting that needs confirming
 *      and by the Reprocess button.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { button } from './ui';

export function ConfirmPanel(props: {
  message: string;
  confirmLabel?: string;
  onConfirm: () => void;
  onCancel: () => void;
}) {
  const { message, confirmLabel = 'Confirm', onConfirm, onCancel } = props;
  return (
    <div className="mt-1 rounded-md border border-amber-700 bg-amber-50 p-2 text-amber-950 dark:border-amber-300 dark:bg-amber-950/40 dark:text-amber-100">
      <p className="font-semibold">{message}</p>
      <div className="mt-2 flex flex-wrap gap-2">
        <button type="button" className={button} onClick={onConfirm}>
          {confirmLabel}
        </button>
        <button type="button" className={button} onClick={onCancel}>
          Cancel
        </button>
      </div>
    </div>
  );
}
