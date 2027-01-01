/*
 * Module Name
 *
 *      PassageCard.tsx
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      The Passage card: one tall card, one scrolling list of Legs and Stays in
 *      time order, the same for crew and the public.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Each row is a button; the picked one carries aria-current and shows its
// details; clicking it again puts it away. What a visitor lacks is decided by
// the data (no flag, no eye; no radius, no ring) and by the calls the page
// hands in, never here.
import { useId, useReducer, type ReactNode } from 'react';
import {
  formatLegTime,
  formatNights,
  formatStayDuration,
  legTitle,
} from '../map/geo';
import { STAY_KIND_LABEL, stayTitle } from '../map/stay-kind';
import type { StayKind, StayPoint, TrackFeature } from '../map/types';
import { FRAME } from './layout';
import { LoadOlder } from './LoadOlder';
import type { PassageItem } from './passage-items';
import {
  INITIAL_VISIBILITY,
  visibilityReducer,
  type VisibilityOutcome,
} from './passage-visibility';
import {
  boatDay,
  formatDuration,
  formatKnots,
  formatNm,
  formatPosition,
  legStats,
} from './playback';
import {
  INITIAL_LEG_END,
  legEndReducer,
  type LegEndOutcome,
} from './leg-end-api';
import { LegEndButton } from './LegEndButton';
import { StayKindButton } from './StayKindButton';
import type { WhereData } from './where-data';
import { VisibilityButton } from './VisibilityButton';

// The Owner's choice of kind, with what the page knows of a save in flight or a
// failed one.
export interface StayKindControl {
  onChange: (id: string, kind: StayKind) => void;
  pending: { id: string; kind: StayKind } | null;
  failed: { id: string; message: string } | null;
}

interface Props {
  items: readonly PassageItem[];
  selectedId: string | null;
  onSelect: (id: string) => void;
  timeZone: string;
  // The card's title: Passages for crew, Past passages for the public (with or
  // without the delay).
  heading?: string;
  // Shown instead of the list when there is nothing: "Loading…", a failure, or
  // "no track for this period".
  message?: ReactNode;
  messageRole?: 'status' | 'alert';
  // The Owner's hide/show call. Absent for everyone else: then no card has an
  // eye. A card also needs the server's publicVisible flag, which only the
  // Owner is sent.
  onSetVisible?: (id: string, visible: boolean) => Promise<VisibilityOutcome>;
  // The Owner's kind call. Absent for everyone else: then a Stay's kind is
  // plain text.
  stayKind?: StayKindControl;
  // The Owner's end-of-Leg call. Absent for everyone else: then no Leg has
  // the button. Only the newest Leg is offered it.
  onSetLegEnded?: (id: string, ended: boolean) => Promise<LegEndOutcome>;
  // The crew's log comes a page at a time: the control for the next older page,
  // or the note that the page loads no more.
  older?: WhereData['older'];
}

const DETAIL_LABEL =
  'text-xs font-semibold tracking-wide text-ink-muted uppercase';

function Detail({
  label,
  value,
  wide,
}: {
  label: string;
  value: string;
  wide?: boolean;
}) {
  return (
    <div className={wide === true ? 'col-span-2' : undefined}>
      <dt className={DETAIL_LABEL}>{label}</dt>
      <dd className="text-lg font-semibold tabular-nums">{value}</dd>
    </div>
  );
}

// The eye sits at the right end of the From and To lines, so they keep clear of
// it.
function FromTo({
  startedAt,
  endedAt,
  timeZone,
  eye,
}: {
  startedAt: string;
  endedAt: string;
  timeZone: string;
  eye: boolean;
}) {
  return (
    <p
      className={`mt-3 border-t border-line pt-2 text-sm text-ink-muted ${eye ? 'pr-12' : ''}`}
    >
      From {formatLegTime(startedAt, timeZone)}
      <br />
      To {formatLegTime(endedAt, timeZone)}
    </p>
  );
}

function LegDetails({
  feature,
  timeZone,
  eye,
}: {
  feature: TrackFeature;
  timeZone: string;
  eye: boolean;
}) {
  const stats = legStats(feature);
  return (
    <>
      <dl className="mt-3 grid grid-cols-2 gap-x-4 gap-y-3">
        <Detail label="Distance" value={formatNm(stats.distanceNm)} />
        <Detail label="Duration" value={formatDuration(stats.hours)} />
        <Detail label="Average" value={formatKnots(stats.averageKn)} />
      </dl>
      <FromTo
        startedAt={feature.properties.startedAt}
        endedAt={feature.properties.endedAt}
        timeZone={timeZone}
        eye={eye}
      />
    </>
  );
}

function StayDetails({
  stay,
  timeZone,
  eye,
}: {
  stay: StayPoint;
  timeZone: string;
  eye: boolean;
}) {
  const duration = formatStayDuration(stay.startedAt, stay.endedAt);
  return (
    <>
      <dl className="mt-3 grid grid-cols-2 gap-x-4 gap-y-3">
        {stay.nights !== undefined && stay.kind !== 'LaidUp' && (
          <Detail label="Nights" value={stay.nights.toString()} />
        )}
        {duration !== '' && <Detail label="Duration" value={duration} />}
        <Detail
          label="Position"
          value={formatPosition(stay.lat, stay.lon)}
          wide
        />
      </dl>
      <FromTo
        startedAt={stay.startedAt}
        endedAt={stay.endedAt}
        timeZone={timeZone}
        eye={eye}
      />
    </>
  );
}

// Ended by hand, still growing, or neither (a closed Leg has no button).
function endedOf(feature: TrackFeature): boolean | undefined {
  const { endedByOwner, open } = feature.properties;
  return endedByOwner === true ? true : open === true ? false : undefined;
}

export function legSummaryLine(
  feature: TrackFeature,
  timeZone: string,
): string {
  const stats = legStats(feature);
  return `${boatDay(feature.properties.startedAt, timeZone)} → ${boatDay(feature.properties.endedAt, timeZone)} · ${formatNm(stats.distanceNm)} · ${formatDuration(stats.hours)}`;
}

export function staySummaryLine(stay: StayPoint, timeZone: string): string {
  const parts = [
    STAY_KIND_LABEL[stay.kind],
    `${boatDay(stay.startedAt, timeZone)} → ${boatDay(stay.endedAt, timeZone)}`,
  ];
  // A Laid up Stay has no night count: a year in a marina is not a year of
  // nights.
  if (stay.nights !== undefined && stay.kind !== 'LaidUp') {
    parts.push(formatNights(stay.nights));
  }
  return parts.join(' · ');
}

export function PassageCard({
  items,
  selectedId,
  onSelect,
  timeZone,
  heading = 'Passages',
  message = null,
  messageRole = 'status',
  onSetVisible,
  stayKind,
  onSetLegEnded,
  older,
}: Props) {
  const [legEnd, legEndDispatch] = useReducer(legEndReducer, INITIAL_LEG_END);
  const toggleLegEnd = (id: string, nowEnded: boolean) => {
    if (onSetLegEnded === undefined || legEnd.pendingId !== null) {
      return;
    }
    legEndDispatch({ type: 'start', id });
    void onSetLegEnded(id, !nowEnded).then((outcome) => {
      legEndDispatch(
        outcome.ok
          ? { type: 'done', id, ended: outcome.ended }
          : { type: 'failed', id, message: outcome.message },
      );
    });
  };
  // Only the newest Leg may be ended by hand; a later Leg takes it away.
  const newestLegId = items.findLast((item) => item.type === 'leg')?.id;
  const [visibility, dispatch] = useReducer(
    visibilityReducer,
    INITIAL_VISIBILITY,
  );
  const toggle = (id: string, nowVisible: boolean) => {
    if (onSetVisible === undefined || visibility.pendingId !== null) {
      return;
    }
    dispatch({ type: 'start', id });
    void onSetVisible(id, !nowVisible).then((outcome) => {
      dispatch(
        outcome.ok
          ? { type: 'done', id, visible: outcome.visible }
          : { type: 'failed', id, message: outcome.message },
      );
    });
  };
  // useId: the crew and the public cards are both in the page (one hidden), so
  // a fixed id would be a duplicate.
  const headingId = useId();
  return (
    <section
      aria-labelledby={headingId}
      data-card="passages"
      className={FRAME.passage}
    >
      <div className="flex items-baseline justify-between gap-2 px-4 pt-4 pb-3">
        <h2 id={headingId} className="eyebrow text-ink-muted">
          {heading}
        </h2>
      </div>
      <div className="min-h-0 flex-1 overflow-y-auto px-3 pb-3">
        {message !== null && (
          <p
            role={messageRole}
            className="rounded-xl border border-line p-3 text-sm text-ink-muted"
          >
            {message}
          </p>
        )}
        <ul className="space-y-2">
          {items
            .slice()
            .reverse()
            .map((item) => {
              const selected = item.id === selectedId;
              // Only the Owner is sent the flag; the server's last answer wins
              // over what the page loaded with.
              const loaded =
                item.type === 'leg'
                  ? item.feature.properties.publicVisible
                  : item.stay.publicVisible;
              const publicVisible = visibility.confirmed[item.id] ?? loaded;
              const showEye =
                onSetVisible !== undefined && publicVisible !== undefined;
              const failed =
                visibility.failed?.id === item.id
                  ? visibility.failed.message
                  : null;
              // The kind choice belongs to the Owner, who is the one sent the
              // flag; the same signal as the eye.
              const choosesKind =
                item.type === 'stay' &&
                stayKind !== undefined &&
                item.stay.publicVisible !== undefined;
              const kindFailed =
                stayKind?.failed?.id === item.id
                  ? stayKind.failed.message
                  : null;
              const kindPending =
                stayKind?.pending?.id === item.id
                  ? stayKind.pending.kind
                  : null;
              // The Owner's signal is the flag, as for the eye; the server says
              // whether this Leg is still growing or was ended by hand.
              const legEnded =
                item.type === 'leg' && item.id === newestLegId
                  ? (legEnd.confirmed[item.id] ?? endedOf(item.feature))
                  : undefined;
              const endsLeg =
                onSetLegEnded !== undefined &&
                publicVisible !== undefined &&
                legEnded !== undefined;
              const legEndFailed =
                legEnd.failed?.id === item.id ? legEnd.failed.message : null;
              return (
                <li key={item.id} className="relative" data-passage={item.type}>
                  <button
                    type="button"
                    aria-current={selected ? 'true' : undefined}
                    onClick={() => {
                      onSelect(item.id);
                    }}
                    className={`w-full rounded-2xl border p-3 text-left ${showEye && !selected ? 'pb-14' : ''} focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-accent ${selected ? 'border-ink bg-page' : 'border-line hover:border-ink-muted'}`}
                  >
                    <span className="flex items-baseline justify-between gap-2">
                      <span className="font-semibold">
                        {item.type === 'leg'
                          ? legTitle(item.feature)
                          : stayTitle(item.stay)}
                      </span>
                      <span className="text-sm text-ink-muted tabular-nums">
                        {boatDay(item.startedAt, timeZone)}
                      </span>
                    </span>
                    <span className="mt-0.5 block text-sm text-ink-muted">
                      {item.type === 'leg'
                        ? legSummaryLine(item.feature, timeZone)
                        : staySummaryLine(item.stay, timeZone)}
                    </span>
                    {selected &&
                      (item.type === 'leg' ? (
                        <LegDetails
                          feature={item.feature}
                          timeZone={timeZone}
                          eye={showEye}
                        />
                      ) : (
                        <StayDetails
                          stay={item.stay}
                          timeZone={timeZone}
                          eye={showEye}
                        />
                      ))}
                  </button>
                  {choosesKind && (
                    <StayKindButton
                      stayId={item.id}
                      kind={item.stay.kind}
                      pendingKind={kindPending}
                      onChange={(kind) => {
                        stayKind.onChange(item.id, kind);
                      }}
                    />
                  )}
                  {endsLeg && (
                    <LegEndButton
                      ended={legEnded}
                      pending={legEnd.pendingId === item.id}
                      onToggle={() => {
                        toggleLegEnd(item.id, legEnded);
                      }}
                    />
                  )}
                  {showEye && (
                    <VisibilityButton
                      visible={publicVisible}
                      pending={visibility.pendingId === item.id}
                      onToggle={() => {
                        toggle(item.id, publicVisible);
                      }}
                    />
                  )}
                  {failed !== null && (
                    <p role="alert" className="mt-1 px-1 text-sm text-ink">
                      {failed}
                    </p>
                  )}
                  {legEndFailed !== null && (
                    <p role="alert" className="mt-1 px-1 text-sm text-ink">
                      {legEndFailed}
                    </p>
                  )}
                  {kindFailed !== null && (
                    <p role="alert" className="mt-1 px-1 text-sm text-ink">
                      {kindFailed}
                    </p>
                  )}
                </li>
              );
            })}
        </ul>
        <LoadOlder older={older} />
      </div>
    </section>
  );
}
