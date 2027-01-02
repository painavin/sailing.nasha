/*
 * Module Name
 *
 *      ScrollBox.tsx
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md
 *
 * Abstract
 *
 *      The bounded, keyboard-focusable box a list that loads in parts scrolls
 *      inside, so loading more rows never makes the page longer. Shared by the
 *      logbook home list and the inventory table; the MoreControl inside it
 *      is given the same ref as its `root`.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { ReactNode, RefObject } from 'react';

interface ScrollBoxProps {
  // The box itself, for the MoreControl's observer.
  boxRef: RefObject<HTMLDivElement | null>;
  // What screen readers hear for the region.
  label: string;
  children: ReactNode;
}

export function ScrollBox({ boxRef, label, children }: ScrollBoxProps) {
  return (
    <div
      ref={boxRef}
      role="region"
      aria-label={`${label}, scrolls`}
      tabIndex={0}
      className="lb-scroll"
    >
      {children}
    </div>
  );
}
