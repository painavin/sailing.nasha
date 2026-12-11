// The public half of /where-we-are: the Map, Passage and Play cards for everyone who is not crew, built from the stored
// public passages (a delay, a hold-back and the latest leg withheld on the server, unless the Owner has switched the rules
// off: docs/guides/public-passages.md).
// It fetches only /api/public/passages and the anonymous basemap token: no tracks, no latest GPS fix, no crew route. No Live
// card and no marker for where the boat is. It fills the same grid slots and frames as the crew cards (layout.ts).
import { useEffect, useMemo, useState, useSyncExternalStore } from 'react';
import { createApiClient } from '../../api/client';
import { createRequestScope } from '../../api/resilient-fetch';
import type { BasemapAccess } from '../map/basemap-access';
import { sharedBasemapAccess } from '../map/basemap-warm';
import { currentTheme, watchTheme } from '../map/theme-watch';
import TrackMap from '../map/TrackMap';
import { MAP_SETUP_FAILED } from '../map/tracks-api';
import type { MapMarker, MapTheme, TrackCollection } from '../map/types';
import { useRenewedBasemap } from '../map/use-renewed-basemap';
import { MapErrorBoundary } from './MapErrorBoundary';
import { FRAME, PUBLIC_CARDS_ATTRIBUTE, SLOT } from './layout';
import { PassageCard } from './PassageCard';
import { pickFromMap, pickFromRow, PICK_A_PASSAGE, resolveSelected, type Pick } from './selection';
import { PlayCard } from './PlayCard';
import { motionAt, pointsOf } from './playback';
import { fetchPublicPassages } from './public-api';
import { useWrapperShown } from './use-shown';
import { usePlayer } from './use-player';

type State =
  | { phase: 'loading' }
  | { phase: 'failed'; message: string }
  | { phase: 'empty' }
  // The passages are shown even when the map could not be set up (basemap null).
  | {
      phase: 'ready';
      tracks: TrackCollection;
      rulesOff: boolean;
      basemap: BasemapAccess | null;
    };

export const NO_PUBLIC_PASSAGES = 'No public passages yet.';
const LOADING = 'Loading the passages…';
const FAILED = 'The past passages could not be loaded. Try again in a moment.';
// Public times are shown in UTC: the boat's own zone comes from settings that are not public.
const PUBLIC_ZONE = 'UTC';

function useTheme(): MapTheme {
  return useSyncExternalStore(
    watchTheme,
    () =>
      currentTheme(
        document.documentElement,
        window.matchMedia('(prefers-color-scheme: dark)').matches,
      ),
    () => 'light',
  );
}

function usePublicData(shown: boolean): State {
  const [state, setState] = useState<State>({ phase: 'loading' });
  useEffect(() => {
    if (!shown) {
      return undefined;
    }
    const scope = createRequestScope();
    const client = createApiClient(scope);
    void (async () => {
      const passages = await fetchPublicPassages(client);
      if (!passages.ok) {
        if (passages.aborted !== true) {
          setState({ phase: 'failed', message: FAILED });
        }
        return;
      }
      if (passages.data.features.length === 0) {
        setState({ phase: 'empty' });
        return;
      }
      // Nothing to draw, nothing to fetch: the basemap token is asked for only when there is a passage to show.
      const basemap = await sharedBasemapAccess(client);
      if (!basemap.ok && basemap.aborted === true) {
        return;
      }
      setState({
        phase: 'ready',
        tracks: passages.data,
        rulesOff: passages.data.privacyRulesOff,
        basemap: basemap.ok ? basemap.data : null,
      });
    })();
    return () => {
      scope.abortAll();
    };
  }, [shown]);
  return state;
}

export default function WherePublic() {
  const state = usePublicData(useWrapperShown(PUBLIC_CARDS_ATTRIBUTE));
  const theme = useTheme();
  const ready = state.phase === 'ready' ? state : null;
  const legs = useMemo(() => ready?.tracks.features ?? [], [ready]);
  const [pick, setPick] = useState<Pick>(undefined);
  // The newest public passage is open on arrival; a second click on it puts it away (see selection.ts).
  const selected = resolveSelected(legs, pick);
  const [colourBySpeed, setColourBySpeed] = useState(false);
  const points = useMemo(() => (selected === null ? [] : pointsOf(selected)), [selected]);
  const startMs = points[0]?.tMs ?? 0;
  const endMs = points[points.length - 1]?.tMs ?? 0;
  const player = usePlayer(startMs, endMs);
  const motion = motionAt(points, player.timeMs);
  const basemap = useRenewedBasemap(ready?.basemap ?? null);
  const rulesOff = ready?.rulesOff === true;
  const mapSetupFailed = ready !== null && ready.basemap === null;

  const markers: MapMarker[] = [];
  if ((player.playing || player.timeMs > startMs) && motion !== null) {
    markers.push({ id: 'playhead', kind: 'playhead', lon: motion.lon, lat: motion.lat });
  }

  const message =
    state.phase === 'loading'
      ? LOADING
      : state.phase === 'failed'
        ? state.message
        : state.phase === 'empty'
          ? NO_PUBLIC_PASSAGES
          : null;

  return (
    <>
      <div className={SLOT.map}>
        <div className={FRAME.map}>
          {ready !== null && basemap !== null && (
            <MapErrorBoundary>
              <TrackMap
                bare
                fill
                popups={false}
                tracks={ready.tracks}
                selectedId={selected?.id ?? null}
                onSelect={(id) => {
                  setPick(pickFromMap(id));
                }}
                theme={theme}
                basemapUrl={basemap.baseUrl}
                basemapToken={basemap.token}
                basemapTilesFile={basemap.tilesFile}
                timeZone={PUBLIC_ZONE}
                markers={markers}
                colorBy={colourBySpeed ? 'speed' : 'none'}
                label={
                  rulesOff
                    ? 'Map of every passage, including the one in progress. The Passages list has the same passages.'
                    : 'Map of past passages, shared after a delay. The Past passages list has the same passages.'
                }
              />
            </MapErrorBoundary>
          )}
          {mapSetupFailed && (
            <p
              role="alert"
              className="absolute inset-x-3 top-3 rounded-xl border border-line bg-surface p-3 text-sm"
            >
              {MAP_SETUP_FAILED} The list of passages still works.
            </p>
          )}
          {ready === null && message !== null && (
            <p
              role={state.phase === 'failed' ? 'alert' : 'status'}
              className="absolute inset-x-3 top-3 rounded-xl border border-line bg-surface p-3 text-sm text-ink-muted"
            >
              {message}
            </p>
          )}
          <p className="pointer-events-none absolute bottom-10 left-3 rounded-full border border-line bg-surface px-3 py-1 text-xs font-bold tracking-wider uppercase">
            {rulesOff
              ? 'Public: every passage, including the current one'
              : 'Public: past passages, delayed'}
          </p>
        </div>
      </div>
      <div className={SLOT.passage}>
        <PassageCard
          heading={rulesOff ? 'Passages' : 'Past passages'}
          legs={legs}
          selectedId={selected?.id ?? null}
          onSelect={(id) => {
            setPick(pickFromRow(selected?.id ?? null, id));
          }}
          timeZone={PUBLIC_ZONE}
          message={message}
          messageRole={state.phase === 'failed' ? 'alert' : 'status'}
        />
      </div>
      <div className={SLOT.play}>
        <PlayCard
          title={
            selected === null ? 'No passage' : `Leg ${(selected.properties.legIdx + 1).toString()}`
          }
          startMs={startMs}
          endMs={endMs}
          player={player}
          motion={motion}
          colourBySpeed={colourBySpeed}
          onColourBySpeed={setColourBySpeed}
          timeZone={PUBLIC_ZONE}
          message={
            selected === null
              ? legs.length > 0
                ? PICK_A_PASSAGE
                : (message ?? NO_PUBLIC_PASSAGES)
              : null
          }
        />
      </div>
    </>
  );
}
