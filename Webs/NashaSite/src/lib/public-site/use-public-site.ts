/*
 * Module Name
 *
 *      use-public-site.ts
 *
 * Abstract
 *
 *      What pages use: subscribe a React island to the shared store.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useSyncExternalStore } from 'react';
import {
  SERVER_SNAPSHOT,
  publicSiteStore,
  type PublicSiteSnapshot,
} from './store';

function subscribe(listener: () => void): () => void {
  return publicSiteStore().subscribe(listener);
}

function getSnapshot(): PublicSiteSnapshot {
  return publicSiteStore().getSnapshot();
}

function getServerSnapshot(): PublicSiteSnapshot {
  return SERVER_SNAPSHOT;
}

export function usePublicSite(): PublicSiteSnapshot {
  return useSyncExternalStore(subscribe, getSnapshot, getServerSnapshot);
}
