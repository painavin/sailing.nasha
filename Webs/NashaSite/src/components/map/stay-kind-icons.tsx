/*
 * Module Name
 *
 *      stay-kind-icons.tsx
 *
 * Abstract
 *
 *      The Stay kinds as small line icons, in the eye button's style (24 grid,
 *      2 px round strokes, currentColor so they follow the theme). Decorative:
 *      the words always sit beside or in the name of whatever shows one.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Kept apart so the map markers can use the same drawings later.
import type { ReactNode } from 'react';
import type { StayKind } from './types';

const PATHS: Record<StayKind, ReactNode> = {
  // A ring at the top, a shaft with its stock, and the curved arms with their
  // flukes.
  Anchor: (
    <>
      <circle cx="12" cy="5" r="2" />
      <path d="M12 7v13" />
      <path d="M8.5 10.5h7" />
      <path d="M5 13v1a7 7 0 0 0 14 0v-1" />
    </>
  ),
  // A mooring buoy: the ball with its band, the line down and the block on the
  // bottom.
  Mooring: (
    <>
      <circle cx="12" cy="8" r="5" />
      <path d="M7.4 8h9.2" />
      <path d="M12 13v6" />
      <path d="M8.5 20h7" />
    </>
  ),
  // A sailboat tied up beside a pier: hull, mast and sail, and the pier's deck
  // on two posts.
  Marina: (
    <>
      <path d="M3 16h11l-2 3.5H5Z" />
      <path d="M8.5 16V4" />
      <path d="M8.5 5.5 13 14H8.5" />
      <path d="M16.5 11.5h5" />
      <path d="M17.5 11.5V21" />
      <path d="M20.5 11.5V21" />
    </>
  ),
  // A boat laid up ashore: the hull on two stands over the ground line.
  LaidUp: (
    <>
      <path d="M3 13h18l-3 4.5H6Z" />
      <path d="M8 17.5V21" />
      <path d="M16 17.5V21" />
      <path d="M2 21h20" />
      <path d="M12 13V5" />
    </>
  ),
};

export function StayKindIcon({
  kind,
  size = 18,
}: {
  kind: StayKind;
  size?: number;
}) {
  return (
    <svg
      viewBox="0 0 24 24"
      width={size}
      height={size}
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      focusable="false"
      data-stay-kind-icon={kind}
    >
      {PATHS[kind]}
    </svg>
  );
}
