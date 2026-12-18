/*
 * Module Name
 *
 *      SeasonTimelapse.tsx
 *
 * Reference
 *
 *      docs/architecture/tracking/timelapse.md section 1
 *
 * Abstract
 *
 *      The Season timelapse card: a year dropdown, the map with the Live panel
 *      over its corner, and the Play bar below. One calendar year in the boat's
 *      zone plays as one voyage: the Legs back to back with every Stay cut out.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The server picks the source from the caller's role (delayed public passages,
// or the exact Legs for crew), so the card never chooses it.
import { useEffect, useId, useMemo, useState } from 'react';
import { createApiClient } from '../../api/client';
import { createRequestScope } from '../../api/resilient-fetch';
import type { BasemapAccess } from '../map/basemap-access';
import { sharedBasemapAccess } from '../map/basemap-warm';
import TrackMap from '../map/TrackMap';
import { MAP_SETUP_FAILED } from '../map/tracks-api';
import type { MapMarker, MapPadding } from '../map/types';
import { chosenOverlays } from '../map/map-overlays';
import { useRenewedBasemap } from '../map/use-renewed-basemap';
import { usePublicSite } from '../../lib/public-site/use-public-site';
import { FRAME, TITLED_CARD } from '../where/layout';
import { LiveCard } from '../where/LiveCard';
import { AccordionPicker } from '../ui/AccordionPicker';
import { MapErrorBoundary } from '../where/MapErrorBoundary';
import { PlayCard } from '../where/PlayCard';
import { PlayRibbon } from '../where/PlayRibbon';
import { boatTime, formatDuration, formatNm } from '../where/playback';
import { usePlayer } from '../where/use-player';
import {
  INITIAL_CAMERA,
  onFollowToggle,
  onPlayingChange,
  onUserMove,
  onYearChange,
} from './camera';
import { buildTimeline, joinsOf, locate, visitorTimeZone } from './timeline';
import {
  fetchTimelapseYear,
  fetchTimelapseYears,
  type TimelapseYear,
} from './timelapse-api';
import { useNarrow, useTheme } from '../map/use-environment';

export const NO_TIMELAPSE_YEARS = 'No passages to replay yet.';
const LOADING = 'Loading the season…';
const YEARS_FAILED = 'The season could not be loaded. Try again in a moment.';
const YEAR_FAILED = 'That year could not be loaded. Try again in a moment.';
// Pixels the map's fit keeps clear above the track for the Live panel: open, or
// the one-line strip.
const OVERLAY_TOP_OPEN = 190;
const OVERLAY_TOP_STRIP = 70;
const HOUR_SECONDS = 3600;
// Pixels the fit keeps clear along the bottom for the Play ribbon (phones
// only).
const RIBBON_BOTTOM = 120;

type YearsState =
  | { phase: 'loading' }
  | { phase: 'failed' }
  | { phase: 'empty' }
  | { phase: 'ready'; years: number[]; basemap: BasemapAccess | null };

type YearState =
  | { phase: 'loading' }
  | { phase: 'failed' }
  | { phase: 'ready'; data: TimelapseYear };

function useYears(): YearsState {
  const [state, setState] = useState<YearsState>({ phase: 'loading' });
  useEffect(() => {
    const scope = createRequestScope();
    const client = createApiClient(scope);
    void (async () => {
      const years = await fetchTimelapseYears(client);
      if (!years.ok) {
        if (years.aborted !== true) {
          setState({ phase: 'failed' });
        }
        return;
      }
      if (years.data.length === 0) {
        setState({ phase: 'empty' });
        return;
      }
      // Nothing to draw, nothing to fetch: the basemap token is asked for only
      // when there is a year to show.
      const basemap = await sharedBasemapAccess();
      if (!basemap.ok && basemap.aborted === true) {
        return;
      }
      setState({
        phase: 'ready',
        years: years.data,
        basemap: basemap.ok ? basemap.data : null,
      });
    })();
    return () => {
      scope.abortAll();
    };
  }, []);
  return state;
}

function useYear(year: number | null): YearState {
  const [loaded, setLoaded] = useState<{
    year: number;
    state: YearState;
  } | null>(null);
  useEffect(() => {
    if (year === null) {
      return undefined;
    }
    const scope = createRequestScope();
    const client = createApiClient(scope);
    void (async () => {
      const result = await fetchTimelapseYear(client, year);
      if (result.ok) {
        setLoaded({ year, state: { phase: 'ready', data: result.data } });
      } else if (result.aborted !== true) {
        setLoaded({ year, state: { phase: 'failed' } });
      }
    })();
    return () => {
      scope.abortAll();
    };
  }, [year]);
  return loaded !== null && loaded.year === year
    ? loaded.state
    : { phase: 'loading' };
}

interface VoyageProps {
  data: TimelapseYear;
  basemap: BasemapAccess | null;
}

// Keyed by the year, so a new year starts again from the beginning with a fresh
// player.
function Voyage({ data, basemap: first }: VoyageProps) {
  const theme = useTheme();
  const narrow = useNarrow();
  // The public sees times in their own zone; the boat's zone is for crew only
  // and never reaches the public answer.
  const zone = data.source === 'public' ? visitorTimeZone() : data.timeZone;
  const basemap = useRenewedBasemap(first);
  // The season card sits on the public stats page, so it follows the public
  // switches.
  const overlays = chosenOverlays(basemap, usePublicSite().values, 'public');
  const timeline = useMemo(
    () => buildTimeline(data.tracks.features),
    [data.tracks],
  );
  const joins = useMemo(() => joinsOf(timeline), [timeline]);
  const player = usePlayer(0, timeline.totalMs);
  const located = locate(timeline, player.timeMs);
  const motion = located?.motion ?? null;
  const timeText = (sailingMs: number) =>
    boatTime(locate(timeline, sailingMs)?.realMs ?? 0, zone);
  const [colourBySpeed, setColourBySpeed] = useState(false);
  const [camera, setCamera] = useState(INITIAL_CAMERA);
  // Camera decisions follow the player and the year while rendering, so no
  // frame shows the old view.
  const [wasPlaying, setWasPlaying] = useState(player.playing);
  if (wasPlaying !== player.playing) {
    setWasPlaying(player.playing);
    setCamera(onPlayingChange(camera, wasPlaying, player.playing));
  }
  const [shownYear, setShownYear] = useState(data.year);
  if (shownYear !== data.year) {
    setShownYear(data.year);
    setCamera(onYearChange(camera));
  }
  // Phones and tablets start with the one-line strip; a wide screen starts
  // open.
  const [chosen, setChosen] = useState<{
    narrow: boolean;
    open: boolean;
  } | null>(null);
  const liveOpen = chosen?.narrow === narrow ? chosen.open : !narrow;
  const handleUserMove = () => {
    setCamera((current) => onUserMove(current));
  };
  const padding: MapPadding = {
    top: liveOpen ? OVERLAY_TOP_OPEN : OVERLAY_TOP_STRIP,
    right: 50,
    // On a phone the Play ribbon covers the bottom of the map.
    bottom: narrow ? RIBBON_BOTTOM : 50,
    left: 50,
  };
  const markers: MapMarker[] =
    motion === null
      ? []
      : [
          {
            id: 'playhead',
            kind: 'playhead',
            lon: motion.lon,
            lat: motion.lat,
          },
        ];
  const gpsFix =
    located === null || motion === null
      ? null
      : {
          time: new Date(located.realMs).toISOString(),
          lon: motion.lon,
          lat: motion.lat,
        };

  return (
    <>
      <div
        className={`${FRAME.map} mt-4`}
        data-camera={camera.following ? 'following' : 'overview'}
        data-fit-requests={camera.fitRequest}
      >
        {basemap !== null && (
          <MapErrorBoundary>
            <TrackMap
              bare
              fill
              popups={false}
              tracks={data.tracks}
              selectedId={null}
              theme={theme}
              basemapUrl={basemap.baseUrl}
              basemapToken={basemap.token}
              basemapTilesFile={basemap.tilesFile}
              overlays={overlays}
              timeZone={zone}
              markers={markers}
              colorBy={colourBySpeed ? 'speed' : 'none'}
              tracking={{
                markerId: 'playhead',
                on: camera.following,
                onUserMove: handleUserMove,
              }}
              fitRequestId={camera.fitRequest}
              padding={padding}
              label={`Map of the ${data.year.toString()} season: every passage of the year, drawn as separate lines. The Play bar below replays them one after another.`}
            />
          </MapErrorBoundary>
        )}
        {basemap === null && (
          <p
            role="alert"
            className="absolute inset-x-3 bottom-14 rounded-xl border border-line bg-surface p-3 text-sm max-lg:bottom-32"
          >
            {MAP_SETUP_FAILED}
          </p>
        )}
        <LiveCard
          replay
          gpsFix={gpsFix}
          motion={motion}
          nowMs={located?.realMs ?? 0}
          open={liveOpen}
          onOpenChange={(open) => {
            setChosen({ narrow, open });
          }}
          following={camera.following}
          onFollow={() => {
            setCamera(onFollowToggle(camera));
          }}
          narrow={narrow}
          timeZone={zone}
          emptyText="No GPS fix at this point."
        />
        {narrow && (
          <PlayRibbon
            startMs={0}
            endMs={timeline.totalMs}
            player={player}
            formatTime={timeText}
          />
        )}
      </div>
      <div className="mt-4 max-lg:hidden">
        <PlayCard
          title={`Leg ${((located?.legIdx ?? 0) + 1).toString()} of ${timeline.legs.length.toString()}`}
          startMs={0}
          endMs={timeline.totalMs}
          player={player}
          motion={motion}
          colourBySpeed={colourBySpeed}
          onColourBySpeed={setColourBySpeed}
          timeZone={zone}
          formatTime={timeText}
          marks={joins}
        />
      </div>
    </>
  );
}

export default function SeasonTimelapse() {
  const headingId = useId();
  const yearsState = useYears();
  const [chosenYear, setChosenYear] = useState<number | null>(null);
  const years = yearsState.phase === 'ready' ? yearsState.years : [];
  const year =
    chosenYear !== null && years.includes(chosenYear)
      ? chosenYear
      : (years[0] ?? null);
  const yearState = useYear(year);
  // The voyage on screen stays while the next year loads, so the card keeps its
  // frame and its map (no flash).
  const [shown, setShown] = useState<TimelapseYear | null>(null);
  if (yearState.phase === 'ready' && shown !== yearState.data) {
    setShown(yearState.data);
  }
  const switching = yearState.phase === 'loading' && shown !== null;

  const message =
    yearsState.phase === 'loading'
      ? LOADING
      : yearsState.phase === 'failed'
        ? YEARS_FAILED
        : yearsState.phase === 'empty'
          ? NO_TIMELAPSE_YEARS
          : yearState.phase === 'loading'
            ? switching
              ? `Loading ${String(year)}…`
              : LOADING
            : yearState.phase === 'failed'
              ? YEAR_FAILED
              : null;
  const failed = yearsState.phase === 'failed' || yearState.phase === 'failed';

  return (
    <section
      aria-labelledby={headingId}
      data-card="timelapse"
      className={TITLED_CARD.box}
    >
      <div className={TITLED_CARD.header}>
        <h2 id={headingId} className={TITLED_CARD.title}>
          Season timelapse
        </h2>
        {year !== null && (
          <AccordionPicker
            label="Year"
            listLabel="Years"
            className="w-full sm:max-w-48"
            items={years.map((option) => ({
              id: option.toString(),
              label: option.toString(),
            }))}
            selectedId={year.toString()}
            onSelect={(id) => {
              if (id !== null) {
                setChosenYear(Number(id));
              }
            }}
          />
        )}
      </div>
      {yearState.phase === 'ready' && (
        <p className={TITLED_CARD.facts}>
          {yearState.data.tracks.features.length.toString()}{' '}
          {yearState.data.tracks.features.length === 1 ? 'leg' : 'legs'} ·{' '}
          {formatNm(yearState.data.distanceNm)} ·{' '}
          {formatDuration(yearState.data.sailingSeconds / HOUR_SECONDS)} sailing
          {yearState.data.source === 'public'
            ? ' · times in your time zone'
            : ''}
        </p>
      )}
      {message !== null && (
        <p
          role={failed ? 'alert' : 'status'}
          className="mt-3 text-sm text-ink-muted"
        >
          {message}
        </p>
      )}
      {yearsState.phase === 'ready' &&
        yearState.phase !== 'failed' &&
        shown !== null && (
          <div
            aria-busy={switching}
            className={switching ? 'opacity-60' : undefined}
          >
            <Voyage data={shown} basemap={yearsState.basemap} />
          </div>
        )}
    </section>
  );
}
