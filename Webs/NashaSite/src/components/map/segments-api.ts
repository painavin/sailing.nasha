// The segments call over the generated client (decision #37), mapped to the map's own types: Legs become the track lines
// and Stays the markers. Crew, Lookout and up; every position is exact (S6), so it is fetched after sign-in, never cached
// and never built into a page.
import type { Client } from 'openapi-fetch';
import type { paths, components } from '../../api/schema';
import { settle, type ApiResult } from '../logbook/data/logbook-api';
import { composeLegTitle } from './leg-title';
import { placeOf, stayKindOf, stayKindSourceOf, stayLabel } from './stay-kind';
import type { StayPoint, TrackCollection, TrackFeature } from './types';

type Segment = components['schemas']['SegmentResponse'];

const METRES_PER_NAUTICAL_MILE = 1852;

export interface SegmentRange {
  from?: string;
  until?: string;
}

export interface SegmentView {
  tracks: TrackCollection;
  stays: StayPoint[];
}

// The generated types call every double "number | string"; a bad value is dropped, never guessed.
function finite(value: number | string | null | undefined): number | null {
  if (value === null || value === undefined) {
    return null;
  }
  const number = typeof value === 'number' ? value : Number(value);
  return Number.isFinite(number) ? number : null;
}

function legOf(segment: Segment, legIdx: number, title: string | undefined): TrackFeature | null {
  const coordinates: [number, number][] = [];
  const times: string[] = [];
  segment.track?.geometry.coordinates.forEach((pair, pointIdx) => {
    const lon = finite(pair[0]);
    const lat = finite(pair[1]);
    if (lon !== null && lat !== null) {
      coordinates.push([lon, lat]);
      // A missing time falls back to the leg's start, as the map's other mapper does; playback then holds still there.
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
      ...(distanceNm === null ? {} : { distanceM: distanceNm * METRES_PER_NAUTICAL_MILE }),
      ...(typeof segment.publicVisible === 'boolean'
        ? { publicVisible: segment.publicVisible }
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
  // Found across a tracker gap: the boat was somewhere in the circle, but the track does not show it.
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
    ...(typeof segment.publicVisible === 'boolean' ? { publicVisible: segment.publicVisible } : {}),
  };
}

// The place of the segment right next to a Leg when that is a Stay; a Leg or no neighbour gives none, and nothing is skipped over.
function neighbourPlace(segment: Segment | undefined): string | undefined {
  return segment?.kind === 'Stay' ? placeOf(segment.place) : undefined;
}

export function toSegmentView(response: components['schemas']['SegmentListResponse']): SegmentView {
  const ordered = [...response.segments].sort(
    (first, second) => Date.parse(first.start) - Date.parse(second.start),
  );
  const features: TrackFeature[] = [];
  const stays: StayPoint[] = [];
  ordered.forEach((segment, segmentIdx) => {
    if (segment.kind === 'Leg') {
      // Every Stay's place counts here (crew and Owner); the public answer is titled on the server from public Stays only.
      const title = composeLegTitle(
        neighbourPlace(ordered[segmentIdx - 1]),
        neighbourPlace(ordered[segmentIdx + 1]),
      );
      const leg = legOf(segment, features.length, title);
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

export async function fetchSegments(
  client: Client<paths>,
  range: SegmentRange,
): Promise<ApiResult<SegmentView>> {
  const result = await settle(() =>
    client.GET('/api/tracking/segments', { params: { query: range } }),
  );
  return result.ok ? { ok: true, data: toSegmentView(result.data) } : result;
}
