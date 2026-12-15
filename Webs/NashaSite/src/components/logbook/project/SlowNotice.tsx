// Design: docs/architecture/common/observability.md section 5: a calm note while a logbook read is slower than usual. The live region is always in the page,
// so a screen reader hears the words once, when they appear. No motion at all, so reduced-motion needs nothing.
import { useSyncExternalStore } from 'react';
import { slowReads } from '../../../api/resilient-fetch';

export function SlowNotice() {
  const slow = useSyncExternalStore(slowReads.subscribe, slowReads.isSlow, () => false);
  return (
    <p role="status" className="lb-slow">
      {slow ? 'Still waiting for the server…' : ''}
    </p>
  );
}
