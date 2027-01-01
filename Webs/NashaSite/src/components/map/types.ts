/*
 * Module Name
 *
 *      types.ts
 *
 * Reference
 *
 *      docs/architecture/site/where-we-are.md#the-interface
 *      docs/architecture/tracking/gps-fix-serving.md section 2
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      The map's contract: GeoJSON and our own types in, nothing from any map
 *      library out. Any provider (MapLibre now; Azure Maps or Google later)
 *      implements TrackMapProps and nothing else.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Markers (the last known GPS fix, the playhead), speed colouring, follow and
// an overlay-aware fit are props here; `stays` (anchorage and marina points)
// arrive with the detector. Everything on this map is exact position data: Crew
// and up only, fetched after sign-in, never built into a page.

import type { MapOverlays } from './map-overlays';

export type MapTheme = 'light' | 'dark';

export type MapProviderName = 'maplibre';

// West, south, east, north in degrees.
export type Bounds = readonly [
  west: number,
  south: number,
  east: number,
  north: number,
];

export interface TrackProperties {
  // ISO 8601, UTC, as the API sends them.
  startedAt: string;
  endedAt: string;
  // One ISO time per coordinate, for playback later.
  times: readonly string[];
  legIdx: number;
  // The journey from the places of the Stays around the Leg ("X to Y", "From
  // X"); absent when no end has a name. The public answer holds the names of
  // public Stays only.
  title?: string;
  // The leg's length in metres before it was simplified; absent when unknown.
  distanceM?: number;
  // The Owner's choice to hide this passage from the public; sent to the Owner
  // only, so absent for everyone else.
  publicVisible?: boolean;
  // Sent to the Owner only: the Leg is still growing, and the Owner has ended
  // it by hand (its end-of-Leg mark).
  open?: boolean;
  endedByOwner?: boolean;
}

export interface TrackFeature {
  type: 'Feature';
  id: string;
  geometry: {
    type: 'LineString';
    coordinates: readonly (readonly [lon: number, lat: number])[];
  };
  properties: TrackProperties;
}

export interface TrackCollection {
  type: 'FeatureCollection';
  features: readonly TrackFeature[];
}

// What kind of stop a Stay was. Marina is the server's default until the Owner
// or the detector says otherwise.
export type StayKind = 'Anchor' | 'Mooring' | 'Marina' | 'LaidUp';

// Where the kind came from: the server's default, a detector, or the Owner's
// own choice.
export type ValueSource = 'Default' | 'Detected' | 'Owner';

// A place the boat stayed: the centre is the mean of its GPS fixes and RadiusM
// the largest distance from it (the public answer has no radius). Approximate
// is a Stay found across a tracker gap, drawn dashed and hollow.
export interface StayPoint {
  id: string;
  lon: number;
  lat: number;
  // The kind in words, for the marker's name, tooltip and popup ("Stay at
  // anchor").
  label: string;
  kind: StayKind;
  kindSource?: ValueSource;
  startedAt: string;
  endedAt: string;
  radiusM?: number;
  approximate?: boolean;
  // The Owner's choice to hide this Stay from the public; sent to the Owner
  // only, so absent for everyone else.
  publicVisible?: boolean;
  // Nights spent there, counted in the boat's zone; absent where the page was
  // not given enough to count them.
  nights?: number;
  // The GeoNames place name at the Stay's centre, as the server sent it (the
  // public answer carries it only for a Stay the public may see); absent when
  // there is none.
  place?: string;
}

// 'speed' colours the selected leg (every leg when none is selected) by speed
// over the ground, from the leg's own distances and times.
export type ColorBy = 'none' | 'speed';

// A boat arrow (the last known GPS fix) or a playhead dot. HeadingDeg is
// degrees true; absent or null draws it unrotated. A marker is decoration for
// the pointer; the page's text says the same thing.
export interface MapMarker {
  id: string;
  kind: 'boat' | 'playhead';
  lon: number;
  lat: number;
  headingDeg?: number | null;
}

// Pixels kept clear on each side when the view is fitted, so an overlay never
// sits on the track.
export interface MapPadding {
  top: number;
  right: number;
  bottom: number;
  left: number;
}

// Eases the view to a marker each time requestId changes; 0 means no request
// yet.
export interface FollowRequest {
  markerId: string;
  requestId: number;
}

// Keeps a marker centred at the follow zoom while `on` (the season timelapse);
// a pan, zoom or key move by the visitor calls onUserMove, and the page then
// turns `on` off. The one-shot `follow` above is unchanged.
export interface TrackingRequest {
  markerId: string;
  on: boolean;
  onUserMove: () => void;
}

export interface TrackMapProps {
  tracks: TrackCollection;
  // Extra layers the Owner switched on for this map (GeoNames places, Seamap
  // seamarks); absent or null files draw nothing.
  overlays?: MapOverlays;
  stays?: readonly StayPoint[];
  // Where to fit the view; defaults to the extent of the tracks.
  bounds?: Bounds;
  selectedId?: string | null;
  onSelect?: (id: string | null) => void;
  theme: MapTheme;
  // Base URL of the basemap files: `/basemap` locally, the blob container in
  // Azure; no query. See where-we-are.
  basemapUrl: string;
  // The read token from GET /api/public-files/token?container=basemap, added to
  // every basemap request; empty or absent locally. Change it to renew.
  basemapToken?: string;
  // The archive under basemapUrl (the token response's selected.tiles);
  // defaults to "tiles.pmtiles". A new name restyles the map.
  basemapTilesFile?: string;
  // IANA zone for the times shown; the boat's zone. Defaults to UTC.
  timeZone?: string;
  // Which implementation draws it; defaults to the site's configured provider.
  provider?: MapProviderName;
  // A short description of what the map shows, for assistive technology.
  label?: string;
  markers?: readonly MapMarker[];
  colorBy?: ColorBy;
  follow?: FollowRequest;
  tracking?: TrackingRequest;
  // Each time this changes the view fits every leg again (zoom out); 0 means no
  // request yet.
  fitRequestId?: number;
  // Applied to every fit (the first, a new range, a picked leg); the view is
  // fitted again when it changes.
  padding?: MapPadding;
  // The popup over a picked leg; default true. A page that lists the legs
  // itself turns it off.
  popups?: boolean;
  // Fill the parent's height instead of the fixed 28 rem, with no border of its
  // own (the page's card is the frame).
  fill?: boolean;
  // Draw only the map: the caller supplies the leg list and the keyboard hint
  // (TrackMap only).
  bare?: boolean;
}

// The map that places a privacy zone's centre (Owner only, on the settings
// page). The caller owns the position: a click is reported through onPick and
// the caller sends the new centre back. Nothing here leaves the browser except
// tile requests.
export interface ZonePickerProps {
  theme: MapTheme;
  basemapUrl: string;
  basemapToken?: string;
  basemapTilesFile?: string;
  // Where an empty map starts instead of the whole world (the browser's
  // position, memory only); ignored once a centre is set.
  startView?: { lon: number; lat: number } | null;
  // The marker; null draws none.
  centre: { lon: number; lat: number } | null;
  // The circle's radius in nautical miles; null draws the marker alone.
  radiusNm: number | null;
  // A click on the map, in degrees; the longitude may lie beyond -180 to 180 on
  // a repeated copy of the world.
  onPick: (lon: number, lat: number) => void;
  // The map is not fully working: fatal when it could not start (no WebGL),
  // else a tile or style piece failed.
  onProblem: (fatal: boolean) => void;
  label: string;
}
