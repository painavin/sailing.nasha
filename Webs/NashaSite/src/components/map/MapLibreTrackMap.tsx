// The MapLibre GL JS implementation of TrackMapProps (decision #86). Loaded on demand by TrackMap, so the map library
// is in no other page's bundle. No MapLibre type leaves this file; the props are our own.
import 'maplibre-gl/dist/maplibre-gl.css';
import './map.css';
import {
  AttributionControl,
  addProtocol,
  Map as MapLibreMap,
  NavigationControl,
  Popup,
  ScaleControl,
  setWorkerUrl,
} from 'maplibre-gl';
// MapLibre 6 looks for its worker beside the bundle, where Vite doesn't put it, so the URL is given explicitly.
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?url';
import { PMTiles, Protocol } from 'pmtiles';
import { useEffect, useRef, useState } from 'react';
import { TokenisedSource, withBasemapToken } from './basemap-access';
import { extentOf, extentOfFeature, formatDistance, formatLegTime, legTitle } from './geo';
import {
  buildStyle,
  resolveBasemapUrl,
  selectionFilter,
  toGeoJson,
  TRACK_LAYERS,
  TRACKS_SOURCE,
  type TrackGeoJson,
} from './style';
import type { Bounds, TrackFeature, TrackMapProps } from './types';

const FIT_PADDING = 48;
const FIT_MAX_ZOOM = 12;
// The basemap is built to zoom 15; a little over-zoom is fine, more is a blur.
const MAX_ZOOM = 16;
// Fat-finger room around a tap, in pixels.
const CLICK_SLOP = 8;

let protocolRegistered = false;
const protocol = new Protocol();
const archives = new Set<string>();
// The newest token for each basemap base, read on every request, so a renewal needs no new map.
const currentTokens = new Map<string, string>();

// MapLibre's protocol table is global, so this runs once per page however many maps there are.
function registerPmtiles(base: string, token: string): void {
  if (!protocolRegistered) {
    setWorkerUrl(workerUrl);
    addProtocol('pmtiles', protocol.tile);
    protocolRegistered = true;
  }
  currentTokens.set(base, token);
  const archive = `${base}/tiles.pmtiles`;
  if (!archives.has(archive)) {
    archives.add(archive);
    protocol.add(new PMTiles(new TokenisedSource(archive, () => currentTokens.get(base) ?? '')));
  }
}

function prefersReducedMotion(): boolean {
  return window.matchMedia('(prefers-reduced-motion: reduce)').matches;
}

function popupContent(feature: TrackFeature, timeZone: string): HTMLElement {
  const root = document.createElement('div');
  const title = document.createElement('strong');
  title.textContent = legTitle(feature);
  root.append(title);
  const lines = [
    `From ${formatLegTime(feature.properties.startedAt, timeZone)}`,
    `To ${formatLegTime(feature.properties.endedAt, timeZone)}`,
    formatDistance(feature.properties.distanceM),
  ];
  for (const line of lines) {
    if (line !== null) {
      const row = document.createElement('div');
      row.textContent = line;
      root.append(row);
    }
  }
  return root;
}

function middleOf(feature: TrackFeature): [number, number] {
  const coordinates = feature.geometry.coordinates;
  const middle = coordinates[Math.floor(coordinates.length / 2)] ?? [0, 0];
  return [middle[0], middle[1]];
}

export default function MapLibreTrackMap(props: TrackMapProps) {
  const {
    tracks,
    bounds,
    selectedId = null,
    theme,
    basemapUrl,
    basemapToken,
    timeZone = 'UTC',
    label,
  } = props;
  const containerRef = useRef<HTMLDivElement>(null);
  const mapRef = useRef<MapLibreMap | null>(null);
  const popupRef = useRef<Popup | null>(null);
  const [failure, setFailure] = useState<string | null>(null);
  // The map's own handlers read the newest props through this, so they never go stale.
  const latest = useRef(props);
  const shownTheme = useRef(theme);
  useEffect(() => {
    latest.current = props;
  });

  useEffect(() => {
    const container = containerRef.current;
    if (container === null) {
      return undefined;
    }
    const base = resolveBasemapUrl(latest.current.basemapUrl, window.location.href);
    registerPmtiles(base, latest.current.basemapToken ?? '');
    const initial = latest.current;
    const map = new MapLibreMap({
      container,
      style: buildStyle(initial.theme, base, toGeoJson(initial.tracks), initial.selectedId ?? null),
      maxZoom: MAX_ZOOM,
      // Glyphs and sprites; the tiles get the same token inside TokenisedSource.
      transformRequest: (url) => ({
        url: withBasemapToken(url, base, currentTokens.get(base) ?? ''),
      }),
      attributionControl: false,
      // A track map has no use for rotation, and a rotated map is hard to use from the keyboard.
      dragRotate: false,
      pitchWithRotate: false,
      fadeDuration: prefersReducedMotion() ? 0 : 300,
    });
    map.touchZoomRotate.disableRotation();
    map.keyboard.disableRotation();
    map.addControl(new AttributionControl({ compact: false }), 'bottom-right');
    map.addControl(
      new NavigationControl({ showCompass: false, visualizePitch: false }),
      'top-right',
    );
    map.addControl(new ScaleControl({ unit: 'nautical' }), 'bottom-left');
    const initialBounds = initial.bounds ?? extentOf(initial.tracks);
    if (initialBounds !== null) {
      map.fitBounds(toLngLatBounds(initialBounds), {
        padding: FIT_PADDING,
        maxZoom: FIT_MAX_ZOOM,
        animate: false,
      });
    }

    map.on('click', (event) => {
      const { x, y } = event.point;
      const hit = map.queryRenderedFeatures(
        [
          [x - CLICK_SLOP, y - CLICK_SLOP],
          [x + CLICK_SLOP, y + CLICK_SLOP],
        ],
        { layers: [TRACK_LAYERS.line] },
      )[0];
      const featureId: unknown = hit?.properties.featureId;
      latest.current.onSelect?.(typeof featureId === 'string' ? featureId : null);
    });
    map.on('mousemove', (event) => {
      const { x, y } = event.point;
      const over = map.queryRenderedFeatures(
        [
          [x - CLICK_SLOP, y - CLICK_SLOP],
          [x + CLICK_SLOP, y + CLICK_SLOP],
        ],
        { layers: [TRACK_LAYERS.line] },
      );
      map.getCanvas().style.cursor = over.length > 0 ? 'pointer' : '';
    });
    // A missing file or a refused token is shown, not swallowed; one note is enough.
    map.on('error', () => {
      setFailure('The map could not load all of its pieces. The list of legs below still works.');
    });
    const canvas = map.getCanvas();
    canvas.setAttribute('role', 'application');
    canvas.setAttribute('aria-label', latest.current.label ?? 'Map of the track');

    mapRef.current = map;
    return () => {
      popupRef.current?.remove();
      popupRef.current = null;
      map.remove();
      mapRef.current = null;
    };
  }, []);

  useEffect(() => {
    currentTokens.set(resolveBasemapUrl(basemapUrl, window.location.href), basemapToken ?? '');
  }, [basemapUrl, basemapToken]);

  // The basemap and its sprites change with the theme; the style carries the tracks and the selection with it.
  useEffect(() => {
    const map = mapRef.current;
    if (map === null || shownTheme.current === theme) {
      return;
    }
    shownTheme.current = theme;
    const base = resolveBasemapUrl(basemapUrl, window.location.href);
    map.setStyle(buildStyle(theme, base, toGeoJson(tracks), selectedId));
    // eslint-disable-next-line react-hooks/exhaustive-deps -- only a theme change restyles; the others update in place
  }, [theme]);

  useEffect(() => {
    const map = mapRef.current;
    if (map === null) {
      return undefined;
    }
    const update = () => {
      const source = map.getSource(TRACKS_SOURCE);
      if (source !== undefined && 'setData' in source) {
        (source as { setData: (data: TrackGeoJson) => void }).setData(toGeoJson(tracks));
      }
      const target = bounds ?? extentOf(tracks);
      if (target !== null) {
        map.fitBounds(toLngLatBounds(target), {
          padding: FIT_PADDING,
          maxZoom: FIT_MAX_ZOOM,
          animate: !prefersReducedMotion(),
        });
      }
    };
    if (map.isStyleLoaded()) {
      update();
      return undefined;
    }
    map.once('style.load', update);
    return () => {
      map.off('style.load', update);
    };
  }, [tracks, bounds]);

  useEffect(() => {
    const map = mapRef.current;
    if (map === null) {
      return undefined;
    }
    const show = () => {
      if (map.getLayer(TRACK_LAYERS.selected) !== undefined) {
        map.setFilter(TRACK_LAYERS.selected, selectionFilter(selectedId));
      }
      popupRef.current?.remove();
      popupRef.current = null;
      const feature = tracks.features.find((candidate) => candidate.id === selectedId);
      if (feature === undefined) {
        return;
      }
      const extent = extentOfFeature(feature);
      if (extent !== null) {
        map.fitBounds(toLngLatBounds(extent), {
          padding: FIT_PADDING,
          maxZoom: FIT_MAX_ZOOM,
          animate: !prefersReducedMotion(),
        });
      }
      const popup = new Popup({ closeButton: true, closeOnClick: false, maxWidth: '280px' })
        .setLngLat(middleOf(feature))
        .setDOMContent(popupContent(feature, timeZone));
      popup.on('close', () => {
        if (popupRef.current === popup) {
          popupRef.current = null;
          latest.current.onSelect?.(null);
        }
      });
      popup.addTo(map);
      popupRef.current = popup;
    };
    if (map.isStyleLoaded()) {
      show();
      return undefined;
    }
    map.once('style.load', show);
    return () => {
      map.off('style.load', show);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps -- tracks and zone are read when a leg is picked
  }, [selectedId]);

  return (
    <div className="nasha-map">
      <div
        ref={containerRef}
        className="nasha-map__canvas"
        aria-label={label ?? 'Map of the track'}
      />
      {failure !== null && (
        <p role="alert" className="mt-2 text-sm text-ink">
          {failure}
        </p>
      )}
    </div>
  );
}

function toLngLatBounds(bounds: Bounds): [[number, number], [number, number]] {
  return [
    [bounds[0], bounds[1]],
    [bounds[2], bounds[3]],
  ];
}
