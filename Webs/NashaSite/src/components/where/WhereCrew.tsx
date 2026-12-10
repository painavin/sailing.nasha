// The crew half of /where-we-are: the Map, Passage and Play cards (with the Live card over the map) on real data,
// fetched from the API after sign-in; none of it is built into the page (S6). It renders into the same grid slots and
// frames as the public cards (layout.ts), so nothing moves when the audience is decided.
import { useEffect, useMemo, useState, useSyncExternalStore } from 'react';
import { createApiClient, NASHA_VESSEL } from '../../api/client';
import { createRequestScope } from '../../api/resilient-fetch';
import { createLogbookApi } from '../logbook/data/logbook-api';
import { boatTimeZoneOf } from '../logbook/data/model';
import type { BasemapAccess } from '../map/basemap-access';
import { sharedBasemapAccess } from '../map/basemap-warm';
import { currentTheme, watchTheme } from '../map/theme-watch';
import TrackMap from '../map/TrackMap';
import { failureMessage, fetchTracks, MAP_SETUP_FAILED, rangeFromSearch } from '../map/tracks-api';
import type { Bounds, MapMarker, MapPadding, MapTheme, TrackCollection } from '../map/types';
import { useRenewedBasemap } from '../map/use-renewed-basemap';
import { fetchLatest, windowFor, type LatestFix } from './latest-api';
import { CREW_CARDS_ATTRIBUTE, FRAME, SLOT } from './layout';
import { LiveCard } from './LiveCard';
import { PassageCard } from './PassageCard';
import { PlayCard } from './PlayCard';
import { lastStep, motionAt, pointsOf, type Motion } from './playback';
import { usePlayer } from './use-player';

interface Loaded {
  tracks: TrackCollection;
  latest: LatestFix | null;
  timeZone: string;
  basemap: BasemapAccess;
}
type State =
  { phase: 'loading' } | { phase: 'failed'; message: string } | ({ phase: 'ready' } & Loaded);

const NARROW_QUERY = '(max-width: 1023px)';
// Pixels the fit keeps clear above the track for the Live card: open, or the one-line strip.
const OVERLAY_TOP_OPEN = 190;
const OVERLAY_TOP_STRIP = 70;
const NO_FIX_TEXT = 'No position has been received yet.';
const LOADING_TEXT = 'Loading the last known fix…';
// The age on the Live card is only ever a rough "minutes ago"; once a minute is enough.
const NOW_TICK_MS = 30_000;

function subscribeNarrow(onChange: () => void): () => void {
  const list = window.matchMedia(NARROW_QUERY);
  list.addEventListener('change', onChange);
  return () => {
    list.removeEventListener('change', onChange);
  };
}

function useNarrow(): boolean {
  return useSyncExternalStore(
    subscribeNarrow,
    () => window.matchMedia(NARROW_QUERY).matches,
    () => false,
  );
}

// A timeout chain rather than a repeating timer, which would keep the page out of the back/forward cache.
function useNow(): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    let timer = 0;
    const tick = () => {
      setNow(Date.now());
      timer = window.setTimeout(tick, NOW_TICK_MS);
    };
    timer = window.setTimeout(tick, NOW_TICK_MS);
    return () => {
      window.clearTimeout(timer);
    };
  }, []);
  return now;
}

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

// The page marks the wrapper of these cards and hides it from anyone who is not crew (roles attribute); nothing is
// fetched until it is shown, so a signed-out visitor never makes a position request.
function subscribeShown(onChange: () => void): () => void {
  const wrapper = document.querySelector(`[${CREW_CARDS_ATTRIBUTE}]`);
  if (wrapper === null) {
    return () => undefined;
  }
  const observer = new MutationObserver(onChange);
  observer.observe(wrapper, { attributes: true, attributeFilter: ['hidden'] });
  return () => {
    observer.disconnect();
  };
}

function useShown(): boolean {
  return useSyncExternalStore(
    subscribeShown,
    () => document.querySelector<HTMLElement>(`[${CREW_CARDS_ATTRIBUTE}]`)?.hidden === false,
    () => false,
  );
}

function useWhereData(shown: boolean): State {
  const [state, setState] = useState<State>({ phase: 'loading' });
  useEffect(() => {
    if (!shown) {
      return undefined;
    }
    const scope = createRequestScope();
    const client = createApiClient(scope);
    void (async () => {
      const [latest, settings, basemap] = await Promise.all([
        fetchLatest(client),
        createLogbookApi(client, NASHA_VESSEL).settings(),
        sharedBasemapAccess(client),
      ]);
      if (!latest.ok && latest.aborted === true) {
        return;
      }
      // No fix yet is an answer, not a failure; anything else on the latest call is shown.
      if (!latest.ok && latest.kind !== 'notFound') {
        setState({ phase: 'failed', message: failureMessage(latest) });
        return;
      }
      if (!basemap.ok) {
        if (basemap.aborted !== true) {
          setState({ phase: 'failed', message: MAP_SETUP_FAILED });
        }
        return;
      }
      const newest = latest.ok ? latest.data : null;
      const range = windowFor(rangeFromSearch(window.location.search), newest);
      const tracks = await fetchTracks(client, range);
      if (!tracks.ok) {
        if (tracks.aborted !== true) {
          setState({ phase: 'failed', message: failureMessage(tracks) });
        }
        return;
      }
      setState({
        phase: 'ready',
        tracks: tracks.data,
        latest: newest,
        // The boat's zone (Q3); if the settings can't be read the times say UTC rather than guess.
        timeZone: settings.ok ? boatTimeZoneOf(settings.data) : 'UTC',
        basemap: basemap.data,
      });
    })();
    return () => {
      scope.abortAll();
    };
  }, [shown]);
  return state;
}

// The speed and course at the newest fix, when the newest leg really ends there.
function liveMotion(tracks: TrackCollection, latest: LatestFix | null): Motion | null {
  const leg = tracks.features[tracks.features.length - 1];
  if (leg === undefined || latest === null) {
    return null;
  }
  const lastTime = Date.parse(leg.properties.endedAt);
  return Math.abs(lastTime - Date.parse(latest.time)) <= 1000 ? lastStep(pointsOf(leg)) : null;
}

export default function WhereCrew() {
  const state = useWhereData(useShown());
  const theme = useTheme();
  const narrow = useNarrow();
  const nowMs = useNow();
  const ready = state.phase === 'ready' ? state : null;
  const tracks = ready?.tracks ?? { type: 'FeatureCollection' as const, features: [] };
  const legs = tracks.features;
  const [pickedId, setPickedId] = useState<string | null>(null);
  // The newest leg is the one open on arrival.
  const selected = legs.find((leg) => leg.id === pickedId) ?? legs[legs.length - 1] ?? null;
  const [colourBySpeed, setColourBySpeed] = useState(false);
  const [followRequest, setFollowRequest] = useState(0);
  // Phones and tablets start with the one-line strip; a wide screen starts open.
  // Whoever toggles it decides until the screen size class changes.
  const [chosen, setChosen] = useState<{ narrow: boolean; open: boolean } | null>(null);
  const liveOpen = chosen?.narrow === narrow ? chosen.open : !narrow;
  const setLiveOpen = (open: boolean) => {
    setChosen({ narrow, open });
  };

  const points = useMemo(() => (selected === null ? [] : pointsOf(selected)), [selected]);
  const startMs = points[0]?.tMs ?? 0;
  const endMs = points[points.length - 1]?.tMs ?? 0;
  const player = usePlayer(startMs, endMs);
  const motion = motionAt(points, player.timeMs);
  const basemap = useRenewedBasemap(ready?.basemap ?? null);
  const timeZone = ready?.timeZone ?? 'UTC';
  const newestMotion = useMemo(
    () => (ready === null ? null : liveMotion(ready.tracks, ready.latest)),
    [ready],
  );

  // With no passage in the window the map still opens on the last known fix.
  const boundsAroundFix: Bounds | undefined =
    ready?.latest && legs.length === 0
      ? [
          ready.latest.lon - 0.2,
          ready.latest.lat - 0.2,
          ready.latest.lon + 0.2,
          ready.latest.lat + 0.2,
        ]
      : undefined;
  const markers: MapMarker[] = [];
  if (ready?.latest) {
    markers.push({
      id: 'last-fix',
      kind: 'boat',
      lon: ready.latest.lon,
      lat: ready.latest.lat,
      headingDeg: newestMotion?.courseDeg ?? null,
    });
  }
  const playing = player.playing || player.timeMs > startMs;
  if (playing && motion !== null) {
    markers.push({ id: 'playhead', kind: 'playhead', lon: motion.lon, lat: motion.lat });
  }
  // Keep the fitted track clear of the Live card so it can never sit on the boat.
  const padding: MapPadding = {
    top: liveOpen ? OVERLAY_TOP_OPEN : OVERLAY_TOP_STRIP,
    right: 50,
    bottom: 50,
    left: 50,
  };

  const message =
    state.phase === 'loading'
      ? 'Loading the passages…'
      : state.phase === 'failed'
        ? state.message
        : legs.length === 0
          ? 'There is no track for this period yet.'
          : null;

  return (
    <>
      <div className={SLOT.map}>
        <div className={FRAME.map}>
          {ready !== null && basemap !== null && (
            <TrackMap
              bare
              fill
              popups={false}
              tracks={tracks}
              {...(boundsAroundFix === undefined ? {} : { bounds: boundsAroundFix })}
              selectedId={selected?.id ?? null}
              onSelect={setPickedId}
              theme={theme}
              basemapUrl={basemap.baseUrl}
              basemapToken={basemap.token}
              basemapTilesFile={basemap.tilesFile}
              timeZone={timeZone}
              markers={markers}
              colorBy={colourBySpeed ? 'speed' : 'none'}
              follow={{ markerId: 'last-fix', requestId: followRequest }}
              padding={padding}
              label="Map of the boat's passages, for crew. The Passages list has the same legs."
            />
          )}
          <LiveCard
            fix={ready?.latest ?? null}
            motion={newestMotion}
            nowMs={nowMs}
            open={liveOpen}
            onOpenChange={setLiveOpen}
            onFollow={() => {
              setFollowRequest((count) => count + 1);
            }}
            narrow={narrow}
            timeZone={timeZone}
            emptyText={state.phase === 'loading' ? LOADING_TEXT : NO_FIX_TEXT}
          />
          <p className="pointer-events-none absolute bottom-10 left-3 rounded-full border border-line bg-surface px-3 py-1 text-xs font-bold tracking-wider uppercase">
            Crew: exact positions
          </p>
          {state.phase === 'failed' && (
            <p
              role="alert"
              className="absolute inset-x-3 bottom-14 rounded-xl border border-line bg-surface p-3 text-sm"
            >
              {state.message}
            </p>
          )}
        </div>
      </div>
      <div className={SLOT.passage}>
        <PassageCard
          legs={legs}
          selectedId={selected?.id ?? null}
          onSelect={setPickedId}
          timeZone={timeZone}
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
          timeZone={timeZone}
        />
      </div>
    </>
  );
}
