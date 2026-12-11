// The crew half of /where-we-are: the Map, Passage and Play cards (with the Live card over the map) on real data,
// fetched from the API after sign-in; none of it is built into the page (S6). It renders into the same grid slots and
// frames as the public cards (layout.ts), so nothing moves when the audience is decided.
import { useEffect, useMemo, useState, useSyncExternalStore, type ReactNode } from 'react';
import { createApiClient, NASHA_VESSEL } from '../../api/client';
import { createRequestScope } from '../../api/resilient-fetch';
import { browserStorage, readRolesCache } from '../../lib/roles-cache';
import { LOGBOOK_ROLES } from '../../lib/site-tabs';
import { createLogbookApi } from '../logbook/data/logbook-api';
import { boatTimeZoneOf } from '../logbook/data/model';
import type { BasemapAccess } from '../map/basemap-access';
import { sharedBasemapAccess } from '../map/basemap-warm';
import { currentTheme, watchTheme } from '../map/theme-watch';
import TrackMap from '../map/TrackMap';
import { fetchSegments } from '../map/segments-api';
import { failureMessage, MAP_SETUP_FAILED, rangeFromSearch } from '../map/tracks-api';
import type {
  Bounds,
  MapMarker,
  MapPadding,
  MapTheme,
  StayPoint,
  TrackCollection,
} from '../map/types';
import { useRenewedBasemap } from '../map/use-renewed-basemap';
import { fetchLatest, windowFor, type LatestGpsFix } from './latest-api';
import { CREW_CARDS_ATTRIBUTE, FRAME, SLOT } from './layout';
import { MapErrorBoundary } from './MapErrorBoundary';
import { LiveCard } from './LiveCard';
import { PassageCard } from './PassageCard';
import { pickFromMap, pickFromRow, PICK_A_PASSAGE, resolveSelected, type Pick } from './selection';
import { requestVisibility } from './passage-visibility';
import { PlayCard } from './PlayCard';
import { lastStep, motionAt, pointsOf, type Motion } from './playback';
import { usePlayer } from './use-player';
import { useWrapperShown } from './use-shown';

interface Loaded {
  tracks: TrackCollection;
  stays: StayPoint[];
  latest: LatestGpsFix | null;
  timeZone: string;
  basemap: BasemapAccess;
}
type State =
  { phase: 'loading' } | { phase: 'failed'; message: string } | ({ phase: 'ready' } & Loaded);

const NARROW_QUERY = '(max-width: 1023px)';
// Pixels the fit keeps clear above the track for the Live card: open, or the one-line strip.
const OVERLAY_TOP_OPEN = 190;
const OVERLAY_TOP_STRIP = 70;
const NO_PASSAGES = 'No passages yet.';
const NO_GPS_FIX_TEXT = 'No position has been received yet.';
const LOADING_TEXT = 'Loading the last known GPS fix…';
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

// The boat's time zone is a logbook setting, which a Lookout may not read (the logbook stays closed to it): it gets UTC
// and no refused request. Unknown roles (no remembered entry) try, and the 403 is tolerated.
function readsLogbookSettings(): boolean {
  const roles = readRolesCache(browserStorage(), Date.now());
  return roles === null || roles.some((role) => LOGBOOK_ROLES.some((allowed) => allowed === role));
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
        readsLogbookSettings()
          ? createLogbookApi(client, NASHA_VESSEL).settings()
          : Promise.resolve(null),
        sharedBasemapAccess(client),
      ]);
      if (!latest.ok && latest.aborted === true) {
        return;
      }
      // No GPS fix yet is an answer, not a failure; anything else on the latest call is shown.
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
      const tracks = await fetchSegments(client, {
        ...(range.from === undefined ? {} : { from: range.from }),
        ...(range.until === undefined ? {} : { until: range.until }),
      });
      if (!tracks.ok) {
        if (tracks.aborted !== true) {
          setState({ phase: 'failed', message: failureMessage(tracks) });
        }
        return;
      }
      setState({
        phase: 'ready',
        tracks: tracks.data.tracks,
        stays: tracks.data.stays,
        latest: newest,
        // The boat's zone (Q3); if the settings can't be read the times say UTC rather than guess.
        timeZone: settings?.ok === true ? boatTimeZoneOf(settings.data) : 'UTC',
        basemap: basemap.data,
      });
    })();
    return () => {
      scope.abortAll();
    };
  }, [shown]);
  return state;
}

// The speed and course at the newest GPS fix, when the newest leg really ends there.
function liveMotion(tracks: TrackCollection, latest: LatestGpsFix | null): Motion | null {
  const leg = tracks.features[tracks.features.length - 1];
  if (leg === undefined || latest === null) {
    return null;
  }
  const lastTime = Date.parse(leg.properties.endedAt);
  return Math.abs(lastTime - Date.parse(latest.time)) <= 1000 ? lastStep(pointsOf(leg)) : null;
}

// Only the Owner can process the positions, so only the Owner is told where; read from the roles the header remembers.
function ownerHint(): ReactNode {
  const roles = readRolesCache(browserStorage(), Date.now());
  return roles?.includes('owner') === true ? (
    <>
      {' '}
      Process the positions in{' '}
      <a href="/admin/" className="underline">
        Settings, under Map and tracking
      </a>
      .
    </>
  ) : null;
}

// With no passage in the window the map still opens on the Stays, or failing those on the last known GPS fix.
function boundsWithNoLegs(ready: ({ phase: 'ready' } & Loaded) | null): Bounds | undefined {
  if (ready === null || ready.tracks.features.length > 0) {
    return undefined;
  }
  const points = ready.stays.length > 0 ? ready.stays : ready.latest ? [ready.latest] : [];
  if (points.length === 0) {
    return undefined;
  }
  const margin = 0.2;
  return [
    Math.min(...points.map((point) => point.lon)) - margin,
    Math.min(...points.map((point) => point.lat)) - margin,
    Math.max(...points.map((point) => point.lon)) + margin,
    Math.max(...points.map((point) => point.lat)) + margin,
  ];
}

export default function WhereCrew() {
  const state = useWhereData(useWrapperShown(CREW_CARDS_ATTRIBUTE));
  const theme = useTheme();
  const narrow = useNarrow();
  const nowMs = useNow();
  const ready = state.phase === 'ready' ? state : null;
  const tracks = ready?.tracks ?? { type: 'FeatureCollection' as const, features: [] };
  const legs = tracks.features;
  const [pick, setPick] = useState<Pick>(undefined);
  // The newest leg is the one open on arrival; a second click on it puts it away (see selection.ts).
  const selected = resolveSelected(legs, pick);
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

  // With no passage in the window the map still opens on the last known GPS fix.
  const boundsAroundGpsFix: Bounds | undefined = boundsWithNoLegs(ready);
  const markers: MapMarker[] = [];
  if (ready?.latest) {
    markers.push({
      id: 'last-gps-fix',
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

  // S5: the call is offered to every card; a card shows its eye only if the server sent it the flag, which is the Owner only.
  const setVisible = (id: string, visible: boolean) =>
    requestVisibility(createApiClient(createRequestScope()), id, visible);

  const message =
    state.phase === 'loading' ? (
      'Loading the passages…'
    ) : state.phase === 'failed' ? (
      state.message
    ) : legs.length === 0 ? (
      <>
        {NO_PASSAGES}
        {ownerHint()}
      </>
    ) : null;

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
                tracks={tracks}
                stays={ready.stays}
                {...(boundsAroundGpsFix === undefined ? {} : { bounds: boundsAroundGpsFix })}
                selectedId={selected?.id ?? null}
                onSelect={(id) => {
                  setPick(pickFromMap(id));
                }}
                theme={theme}
                basemapUrl={basemap.baseUrl}
                basemapToken={basemap.token}
                basemapTilesFile={basemap.tilesFile}
                timeZone={timeZone}
                markers={markers}
                colorBy={colourBySpeed ? 'speed' : 'none'}
                follow={{ markerId: 'last-gps-fix', requestId: followRequest }}
                padding={padding}
                label="Map of the boat's passages, for crew. The Passages list has the same legs."
              />
            </MapErrorBoundary>
          )}
          <LiveCard
            gpsFix={ready?.latest ?? null}
            motion={newestMotion}
            nowMs={nowMs}
            open={liveOpen}
            onOpenChange={setLiveOpen}
            onFollow={() => {
              setFollowRequest((count) => count + 1);
            }}
            narrow={narrow}
            timeZone={timeZone}
            emptyText={state.phase === 'loading' ? LOADING_TEXT : NO_GPS_FIX_TEXT}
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
          onSelect={(id) => {
            setPick(pickFromRow(selected?.id ?? null, id));
          }}
          timeZone={timeZone}
          message={message}
          messageRole={state.phase === 'failed' ? 'alert' : 'status'}
          onSetVisible={setVisible}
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
          message={selected === null ? (legs.length > 0 ? PICK_A_PASSAGE : NO_PASSAGES) : null}
        />
      </div>
    </>
  );
}
