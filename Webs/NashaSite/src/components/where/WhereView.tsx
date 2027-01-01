/*
 * Module Name
 *
 *      WhereView.tsx
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 2
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      The Where we are view, for crew and for the public: the Map, Passages
 *      and Play cards (and the Live card over the map, where the data has the
 *      boat's last GPS fix).
 *
 * Author
 *
 *      Navin Pai
 *
 */
// One set of components and one data shape (where-data.ts); the public gets the
// same data with some of it left out by the server's privacy rules, so nothing
// here asks who is looking. The Owner's eye and kind choice appear only on a
// Leg or Stay whose data carries the Owner-only flag. The crew's data is
// fetched after sign-in and never built into the page; both audiences fill the
// same grid slots and frames (layout.ts).
import { useId, useMemo, useReducer, useState, type ReactNode } from 'react';
import { createApiClient } from '../../api/client';
import { createRequestScope } from '../../api/resilient-fetch';
import { browserStorage, readRolesCache } from '../../lib/roles-cache';
import { MAP_SETUP_FAILED } from '../map/tracks-api';
import { chosenOverlays } from '../map/map-overlays';
import { useRenewedBasemap } from '../map/use-renewed-basemap';
import { usePublicSite } from '../../lib/public-site/use-public-site';
import { legTitle } from '../map/geo';
import { withKind } from '../map/stay-kind';
import TrackMap from '../map/TrackMap';
import type {
  Bounds,
  MapMarker,
  MapPadding,
  StayKind,
  StayPoint,
} from '../map/types';
import {
  CREW_CARDS_ATTRIBUTE,
  FRAME,
  PUBLIC_CARDS_ATTRIBUTE,
  SLOT,
  TITLED_CARD,
} from './layout';
import { LiveCard } from './LiveCard';
import { LoadOlder } from './LoadOlder';
import { MapErrorBoundary } from './MapErrorBoundary';
import { PassageCard, type StayKindControl } from './PassageCard';
import { passageItems } from './passage-items';
import { PassagePicker } from './PassagePicker';
import { requestVisibility } from './passage-visibility';
import { PlayCard } from './PlayCard';
import { PlayRibbon } from './PlayRibbon';
import {
  boatTime,
  lastStep,
  motionAt,
  pointsOf,
  type Motion,
} from './playback';
import {
  pickFromMap,
  pickFromRow,
  PICK_A_PASSAGE,
  resolveSelectedId,
  STAY_HAS_NOTHING_TO_PLAY,
  type Pick,
} from './selection';
import {
  INITIAL_STAY_KIND,
  requestStayKind,
  stayKindReducer,
} from './stay-kind-api';
import { requestLegEnd } from './leg-end-api';
import { usePlayer } from './use-player';
import { useWrapperShown } from './use-shown';
import { useCrewData, usePublicData, type WhereData } from './where-data';
import { useNarrow, useTheme } from '../map/use-environment';
import { useNow } from './where-hooks';

export type Audience = 'crew' | 'public';

export const NO_PASSAGES = 'No passages yet.';
const NO_GPS_FIX_TEXT = 'No position has been received yet.';
const LOADING_GPS_FIX_TEXT = 'Loading the last known GPS fix…';
const LOADING = 'Loading the passages…';
// The second read after the Owner ends a Leg: a run has made the Stay by then.
const LEG_END_RELOAD_MS = 4000;
// Pixels the fit keeps clear above the track for the Live card: open, or the
// one-line strip.
const OVERLAY_TOP_OPEN = 190;
const OVERLAY_TOP_STRIP = 70;
// Pixels the fit keeps clear along the bottom for the Play ribbon (phones
// only), and the map's default padding.
const RIBBON_BOTTOM = 120;
const DEFAULT_PAD = 48;

// Which wrapper wakes each island.
const AUDIENCES = {
  crew: { attribute: CREW_CARDS_ATTRIBUTE },
  public: { attribute: PUBLIC_CARDS_ATTRIBUTE },
} as const satisfies Record<Audience, { attribute: string }>;

function mapLabel(audience: Audience, rulesOff: boolean): string {
  if (audience === 'crew') {
    return "Map of the boat's passages and stays. The Passages list has the same ones.";
  }
  return rulesOff
    ? 'Map of every passage and stay, including the one in progress. The Past passages list has the same ones.'
    : 'Map of past passages and stays, shared after a delay. The Past passages list has the same ones.';
}

// Only the Owner can process the positions, so only the Owner is told where;
// read from the roles the header remembers.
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

// The speed and course at the newest GPS fix, when the newest leg really ends
// there.
function liveMotion(data: WhereData): Motion | null {
  const leg = data.tracks.features[data.tracks.features.length - 1];
  const latest = data.live?.latest ?? null;
  if (leg === undefined || latest === null) {
    return null;
  }
  const lastTime = Date.parse(leg.properties.endedAt);
  return Math.abs(lastTime - Date.parse(latest.time)) <= 1000
    ? lastStep(pointsOf(leg))
    : null;
}

// With no passage in the window the map still opens on the Stays, or failing
// those on the last known GPS fix.
function boundsWithNoLegs(
  data: WhereData | null,
  stays: readonly StayPoint[],
): Bounds | undefined {
  if (data === null || data.tracks.features.length > 0) {
    return undefined;
  }
  const latest = data.live?.latest ?? null;
  const points = stays.length > 0 ? stays : latest ? [latest] : [];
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

export default function WhereView({ audience }: { audience: Audience }) {
  const copy = AUDIENCES[audience];
  const shown = useWrapperShown(copy.attribute);
  // Both fetchers are hooks, so both are called; only the audience's own is
  // switched on.
  // Bumped after the Owner ends or reopens a Leg: the Stay it makes comes from
  // a processing run, so the page asks again now and once more shortly.
  const [reload, setReload] = useState(0);
  const crewState = useCrewData(shown && audience === 'crew', reload);
  const publicState = usePublicData(shown && audience === 'public');
  const state = audience === 'crew' ? crewState : publicState;
  const theme = useTheme();
  const narrow = useNarrow();
  const cardHeadingId = useId();
  const nowMs = useNow();
  const ready = state.phase === 'ready' ? state : null;
  const live = ready?.live;
  const legs = useMemo(() => ready?.tracks.features ?? [], [ready]);

  // The kinds the server confirmed, over what the page loaded with, so the list
  // and the map agree.
  const [kindState, kindDispatch] = useReducer(
    stayKindReducer,
    INITIAL_STAY_KIND,
  );
  const stays = useMemo(
    () =>
      (ready?.stays ?? []).map((stay) => {
        const confirmed = kindState.confirmed[stay.id];
        return confirmed === undefined
          ? stay
          : withKind(stay, confirmed.kind, confirmed.source);
      }),
    [ready, kindState.confirmed],
  );
  const items = useMemo(() => passageItems(legs, stays), [legs, stays]);

  const [pick, setPick] = useState<Pick>(undefined);
  // The newest leg is the one open on arrival; a second click on it puts it
  // away (see selection.ts).
  const selectedId = resolveSelectedId(legs, stays, pick);
  const selectedLeg = legs.find((leg) => leg.id === selectedId) ?? null;
  const selectedStay = stays.find((stay) => stay.id === selectedId) ?? null;
  const [colourBySpeed, setColourBySpeed] = useState(false);
  // Phones: the Play ribbon lies over the bottom of the map whenever a Leg is
  // picked.
  const ribbon = narrow && selectedLeg !== null;
  const [followRequest, setFollowRequest] = useState(0);
  // Phones and tablets start with the one-line strip; a wide screen starts
  // open. Whoever toggles it decides until the screen size class changes.
  const [chosen, setChosen] = useState<{
    narrow: boolean;
    open: boolean;
  } | null>(null);
  const liveOpen = chosen?.narrow === narrow ? chosen.open : !narrow;
  const setLiveOpen = (open: boolean) => {
    setChosen({ narrow, open });
  };

  const points = useMemo(
    () => (selectedLeg === null ? [] : pointsOf(selectedLeg)),
    [selectedLeg],
  );
  const startMs = points[0]?.tMs ?? 0;
  const endMs = points[points.length - 1]?.tMs ?? 0;
  const player = usePlayer(startMs, endMs);
  const motion = motionAt(points, player.timeMs);
  const basemap = useRenewedBasemap(ready?.basemap ?? null);
  // The Owner's display switches for this map: the crew and Owner map is the
  // private one, the Where we are page of visitors the public one.
  const overlays = chosenOverlays(
    basemap,
    usePublicSite().values,
    audience === 'crew' ? 'private' : 'public',
  );
  const timeZone = ready?.timeZone ?? 'UTC';
  const rulesOff = ready?.rulesOff === true;
  const newestMotion = useMemo(
    () => (ready === null ? null : liveMotion(ready)),
    [ready],
  );
  const mapSetupFailed =
    ready !== null && ready.basemap === null && items.length > 0;

  const markers: MapMarker[] = [];
  if (live?.latest) {
    markers.push({
      id: 'last-gps-fix',
      kind: 'boat',
      lon: live.latest.lon,
      lat: live.latest.lat,
      headingDeg: newestMotion?.courseDeg ?? null,
    });
  }
  if ((player.playing || player.timeMs > startMs) && motion !== null) {
    markers.push({
      id: 'playhead',
      kind: 'playhead',
      lon: motion.lon,
      lat: motion.lat,
    });
  }
  // Keep the fitted track clear of the Live card so it can never sit on the
  // boat.
  const padding: MapPadding | undefined =
    live === undefined && !ribbon
      ? undefined
      : {
          top:
            live === undefined
              ? DEFAULT_PAD
              : liveOpen
                ? OVERLAY_TOP_OPEN
                : OVERLAY_TOP_STRIP,
          right: live === undefined ? DEFAULT_PAD : 50,
          bottom: ribbon
            ? RIBBON_BOTTOM
            : live === undefined
              ? DEFAULT_PAD
              : 50,
          left: live === undefined ? DEFAULT_PAD : 50,
        };
  const bounds = boundsWithNoLegs(ready, stays);

  // The calls are offered to every card; a card shows its eye and its kind
  // choice only if the server sent it the Owner-only flag.
  const setVisible = (id: string, visible: boolean) =>
    requestVisibility(createApiClient(createRequestScope()), id, visible);
  const setLegEnded = async (id: string, ended: boolean) => {
    const outcome = await requestLegEnd(
      createApiClient(createRequestScope()),
      id,
      ended,
    );
    if (outcome.ok) {
      setReload((count) => count + 1);
      window.setTimeout(() => {
        setReload((count) => count + 1);
      }, LEG_END_RELOAD_MS);
    }
    return outcome;
  };
  const stayKind: StayKindControl = {
    pending: kindState.pending,
    failed: kindState.failed,
    onChange: (id: string, kind: StayKind) => {
      if (kindState.pending !== null) {
        return;
      }
      kindDispatch({ type: 'start', id, kind });
      void requestStayKind(
        createApiClient(createRequestScope()),
        id,
        kind,
      ).then((outcome) => {
        kindDispatch(
          outcome.ok
            ? { type: 'done', id, kind: outcome.kind, source: outcome.source }
            : { type: 'failed', id, message: outcome.message },
        );
      });
    },
  };

  const message: ReactNode =
    state.phase === 'loading' ? (
      LOADING
    ) : state.phase === 'failed' ? (
      state.message
    ) : items.length === 0 ? (
      <>
        {NO_PASSAGES}
        {audience === 'crew' ? ownerHint() : null}
      </>
    ) : null;
  const playMessage =
    selectedLeg !== null
      ? null
      : selectedStay !== null
        ? STAY_HAS_NOTHING_TO_PLAY
        : items.length > 0
          ? PICK_A_PASSAGE
          : NO_PASSAGES;

  const headingText = audience === 'public' ? 'Past passages' : 'Passages';
  const mapFrame = (
    <div className={FRAME.map}>
      {ready !== null && basemap !== null && (
        <MapErrorBoundary>
          <TrackMap
            bare
            fill
            popups={false}
            tracks={ready.tracks}
            stays={stays}
            {...(bounds === undefined ? {} : { bounds })}
            selectedId={selectedId}
            onSelect={(id) => {
              setPick(pickFromMap(id));
            }}
            theme={theme}
            basemapUrl={basemap.baseUrl}
            basemapToken={basemap.token}
            basemapTilesFile={basemap.tilesFile}
            overlays={overlays}
            timeZone={timeZone}
            markers={markers}
            colorBy={colourBySpeed ? 'speed' : 'none'}
            {...(live === undefined
              ? {}
              : {
                  follow: {
                    markerId: 'last-gps-fix',
                    requestId: followRequest,
                  },
                })}
            {...(padding === undefined ? {} : { padding })}
            label={mapLabel(audience, rulesOff)}
          />
        </MapErrorBoundary>
      )}
      {live !== undefined && (
        <LiveCard
          gpsFix={live.latest}
          motion={newestMotion}
          nowMs={nowMs}
          open={liveOpen}
          onOpenChange={setLiveOpen}
          onFollow={() => {
            setFollowRequest((count) => count + 1);
          }}
          narrow={narrow}
          timeZone={timeZone}
          emptyText={
            state.phase === 'loading' ? LOADING_GPS_FIX_TEXT : NO_GPS_FIX_TEXT
          }
        />
      )}
      {ribbon && (
        <PlayRibbon
          startMs={startMs}
          endMs={endMs}
          player={player}
          formatTime={(ms) => boatTime(ms, timeZone)}
        />
      )}
      {mapSetupFailed && (
        <p
          role="alert"
          className="absolute inset-x-3 bottom-14 rounded-xl border border-line bg-surface p-3 text-sm max-lg:bottom-32"
        >
          {MAP_SETUP_FAILED} The list of passages still works.
        </p>
      )}
      {ready === null && (
        <p
          role={state.phase === 'failed' ? 'alert' : 'status'}
          className="absolute inset-x-3 bottom-14 rounded-xl border border-line bg-surface p-3 text-sm"
        >
          {message}
        </p>
      )}
    </div>
  );

  return (
    <>
      <div className={SLOT.map}>
        {narrow ? (
          <section
            aria-labelledby={cardHeadingId}
            data-card="passage-picker"
            className={TITLED_CARD.box}
          >
            <div className={TITLED_CARD.header}>
              <h2 id={cardHeadingId} className={TITLED_CARD.title}>
                {headingText}
              </h2>
            </div>
            {ready !== null && items.length > 0 && (
              <PassagePicker
                items={items}
                selectedId={selectedId}
                onSelect={(id) => {
                  // As a second click on the open row in the list: null puts it
                  // away (selection.ts).
                  setPick(id);
                }}
                timeZone={timeZone}
                listLabel={`${headingText} list`}
                footer={<LoadOlder older={ready.older} />}
              />
            )}
            {ready !== null && items.length === 0 && message !== null && (
              <p role="status" className="mt-3 text-sm text-ink-muted">
                {message}
              </p>
            )}
            <div className="mt-4">{mapFrame}</div>
          </section>
        ) : (
          mapFrame
        )}
      </div>
      <div className={SLOT.passage}>
        <PassageCard
          heading={headingText}
          items={items}
          selectedId={selectedId}
          onSelect={(id) => {
            setPick(pickFromRow(selectedId, id));
          }}
          timeZone={timeZone}
          message={message}
          messageRole={state.phase === 'failed' ? 'alert' : 'status'}
          onSetVisible={setVisible}
          stayKind={stayKind}
          onSetLegEnded={setLegEnded}
          older={ready?.older}
        />
      </div>
      <div className={SLOT.play}>
        <PlayCard
          title={selectedLeg === null ? 'No passage' : legTitle(selectedLeg)}
          startMs={startMs}
          endMs={endMs}
          player={player}
          motion={motion}
          colourBySpeed={colourBySpeed}
          onColourBySpeed={setColourBySpeed}
          timeZone={timeZone}
          message={playMessage}
        />
      </div>
    </>
  );
}
