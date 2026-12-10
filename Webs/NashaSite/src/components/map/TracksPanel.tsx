// The signed-in box on /where-we-are: fetches the crew-only tracks from the API after sign-in and shows them on the
// map. Nothing here is built into the page (S6). Loading, failure and "no track yet" each say so plainly.
import { useEffect, useMemo, useState } from 'react';
import { createApiClient, NASHA_VESSEL } from '../../api/client';
import { createRequestScope } from '../../api/resilient-fetch';
import { createLogbookApi, type ApiFailure } from '../logbook/data/logbook-api';
import { boatTimeZoneOf } from '../logbook/data/model';
import { fetchBasemapAccess, renewDelayMs, type BasemapAccess } from './basemap-access';
import { fetchTracks, rangeFromSearch } from './tracks-api';
import TrackMap from './TrackMap';
import { currentTheme, watchTheme } from './theme-watch';
import type { MapTheme, TrackCollection } from './types';

type State =
  | { phase: 'loading' }
  | { phase: 'failed'; message: string }
  | { phase: 'ready'; tracks: TrackCollection; timeZone: string; basemap: BasemapAccess };

export function failureMessage(failure: ApiFailure): string {
  switch (failure.kind) {
    case 'unauthorized':
      return 'Sign in to see the track.';
    case 'forbidden':
      return 'The track is for crew only.';
    case 'validation':
      return failure.problem?.detail ?? 'That date range was not understood.';
    default:
      return failure.timedOut === true
        ? 'The track took too long to load. Try again in a moment.'
        : 'The track could not be loaded. Try again in a moment.';
  }
}

export const MAP_SETUP_FAILED = 'The map could not be set up. Try again in a moment.';

// Fetches the basemap token again shortly before the one in use expires, so the map never needs a reload.
function useRenewedBasemap(first: BasemapAccess | null): BasemapAccess | null {
  const [renewed, setRenewed] = useState<BasemapAccess | null>(null);
  // Bumped when a renewal fails, so the next try is scheduled a minute later while the old token still works.
  const [failedTries, setFailedTries] = useState(0);
  const current = renewed ?? first;
  const expiresAt = current?.expiresAt;
  useEffect(() => {
    if (expiresAt === undefined) {
      return undefined;
    }
    const scope = createRequestScope();
    const timer = window.setTimeout(
      () => {
        void fetchBasemapAccess(createApiClient(scope)).then((result) => {
          if (result.ok) {
            setRenewed(result.data);
          } else if (result.aborted !== true) {
            setFailedTries((tries) => tries + 1);
          }
        });
      },
      renewDelayMs(expiresAt, Date.now()),
    );
    return () => {
      window.clearTimeout(timer);
      scope.abortAll();
    };
  }, [expiresAt, failedTries]);
  return current;
}

export default function TracksPanel() {
  const [state, setState] = useState<State>({ phase: 'loading' });
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [theme, setTheme] = useState<MapTheme>(() =>
    typeof document === 'undefined'
      ? 'light'
      : currentTheme(
          document.documentElement,
          window.matchMedia('(prefers-color-scheme: dark)').matches,
        ),
  );
  const range = useMemo(
    () => (typeof window === 'undefined' ? {} : rangeFromSearch(window.location.search)),
    [],
  );

  useEffect(() => watchTheme(setTheme), []);

  useEffect(() => {
    const scope = createRequestScope();
    const client = createApiClient(scope);
    void (async () => {
      const [tracks, settings, basemap] = await Promise.all([
        fetchTracks(client, range),
        createLogbookApi(client, NASHA_VESSEL).settings(),
        fetchBasemapAccess(client),
      ]);
      if (!tracks.ok) {
        if (tracks.aborted !== true) {
          setState({ phase: 'failed', message: failureMessage(tracks) });
        }
        return;
      }
      if (!basemap.ok) {
        if (basemap.aborted !== true) {
          setState({ phase: 'failed', message: MAP_SETUP_FAILED });
        }
        return;
      }
      // The boat's zone (Q3); if the settings can't be read the times say UTC rather than guess.
      setState({
        phase: 'ready',
        tracks: tracks.data,
        timeZone: settings.ok ? boatTimeZoneOf(settings.data) : 'UTC',
        basemap: basemap.data,
      });
    })();
    return () => {
      scope.abortAll();
    };
  }, [range]);

  const basemap = useRenewedBasemap(state.phase === 'ready' ? state.basemap : null);

  if (state.phase === 'loading') {
    return (
      <p role="status" className="mt-3">
        Loading the track…
      </p>
    );
  }
  if (state.phase === 'failed') {
    return (
      <p role="alert" className="mt-3">
        {state.message}
      </p>
    );
  }
  if (state.tracks.features.length === 0) {
    return (
      <p role="status" className="mt-3">
        There is no track for this period yet.
      </p>
    );
  }
  return (
    <div className="mt-3">
      <TrackMap
        tracks={state.tracks}
        selectedId={selectedId}
        onSelect={setSelectedId}
        theme={theme}
        basemapUrl={(basemap ?? state.basemap).baseUrl}
        basemapToken={(basemap ?? state.basemap).token}
        timeZone={state.timeZone}
        label="Map of the boat's track, for crew"
      />
    </div>
  );
}
