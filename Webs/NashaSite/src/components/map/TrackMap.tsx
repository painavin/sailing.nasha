/*
 * Module Name
 *
 *      TrackMap.tsx
 *
 * Reference
 *
 *      docs/architecture/site/where-we-are.md#the-interface
 *
 * Abstract
 *
 *      The island that picks the map implementation. Callers pass GeoJSON and
 *      our own types and get a map plus its text alternative; which library
 *      draws it is one config value, PUBLIC_MAP_PROVIDER (default "maplibre").
 *
 * Author
 *
 *      Navin Pai
 *
 */
// To add a provider: implement TrackMapProps in a new file, then add it to
// PROVIDERS and MapProviderName.
import { lazy, Suspense, type ComponentType } from 'react';
import { TrackLegList } from './TrackLegList';
import type { MapProviderName, TrackMapProps } from './types';

// Lazy, so a provider's library is fetched only on a page that shows a map.
const PROVIDERS: Record<MapProviderName, ComponentType<TrackMapProps>> = {
  maplibre: lazy(() => import('./MapLibreTrackMap')),
};

export function providerFromConfig(
  configured: string | undefined,
): MapProviderName {
  return configured !== undefined && configured in PROVIDERS
    ? (configured as MapProviderName)
    : 'maplibre';
}

export default function TrackMap(props: TrackMapProps) {
  const {
    provider,
    tracks,
    selectedId = null,
    onSelect,
    timeZone = 'UTC',
    bare = false,
    fill = false,
  } = props;
  const Implementation =
    PROVIDERS[
      provider ?? providerFromConfig(import.meta.env.PUBLIC_MAP_PROVIDER)
    ];
  return (
    <div className={fill ? 'h-full' : undefined}>
      <Suspense fallback={<p role="status">Loading the map…</p>}>
        <Implementation {...props} />
      </Suspense>
      {!bare && (
        <>
          <p className="mt-2 text-sm text-ink-muted">
            Click the map, then use the arrow keys to move it and plus and minus
            to zoom. The list below does everything the map does.
          </p>
          <TrackLegList
            tracks={tracks}
            selectedId={selectedId}
            onSelect={(id) => {
              onSelect?.(id);
            }}
            timeZone={timeZone}
          />
        </>
      )}
    </div>
  );
}
