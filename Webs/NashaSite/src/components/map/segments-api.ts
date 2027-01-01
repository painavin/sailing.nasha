/*
 * Module Name
 *
 *      segments-api.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/tracking/gps-fix-serving.md section 2
 *
 * Abstract
 *
 *      The segments call over the generated client, mapped to the map's own
 *      types: Legs become the track lines and Stays the markers.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Crew, Lookout and up; every position is exact, so it is fetched after
// sign-in, never cached and never built into a page.
import type { Client } from 'openapi-fetch';
import type { paths, components } from '../../api/schema';
import { settle, type ApiResult } from '../logbook/data/logbook-api';
import { composeLegTitle } from './leg-title';
import { placeOf, stayKindOf, stayKindSourceOf, stayLabel } from './stay-kind';
import type { StayPoint, TrackCollection, TrackFeature } from './types';

type Segment = components['schemas']['SegmentResponse'];
type SegmentListResponse = components['schemas']['SegmentListResponse'];

const METRES_PER_NAUTICAL_MILE = 1852;

export interface SegmentView {
  tracks: TrackCollection;
  stays: StayPoint[];
}

// The generated types call every double "number | string"; a bad value is
// dropped, never guessed.
function finite(value: number | string | null | undefined): number | null {
  if (value === null || value === undefined) {
    return null;
  }
  const number = typeof value === 'number' ? value : Number(value);
  return Number.isFinite(number) ? number : null;
}

function legOf(
  segment: Segment,
  legIdx: number,
  title: string | undefined,
): TrackFeature | null {
  const coordinates: [number, number][] = [];
  const times: string[] = [];
  segment.track?.geometry.coordinates.forEach((pair, pointIdx) => {
    const lon = finite(pair[0]);
    const lat = finite(pair[1]);
    if (lon !== null && lat !== null) {
      coordinates.push([lon, lat]);
      // A missing time falls back to the leg's start, as the map's other mapper
      // does; playback then holds still there.
      times.push(segment.track?.times[pointIdx] ?? segment.start);
    }
  });
  if (coordinates.length < 2) {
    return null;
  }
  const distanceNm = finite(segment.distanceNm);
  return {
    type: 'Feature',
    id: segment.id,
    geometry: { type: 'LineString', coordinates },
    properties: {
      startedAt: segment.start,
      endedAt: segment.end,
      times,
      legIdx,
      ...(title === undefined ? {} : { title }),
      ...(distanceNm === null
        ? {}
        : { distanceM: distanceNm * METRES_PER_NAUTICAL_MILE }),
      ...(typeof segment.publicVisible === 'boolean'
        ? { publicVisible: segment.publicVisible }
        : {}),
      open: segment.open,
      ...(typeof segment.endedByOwner === 'boolean'
        ? { endedByOwner: segment.endedByOwner }
        : {}),
    },
  };
}

function stayOf(segment: Segment): StayPoint | null {
  const lon = finite(segment.centre?.longitude);
  const lat = finite(segment.centre?.latitude);
  if (lon === null || lat === null) {
    return null;
  }
  const radiusM = finite(segment.radiusM);
  // Found across a tracker gap: the boat was somewhere in the circle, but the
  // track does not show it.
  const approximate = (finite(segment.gapCount) ?? 0) > 0;
  const kind = stayKindOf(segment.stayKind);
  const kindSource = stayKindSourceOf(segment.stayKindSource);
  const place = placeOf(segment.place);
  return {
    id: segment.id,
    lon,
    lat,
    label: stayLabel(kind, approximate, place),
    kind,
    ...(kindSource === undefined ? {} : { kindSource }),
    ...(place === undefined ? {} : { place }),
    startedAt: segment.start,
    endedAt: segment.end,
    ...(radiusM === null ? {} : { radiusM }),
    approximate,
    ...(typeof segment.publicVisible === 'boolean'
      ? { publicVisible: segment.publicVisible }
      : {}),
  };
}

// The place of the segment right next to a Leg when that is a Stay; a Leg or no
// neighbour gives none, and nothing is skipped over.
function neighbourPlace(segment: Segment | undefined): string | undefined {
  return segment?.kind === 'Stay' ? placeOf(segment.place) : undefined;
}

// Builds the view from loaded segments in any order. `before` is the Stay just
// older than the oldest loaded segment (never drawn, only read for the title of
// the oldest Leg), and `legsOlder` the Legs older than those loaded, so a Leg
// keeps its number as pages arrive.
function viewOf(
  segments: Segment[],
  before: Segment | null,
  legsOlder: number,
): SegmentView {
  const ordered = [...segments].sort(
    (first, second) => Date.parse(first.start) - Date.parse(second.start),
  );
  const features: TrackFeature[] = [];
  const stays: StayPoint[] = [];
  ordered.forEach((segment, segmentIdx) => {
    if (segment.kind === 'Leg') {
      // Every Stay's place counts here (crew and Owner); the public answer is
      // titled on the server from public Stays only.
      const title = composeLegTitle(
        neighbourPlace(
          segmentIdx === 0 ? (before ?? undefined) : ordered[segmentIdx - 1],
        ),
        neighbourPlace(ordered[segmentIdx + 1]),
      );
      const leg = legOf(segment, legsOlder + features.length, title);
      if (leg !== null) {
        features.push(leg);
      }
    } else if (segment.kind === 'Stay') {
      const stay = stayOf(segment);
      if (stay !== null) {
        stays.push(stay);
      }
    }
  });
  return { tracks: { type: 'FeatureCollection', features }, stays };
}

export function toSegmentView(
  response: Pick<SegmentListResponse, 'segments'> &
    Partial<Pick<SegmentListResponse, 'olderStay' | 'legsOlder'>>,
): SegmentView {
  return viewOf(
    response.segments,
    response.olderStay ?? null,
    finite(response.legsOlder) ?? 0,
  );
}

// One answer of the whole-log call: a page of segments, where the next older
// page starts (none at the end of the log), and whether the page stopped at the
// most segments the page may load.
export interface SegmentPage {
  response: SegmentListResponse;
  nextCursor: string | null;
  capped: boolean;
}

// The view of the pages loaded so far, newest page first; the oldest page says
// what lies before them.
export function viewOfPages(pages: readonly SegmentPage[]): SegmentView {
  const oldest = pages[pages.length - 1]?.response;
  return viewOf(
    pages.flatMap((page) => page.response.segments),
    oldest?.olderStay ?? null,
    finite(oldest?.legsOlder) ?? 0,
  );
}

// No range asked: the log newest first, a page at a time; the cursor of the
// previous page asks for the next older one.
export async function fetchSegmentPage(
  client: Client<paths>,
  cursor?: string,
): Promise<ApiResult<SegmentPage>> {
  const result = await settle(() =>
    client.GET(
      '/api/tracking/segments',
      cursor === undefined ? {} : { params: { query: { cursor } } },
    ),
  );
  return result.ok
    ? {
        ok: true,
        data: {
          response: result.data,
          nextCursor: result.data.nextCursor ?? null,
          capped: result.data.capped,
        },
      }
    : result;
}
