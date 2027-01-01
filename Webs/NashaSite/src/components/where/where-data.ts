/*
 * Module Name
 *
 *      where-data.ts
 *
 * Reference
 *
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      What the Where we are page is built from, whoever is looking: one shape,
 *      filled by the crew's calls (exact segments and the last GPS fix, fetched
 *      after sign-in) or by the public call (the stored passages the server
 *      chose to send).
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The view never asks which it is; it draws what is here and leaves out what is
// not.
import { useEffect, useState } from 'react';
import { createApiClient, NASHA_VESSEL } from '../../api/client';
import { createRequestScope } from '../../api/resilient-fetch';
import { browserStorage, readRolesCache } from '../../lib/roles-cache';
import { LOGBOOK_ROLES } from '../../lib/site-tabs';
import { createLogbookApi } from '../logbook/data/logbook-api';
import { boatTimeZoneOf } from '../logbook/data/model';
import type { BasemapAccess } from '../map/basemap-access';
import { sharedBasemapAccess } from '../map/basemap-warm';
import { nightsBetween } from '../map/geo';
import {
  fetchSegmentPage,
  viewOfPages,
  type SegmentPage,
} from '../map/segments-api';
import { failureMessage, MAP_SETUP_FAILED } from '../map/tracks-api';
import type { StayPoint, TrackCollection } from '../map/types';
import { fetchLatest, type LatestGpsFix } from './latest-api';
import { fetchPublicPassages } from './public-api';

export interface WhereData {
  tracks: TrackCollection;
  stays: StayPoint[];
  timeZone: string;
  // Null when the map could not be set up: the list still works.
  basemap: BasemapAccess | null;
  // The Owner has switched the public delay and hidden places off; only the
  // public answer says so.
  rulesOff: boolean;
  // Only the crew's data has the boat's last GPS fix; where it is absent there
  // is no Live card and no boat marker.
  live?: { latest: LatestGpsFix | null };
  // The crew's log comes a page at a time, newest first; absent when the whole
  // log is loaded. `capped` is the end of what the page may load (the segments
  // setting ApiMaxSegments), not the end of the log.
  older?: {
    phase: 'more' | 'loading' | 'failed' | 'capped';
    onLoad: () => void;
  };
}

export type WhereState =
  | { phase: 'loading' }
  | { phase: 'failed'; message: string }
  | ({ phase: 'ready' } & WhereData);

export const OLDER_FAILED =
  'Older passages could not be loaded. Try again in a moment.';
const PUBLIC_FAILED =
  'The past passages could not be loaded. Try again in a moment.';
// Public times are shown in UTC: the boat's own zone comes from settings that
// are not public.
const PUBLIC_ZONE = 'UTC';

// The boat's time zone is a logbook setting, which Crew and up may read; the
// public gets UTC and no refused request. Unknown roles (no remembered entry)
// try, and the 403 is tolerated.
function readsLogbookSettings(): boolean {
  const roles = readRolesCache(browserStorage(), Date.now());
  return (
    roles === null ||
    roles.some((role) => LOGBOOK_ROLES.some((allowed) => allowed === role))
  );
}

// The crew count nights in the boat's zone; the public answer carries no nights
// and none are made up for it.
function withNights(stays: StayPoint[], timeZone: string): StayPoint[] {
  return stays.map((stay) => {
    const nights = nightsBetween(stay.startedAt, stay.endedAt, timeZone);
    return nights === null ? stay : { ...stay, nights };
  });
}

// Another `reload` value reads everything again (the Owner just changed what
// the server holds); the page keeps showing what it has meanwhile.
export function useCrewData(shown: boolean, reload = 0): WhereState {
  const [state, setState] = useState<WhereState>({ phase: 'loading' });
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
        sharedBasemapAccess(),
      ]);
      if (!latest.ok && latest.aborted === true) {
        return;
      }
      // No GPS fix yet is an answer, not a failure; anything else on the latest
      // call is shown.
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
      const first = await fetchSegmentPage(client);
      if (!first.ok) {
        if (first.aborted !== true) {
          setState({ phase: 'failed', message: failureMessage(first) });
        }
        return;
      }
      // The boat's zone; if the settings can't be read the times say UTC rather
      // than guess.
      const timeZone =
        settings?.ok === true ? boatTimeZoneOf(settings.data) : 'UTC';
      const pages: SegmentPage[] = [first.data];
      let loading = false;
      const publish = (phase: 'loading' | 'failed' | null): void => {
        const view = viewOfPages(pages);
        const last = pages[pages.length - 1];
        const older =
          phase ??
          (last?.capped === true ? 'capped' : last?.nextCursor ? 'more' : null);
        setState({
          phase: 'ready',
          tracks: view.tracks,
          stays: withNights(view.stays, timeZone),
          timeZone,
          basemap: basemap.data,
          rulesOff: false,
          live: { latest: newest },
          ...(older === null
            ? {}
            : { older: { phase: older, onLoad: loadOlder } }),
        });
      };
      // A cursor, not an offset, so the next page is exactly the segments older
      // than the last one loaded.
      const loadOlder = (): void => {
        const cursor = pages[pages.length - 1]?.nextCursor;
        if (loading || !cursor) {
          return;
        }
        loading = true;
        publish('loading');
        void fetchSegmentPage(client, cursor).then((next) => {
          loading = false;
          if (!next.ok) {
            if (next.aborted !== true) {
              publish('failed');
            }
            return;
          }
          pages.push(next.data);
          publish(null);
        });
      };
      publish(null);
    })();
    return () => {
      scope.abortAll();
    };
  }, [shown, reload]);
  return state;
}

export function usePublicData(shown: boolean): WhereState {
  const [state, setState] = useState<WhereState>({ phase: 'loading' });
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
          setState({ phase: 'failed', message: PUBLIC_FAILED });
        }
        return;
      }
      const { features, stays, privacyRulesOff } = passages.data;
      const nothing = features.length === 0 && stays.length === 0;
      // Nothing to draw, nothing to fetch: the basemap token is asked for only
      // when there is something to show.
      const basemap = nothing ? null : await sharedBasemapAccess();
      if (basemap !== null && !basemap.ok && basemap.aborted === true) {
        return;
      }
      setState({
        phase: 'ready',
        tracks: { type: 'FeatureCollection', features },
        stays,
        timeZone: PUBLIC_ZONE,
        basemap: basemap?.ok === true ? basemap.data : null,
        rulesOff: privacyRulesOff,
      });
    })();
    return () => {
      scope.abortAll();
    };
  }, [shown]);
  return state;
}
