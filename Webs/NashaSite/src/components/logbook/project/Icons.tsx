/*
 * Module Name
 *
 *      Icons.tsx
 *
 * Abstract
 *
 *      Inline SVG icons from prototype D. Each is decorative (aria-hidden): the
 *      text beside it carries the meaning.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { ReactNode } from 'react';

export type IconName =
  | 'planned'
  | 'progress'
  | 'paused'
  | 'complete'
  | 'cancelled'
  | 'flag'
  | 'alert'
  | 'box'
  | 'boxHalf'
  | 'boxBlocked'
  | 'boxDone'
  | 'lock'
  | 'back'
  | 'close'
  | 'chevron'
  | 'sort'
  | 'up'
  | 'down'
  | 'calendar'
  | 'doc'
  | 'clip'
  | 'plus'
  | 'shield'
  | 'camera'
  | 'photo'
  | 'pencil'
  | 'trash'
  | 'link'
  | 'external'
  | 'play'
  | 'pin';

const ring = (
  <circle
    cx="8"
    cy="8"
    r="6"
    fill="none"
    stroke="currentColor"
    strokeWidth="2"
  />
);
const box = (
  <rect
    x="2"
    y="2"
    width="12"
    height="12"
    rx="2.5"
    fill="none"
    stroke="currentColor"
    strokeWidth="1.8"
  />
);
const line = {
  fill: 'none',
  stroke: 'currentColor',
  strokeWidth: 2,
  strokeLinecap: 'round',
  strokeLinejoin: 'round',
} as const;

const SHAPES: Record<IconName, ReactNode> = {
  planned: ring,
  progress: (
    <>
      {ring}
      <path d="M8 2a6 6 0 0 1 0 12z" fill="currentColor" />
    </>
  ),
  paused: (
    <>
      {ring}
      <path
        d="M6.3 5.2v5.6M9.7 5.2v5.6"
        stroke="currentColor"
        strokeWidth="2"
      />
    </>
  ),
  complete: (
    <>
      <circle cx="8" cy="8" r="7" fill="currentColor" />
      <path d="M4.7 8.3l2.2 2.2 4.4-4.8" className="lb-knock" {...line} />
    </>
  ),
  cancelled: (
    <>
      {ring}
      <path d="M3.8 12.2l8.4-8.4" stroke="currentColor" strokeWidth="2" />
    </>
  ),
  flag: (
    <>
      <path
        d="M3.5 1.5v13"
        stroke="currentColor"
        strokeWidth="2"
        strokeLinecap="round"
      />
      <path d="M4.5 2h9l-2.6 3.6L13.5 9.2h-9z" fill="currentColor" />
    </>
  ),
  alert: (
    <>
      <path d="M8 1.2l7.2 13.3H.8z" fill="currentColor" />
      <path
        d="M8 5.8v4.2M8 11.7v1.2"
        className="lb-knock"
        strokeWidth="1.8"
        strokeLinecap="round"
      />
    </>
  ),
  box,
  boxHalf: (
    <>
      {box}
      <path d="M5 5h3v6H5z" fill="currentColor" />
    </>
  ),
  boxBlocked: (
    <>
      {box}
      <path
        d="M6.2 5.2v5.6M9.8 5.2v5.6"
        stroke="currentColor"
        strokeWidth="1.8"
      />
    </>
  ),
  boxDone: (
    <>
      <rect
        x="1.5"
        y="1.5"
        width="13"
        height="13"
        rx="2.8"
        fill="currentColor"
      />
      <path d="M4.6 8.2l2.3 2.3 4.5-5" className="lb-knock" {...line} />
    </>
  ),
  lock: (
    <>
      <rect
        x="2.5"
        y="7"
        width="11"
        height="7.5"
        rx="1.5"
        fill="currentColor"
      />
      <path
        d="M5 7V5a3 3 0 0 1 6 0v2"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.8"
      />
    </>
  ),
  back: <path d="M10 2.5L4.5 8l5.5 5.5" {...line} />,
  close: (
    <path
      d="M3.5 3.5l9 9M12.5 3.5l-9 9"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
    />
  ),
  chevron: <path d="M6 2.5L11.5 8 6 13.5" {...line} />,
  sort: (
    <path d="M5 6l3-3.5L11 6M5 10l3 3.5 3-3.5" {...line} strokeWidth="1.6" />
  ),
  up: <path d="M4 10l4-4.5 4 4.5" {...line} />,
  down: <path d="M4 6l4 4.5L12 6" {...line} />,
  calendar: (
    <>
      <rect
        x="2"
        y="3"
        width="12"
        height="11"
        rx="2"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.6"
      />
      <path
        d="M2 6.5h12M5.5 1.5v3M10.5 1.5v3"
        stroke="currentColor"
        strokeWidth="1.6"
      />
    </>
  ),
  doc: (
    <>
      <path
        d="M3.5 1.5h6l3 3v10h-9z"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.6"
        strokeLinejoin="round"
      />
      <path
        d="M9.5 1.5v3h3M5.5 8h5M5.5 10.5h5"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.4"
      />
    </>
  ),
  clip: (
    <path
      d="M11.5 7.2L7 11.7a2.6 2.6 0 0 1-3.7-3.7l5-5a1.7 1.7 0 0 1 2.4 2.4L5.9 10.2a.8.8 0 0 1-1.1-1.1L9 4.9"
      {...line}
      strokeWidth="1.5"
    />
  ),
  plus: (
    <path
      d="M8 3v10M3 8h10"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
    />
  ),
  shield: (
    <path
      d="M8 1.5l5.5 2v4.2c0 3.3-2.3 5.8-5.5 6.8-3.2-1-5.5-3.5-5.5-6.8V3.5z"
      fill="currentColor"
    />
  ),
  camera: (
    <g
      fill="none"
      stroke="currentColor"
      strokeWidth="1.2"
      strokeLinejoin="round"
    >
      <path d="M2.7 4.7h2l1.3-1.7h4l1.3 1.7h2a.7.7 0 0 1 .7.7v6.6a.7.7 0 0 1-.7.7H2.7a.7.7 0 0 1-.7-.7V5.4a.7.7 0 0 1 .7-.7z" />
      <circle cx="8" cy="8.7" r="2.5" />
    </g>
  ),
  photo: (
    <g
      fill="none"
      stroke="currentColor"
      strokeWidth="1.2"
      strokeLinejoin="round"
      strokeLinecap="round"
    >
      <rect x="2" y="3" width="12" height="10" rx="1.2" />
      <circle cx="5.7" cy="6.3" r="1.1" />
      <path d="M2.4 12l3.6-3.4 2.6 2.4 2-1.8 3 2.8" />
    </g>
  ),
  pencil: <path d="M10.5 2.5l3 3-8 8H2.5v-3z" {...line} strokeWidth="1.6" />,
  trash: (
    <path
      d="M2.5 4h11M6 4V2.5h4V4M4 4l.7 9.5h6.6L12 4M6.8 6.5v4.5M9.2 6.5v4.5"
      {...line}
      strokeWidth="1.5"
    />
  ),
  link: (
    <path
      d="M6.8 9.2a2.6 2.6 0 0 0 3.7 0l2-2a2.6 2.6 0 0 0-3.7-3.7l-.7.7M9.2 6.8a2.6 2.6 0 0 0-3.7 0l-2 2a2.6 2.6 0 0 0 3.7 3.7l.7-.7"
      {...line}
      strokeWidth="1.5"
    />
  ),
  external: (
    <path
      d="M9.5 2.5h4v4M13.5 2.5L7.5 8.5M12 9.5v4H2.5V4h4"
      {...line}
      strokeWidth="1.5"
    />
  ),
  play: (
    <>
      <rect
        x="1.8"
        y="3.2"
        width="12.4"
        height="9.6"
        rx="2.4"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.5"
      />
      <path d="M6.7 6l3.6 2-3.6 2z" fill="currentColor" />
    </>
  ),
  pin: (
    <>
      <path
        d="M8 14.2s4.8-4.1 4.8-7.6a4.8 4.8 0 0 0-9.6 0c0 3.5 4.8 7.6 4.8 7.6z"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.5"
        strokeLinejoin="round"
      />
      <circle cx="8" cy="6.6" r="1.6" fill="currentColor" />
    </>
  ),
};

export function Icon({
  name,
  className = '',
}: {
  name: IconName;
  className?: string;
}) {
  return (
    <svg
      className={`lb-ic ${className}`}
      viewBox="0 0 16 16"
      aria-hidden="true"
      focusable="false"
    >
      {SHAPES[name]}
    </svg>
  );
}
