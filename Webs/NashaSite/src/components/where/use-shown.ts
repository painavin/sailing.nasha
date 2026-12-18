/*
 * Module Name
 *
 *      use-shown.ts
 *
 * Abstract
 *
 *      Whether the page has shown a wrapper that the roles check can hide.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The crew cards and the public cards each sit in one; an island fetches
// nothing until its wrapper is shown, so a visitor never makes a request for
// cards they don't get.
import { useSyncExternalStore } from 'react';

export function useWrapperShown(attribute: string): boolean {
  return useSyncExternalStore(
    (onChange) => {
      const wrapper = document.querySelector(`[${attribute}]`);
      if (wrapper === null) {
        return () => undefined;
      }
      const observer = new MutationObserver(onChange);
      observer.observe(wrapper, {
        attributes: true,
        attributeFilter: ['hidden'],
      });
      return () => {
        observer.disconnect();
      };
    },
    () =>
      document.querySelector<HTMLElement>(`[${attribute}]`)?.hidden === false,
    () => false,
  );
}
