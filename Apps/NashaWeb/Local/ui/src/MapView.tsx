// The map: the site's own basemap style and PMTiles setup, with the analyzer's layers added on top. MapLibre is driven
// directly because the site's TrackMap is built for whole passages, not a moving point (docs/guides/splitter-analyzer.md).
import { registerPmtiles } from '@site/components/map/register-pmtiles';
import { buildStyle, resolveBasemapUrl } from '@site/components/map/style';
import { useTheme } from '@site/components/map/use-environment';
import type { MapTheme } from '@site/components/map/types';
import {
  GeoJSONSource,
  Map as MapLibreMap,
  setWorkerUrl,
  NavigationControl,
  ScaleControl,
  type StyleSpecification,
  type FilterSpecification,
} from 'maplibre-gl';
import 'maplibre-gl/dist/maplibre-gl.css';
// The worker is given explicitly (as the site does), also when there is no basemap and register-pmtiles is not called.
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?url';
import { useEffect, useRef, useState } from 'react';
import {
  anchorShapes,
  collection,
  currentPoint,
  rangeLine,
  rawShapes,
  segmentShapes,
  trailLines,
} from './mapdata';
import { prefersReducedMotion } from './playback';
import { addSeamap, removeSeamap, seamapParts } from './seamap';
import {
  KIND_CHOICES,
  KIND_COLOURS,
  kindColourExpression,
  kindFilterExpression,
  type PlaceKindWord,
} from './placekinds';
import { showZoom, type MapFocus } from './saved';
import type { Paint } from './trace';
import type { AttemptView } from './visible';
import type { GpsFix, Segment } from './types';

interface BasemapAnswer {
  baseUrl: string;
  token: string;
  tilesFile: string;
  // The chosen GeoNames file, or null/absent when there is none.
  geoNamesFile?: string | null;
  // The Seamap seamark tiles (Local only), or null/absent when the file is not there.
  seamapFile?: string | null;
}

// Where the GeoNames places file is read from; registered with the same token as the basemap.
interface PlacesArchive {
  base: string;
  file: string;
}

function isBasemapAnswer(value: unknown): value is BasemapAnswer {
  const record = value as Partial<BasemapAnswer> | null;
  return (
    typeof record?.baseUrl === 'string' &&
    typeof record.token === 'string' &&
    typeof record.tilesFile === 'string'
  );
}

setWorkerUrl(workerUrl);

const PLAIN: Record<MapTheme, string> = { light: '#e8eef2', dark: '#16202b' };

// The local basemap through NashaWeb's own routes when the file is there, else a plain background; never the internet.
interface Styled {
  style: StyleSpecification;
  basemap: boolean;
  // Why there is no basemap, in the server's own words when it gave them.
  why: string;
  places: PlacesArchive | null;
  seamap: PlacesArchive | null;
}

const plainStyle = (theme: MapTheme): StyleSpecification => ({
  version: 8,
  sources: {},
  layers: [{ id: 'plain', type: 'background', paint: { 'background-color': PLAIN[theme] } }],
});

async function styleFor(theme: MapTheme): Promise<Styled> {
  let why = 'No local basemap file.';
  try {
    const response = await fetch('/api/basemap/token');
    const body: unknown = response.ok ? await response.json() : null;
    if (isBasemapAnswer(body)) {
      const base = resolveBasemapUrl(body.baseUrl, window.location.origin);
      // The token route answers even with no basemap file, so look for the file itself.
      const probe = await fetch(`${base}/${body.tilesFile}`, { headers: { Range: 'bytes=0-0' } });
      if (!probe.ok) {
        const detail: unknown = await probe.json().catch(() => null);
        const text = (detail as { detail?: unknown } | null)?.detail;
        why =
          typeof text === 'string' ? text : `The basemap route answered ${String(probe.status)}.`;
        throw new Error(why);
      }
      registerPmtiles(base, body.tilesFile, body.token);
      const style = buildStyle(theme, base, body.tilesFile, {
        tracks: { type: 'FeatureCollection', features: [] },
        speed: { type: 'FeatureCollection', features: [] },
        selectedId: null,
        colorBy: 'none',
      });
      const places =
        typeof body.geoNamesFile === 'string' && body.geoNamesFile !== ''
          ? { base, file: body.geoNamesFile }
          : null;
      if (places) {
        registerPmtiles(places.base, places.file, body.token);
      }
      // The chart's labels need the basemap's glyphs, so it is offered with a basemap only.
      const seamap =
        typeof body.seamapFile === 'string' && body.seamapFile !== ''
          ? { base, file: body.seamapFile }
          : null;
      if (seamap) {
        registerPmtiles(seamap.base, seamap.file, body.token);
      }
      return { style, basemap: true, why: '', places, seamap };
    }
  } catch {
    // No token route or no basemap file: the plain background below.
  }
  return { style: plainStyle(theme), basemap: false, why, places: null, seamap: null };
}

const LAYER_SOURCES = [
  'raw-line',
  'raw-dots',
  'stored',
  'trail',
  'unknown',
  'highlight',
  'segments',
  'ends',
  'anchor',
  'current',
] as const;

function addLayers(map: MapLibreMap, theme: MapTheme): void {
  for (const source of LAYER_SOURCES) {
    map.addSource(source, { type: 'geojson', data: collection([]) });
  }
  const moving = theme === 'dark' ? '#5aa9ff' : '#0b5cad';
  const stopped = theme === 'dark' ? '#c4cad2' : '#6b7280';
  map.addLayer({
    id: 'raw-line',
    type: 'line',
    source: 'raw-line',
    paint: { 'line-color': '#9aa3ad', 'line-width': 1.5 },
  });
  map.addLayer({
    id: 'raw-dots',
    type: 'circle',
    source: 'raw-dots',
    paint: { 'circle-radius': 2.5, 'circle-color': '#9aa3ad' },
  });
  map.addLayer({
    id: 'stored',
    type: 'line',
    source: 'stored',
    paint: {
      'line-color': ['match', ['get', 'kind'], 'Leg', '#2e9e4f', '#8a4fc7'],
      'line-width': 18,
      'line-opacity': 0.18,
    },
  });
  map.addLayer({
    id: 'segments',
    type: 'line',
    source: 'segments',
    paint: {
      'line-color': ['match', ['get', 'kind'], 'Leg', '#2e9e4f', '#8a4fc7'],
      'line-width': 12,
      'line-opacity': 0.3,
    },
  });
  map.addLayer({
    id: 'highlight',
    type: 'line',
    source: 'highlight',
    paint: { 'line-color': '#ffd400', 'line-width': 14, 'line-opacity': 0.7 },
  });
  map.addLayer({
    id: 'trail',
    type: 'line',
    source: 'trail',
    layout: { 'line-cap': 'round', 'line-join': 'round' },
    paint: {
      'line-color': ['match', ['get', 'state'], 'moving', moving, stopped],
      'line-width': 4,
    },
  });
  map.addLayer({
    id: 'unknown',
    type: 'line',
    source: 'unknown',
    layout: { 'line-cap': 'round' },
    paint: { 'line-color': '#e8590c', 'line-width': 5, 'line-dasharray': [1, 1.5] },
  });
  map.addLayer({
    id: 'diameter-fill',
    type: 'fill',
    source: 'anchor',
    filter: ['==', ['get', 'part'], 'diameter'],
    paint: { 'fill-color': '#c2255c', 'fill-opacity': 0.08 },
  });
  map.addLayer({
    id: 'diameter-line',
    type: 'line',
    source: 'anchor',
    filter: ['==', ['get', 'part'], 'diameter'],
    paint: { 'line-color': '#c2255c', 'line-width': 2, 'line-dasharray': [3, 2] },
  });
  map.addLayer({
    id: 'anchor',
    type: 'circle',
    source: 'anchor',
    filter: ['==', ['get', 'part'], 'anchor'],
    paint: {
      'circle-radius': 6,
      'circle-color': '#c2255c',
      'circle-stroke-color': '#ffffff',
      'circle-stroke-width': 2,
    },
  });
  map.addLayer({
    id: 'ends',
    type: 'circle',
    source: 'ends',
    // The larger start marker of a shared GPS fix is drawn first, under the end marker, so both rings show.
    layout: {
      'circle-sort-key': [
        'case',
        ['all', ['==', ['get', 'end'], 'start'], ['get', 'shared']],
        0,
        1,
      ],
    },
    paint: {
      'circle-radius': [
        'match',
        ['get', 'end'],
        'checkpoint',
        7,
        'centre',
        6,
        'start',
        ['case', ['get', 'shared'], 9, 5],
        5,
      ],
      'circle-color': [
        'match',
        ['get', 'end'],
        'start',
        '#ffffff',
        'end',
        '#111111',
        'checkpoint',
        '#ffd400',
        '#c2255c',
      ],
      'circle-stroke-color': ['match', ['get', 'kind'], 'Leg', '#2e9e4f', '#8a4fc7'],
      'circle-stroke-width': 3,
    },
  });
  map.addLayer({
    id: 'current',
    type: 'circle',
    source: 'current',
    paint: {
      'circle-radius': 7,
      'circle-color': '#ffffff',
      'circle-stroke-color': '#000000',
      'circle-stroke-width': 3,
    },
  });
}

const PLACES_SOURCE = 'geonames';
// The tile file holds zoom 11 only (docs/guides/place-index.md); the dots show from there and the names from 13.
const PLACES_MIN_ZOOM = 11;
const PLACE_LABELS_MIN_ZOOM = 13;

function placesOn(map: MapLibreMap, places: PlacesArchive, labels: boolean, theme: MapTheme): void {
  if (map.getSource(PLACES_SOURCE)) {
    return;
  }
  map.addSource(PLACES_SOURCE, { type: 'vector', url: `pmtiles://${places.base}/${places.file}` });
  map.addLayer({
    id: 'geonames-dots',
    type: 'circle',
    source: PLACES_SOURCE,
    'source-layer': 'places',
    minzoom: PLACES_MIN_ZOOM,
    paint: {
      'circle-radius': 4.5,
      'circle-color': kindColourExpression() as unknown as string,
      'circle-stroke-color': theme === 'dark' ? '#0b1118' : '#ffffff',
      'circle-stroke-width': 1.5,
    },
  });
  // Names need the basemap's glyphs; the plain background has none.
  if (labels) {
    map.addLayer({
      id: 'geonames-labels',
      type: 'symbol',
      source: PLACES_SOURCE,
      'source-layer': 'places',
      minzoom: PLACE_LABELS_MIN_ZOOM,
      layout: {
        'text-field': ['get', 'name'],
        'text-font': ['Noto Sans Regular'],
        'text-size': 12,
        'text-offset': [0, 0.9],
        'text-anchor': 'top',
      },
      paint: {
        'text-color': theme === 'dark' ? '#e6edf3' : '#1b2733',
        'text-halo-color': theme === 'dark' ? '#0b1118' : '#ffffff',
        'text-halo-width': 1.5,
      },
    });
  }
}

function placesOff(map: MapLibreMap): void {
  for (const id of ['geonames-labels', 'geonames-dots']) {
    if (map.getLayer(id)) {
      map.removeLayer(id);
    }
  }
  if (map.getSource(PLACES_SOURCE)) {
    map.removeSource(PLACES_SOURCE);
  }
}

function setData(
  map: MapLibreMap,
  source: (typeof LAYER_SOURCES)[number],
  features: unknown[],
): void {
  const target = map.getSource(source);
  if (target instanceof GeoJSONSource) {
    void target.setData(collection(features));
  }
}

interface Props {
  gpsFixes: readonly GpsFix[];
  paint: Paint;
  // Segments the replay has closed by the playhead.
  segments: readonly Segment[];
  // The stored (final) segments, drawn only when asked for.
  stored: readonly Pick<Segment, 'kind' | 'firstIdx' | 'lastIdx'>[] | null;
  // GPS fix indexes of the checkpoints taken so far.
  checkpoints: readonly number[];
  // Where "Show on map" asked the map to go.
  focus: MapFocus | null;
  attempt: AttemptView | undefined;
  playhead: number;
  follow: boolean;
  onFollow: (follow: boolean) => void;
}

export function MapView({
  gpsFixes,
  paint,
  segments,
  stored,
  checkpoints,
  focus,
  attempt,
  playhead,
  follow,
  onFollow,
}: Props) {
  const theme = useTheme();
  const box = useRef<HTMLDivElement>(null);
  const mapRef = useRef<MapLibreMap | null>(null);
  const [ready, setReady] = useState(false);
  const [basemap, setBasemap] = useState<boolean | null>(null);
  const [why, setWhy] = useState('');
  const [places, setPlaces] = useState<PlacesArchive | null>(null);
  const [showPlaces, setShowPlaces] = useState(false);
  const [seamap, setSeamap] = useState<PlacesArchive | null>(null);
  const [showSeamap, setShowSeamap] = useState(false);
  // Every kind is shown until its box is unticked.
  const [shownKinds, setShownKinds] = useState<ReadonlySet<PlaceKindWord>>(
    () => new Set(KIND_CHOICES),
  );

  // One map per theme; the style carries the basemap, the layers are added once it has loaded.
  useEffect(() => {
    let cancelled = false;
    let map: MapLibreMap | null = null;
    void styleFor(theme).then(
      ({ style, basemap: hasBasemap, why: reason, places: archive, seamap: chart }) => {
        if (cancelled || !box.current) {
          return;
        }
        setBasemap(hasBasemap);
        setWhy(reason);
        setPlaces(archive);
        setSeamap(chart);
        const first = gpsFixes[0];
        map = new MapLibreMap({
          container: box.current,
          style,
          center: first ? [first.longitude, first.latitude] : [0, 0],
          zoom: first ? 14 : 2,
          attributionControl: { compact: true },
        });
        map.addControl(new NavigationControl({ showCompass: false }), 'top-right');
        map.addControl(new ScaleControl({ unit: 'metric' }), 'bottom-left');
        map.on('dragstart', () => {
          onFollow(false);
        });
        // Every style that loads (the first, or the plain one after a failure) gets the layers.
        let styled = false;
        map.on('style.load', () => {
          if (map) {
            styled = true;
            addLayers(map, theme);
            mapRef.current = map;
            map.resize();
            setReady(true);
          }
        });
        // A basemap whose style cannot load (a missing sprite, say) must not leave a blank map: fall back to the plain one.
        map.on('error', (failure) => {
          if (!styled && map) {
            setReady(false);
            setBasemap(false);
            setWhy(`The basemap could not be loaded (${failure.error.message}).`);
            map.setStyle(plainStyle(theme));
          }
        });
      },
    );
    return () => {
      cancelled = true;
      setReady(false);
      mapRef.current = null;
      map?.remove();
    };
    // The map is rebuilt for a theme only; the data effects below feed it.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [theme]);

  // The raw GPS fixes are all there is at the start; everything else is added by the effect below as the playhead reaches it.
  // The map takes the space it is given and follows it when the window or a panel changes size.
  useEffect(() => {
    const element = box.current;
    if (!element) {
      return;
    }
    const observer = new ResizeObserver(() => {
      mapRef.current?.resize();
    });
    observer.observe(element);
    return () => {
      observer.disconnect();
    };
  }, []);

  // The places are added under the analyzer's layers; a theme change rebuilds the map and this runs again.
  useEffect(() => {
    const map = mapRef.current;
    if (!ready || !map) {
      return;
    }
    if (showPlaces && places) {
      placesOn(map, places, basemap === true, theme);
      const filter = kindFilterExpression(shownKinds) as FilterSpecification;
      for (const id of ['geonames-labels', 'geonames-dots']) {
        if (map.getLayer(id)) {
          map.setFilter(id, filter);
        }
      }
      if (map.getLayer('raw-line')) {
        for (const id of ['geonames-labels', 'geonames-dots']) {
          if (map.getLayer(id)) {
            map.moveLayer(id, 'raw-line');
          }
        }
      }
    } else {
      placesOff(map);
    }
  }, [ready, showPlaces, places, basemap, theme, shownKinds]);

  // The sprite sheet is copied beside the page at build time (vite.config.ts), so MapLibre reads it from NashaWeb.
  useEffect(() => {
    const map = mapRef.current;
    if (!ready || !map || !seamap) {
      return;
    }
    const spriteBase = `${window.location.origin}${import.meta.env.BASE_URL}seamap-sprites`;
    const parts = seamapParts(seamap.base, seamap.file, spriteBase);
    if (showSeamap) {
      addSeamap(map, parts);
    } else {
      removeSeamap(map, parts);
    }
  }, [ready, showSeamap, seamap]);

  useEffect(() => {
    const map = mapRef.current;
    if (!ready || !map) {
      return;
    }
    const raw = rawShapes(gpsFixes);
    setData(map, 'raw-line', raw.line);
    setData(map, 'raw-dots', raw.dots);
  }, [ready, gpsFixes]);

  useEffect(() => {
    const map = mapRef.current;
    if (!ready || !map) {
      return;
    }
    setData(map, 'stored', stored ? segmentShapes(gpsFixes, stored, gpsFixes.length).lines : []);
  }, [ready, gpsFixes, stored]);

  useEffect(() => {
    const map = mapRef.current;
    if (!ready || !map) {
      return;
    }
    const shapes = segmentShapes(gpsFixes, segments, playhead, checkpoints);
    setData(map, 'trail', trailLines(gpsFixes, paint));
    setData(map, 'unknown', rangeLine(gpsFixes, paint.unknown));
    setData(map, 'highlight', rangeLine(gpsFixes, paint.highlight));
    setData(map, 'segments', shapes.lines);
    setData(map, 'ends', shapes.ends);
    setData(map, 'anchor', anchorShapes(gpsFixes, attempt));
    setData(map, 'current', currentPoint(gpsFixes, playhead));
  }, [ready, gpsFixes, paint, segments, checkpoints, attempt, playhead]);

  useEffect(() => {
    const map = mapRef.current;
    if (ready && map && focus) {
      const target = {
        center: [focus.longitude, focus.latitude] as [number, number],
        zoom: showZoom(map.getZoom()),
      };
      if (prefersReducedMotion()) {
        map.jumpTo(target);
      } else {
        map.easeTo({ ...target, duration: 300 });
      }
    }
  }, [ready, focus]);

  useEffect(() => {
    const map = mapRef.current;
    const gpsFix = gpsFixes[playhead];
    if (ready && map && follow && gpsFix) {
      const target = { center: [gpsFix.longitude, gpsFix.latitude] as [number, number] };
      if (prefersReducedMotion()) {
        map.jumpTo(target);
      } else {
        map.easeTo({ ...target, duration: 150 });
      }
    }
  }, [ready, follow, gpsFixes, playhead]);

  return (
    <div className="map-view">
      <label>
        <input
          type="checkbox"
          checked={follow}
          onChange={(event) => {
            onFollow(event.target.checked);
          }}
        />{' '}
        Follow the GPS fix
      </label>{' '}
      <small>
        {basemap === null
          ? 'Loading the map.'
          : basemap
            ? 'Local basemap.'
            : `${why} Plain background; set Nasha__Basemap__Directory to the folder with the basemap file (see the guide).`}
      </small>
      <div className="places-switch">
        <label>
          <input
            type="checkbox"
            checked={showSeamap}
            disabled={seamap === null}
            onChange={(event) => {
              setShowSeamap(event.target.checked);
            }}
          />{' '}
          Show Seamap seamarks
        </label>{' '}
        <small>
          {seamap === null
            ? 'The Seamap file is not there (put seamap-bvi-fll.pmtiles in the basemap folder), or there is no basemap.'
            : 'Buoys, beacons, lights and hazards from Open Waters Seamap.'}
        </small>
      </div>
      <div className="places-switch">
        <label>
          <input
            type="checkbox"
            checked={showPlaces}
            disabled={places === null}
            onChange={(event) => {
              setShowPlaces(event.target.checked);
            }}
          />{' '}
          Show GeoNames places
        </label>{' '}
        <small>
          {places === null
            ? 'No GeoNames file is chosen in Settings (or set Nasha__Places__File locally).'
            : 'Places show from zoom 11, names from zoom 13.'}
        </small>
        {places ? (
          <ul className="places-legend">
            {KIND_CHOICES.map((kind) => (
              <li key={kind}>
                <label>
                  <input
                    type="checkbox"
                    checked={shownKinds.has(kind)}
                    disabled={!showPlaces}
                    onChange={(event) => {
                      setShownKinds((current) => {
                        const next = new Set(current);
                        if (event.target.checked) {
                          next.add(kind);
                        } else {
                          next.delete(kind);
                        }
                        return next;
                      });
                    }}
                  />{' '}
                  <span className="places-dot" style={{ background: KIND_COLOURS[kind] }} /> {kind}
                </label>
              </li>
            ))}
          </ul>
        ) : null}
      </div>
      <div ref={box} className="map-box" />
    </div>
  );
}
