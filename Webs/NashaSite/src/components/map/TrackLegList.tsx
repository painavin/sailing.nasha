/*
 * Module Name
 *
 *      TrackLegList.tsx
 *
 * Reference
 *
 *      docs/architecture/site/accessibility-and-performance.md section 1
 *
 * Abstract
 *
 *      The text alternative to the map: every leg as a button with its start,
 *      end and distance.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// It also drives selection, so a keyboard or screen-reader user does everything
// a pointer user can (WCAG 2.2 AA, accessibility-and-performance section 1).
import { useId } from 'react';
import { formatDistance, formatLegTime, legTitle } from './geo';
import type { TrackCollection } from './types';

interface Props {
  tracks: TrackCollection;
  selectedId: string | null;
  onSelect: (id: string | null) => void;
  timeZone: string;
}

export function TrackLegList({
  tracks,
  selectedId,
  onSelect,
  timeZone,
}: Props) {
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="mt-4">
      <h3 id={headingId} className="text-base font-semibold">
        Legs on the map
      </h3>
      <ol className="mt-2 grid gap-2">
        {tracks.features.map((feature) => {
          const selected = feature.id === selectedId;
          const distance = formatDistance(feature.properties.distanceM);
          return (
            <li key={feature.id}>
              <button
                type="button"
                aria-pressed={selected}
                onClick={() => {
                  onSelect(selected ? null : feature.id);
                }}
                className="w-full rounded-xl border border-line bg-surface px-4 py-2.5 text-left text-ink hover:border-accent focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-accent aria-pressed:border-accent aria-pressed:bg-nasha-mist aria-pressed:text-nasha-navy dark:aria-pressed:bg-nasha-slate dark:aria-pressed:text-nasha-mist"
              >
                <span className="font-semibold">{legTitle(feature)}</span>
                <span className="block text-sm">
                  From {formatLegTime(feature.properties.startedAt, timeZone)}
                </span>
                <span className="block text-sm">
                  To {formatLegTime(feature.properties.endedAt, timeZone)}
                  {distance === null ? '' : ` · ${distance}`}
                </span>
              </button>
            </li>
          );
        })}
      </ol>
    </section>
  );
}
