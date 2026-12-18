/*
 * Module Name
 *
 *      MapLibreTrackMap.tsx
 *
 * Reference
 *
 *      docs/architecture/site/where-we-are.md#the-interface
 *
 * Abstract
 *
 *      The MapLibre GL JS implementation of TrackMapProps. Loaded on demand by
 *      TrackMap, so the map library is in no other page's bundle.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// No MapLibre type leaves this file; the props are our own.
import 'maplibre-gl/dist/maplibre-gl.css';
import './map.css';
import {
  AttributionControl,
  Map as MapLibreMap,
  Marker,
  NavigationControl,
  Popup,
  ScaleControl,
} from 'maplibre-gl';
import { useEffect, useRef, useState } from 'react';
import { withBasemapToken } from './basemap-access';
import { fitFeature, fitStay, styleHasLayer } from './fit';
import {
  extentOf,
  extentOfFeature,
  formatDistance,
  formatLegTime,
  formatStayDuration,
  legTitle,
  staySummary,
} from './geo';
import {
  buildStyle,
  lineOpacity,
  resolveBasemapUrl,
  selectionFilter,
  SPEED_SOURCE,
  STAY_LAYERS,
  STAYS_SOURCE,
  toGeoJson,
  toStaysGeoJson,
  toSpeedGeoJson,
  TRACK_LAYERS,
  TRACKS_SOURCE,
  type StaysGeoJson,
  type StyleOptions,
  type TrackGeoJson,
} from './style';
import {
  basemapTokenFor,
  DEFAULT_TILES_FILE,
  setBasemapToken,
} from './pmtiles-registry';
import { applyOverlays } from './apply-overlays';
import { NO_OVERLAYS } from './map-overlays';
import { registerPmtiles } from './register-pmtiles';
import type {
  Bounds,
  MapMarker,
  MapPadding,
  StayPoint,
  TrackFeature,
  TrackMapProps,
} from './types';

const DEFAULT_PADDING: MapPadding = {
  top: 48,
  right: 48,
  bottom: 48,
  left: 48,
};
const FIT_MAX_ZOOM = 12;
// Follow comes in close enough to see the boat's surroundings; the basemap is
// built to zoom 15.
const FOLLOW_ZOOM = 11;
const FOLLOW_MS = 800;
// The basemap is built to zoom 15; a little over-zoom is fine, more is a blur.
const MAX_ZOOM = 16;
// Fat-finger room around a tap, in pixels.
const CLICK_SLOP = 8;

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

function styleOptionsOf(props: TrackMapProps): StyleOptions {
  const pickedId = props.selectedId ?? null;
  // A picked Stay highlights its own ring; the legs then read as if nothing
  // were picked.
  const selectedId = props.tracks.features.some((leg) => leg.id === pickedId)
    ? pickedId
    : null;
  return {
    tracks: toGeoJson(props.tracks),
    speed: toSpeedGeoJson(props.tracks.features, selectedId),
    stays: toStaysGeoJson(props.stays ?? [], pickedId),
    selectedId,
    colorBy: props.colorBy ?? 'none',
  };
}

const BOAT_ARROW =
  '<svg viewBox="0 0 24 24" width="30" height="30" aria-hidden="true"><path d="M12 2 20 21 12 17 4 21Z" /></svg>';
const PLAYHEAD_DOT =
  '<svg viewBox="0 0 24 24" width="22" height="22" aria-hidden="true"><circle cx="12" cy="12" r="8" /></svg>';

// The marker is for the pointer; the page's own text carries the same facts, so
// it is hidden from assistive tech.
function markerElement(kind: MapMarker['kind']): HTMLDivElement {
  const element = document.createElement('div');
  element.className = `nasha-marker nasha-marker--${kind}`;
  element.setAttribute('aria-hidden', 'true');
  element.innerHTML = kind === 'boat' ? BOAT_ARROW : PLAYHEAD_DOT;
  return element;
}

const STAY_DOT_SOLID =
  '<svg viewBox="0 0 20 20" width="20" height="20" aria-hidden="true"><circle cx="10" cy="10" r="6" /></svg>';
const STAY_DOT_HOLLOW =
  '<svg viewBox="0 0 20 20" width="20" height="20" aria-hidden="true"><circle cx="10" cy="10" r="6" /></svg>';

// A real button, so a keyboard user can reach a Stay and open its details;
// hollow and dashed when the position is approximate.
function stayElement(stay: StayPoint, timeZone: string): HTMLButtonElement {
  const element = document.createElement('button');
  element.type = 'button';
  element.className = `nasha-stay ${stay.approximate === true ? 'nasha-stay--approximate' : 'nasha-stay--exact'}`;
  element.dataset.stayId = stay.id;
  element.setAttribute('aria-label', staySummary(stay, timeZone));
  element.title = staySummary(stay, timeZone);
  element.innerHTML =
    stay.approximate === true ? STAY_DOT_HOLLOW : STAY_DOT_SOLID;
  return element;
}

function stayPopupContent(stay: StayPoint, timeZone: string): HTMLElement {
  const root = document.createElement('div');
  const title = document.createElement('strong');
  title.textContent = stay.label;
  root.append(title);
  const duration = formatStayDuration(stay.startedAt, stay.endedAt);
  for (const line of [
    `From ${formatLegTime(stay.startedAt, timeZone)}`,
    `To ${formatLegTime(stay.endedAt, timeZone)}`,
    duration === '' ? null : duration,
  ]) {
    if (line !== null) {
      const row = document.createElement('div');
      row.textContent = line;
      root.append(row);
    }
  }
  return root;
}

interface DrawnMarker {
  marker: Marker;
  kind: MapMarker['kind'];
}

interface Source {
  setData: (
    data: TrackGeoJson | ReturnType<typeof toSpeedGeoJson> | StaysGeoJson,
  ) => void;
}

function styleHasTracks(map: MapLibreMap): boolean {
  return styleHasLayer(map, TRACK_LAYERS.line);
}

function sourceOf(map: MapLibreMap, id: string): Source | null {
  const source = map.getSource(id);
  return source !== undefined && 'setData' in source
    ? (source as unknown as Source)
    : null;
}

// The extra layers go under the stays and tracks, so the boat's own lines stay
// on top.
function drawOverlays(map: MapLibreMap, props: TrackMapProps): void {
  applyOverlays(
    map,
    {
      overlays: props.overlays,
      base: resolveBasemapUrl(props.basemapUrl, window.location.href),
      token: props.basemapToken ?? '',
      theme: props.theme,
      before: STAY_LAYERS.fill,
    },
    registerPmtiles,
  );
}

export default function MapLibreTrackMap(props: TrackMapProps) {
  const {
    tracks,
    bounds,
    selectedId = null,
    theme,
    basemapUrl,
    basemapToken,
    basemapTilesFile = DEFAULT_TILES_FILE,
    label,
    colorBy = 'none',
    markers,
    stays,
    follow,
    tracking,
    fitRequestId = 0,
    padding,
    popups = true,
    fill = false,
    overlays = NO_OVERLAYS,
  } = props;
  const containerRef = useRef<HTMLDivElement>(null);
  const mapRef = useRef<MapLibreMap | null>(null);
  const popupRef = useRef<Popup | null>(null);
  const drawnMarkers = useRef(new Map<string, DrawnMarker>());
  const stayMarkers = useRef<Marker[]>([]);
  const stayPopupRef = useRef<Popup | null>(null);
  const [failure, setFailure] = useState<string | null>(null);
  // The map's own handlers read the newest props through this, so they never go
  // stale.
  const latest = useRef(props);
  const shownTheme = useRef(theme);
  const shownTiles = useRef(basemapTilesFile);
  const handledFollow = useRef(follow?.requestId ?? 0);
  // True while the camera is still easing in to a followed marker; the marker's
  // own updates wait for it to land.
  const entering = useRef(false);
  const handledFit = useRef(fitRequestId);
  const paddingKey =
    padding === undefined ? '' : Object.values(padding).join(',');
  useEffect(() => {
    latest.current = props;
  });

  useEffect(() => {
    const container = containerRef.current;
    if (container === null) {
      return undefined;
    }
    const base = resolveBasemapUrl(
      latest.current.basemapUrl,
      window.location.href,
    );
    registerPmtiles(
      base,
      shownTiles.current,
      latest.current.basemapToken ?? '',
    );
    const initial = latest.current;
    const map = new MapLibreMap({
      container,
      style: buildStyle(
        initial.theme,
        base,
        shownTiles.current,
        styleOptionsOf(initial),
      ),
      maxZoom: MAX_ZOOM,
      // Glyphs and sprites; the tiles get the same token inside
      // TokenisedSource.
      transformRequest: (url) => ({
        url: withBasemapToken(url, base, basemapTokenFor(base)),
      }),
      attributionControl: false,
      // A track map has no use for rotation, and a rotated map is hard to use
      // from the keyboard.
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
        padding: initial.padding ?? DEFAULT_PADDING,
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
      latest.current.onSelect?.(
        typeof featureId === 'string' ? featureId : null,
      );
    });
    // Follow: a move the visitor makes (drag, wheel, pinch, keys) carries the
    // original event; ours never do.
    const userMoved = (event: { originalEvent?: unknown }) => {
      if (event.originalEvent !== undefined) {
        latest.current.tracking?.onUserMove();
      }
    };
    // A new style (the first, or a theme change) starts without the extra
    // layers, so they are drawn again.
    map.on('style.load', () => {
      drawOverlays(map, latest.current);
    });
    map.on('dragstart', userMoved);
    map.on('zoomstart', userMoved);
    map.on('movestart', userMoved);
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
    // A missing file or a refused token is shown, not swallowed; one note is
    // enough.
    map.on('error', () => {
      setFailure(
        'The map could not load all of its pieces. The list of legs still works.',
      );
    });
    const canvas = map.getCanvas();
    canvas.setAttribute('role', 'application');
    canvas.setAttribute(
      'aria-label',
      latest.current.label ?? 'Map of the track',
    );
    // A card that grows or shrinks (a collapsing overlay never does, but the
    // grid does) needs the canvas told.
    const resize = new ResizeObserver(() => {
      map.resize();
    });
    resize.observe(container);

    mapRef.current = map;
    const markersDrawn = drawnMarkers.current;
    return () => {
      resize.disconnect();
      popupRef.current?.remove();
      popupRef.current = null;
      for (const drawn of markersDrawn.values()) {
        drawn.marker.remove();
      }
      markersDrawn.clear();
      map.remove();
      mapRef.current = null;
    };
  }, []);

  useEffect(() => {
    setBasemapToken(
      resolveBasemapUrl(basemapUrl, window.location.href),
      basemapToken ?? '',
    );
  }, [basemapUrl, basemapToken]);

  // The basemap and its sprites change with the theme, and the archive with a
  // switch to another dated file; the style carries the tracks and the
  // selection with it.
  useEffect(() => {
    const map = mapRef.current;
    if (
      map === null ||
      (shownTheme.current === theme && shownTiles.current === basemapTilesFile)
    ) {
      return;
    }
    shownTheme.current = theme;
    shownTiles.current = basemapTilesFile;
    const base = resolveBasemapUrl(basemapUrl, window.location.href);
    registerPmtiles(base, basemapTilesFile, basemapToken ?? '');
    map.setStyle(
      buildStyle(theme, base, basemapTilesFile, styleOptionsOf(latest.current)),
    );
    // eslint-disable-next-line react-hooks/exhaustive-deps -- only a theme or archive change restyles; the others update in place
  }, [theme, basemapTilesFile]);

  // The GeoNames places and the Seamap seamarks, when the Owner has switched
  // them on for this map and chosen their files.
  useEffect(() => {
    const map = mapRef.current;
    if (map?.isStyleLoaded() === true) {
      drawOverlays(map, latest.current);
    }
  }, [overlays.geoNames, overlays.seamap, basemapUrl, basemapToken]);

  // The tracks, the picked leg and the colouring, in place: data, the highlight
  // filter, which layers show.
  useEffect(() => {
    const map = mapRef.current;
    if (map === null) {
      return undefined;
    }
    const sync = () => {
      const options = styleOptionsOf(latest.current);
      sourceOf(map, TRACKS_SOURCE)?.setData(options.tracks);
      sourceOf(map, SPEED_SOURCE)?.setData(options.speed);
      sourceOf(map, STAYS_SOURCE)?.setData(options.stays ?? toStaysGeoJson([]));
      const speeding = options.colorBy === 'speed';
      if (map.getLayer(TRACK_LAYERS.selected) !== undefined) {
        map.setFilter(
          TRACK_LAYERS.selected,
          selectionFilter(options.selectedId),
        );
        map.setLayoutProperty(
          TRACK_LAYERS.selected,
          'visibility',
          speeding ? 'none' : 'visible',
        );
        map.setLayoutProperty(
          TRACK_LAYERS.speed,
          'visibility',
          speeding ? 'visible' : 'none',
        );
        map.setPaintProperty(
          TRACK_LAYERS.line,
          'line-opacity',
          lineOpacity(options.selectedId),
        );
      }
    };
    if (styleHasTracks(map)) {
      sync();
      return undefined;
    }
    map.once('style.load', sync);
    return () => {
      map.off('style.load', sync);
    };
  }, [tracks, selectedId, colorBy, stays]);

  // A new range of tracks: fit all of it, with room for whatever the page lays
  // over the map.
  useEffect(() => {
    const map = mapRef.current;
    if (map === null) {
      return undefined;
    }
    const fitAll = () => {
      const target = latest.current.bounds ?? extentOf(latest.current.tracks);
      if (target !== null) {
        map.fitBounds(toLngLatBounds(target), {
          padding: latest.current.padding ?? DEFAULT_PADDING,
          maxZoom: FIT_MAX_ZOOM,
          animate: !prefersReducedMotion(),
        });
      }
    };
    if (styleHasTracks(map)) {
      fitAll();
      return undefined;
    }
    map.once('style.load', fitAll);
    return () => {
      map.off('style.load', fitAll);
    };
  }, [tracks, bounds]);

  // The picked leg: fit it, and name it in a popup unless the page lists the
  // legs itself. Putting the pick away fits every leg again.
  const previousPick = useRef<string | null>(null);
  useEffect(() => {
    const map = mapRef.current;
    if (map === null) {
      return undefined;
    }
    const putAway = previousPick.current !== null && selectedId === null;
    previousPick.current = selectedId;
    const show = () => {
      popupRef.current?.remove();
      popupRef.current = null;
      const feature = latest.current.tracks.features.find(
        (candidate) => candidate.id === selectedId,
      );
      const pickedStay = (latest.current.stays ?? []).find(
        (candidate) => candidate.id === selectedId,
      );
      if (feature === undefined && pickedStay !== undefined) {
        fitStay(
          map,
          pickedStay,
          latest.current.padding,
          !prefersReducedMotion(),
        );
        return;
      }
      if (feature === undefined) {
        const target = putAway
          ? (latest.current.bounds ?? extentOf(latest.current.tracks))
          : null;
        if (target !== null) {
          map.fitBounds(toLngLatBounds(target), {
            padding: latest.current.padding ?? DEFAULT_PADDING,
            maxZoom: FIT_MAX_ZOOM,
            animate: !prefersReducedMotion(),
          });
        }

        return;
      }
      fitFeature(map, feature, latest.current.padding, !prefersReducedMotion());
      if (latest.current.popups === false) {
        return;
      }
      const popup = new Popup({
        closeButton: true,
        closeOnClick: false,
        maxWidth: '280px',
      })
        .setLngLat(middleOf(feature))
        .setDOMContent(popupContent(feature, latest.current.timeZone ?? 'UTC'));
      popup.on('close', () => {
        if (popupRef.current === popup) {
          popupRef.current = null;
          latest.current.onSelect?.(null);
        }
      });
      popup.addTo(map);
      popupRef.current = popup;
    };
    if (styleHasTracks(map)) {
      show();
      return undefined;
    }
    map.once('style.load', show);
    return () => {
      map.off('style.load', show);
    };
  }, [selectedId, popups]);

  // The overlay opened or closed: fit again so the track stays clear of it. The
  // first run is the mount.
  const firstPadding = useRef(true);
  useEffect(() => {
    const map = mapRef.current;
    if (map === null || firstPadding.current) {
      firstPadding.current = false;
      return;
    }
    const current = latest.current;
    const feature = current.tracks.features.find(
      (candidate) => candidate.id === current.selectedId,
    );
    const pickedStay = (current.stays ?? []).find(
      (candidate) => candidate.id === current.selectedId,
    );
    if (feature === undefined && pickedStay !== undefined) {
      fitStay(map, pickedStay, current.padding, !prefersReducedMotion());
      return;
    }
    const target =
      (feature === undefined ? null : extentOfFeature(feature)) ??
      current.bounds ??
      extentOf(current.tracks);
    if (target !== null) {
      map.fitBounds(toLngLatBounds(target), {
        padding: current.padding ?? DEFAULT_PADDING,
        maxZoom: FIT_MAX_ZOOM,
        animate: !prefersReducedMotion(),
      });
    }
  }, [paddingKey]);

  // Markers are DOM elements over the map, so a theme change keeps them; CSS
  // colours them for the theme.
  useEffect(() => {
    const map = mapRef.current;
    if (map === null) {
      return;
    }
    const wanted = new Map(
      (markers ?? []).map((marker) => [marker.id, marker]),
    );
    for (const [id, drawn] of drawnMarkers.current) {
      if (wanted.get(id)?.kind !== drawn.kind) {
        drawn.marker.remove();
        drawnMarkers.current.delete(id);
      }
    }
    for (const marker of wanted.values()) {
      let drawn = drawnMarkers.current.get(marker.id);
      if (drawn === undefined) {
        drawn = {
          kind: marker.kind,
          marker: new Marker({
            element: markerElement(marker.kind),
            rotationAlignment: 'map',
          })
            .setLngLat([marker.lon, marker.lat])
            .addTo(map),
        };
        drawnMarkers.current.set(marker.id, drawn);
      }
      drawn.marker
        .setLngLat([marker.lon, marker.lat])
        .setRotation(marker.headingDeg ?? 0);
    }
    // Following: keep the marker centred without animating, so a jump between
    // Legs never flies across the map.
    const wantedTracking = latest.current.tracking;
    const followed =
      wantedTracking?.on === true
        ? wanted.get(wantedTracking.markerId)
        : undefined;
    if (followed !== undefined && !entering.current) {
      map.jumpTo({
        center: [followed.lon, followed.lat],
        padding: latest.current.padding ?? DEFAULT_PADDING,
      });
    }
  }, [markers]);

  // Follow switched on: come in to the follow zoom on the marker, then keep it
  // centred (above).
  const followOn = tracking?.on === true;
  useEffect(() => {
    const map = mapRef.current;
    const target = (latest.current.markers ?? []).find(
      (marker) => marker.id === latest.current.tracking?.markerId,
    );
    if (map === null || !followOn || target === undefined) {
      return;
    }
    entering.current = true;
    map.once('moveend', () => {
      entering.current = false;
    });
    map.easeTo({
      center: [target.lon, target.lat],
      zoom: FOLLOW_ZOOM,
      padding: latest.current.padding ?? DEFAULT_PADDING,
      duration: prefersReducedMotion() ? 0 : FOLLOW_MS,
    });
  }, [followOn]);

  // Zoom out on request: every leg in view again.
  useEffect(() => {
    const map = mapRef.current;
    if (map === null || fitRequestId === handledFit.current) {
      return;
    }
    handledFit.current = fitRequestId;
    const target = latest.current.bounds ?? extentOf(latest.current.tracks);
    if (target !== null) {
      map.fitBounds(toLngLatBounds(target), {
        padding: latest.current.padding ?? DEFAULT_PADDING,
        maxZoom: FIT_MAX_ZOOM,
        animate: !prefersReducedMotion(),
      });
    }
  }, [fitRequestId]);

  // Stays: one marker each, redrawn when the list changes (it changes once,
  // when the page loads).
  useEffect(() => {
    const map = mapRef.current;
    if (map === null) {
      return undefined;
    }
    const zone = latest.current.timeZone ?? 'UTC';
    const drawn = (stays ?? []).map((stay) => {
      const element = stayElement(stay, zone);
      element.addEventListener('click', (event) => {
        event.stopPropagation();
        // A page with its own list picks the Stay there, as it does for a leg;
        // the list row says the rest.
        if (latest.current.popups === false) {
          latest.current.onSelect?.(stay.id);
          return;
        }
        stayPopupRef.current?.remove();
        stayPopupRef.current = new Popup({
          closeButton: true,
          closeOnClick: true,
          maxWidth: '280px',
        })
          .setLngLat([stay.lon, stay.lat])
          .setDOMContent(stayPopupContent(stay, zone))
          .addTo(map);
      });
      return new Marker({ element }).setLngLat([stay.lon, stay.lat]).addTo(map);
    });
    stayMarkers.current = drawn;
    return () => {
      for (const marker of drawn) {
        marker.remove();
      }
      stayPopupRef.current?.remove();
      stayPopupRef.current = null;
    };
  }, [stays]);

  // The picked Stay's marker is marked, for the pointer and for assistive
  // technology.
  useEffect(() => {
    for (const marker of stayMarkers.current) {
      const element = marker.getElement();
      const picked = element.dataset.stayId === selectedId;
      element.classList.toggle('nasha-stay--selected', picked);
      element.setAttribute('aria-pressed', picked ? 'true' : 'false');
    }
  }, [selectedId, stays]);

  // Follow: ease to the marker each time the page asks.
  useEffect(() => {
    const map = mapRef.current;
    if (
      map === null ||
      follow === undefined ||
      follow.requestId === handledFollow.current
    ) {
      return;
    }
    handledFollow.current = follow.requestId;
    const target = (latest.current.markers ?? []).find(
      (marker) => marker.id === follow.markerId,
    );
    if (target !== undefined) {
      map.easeTo({
        center: [target.lon, target.lat],
        zoom: FOLLOW_ZOOM,
        padding: latest.current.padding ?? DEFAULT_PADDING,
        duration: prefersReducedMotion() ? 0 : FOLLOW_MS,
      });
    }
  }, [follow]);

  return (
    <div className={fill ? 'nasha-map nasha-map--fill' : 'nasha-map'}>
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
