/*
 * Module Name
 *
 *      use-renewed-basemap.ts
 *
 * Abstract
 *
 *      Keeps the basemap read token fresh: asks again shortly before the one in use expires, so the map never needs a
 *      reload.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useState } from 'react';
import { createApiClient } from '../../api/client';
import { createRequestScope } from '../../api/resilient-fetch';
import { fetchBasemapAccess, renewDelayMs, type BasemapAccess } from './basemap-access';

export function useRenewedBasemap(first: BasemapAccess | null): BasemapAccess | null {
  const [renewed, setRenewed] = useState<BasemapAccess | null>(null);
  // Bumped when a renewal fails, so the next try is scheduled a minute later while the old token still works.
  const [failedTries, setFailedTries] = useState(0);
  const current = renewed ?? first;
  const expiresAt = current?.expiresAt;
  useEffect(() => {
    if (expiresAt === undefined) {
      return undefined;
    }
    const scope = createRequestScope();
    const timer = window.setTimeout(
      () => {
        void fetchBasemapAccess(createApiClient(scope)).then((result) => {
          if (result.ok) {
            setRenewed(result.data);
          } else if (result.aborted !== true) {
            setFailedTries((tries) => tries + 1);
          }
        });
      },
      renewDelayMs(expiresAt, Date.now()),
    );
    return () => {
      window.clearTimeout(timer);
      scope.abortAll();
    };
  }, [expiresAt, failedTries]);
  return current;
}
