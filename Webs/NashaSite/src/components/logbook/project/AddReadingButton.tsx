/*
 * Module Name
 *
 *      AddReadingButton.tsx
 *
 * Reference
 *
 *      docs/architecture/logbook/maintenance.md section 7
 *      docs/architecture/readings/readings.md section 7
 *
 * Abstract
 *
 *      The Maintenance page's Add reading button for Editor and Owner. It
 *      opens the Readings card's Add reading dialog, offering counters only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useState } from 'react';
import { AddReadingDialog } from '../../readings/AddReadingDialog';
import { isCounter } from '../../readings/readings-model';
import { BUTTON } from '../../readings/readings-ui';
import { useMeters } from './use-meters';

// Shown when Readings holds no counter yet.
export function NoMetersHint() {
  return (
    <>
      No meters yet: add one on the <a href="/stats/">Stats page</a>
    </>
  );
}

interface Props {
  timeZone: string;
  // A reading was saved: the page refreshes what depends on it.
  onSaved?: () => void;
}

export function AddReadingButton({ timeZone, onSaved }: Props) {
  const [open, setOpen] = useState(false);
  const meters = useMeters(open);
  return (
    <>
      <button
        type="button"
        className="lb-btn lb-small"
        data-add-reading
        onClick={() => {
          setOpen(true);
        }}
      >
        Add reading
      </button>
      {open && meters.phase === 'ready' && meters.series.length > 0 && (
        <AddReadingDialog
          series={meters.series}
          filter={isCounter}
          timeZone={timeZone}
          onClose={() => {
            setOpen(false);
          }}
          onSaved={() => {
            setOpen(false);
            onSaved?.();
          }}
        />
      )}
      {open && meters.phase === 'ready' && meters.series.length === 0 && (
        <p role="status" className="lb-help">
          <NoMetersHint />{' '}
          <button
            type="button"
            className={BUTTON}
            onClick={() => {
              setOpen(false);
            }}
          >
            Close
          </button>
        </p>
      )}
      {open && meters.phase === 'failed' && (
        <p role="alert" className="lb-help">
          The meters could not be loaded. Try again.
        </p>
      )}
    </>
  );
}
