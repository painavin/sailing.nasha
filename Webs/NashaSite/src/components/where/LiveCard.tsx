/*
 * Module Name
 *
 *      LiveCard.tsx
 *
 * Abstract
 *
 *      The Live card, laid over the map's top-left corner. There is no live
 *      feed yet, so it says "Last known GPS fix" with the time and age, and the
 *      speed, course and heading worked out from the last two points.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Always an opaque navy panel, so its text does not depend on the basemap
// behind it. Collapses to a one-line strip.
import {
  boatTime,
  formatAge,
  formatDegrees,
  formatKnots,
  formatPosition,
  type Motion,
} from './playback';
import type { LatestGpsFix } from './latest-api';

interface Props {
  gpsFix: LatestGpsFix | null;
  // From the last two points of the newest leg, when that leg ends at the
  // GPS fix; otherwise null.
  motion: Motion | null;
  nowMs: number;
  open: boolean;
  onOpenChange: (open: boolean) => void;
  onFollow: () => void;
  narrow: boolean;
  timeZone: string;
  // Why there is no GPS fix to show: still loading, or the boat has sent none.
  emptyText: string;
  // The season timelapse shows the GPS fix at the played point, not the last
  // known one: no age, and the labels say so.
  replay?: boolean;
  // A toggle (aria-pressed) when given: the season timelapse's Follow keeps the
  // map on the played point. Absent: a plain button.
  following?: boolean;
}

function Readout({
  label,
  value,
  wide = false,
}: {
  label: string;
  value: string;
  wide?: boolean;
}) {
  return (
    <div className={wide ? 'col-span-3' : undefined}>
      <div className="text-xs font-semibold tracking-wide text-nasha-fog uppercase">
        {label}
      </div>
      <div
        className={`font-semibold text-white tabular-nums ${wide ? 'text-base' : 'text-xl'}`}
      >
        {value}
      </div>
    </div>
  );
}

export function LiveCard({
  gpsFix,
  motion,
  nowMs,
  open,
  onOpenChange,
  onFollow,
  narrow,
  timeZone,
  emptyText,
  replay = false,
  following,
}: Props) {
  const label = replay ? 'GPS fix at the played point' : 'Last known GPS fix';
  const base =
    'absolute top-3 left-3 z-10 rounded-2xl border border-white/25 bg-nasha-navy text-nasha-mist shadow-xl';
  const toggle = (
    <button
      type="button"
      onClick={() => {
        onOpenChange(!open);
      }}
      aria-expanded={open}
      aria-label={
        open
          ? `Collapse the ${label.toLowerCase()} panel`
          : `Expand the ${label.toLowerCase()} panel`
      }
      className="grid size-8 shrink-0 place-items-center rounded-full border border-nasha-fog text-white focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-white"
    >
      <svg
        viewBox="0 0 24 24"
        className={`size-4 transition-transform motion-reduce:transition-none ${open ? '' : 'rotate-180'}`}
        fill="none"
        stroke="currentColor"
        strokeWidth="2.5"
        strokeLinecap="round"
        aria-hidden="true"
      >
        <path d="m6 15 6-6 6 6" />
      </svg>
    </button>
  );
  const age =
    gpsFix === null || replay
      ? null
      : formatAge(nowMs - Date.parse(gpsFix.time));
  if (!open) {
    return (
      <section
        aria-label={label}
        className={`${base} flex items-center gap-3 py-1.5 pr-2 pl-4 text-sm ${narrow ? 'right-14' : ''}`}
      >
        <span className="min-w-0 flex-1 truncate font-semibold text-white">
          {gpsFix === null
            ? emptyText
            : `${replay ? boatTime(Date.parse(gpsFix.time), timeZone) : `Last GPS fix ${age ?? ''}`} · ${formatKnots(motion?.speedKn ?? null)} · ${formatDegrees(motion?.courseDeg ?? null)}`}
        </span>
        {toggle}
      </section>
    );
  }
  return (
    <section
      aria-label={label}
      className={`${base} p-3.5 ${narrow ? 'right-14' : 'w-[21rem]'}`}
    >
      <div className="flex items-center justify-between gap-2">
        <div>
          <p className="eyebrow text-nasha-teal-light">
            {replay ? 'Voyage replay · GPS fix' : 'Last GPS fix'}
          </p>
          <p className="mt-0.5 text-sm text-white">
            {gpsFix === null
              ? emptyText
              : replay
                ? boatTime(Date.parse(gpsFix.time), timeZone)
                : `${boatTime(Date.parse(gpsFix.time), timeZone)} · ${age ?? ''}`}
          </p>
        </div>
        <div className="flex items-center gap-2">
          {gpsFix !== null && (
            <button
              type="button"
              onClick={onFollow}
              {...(following === undefined
                ? {}
                : { 'aria-pressed': following })}
              className={`rounded-full px-3 py-1 text-sm font-semibold focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-white ${following === true ? 'border border-white bg-transparent text-white' : 'bg-white text-nasha-navy'}`}
            >
              Follow
            </button>
          )}
          {toggle}
        </div>
      </div>
      {gpsFix !== null && (
        <div className="mt-3 grid grid-cols-3 gap-x-4 gap-y-2.5">
          <Readout
            label="Position"
            value={formatPosition(gpsFix.lat, gpsFix.lon)}
            wide
          />
          <Readout label="Speed" value={formatKnots(motion?.speedKn ?? null)} />
          <Readout
            label="Course"
            value={formatDegrees(motion?.courseDeg ?? null)}
          />
          <Readout
            label="Heading"
            value={formatDegrees(motion?.courseDeg ?? null)}
          />
        </div>
      )}
    </section>
  );
}
