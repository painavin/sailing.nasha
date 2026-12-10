// The map's contract: GeoJSON and our own types in, nothing from any map library out (decision #86).
// Any provider (MapLibre now; Azure Maps or Google later) implements TrackMapProps and nothing else.
//
// Later iterations add, without changing what is here: a live boat marker (a `boat` prop, crew only), playback
// (a `playhead` time that moves a marker along `properties.times`), and `stays` as anchorage and marina points.
// Everything on this map is exact position data: Crew and up only, fetched after sign-in, never built into a page (S6).

export type MapTheme = 'light' | 'dark';

export type MapProviderName = 'maplibre';

// West, south, east, north in degrees.
export type Bounds = readonly [west: number, south: number, east: number, north: number];

export interface TrackProperties {
  // ISO 8601, UTC, as the API sends them.
  startedAt: string;
  endedAt: string;
  // One ISO time per coordinate, for playback later.
  times: readonly string[];
  legIdx: number;
  // The leg's length in metres before it was simplified; absent when unknown.
  distanceM?: number;
}

export interface TrackFeature {
  type: 'Feature';
  id: string;
  geometry: { type: 'LineString'; coordinates: readonly (readonly [lon: number, lat: number])[] };
  properties: TrackProperties;
}

export interface TrackCollection {
  type: 'FeatureCollection';
  features: readonly TrackFeature[];
}

// A place the boat stayed (anchorage, marina). Empty for now; the detector (gps-tracking D0 to D3) will fill it.
export interface StayPoint {
  id: string;
  lon: number;
  lat: number;
  label: string;
  startedAt: string;
  endedAt: string;
}

export interface TrackMapProps {
  tracks: TrackCollection;
  stays?: readonly StayPoint[];
  // Where to fit the view; defaults to the extent of the tracks.
  bounds?: Bounds;
  selectedId?: string | null;
  onSelect?: (id: string | null) => void;
  theme: MapTheme;
  // Base URL of the basemap files: `/basemap` locally, the blob container in Azure; no query. See docs/guides/map-component.md.
  basemapUrl: string;
  // The read token from GET /api/basemap/token, added to every basemap request; empty or absent locally. Change it to renew.
  basemapToken?: string;
  // IANA zone for the times shown; the boat's zone (Q3). Defaults to UTC.
  timeZone?: string;
  // Which implementation draws it; defaults to the site's configured provider.
  provider?: MapProviderName;
  // A short description of what the map shows, for assistive technology.
  label?: string;
}
