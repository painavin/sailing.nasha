// The signed-in box on /where-we-are: fetches the crew-only tracks from the API after sign-in and shows them on the
// map. Nothing here is built into the page (S6). Loading, failure and "no track yet" each say so plainly.
import { useEffect, useMemo, useState } from 'react';
import { createApiClient, NASHA_VESSEL } from '../../api/client';
import { createRequestScope } from '../../api/resilient-fetch';
import { createLogbookApi, type ApiFailure } from '../logbook/data/logbook-api';
import { boatTimeZoneOf } from '../logbook/data/model';
import { fetchTracks, rangeFromSearch } from './tracks-api';
import TrackMap from './TrackMap';
import { currentTheme, watchTheme } from './theme-watch';
import type { MapTheme, TrackCollection } from './types';

const BASEMAP_URL: string = import.meta.env.PUBLIC_BASEMAP_URL ?? '/basemap';

type State =
  | { phase: 'loading' }
  | { phase: 'failed'; message: string }
  | { phase: 'ready'; tracks: TrackCollection; timeZone: string };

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
      const [tracks, settings] = await Promise.all([
        fetchTracks(client, range),
        createLogbookApi(client, NASHA_VESSEL).settings(),
      ]);
      if (!tracks.ok) {
        if (tracks.aborted !== true) {
          setState({ phase: 'failed', message: failureMessage(tracks) });
        }
        return;
      }
      // The boat's zone (Q3); if the settings can't be read the times say UTC rather than guess.
      setState({
        phase: 'ready',
        tracks: tracks.data,
        timeZone: settings.ok ? boatTimeZoneOf(settings.data) : 'UTC',
      });
    })();
    return () => {
      scope.abortAll();
    };
  }, [range]);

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
        basemapUrl={BASEMAP_URL}
        timeZone={state.timeZone}
        label="Map of the boat's track, for crew"
      />
    </div>
  );
}
