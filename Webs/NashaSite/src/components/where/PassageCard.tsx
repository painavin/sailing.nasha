// The Passage card: one tall card, one scrolling list of passages (a passage is a leg until stored passages exist).
// Each row is a button; the picked one carries aria-current and shows its stats; clicking it again puts it away. Nights at anchor and stays are not
// shown: that data does not exist yet.
import { useId, useReducer, type ReactNode } from 'react';
import { formatLegTime, legTitle } from '../map/geo';
import type { TrackFeature } from '../map/types';
import { FRAME } from './layout';
import {
  INITIAL_VISIBILITY,
  visibilityReducer,
  type VisibilityOutcome,
} from './passage-visibility';
import { boatDay, formatDuration, formatKnots, formatNm, legStats } from './playback';
import { VisibilityButton } from './VisibilityButton';

interface Props {
  legs: readonly TrackFeature[];
  selectedId: string | null;
  onSelect: (id: string) => void;
  timeZone: string;
  // The card's title: Passages for crew, Past passages for the public.
  heading?: string;
  // Shown instead of the list when there are no legs: "Loading…", a failure, or "no track for this period".
  message?: ReactNode;
  messageRole?: 'status' | 'alert';
  // The Owner's hide/show call (S5). Absent for everyone else: then no card has an eye. A card also needs the server's
  // publicVisible flag, which only the Owner is sent.
  onSetVisible?: (id: string, visible: boolean) => Promise<VisibilityOutcome>;
}

// The eye sits at the right end of the From and To lines, so they keep clear of it.
function StatGrid({
  feature,
  timeZone,
  eye,
}: {
  feature: TrackFeature;
  timeZone: string;
  eye: boolean;
}) {
  const stats = legStats(feature);
  const items: [string, string][] = [
    ['Distance', formatNm(stats.distanceNm)],
    ['Duration', formatDuration(stats.hours)],
    ['Average', formatKnots(stats.averageKn)],
  ];
  return (
    <>
      <dl className="mt-3 grid grid-cols-2 gap-x-4 gap-y-3">
        {items.map(([label, value]) => (
          <div key={label}>
            <dt className="text-xs font-semibold tracking-wide text-ink-muted uppercase">
              {label}
            </dt>
            <dd className="text-lg font-semibold tabular-nums">{value}</dd>
          </div>
        ))}
      </dl>
      <p className={`mt-3 border-t border-line pt-2 text-sm text-ink-muted ${eye ? 'pr-12' : ''}`}>
        From {formatLegTime(feature.properties.startedAt, timeZone)}
        <br />
        To {formatLegTime(feature.properties.endedAt, timeZone)}
      </p>
    </>
  );
}

export function PassageCard({
  legs,
  selectedId,
  onSelect,
  timeZone,
  heading = 'Passages',
  message = null,
  messageRole = 'status',
  onSetVisible,
}: Props) {
  const [visibility, dispatch] = useReducer(visibilityReducer, INITIAL_VISIBILITY);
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
  // useId: the crew and the public cards are both in the page (one hidden), so a fixed id would be a duplicate.
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} data-card="passages" className={FRAME.passage}>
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
          {legs
            .slice()
            .reverse()
            .map((feature) => {
              const selected = feature.id === selectedId;
              const stats = legStats(feature);
              // Only the Owner is sent the flag; the server's last answer wins over what the page loaded with.
              const loaded = feature.properties.publicVisible;
              const publicVisible = visibility.confirmed[feature.id] ?? loaded;
              const showEye = onSetVisible !== undefined && publicVisible !== undefined;
              const failed =
                visibility.failed?.id === feature.id ? visibility.failed.message : null;
              return (
                <li key={feature.id} className="relative">
                  <button
                    type="button"
                    aria-current={selected ? 'true' : undefined}
                    onClick={() => {
                      onSelect(feature.id);
                    }}
                    className={`w-full rounded-2xl border p-3 text-left ${showEye && !selected ? 'pb-14' : ''} focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-accent ${selected ? 'border-ink bg-page' : 'border-line hover:border-ink-muted'}`}
                  >
                    <span className="flex items-baseline justify-between gap-2">
                      <span className="font-semibold">{legTitle(feature)}</span>
                      <span className="text-sm text-ink-muted tabular-nums">
                        {boatDay(feature.properties.startedAt, timeZone)}
                      </span>
                    </span>
                    <span className="mt-0.5 block text-sm text-ink-muted">
                      {boatDay(feature.properties.startedAt, timeZone)} →{' '}
                      {boatDay(feature.properties.endedAt, timeZone)} · {formatNm(stats.distanceNm)}{' '}
                      · {formatDuration(stats.hours)}
                    </span>
                    {selected && <StatGrid feature={feature} timeZone={timeZone} eye={showEye} />}
                  </button>
                  {showEye && (
                    <VisibilityButton
                      visible={publicVisible}
                      pending={visibility.pendingId === feature.id}
                      onToggle={() => {
                        toggle(feature.id, publicVisible);
                      }}
                    />
                  )}
                  {failed !== null && (
                    <p role="alert" className="mt-1 px-1 text-sm text-ink">
                      {failed}
                    </p>
                  )}
                </li>
              );
            })}
        </ul>
      </div>
    </section>
  );
}
